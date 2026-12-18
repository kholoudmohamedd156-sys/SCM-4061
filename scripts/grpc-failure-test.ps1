<# gRPC failure test: stop the inventory container, REST must answer 503 and create nothing.
   Uses the pipeline's test containers (or your docker containers from Task 6a).
   Usage: .\scripts\grpc-failure-test.ps1 -BaseUrl http://localhost:5001 -InventoryContainer inventory-service #>
param(
  [string]$BaseUrl = "http://localhost:5001",
  [string]$InventoryContainer = "inventory-service"
)
$admin = & "$PSScriptRoot\New-Token.ps1" -Role admin
$h = @{ Authorization = "Bearer $admin" }
function Post($body) {
  try { $r = Invoke-WebRequest "$BaseUrl/api/orders" -Method Post -Headers $h -Body $body -ContentType "application/json" -UseBasicParsing; return [int]$r.StatusCode }
  catch { if ($_.Exception.Response) { return [int]$_.Exception.Response.StatusCode } else { return 0 } }
}
$body = '{"resourceId":"4061-R2","quantity":1,"customer":"Ali"}'
[void](Invoke-WebRequest "$BaseUrl/api/admin/reset" -Method Post -Headers $h -UseBasicParsing)
$before = (Invoke-WebRequest "$BaseUrl/api/orders" -Headers $h -UseBasicParsing).Content
docker stop $InventoryContainer | Out-Null
Start-Sleep 2
$code = Post $body
$after = (Invoke-WebRequest "$BaseUrl/api/orders" -Headers $h -UseBasicParsing).Content
docker start $InventoryContainer | Out-Null
Start-Sleep 5
$ok = $true
if ($code -ne 503) { Write-Host "[FAIL] expected 503 while gRPC is down, got $code" -ForegroundColor Red; $ok = $false } else { Write-Host "[PASS] gRPC down -> 503" -ForegroundColor Green }
if ($before -ne $after) { Write-Host "[FAIL] orders changed while gRPC was down" -ForegroundColor Red; $ok = $false } else { Write-Host "[PASS] no order was created" -ForegroundColor Green }
$code2 = Post $body
if ($code2 -ne 201) { Write-Host "[FAIL] did not recover after gRPC came back (got $code2)" -ForegroundColor Red; $ok = $false } else { Write-Host "[PASS] recovered -> 201" -ForegroundColor Green }
if (-not $ok) { exit 1 }
exit 0
