<#
 API tests (REST, business rule, JWT, roles, SOAP, WebSocket) against a RUNNING order service.
 Usage:  .\scripts\run-tests.ps1 -BaseUrl http://localhost:5001
 Needs $env:Jwt__Key (same secret as the service). Exit code 0 = all passed, 1 = something failed.
#>
param(
  [string]$BaseUrl = "http://localhost:5001",
  [string]$SoapUrl = ""
)
if (-not $SoapUrl) { $SoapUrl = "$BaseUrl/soap/availability" }
if (-not $env:Jwt__Key) { throw 'Set $env:Jwt__Key first' }

$script:pass = 0; $script:fail = 0
$admin   = & "$PSScriptRoot\New-Token.ps1" -Role admin
$user    = & "$PSScriptRoot\New-Token.ps1" -Role user
$expired = & "$PSScriptRoot\New-Token.ps1" -Role admin -Expired
$badSig  = & "$PSScriptRoot\New-Token.ps1" -Role admin -BadSignature
$badAud  = & "$PSScriptRoot\New-Token.ps1" -Role admin -WrongAudience
$badIss  = & "$PSScriptRoot\New-Token.ps1" -Role admin -Issuer "evil-issuer"

function Check($name, $ok, $detail = "") {
  if ($ok) { $script:pass++; Write-Host "[PASS] $name" -ForegroundColor Green }
  else     { $script:fail++; Write-Host "[FAIL] $name  $detail" -ForegroundColor Red }
}

function ReadBody($resp) {
  $st = $resp.GetResponseStream()
  if ($st.CanSeek) { [void]$st.Seek(0, [IO.SeekOrigin]::Begin) }
  return (New-Object IO.StreamReader($st)).ReadToEnd()
}

function Call($method, $path, $token, $body = $null) {
  $h = @{}
  if ($token) { $h["Authorization"] = "Bearer $token" }
  $args2 = @{ Uri = "$BaseUrl$path"; Method = $method; Headers = $h; UseBasicParsing = $true }
  if ($null -ne $body) { $args2["Body"] = ($body | ConvertTo-Json -Compress); $args2["ContentType"] = "application/json" }
  try {
    $r = Invoke-WebRequest @args2
    $status = [int]$r.StatusCode; $text = $r.Content
  } catch {
    $resp = $_.Exception.Response
    if ($null -eq $resp) { return @{ Status = 0; Body = $null; Text = $_.Exception.Message } }
    $status = [int]$resp.StatusCode
    $text = ReadBody $resp
  }
  $json = $null
  if ($text) { try { $json = $text | ConvertFrom-Json } catch {} }
  return @{ Status = $status; Body = $json; Text = $text }
}

