#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$PfxPath,
    [Parameter(Mandatory)][securestring]$BackupPassword,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedCertificateSha256,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedPfxSha256
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'RecoveryHelpers.ps1')
if ((Get-FileHash -LiteralPath $PfxPath -Algorithm SHA256).Hash -ine $ExpectedPfxSha256) { throw 'Recovery PFX SHA256 mismatch.' }
Test-BYOFRecoveryFile -Path $PfxPath -Password $BackupPassword -ExpectedCertificateSha256 $ExpectedCertificateSha256.ToUpperInvariant()
$existing = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq 'CN=BYOF Finesse' })
if ($existing.Count -ne 0) { throw 'A BYOF identity already exists. Inspect it instead of replacing it.' }
if ($PSCmdlet.ShouldProcess('CurrentUser\My','Restore verified BYOF signing identity without export permission')) {
    $cert = Import-PfxCertificate -FilePath $PfxPath -CertStoreLocation Cert:\CurrentUser\My -Password $BackupPassword
    if ($cert.Subject -ne 'CN=BYOF Finesse' -or -not $cert.HasPrivateKey) { throw 'Restored identity mismatch.' }
    $cert | Select-Object Subject,Thumbprint,HasPrivateKey,NotAfter
}
