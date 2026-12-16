param(
  [string]$Role = "user",
  [string]$Subject = "kholoud",
  [int]$Minutes = 60,
  [string]$Issuer = "scm-4061-auth",
  [string]$Audience = "scm-4061-api",
  [string]$Key = $env:Jwt__Key,
  [switch]$Expired,
  [switch]$WrongAudience,
  [switch]$BadSignature
)

if (-not $Key) { throw "Set the signing key first: `$env:Jwt__Key = '<at least 32 chars>'" }

function ConvertTo-B64Url([byte[]]$bytes) {
  [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
}

$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$exp = if ($Expired) { $now - 3600 } else { $now + 60 * $Minutes }
$aud = if ($WrongAudience) { "someone-else" } else { $Audience }

$header  = '{"alg":"HS256","typ":"JWT"}'
$payload = [ordered]@{ sub = $Subject; role = $Role; iss = $Issuer; aud = $aud; nbf = $now - 7200; iat = $now - 7200; exp = $exp } | ConvertTo-Json -Compress

$h = ConvertTo-B64Url ([Text.Encoding]::UTF8.GetBytes($header))
$p = ConvertTo-B64Url ([Text.Encoding]::UTF8.GetBytes($payload))

$signKey = if ($BadSignature) { $Key + "-tampered" } else { $Key }
$hmac = New-Object System.Security.Cryptography.HMACSHA256
$hmac.Key = [Text.Encoding]::UTF8.GetBytes($signKey)
$s = ConvertTo-B64Url ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes("$h.$p")))

"$h.$p.$s"