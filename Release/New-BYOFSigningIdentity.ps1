#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$PublicCertificatePath,
    [Parameter(Mandatory)][string]$BackupDirectory,
    [Parameter(Mandatory)][securestring]$BackupPassword
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'RecoveryHelpers.ps1')
$subject = 'CN=BYOF Finesse'
$publicPath = [IO.Path]::GetFullPath($PublicCertificatePath)
$backupDir = (Get-Item -LiteralPath $BackupDirectory).FullName
if (-not (Test-Path -LiteralPath $backupDir -PathType Container)) { throw 'Existing backup directory required.' }
if ($BackupPassword.Length -eq 0) { throw 'A nonempty recovery password is required.' }
if ([IO.Path]::GetExtension($publicPath) -ine '.cer' -or (Test-Path -LiteralPath $publicPath)) { throw 'Use a new public .cer output path.' }
if (-not (Test-Path -LiteralPath ([IO.Path]::GetDirectoryName($publicPath)) -PathType Container)) { throw 'Create the public output directory first.' }
$existing = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject })
if ($existing.Count -ne 0) { throw 'A BYOF identity already exists. Recover or reuse it; never silently rotate.' }
$names = @('BYOF-Finesse.pfx','BYOF-Finesse.cer','Certificate-SHA256.txt','Certificate-Thumbprint.txt','PFX-SHA256.txt','Recovery-Instructions.txt')
foreach ($name in $names) { if (Test-Path -LiteralPath (Join-Path $backupDir $name)) { throw 'Existing backup files must not be overwritten.' } }
if (-not $PSCmdlet.ShouldProcess($subject,'Create recoverable BYOF signing identity and one encrypted backup')) { return }
$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(5)
$thumb = $cert.Thumbprint
try {
    Export-Certificate -Cert $cert -FilePath $publicPath -Type CERT | Out-Null
    $fingerprint = (Get-FileHash -LiteralPath $publicPath -Algorithm SHA256).Hash
    $pfx = Join-Path $backupDir 'BYOF-Finesse.pfx'
    Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $BackupPassword -CryptoAlgorithmOption AES256_SHA256 -ChainOption EndEntityCertOnly -NoClobber | Out-Null
    $pfxHash = (Get-FileHash -LiteralPath $pfx -Algorithm SHA256).Hash
    $backup = Join-Path $backupDir 'BYOF-Finesse.pfx'
    if ((Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash -cne $pfxHash) { throw 'Backup copy hash mismatch.' }
    Test-BYOFRecoveryFile -Path $backup -Password $BackupPassword -ExpectedCertificateSha256 $fingerprint
    Copy-Item -LiteralPath $publicPath -Destination (Join-Path $backupDir 'BYOF-Finesse.cer')
    Set-Content -LiteralPath (Join-Path $backupDir 'Certificate-SHA256.txt') -Value $fingerprint -Encoding Ascii
    Set-Content -LiteralPath (Join-Path $backupDir 'Certificate-Thumbprint.txt') -Value $thumb -Encoding Ascii
    Set-Content -LiteralPath (Join-Path $backupDir 'PFX-SHA256.txt') -Value $pfxHash -Encoding Ascii
    Set-Content -LiteralPath (Join-Path $backupDir 'Recovery-Instructions.txt') -Value 'Keep offline. Never upload PFX or password. Use Restore-BYOFSigningIdentity.ps1 from the official repository with independently retained certificate and PFX SHA256 values. Store password separately. Test recovery before wiping Windows.' -Encoding Ascii
    Write-Host "RECOVERY_BACKUP_VERIFIED $backupDir"
    # Only remove the temporary exportable key after the backup proves possession.
    Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $thumb) -DeleteKey -Force
    $restored = Import-PfxCertificate -FilePath $pfx -CertStoreLocation Cert:\CurrentUser\My -Password $BackupPassword
    if ($restored.Thumbprint -ne $thumb -or -not $restored.HasPrivateKey) { throw 'Working identity import mismatch.' }
    [pscustomobject]@{
        Subject = $subject
        Thumbprint = $thumb
        CertificateSha256 = $fingerprint
        PfxSha256 = $pfxHash
        PublicCertificate = $publicPath
        BackupCount = 1
        PrivateKeyLocation = 'CurrentUser\My (imported without Exportable)'
        WindowsTrustChanged = $false
    }
} catch {
    Write-Warning 'Identity creation incomplete. Preserve all backup files and existing certificate. Do not rerun or delete the key until recovery state is inspected.'
    throw
}