function Soap($resourceId) {
  $xml = @"
<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/" xmlns:av="http://scm4061/availability"><soap:Body><av:GetAvailability><av:resourceId>$resourceId</av:resourceId></av:GetAvailability></soap:Body></soap:Envelope>
"@
  try {
    $r = Invoke-WebRequest -Uri $SoapUrl -Method Post -Body $xml -ContentType "text/xml; charset=utf-8" `
         -Headers @{ SOAPAction = '"http://scm4061/availability/IAvailabilityService/GetAvailability"' } -UseBasicParsing
    return @{ Status = [int]$r.StatusCode; Text = $r.Content }
  } catch {
    $resp = $_.Exception.Response
    if ($null -eq $resp) { return @{ Status = 0; Text = $_.Exception.Message } }
    return @{ Status = [int]$resp.StatusCode; Text = (ReadBody $resp) }
  }
}
function Avail($resourceId) {
  $s = Soap $resourceId
  if ($s.Text -match "<Available>(-?\d+)</Available>") { return [int]$Matches[1] }
  return -1
}
function NewOrder($res, $qty, $token = $user) { Call POST "/api/orders" $token @{ resourceId = $res; quantity = $qty; customer = "Ali" } }
function Reset { [void](Call POST "/api/admin/reset" $admin) }

# ---------- JWT ----------
Write-Host "`n== JWT ==" -ForegroundColor Cyan
Check "no token -> 401"            ((Call GET "/api/orders" $null).Status -eq 401)
Check "bad signature -> 401"       ((Call GET "/api/orders" $badSig).Status -eq 401)
Check "expired token -> 401"       ((Call GET "/api/orders" $expired).Status -eq 401)
Check "wrong audience -> 401"      ((Call GET "/api/orders" $badAud).Status -eq 401)
Check "wrong issuer -> 401"        ((Call GET "/api/orders" $badIss).Status -eq 401)
Check "valid token -> 200"         ((Call GET "/api/orders" $user).Status -eq 200)

# ---------- REST CRUD ----------
Write-Host "`n== REST CRUD ==" -ForegroundColor Cyan
Reset
$c = NewOrder "4061-R2" 3
Check "POST -> 201" ($c.Status -eq 201) "got $($c.Status) $($c.Text)"
$id = $c.Body.id
Check "GET by id -> 200" ((Call GET "/api/orders/$id" $user).Status -eq 200)
Check "GET unknown -> 404" ((Call GET "/api/orders/99999" $user).Status -eq 404)
$p = Call PUT "/api/orders/$id" $admin @{ quantity = 5 }
Check "PUT (admin) -> 200, qty 5" ($p.Status -eq 200 -and $p.Body.quantity -eq 5) "got $($p.Status)"
Check "availability reflects PUT (4086-5=4081)" ((Avail "4061-R2") -eq 4081)
Check "DELETE (admin) -> 204" ((Call DELETE "/api/orders/$id" $admin).Status -eq 204)
Check "capacity released (4086)" ((Avail "4061-R2") -eq 4086)
Check "second DELETE -> 409" ((Call DELETE "/api/orders/$id" $admin).Status -eq 409)
Check "no double release (still 4086)" ((Avail "4061-R2") -eq 4086)
Check "PUT unknown -> 404" ((Call PUT "/api/orders/99999" $admin @{ quantity = 1 }).Status -eq 404)

# ---------- validation ----------
Write-Host "`n== Validation ==" -ForegroundColor Cyan
Reset
Check "quantity 0 -> 400" ((NewOrder "4061-R1" 0).Status -eq 400)
Check "quantity -5 -> 400" ((NewOrder "4061-R1" -5).Status -eq 400)
Check "unknown resource -> 400" ((NewOrder "WRONG" 1).Status -eq 400)
Check "missing customer -> 400" ((Call POST "/api/orders" $user @{ resourceId = "4061-R1"; quantity = 1 }).Status -eq 400)
Check "state unchanged after rejected requests" ((Avail "4061-R1") -eq 4081)

# ---------- roles ----------
Write-Host "`n== Roles ==" -ForegroundColor Cyan
Reset
$o = NewOrder "4061-R2" 10; $oid = $o.Body.id
Check "PUT as non-admin -> 403" ((Call PUT "/api/orders/$oid" $user @{ quantity = 20 }).Status -eq 403)
Check "DELETE as non-admin -> 403" ((Call DELETE "/api/orders/$oid" $user).Status -eq 403)
Check "reset as non-admin -> 403" ((Call POST "/api/admin/reset" $user).Status -eq 403)
$g = Call GET "/api/orders/$oid" $user
Check "order unchanged after 403s" ($g.Body.quantity -eq 10 -and $g.Body.status -eq "Active")
Check "capacity unchanged after 403s (4076)" ((Avail "4061-R2") -eq 4076)

# ---------- business rule: R1 keeps >= 2 ----------
Write-Host "`n== Business rule (R1 keeps at least 2) ==" -ForegroundColor Cyan
Reset
$r = NewOrder "4061-R1" 4080
Check "4080 of R1 -> 409" ($r.Status -eq 409) "got $($r.Status)"
Check "state unchanged (4081)" ((Avail "4061-R1") -eq 4081)
Check "4079 of R1 -> 201 (boundary, leaves 2)" ((NewOrder "4061-R1" 4079).Status -eq 201)
Check "R1 now has 2" ((Avail "4061-R1") -eq 2)
Check "1 more of R1 -> 409" ((NewOrder "4061-R1" 1).Status -eq 409)
Check "still 2" ((Avail "4061-R1") -eq 2)
Reset
$a = NewOrder "4061-R1" 3
Check "PUT to 4079 -> 200" ((Call PUT "/api/orders/$($a.Body.id)" $admin @{ quantity = 4079 }).Status -eq 200)
Check "PUT to 4080 -> 409" ((Call PUT "/api/orders/$($a.Body.id)" $admin @{ quantity = 4080 }).Status -eq 409)
Check "order still 4079" ((Call GET "/api/orders/$($a.Body.id)" $user).Body.quantity -eq 4079)

# ---------- insufficient capacity ----------
Write-Host "`n== Insufficient capacity ==" -ForegroundColor Cyan
Reset
Check "R2 4087 (> 4086) -> 409" ((NewOrder "4061-R2" 4087).Status -eq 409)
Check "R2 unchanged" ((Avail "4061-R2") -eq 4086)
Check "R2 4086 -> 201 (rule is only for R1)" ((NewOrder "4061-R2" 4086).Status -eq 201)
Check "R2 is 0" ((Avail "4061-R2") -eq 0)

# ---------- SOAP ----------
Write-Host "`n== SOAP ==" -ForegroundColor Cyan
Reset
[void](NewOrder "4061-R3" 10)
$s = Soap "4061-R3"
Check "SOAP valid -> 200 and reflects REST order (4081)" ($s.Status -eq 200 -and $s.Text -match "<Available>4081</Available>") $s.Text
$f = Soap "WRONG"
Check "SOAP invalid resource -> Fault" ($f.Status -eq 500 -and $f.Text -match "Fault") "got $($f.Status)"

# ---------- WebSocket ----------
Write-Host "`n== WebSocket ==" -ForegroundColor Cyan
Reset
$wsUrl = ($BaseUrl -replace "^http", "ws") + "/ws"
function WsOpen($token) {
  $ws = New-Object System.Net.WebSockets.ClientWebSocket
  if ($token) { $ws.Options.SetRequestHeader("Authorization", "Bearer $token") }
  [void]$ws.ConnectAsync([Uri]$wsUrl, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
  return $ws
}
function WsSend($ws, $text) {
  $seg = [ArraySegment[byte]]::new([Text.Encoding]::UTF8.GetBytes($text))
  [void]$ws.SendAsync($seg, [Net.WebSockets.WebSocketMessageType]::Text, $true, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
}
function WsRecv($ws, [int]$sec = 5) {
  $cts = [Threading.CancellationTokenSource]::new($sec * 1000)
  $buf = New-Object byte[] 4096
  $seg = [ArraySegment[byte]]::new($buf)
  $text = ""
  try {
    do {
      $r = $ws.ReceiveAsync($seg, $cts.Token).GetAwaiter().GetResult()
      $text += [Text.Encoding]::UTF8.GetString($buf, 0, $r.Count)
    } while (-not $r.EndOfMessage)
  } catch { return $null }
  return $text
}

$rejected = $false
try { $x = WsOpen $null; $x.Dispose() } catch { $rejected = $true }
Check "WS handshake without token rejected" $rejected
$rejected = $false
try { $x = WsOpen $badSig; $x.Dispose() } catch { $rejected = $true }
Check "WS handshake with bad token rejected" $rejected

$ws = WsOpen $user
WsSend $ws '{"action":"subscribe","resourceId":"4061-R2"}'
$ack = WsRecv $ws
Check "WS subscribe -> acknowledgement" ($ack -match '"type":"subscribed"') $ack
WsSend $ws '{"action":"subscribe","resourceId":"WRONG"}'
$err = WsRecv $ws
Check "WS invalid resource -> error message" ($err -match '"type":"error"') $err

$o = NewOrder "4061-R2" 10
$ev = WsRecv $ws
Check "WS event after REST create (same connection)" ($ev -match '"eventType":"OrderCreated"' -and $ev -match "`"transactionId`":`"$($o.Body.id)`"" -and $ev -match '"resourceId":"4061-R2"' -and $ev -match '"remaining":4076') $ev
[void](Call PUT "/api/orders/$($o.Body.id)" $admin @{ quantity = 20 })
$ev = WsRecv $ws
Check "WS event after REST update" ($ev -match '"eventType":"OrderUpdated"' -and $ev -match '"remaining":4066') $ev
[void](Call DELETE "/api/orders/$($o.Body.id)" $admin)
$ev = WsRecv $ws
Check "WS event after REST cancel" ($ev -match '"eventType":"OrderCancelled"' -and $ev -match '"remaining":4086') $ev
[void](NewOrder "4061-R3" 1)
$none = WsRecv $ws 1
Check "no event for a resource I did not subscribe to" ($null -eq $none)
try { [void]$ws.CloseAsync([Net.WebSockets.WebSocketCloseStatus]::NormalClosure, "done", [Threading.CancellationToken]::None).GetAwaiter().GetResult() } catch {}

# ---------- summary ----------
Write-Host ""
Write-Host "RESULT: $script:pass passed, $script:fail failed" -ForegroundColor $(if ($script:fail -eq 0) { "Green" } else { "Red" })
if ($script:fail -gt 0) { exit 1 }
exit 0
