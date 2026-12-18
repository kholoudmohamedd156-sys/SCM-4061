<#
 Local CI/CD pipeline (manual trigger from the committed code):
   build images -> run them -> tests -> (only if green) load into kind -> deploy -> verify.
 Stops at the first failing stage. The full log is saved in logs\pipeline-<time>-<commit>.txt
 Run from the repo root in PowerShell:   $env:Jwt__Key = "..."; .\scripts\pipeline.ps1
#>
$ErrorActionPreference = "Continue"     # native commands (docker/kubectl) are checked with $LASTEXITCODE
Set-Location (Split-Path $PSScriptRoot -Parent)

if (-not $env:Jwt__Key) { throw 'Set $env:Jwt__Key first (at least 32 characters)' }
$N = 4061; $NS = "scm-$N"; $CLUSTER = "scm-$N"; $NET = "scm-$N-net"
$tag = (git rev-parse --short HEAD).Trim()
$orderImg = "scm-order-$N`:$tag"; $invImg = "scm-inventory-$N`:$tag"
$testPort = 5201; $testUrl = "http://localhost:$testPort"
New-Item -ItemType Directory -Force logs | Out-Null
$log = "logs\pipeline-$(Get-Date -Format yyyyMMdd-HHmmss)-$tag.txt"
Start-Transcript -Path $log | Out-Null

$script:stage = "init"
function Stage($name) { $script:stage = $name; Write-Host "`n===== STAGE: $name ($(Get-Date -Format HH:mm:ss)) =====" -ForegroundColor Cyan }
function Exec([scriptblock]$cmd) {
  & $cmd
  if ($LASTEXITCODE -ne 0) { throw "command failed (exit $LASTEXITCODE): $cmd" }
}

$exit = 0
try {
  Stage "1 source"
  Write-Host ("commit: " + (git log -1 --format="%h %s"))
  if (git status --porcelain) { Write-Host "WARNING: uncommitted changes exist (images are tagged with the last commit)" -ForegroundColor Yellow }

  Stage "2 build images"
  Exec { docker build -t $invImg OrderService/InventoryService }
  Exec { docker build -t $orderImg OrderService/OrderService }

  Stage "3 start test containers"
  docker network create $NET 2>$null | Out-Null
  docker rm -f pipe-inventory pipe-order 2>$null | Out-Null
  Exec { docker run -d --name pipe-inventory --network $NET $invImg }
  Exec { docker run -d --name pipe-order --network $NET -p "${testPort}:5001" -e Inventory__GrpcUrl=http://pipe-inventory:5002 -e "Jwt__Key=$env:Jwt__Key" $orderImg }
  $admin = & .\scripts\New-Token.ps1 -Role admin
  $ready = $false
  for ($i = 0; $i -lt 30 -and -not $ready; $i++) {
    try { $r = Invoke-WebRequest "$testUrl/api/admin/reset" -Method Post -Headers @{ Authorization = "Bearer $admin" } -UseBasicParsing; $ready = ($r.StatusCode -eq 200) } catch { Start-Sleep 2 }
  }
  if (-not $ready) { docker logs pipe-order; throw "services did not become ready" }
  Write-Host "services are up and talking to each other"

  Stage "4 tests"
  & .\scripts\run-tests.ps1 -BaseUrl $testUrl
  if ($LASTEXITCODE -ne 0) { throw "API tests failed" }
  & .\scripts\grpc-failure-test.ps1 -BaseUrl $testUrl -InventoryContainer pipe-inventory
  if ($LASTEXITCODE -ne 0) { throw "gRPC failure test failed" }

  Stage "5 remove test containers"
  docker rm -f pipe-inventory pipe-order | Out-Null

  Stage "6 load images into kind ($CLUSTER)"
  Exec { kind load docker-image $orderImg $invImg --name $CLUSTER }

  Stage "7 deploy to Kubernetes ($NS)"
  Exec { kubectl apply -f k8s/namespace.yaml }
  kubectl -n $NS create secret generic scm-jwt --from-literal=Jwt__Key="$env:Jwt__Key" --dry-run=client -o yaml | kubectl apply -f -
  if ($LASTEXITCODE -ne 0) { throw "secret creation failed" }
  Exec { kubectl apply -f k8s/inventory.yaml -f k8s/order.yaml }
  Exec { kubectl -n $NS set image deployment/inventory-service inventory-service=$invImg }
  Exec { kubectl -n $NS set image deployment/order-service order-service=$orderImg }
  Exec { kubectl -n $NS rollout status deployment/inventory-service --timeout=180s }
  Exec { kubectl -n $NS rollout status deployment/order-service --timeout=180s }
  Exec { kubectl -n $NS get pods }

  Stage "8 verify deployment"
  $pf = Start-Process kubectl -ArgumentList "-n $NS port-forward svc/order-service 5102:5001" -PassThru -WindowStyle Hidden
  Start-Sleep 5
  try {
    [void](Invoke-WebRequest "http://localhost:5102/api/admin/reset" -Method Post -Headers @{ Authorization = "Bearer $admin" } -UseBasicParsing)
    $r = Invoke-WebRequest "http://localhost:5102/api/orders" -Method Post -Headers @{ Authorization = "Bearer $admin" } `
         -Body '{"resourceId":"4061-R2","quantity":1,"customer":"Ali"}' -ContentType "application/json" -UseBasicParsing
    if ($r.StatusCode -ne 201) { throw "smoke test returned $($r.StatusCode)" }
    Write-Host "smoke test OK (201): order-service -> inventory-service inside Kubernetes"
  } finally { Stop-Process -Id $pf.Id -Force -ErrorAction SilentlyContinue }
}
catch {
  Write-Host "##### PIPELINE FAILED in stage '$($script:stage)': $($_.Exception.Message)" -ForegroundColor Red
  $exit = 1
}
finally {
  docker rm -f pipe-inventory pipe-order 2>$null | Out-Null
}
if ($exit -eq 0) { Write-Host "##### PIPELINE SUCCEEDED (commit $tag)" -ForegroundColor Green }
Stop-Transcript | Out-Null
exit $exit
