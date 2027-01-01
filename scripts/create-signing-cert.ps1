# 创建/复用 AudioRouter 的自签名代码签名证书：
#  - 证书与私钥保存在 CurrentUser\My（私钥受 DPAPI 保护，不导出 PFX）
#  - 导出公钥证书到 installer\AudioRouter-CodeSign.cer（随仓库分发）
#  - 加入当前用户 Root + TrustedPublisher 信任（仅本机；其他机器需手动信任该 .cer）
param(
    [string]$Subject = 'CN=AudioRouter Dev, O=AdaJyao',
    [string]$FriendlyName = 'AudioRouter Code Signing (self-signed)',
    [int]$Years = 3
)
$ErrorActionPreference = 'Stop'

$existing = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -eq $Subject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } |
    Sort-Object NotAfter -Descending | Select-Object -First 1

if ($existing) {
    $cert = $existing
    "reuse existing certificate: $($cert.Thumbprint)"
} else {
    $cmd = Get-Command New-SelfSignedCertificate -ErrorAction SilentlyContinue
    if (-not $cmd) {
        # PowerShell 7 没有 PKI 模块时借用 Windows PowerShell 5.1
        $thumb = & powershell.exe -NoProfile -Command "(New-SelfSignedCertificate -Type CodeSigningCert -Subject '$Subject' -FriendlyName '$FriendlyName' -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyUsage DigitalSignature -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddYears($Years)).Thumbprint"
        if (-not $thumb) { throw 'New-SelfSignedCertificate failed' }
        $cert = Get-Item "Cert:\CurrentUser\My\$($thumb.Trim())"
    } else {
        $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $Subject -FriendlyName $FriendlyName -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears($Years)
    }
    "created certificate: $($cert.Thumbprint)"
}

$cer = Join-Path $PSScriptRoot '..\installer\AudioRouter-CodeSign.cer'
$cer = [System.IO.Path]::GetFullPath($cer)
Export-Certificate -Cert $cert -FilePath $cer -Force | Out-Null
foreach ($store in 'Cert:\CurrentUser\Root', 'Cert:\CurrentUser\TrustedPublisher') {
    $already = Get-ChildItem $store -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
    if (-not $already) {
        # 用 certutil 静默写入（Import-Certificate 在无 UI 环境下会被拒绝）
        $name = if ($store -like '*Root') { 'Root' } else { 'TrustedPublisher' }
        $out = & certutil -user -addstore -f $name $cer 2>&1
        if ($LASTEXITCODE -ne 0) { throw "certutil addstore $name failed: $($out -join ' ')" }
        "imported into $store"
    }
}

"subject   : $($cert.Subject)"
"thumbprint: $($cert.Thumbprint)"
"notAfter  : $($cert.NotAfter)"
"cer       : $cer"
