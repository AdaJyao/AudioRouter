# 用 CurrentUser\My 中的 AudioRouter 代码签名证书对文件做 Authenticode 签名，并逐文件校验
param(
    [Parameter(Mandatory = $true)][string[]]$Path,
    [string]$Subject = 'CN=AudioRouter Dev, O=AdaJyao',
    [string]$Thumbprint = '',
    [string]$TimestampServer = 'http://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'

if ($Thumbprint) {
    $cert = Get-Item "Cert:\CurrentUser\My\$Thumbprint"
} else {
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.Subject -eq $Subject -and $_.HasPrivateKey } | Sort-Object NotAfter -Descending | Select-Object -First 1
}
if (-not $cert) { throw "未找到代码签名证书（$Subject）。先运行 scripts\create-signing-cert.ps1" }

foreach ($p in $Path) {
    $full = (Resolve-Path $p).Path
    $sig = $null
    if ($TimestampServer) {
        try {
            $sig = Set-AuthenticodeSignature -FilePath $full -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $TimestampServer -ErrorAction Stop
        } catch { $sig = $null }
    }
    if (-not $sig -or $sig.Status -ne 'Valid') {
        # 时间戳服务不可用时退化为无时间戳签名
        $sig = Set-AuthenticodeSignature -FilePath $full -Certificate $cert -HashAlgorithm SHA256 -ErrorAction Stop
    }
    $v = Get-AuthenticodeSignature $full
    $sigInfo = if ($v.SignerCertificate) { $v.SignerCertificate.Subject } else { '<none>' }
    "signed: $full"
    "  status=$($v.Status) signer=$sigInfo"
    if ($v.Status -ne 'Valid') { throw "signature verification failed ($($v.Status)): $full — $($v.StatusMessage)" }
}
