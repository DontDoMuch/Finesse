#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$PublicCertificatePath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$subject = 'CN=BYOF Finesse'
$publicPath = [IO.Path]::GetFullPath($PublicCertificatePath)
if ([IO.Path]::GetExtension($publicPath) -ine '.cer') { throw 'Use a public .cer output path.' }
if (Test-Path -LiteralPath $publicPath) { throw 'Public certificate already exists.' }
$existing = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject -and $_.HasPrivateKey })
if ($existing.Count -ne 0) { throw 'A BYOF identity already exists. Reuse it rather than silently rotating the key.' }
if (-not (Test-Path -LiteralPath ([IO.Path]::GetDirectoryName($publicPath)) -PathType Container)) { throw 'Create the intended public output directory first.' }
if ($PSCmdlet.ShouldProcess($subject, 'Create persistent non-exportable code-signing key in CurrentUser\My')) {
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(5)
    Export-Certificate -Cert $cert -FilePath $publicPath -Type CERT | Out-Null
    [pscustomobject]@{
        Subject = $cert.Subject
        Thumbprint = $cert.Thumbprint
        CertificateSha256 = (Get-FileHash -LiteralPath $publicPath -Algorithm SHA256).Hash
        PublicCertificate = $publicPath
        PrivateKeyLocation = 'CurrentUser\My (non-exportable)'
        WindowsTrustChanged = $false
    }
}
