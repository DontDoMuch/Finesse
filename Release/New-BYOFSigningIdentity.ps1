#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$PublicCertificatePath,
    [Parameter(Mandatory)][string]$PrimaryBackupDirectory,
    [Parameter(Mandatory)][string]$SecondaryBackupDirectory,
    [Parameter(Mandatory)][securestring]$BackupPassword
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'RecoveryHelpers.ps1')
$subject = 'CN=BYOF Finesse'
$publicPath = [IO.Path]::GetFullPath($PublicCertificatePath)
$primary = (Get-Item -LiteralPath $PrimaryBackupDirectory).FullName
$secondary = (Get-Item -LiteralPath $SecondaryBackupDirectory).FullName
if (-not (Test-Path -LiteralPath $primary -PathType Container) -or -not (Test-Path -LiteralPath $secondary -PathType Container)) { throw 'Existing backup directories required.' }
$testRunner = $env:GITHUB_ACTIONS -eq 'true' -and $env:RUNNER_ENVIRONMENT -eq 'github-hosted'
if ($primary -ieq $secondary) { throw 'Distinct backup directories required.' }
if (-not $testRunner -and ([IO.Path]::GetPathRoot($primary) -ieq [IO.Path]::GetPathRoot($secondary) -or [IO.Path]::GetPathRoot($primary) -ieq ($env:SystemDrive + '\') -or [IO.Path]::GetPathRoot($secondary) -ieq ($env:SystemDrive + '\'))) { throw 'Use two separate non-system backup drives.' }
if ($BackupPassword.Length -lt 20) { throw 'Use a unique recovery password of at least 20 characters.' }
if ([IO.Path]::GetExtension($publicPath) -ine '.cer' -or (Test-Path -LiteralPath $publicPath)) { throw 'Use a new public .cer output path.' }
if (-not (Test-Path -LiteralPath ([IO.Path]::GetDirectoryName($publicPath)) -PathType Container)) { throw 'Create the public output directory first.' }
$existing = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject })
if ($existing.Count -ne 0) { throw 'A BYOF identity already exists. Recover or reuse it; never silently rotate.' }
$names = @('BYOF-Finesse.pfx','BYOF-Finesse.cer','Certificate-SHA256.txt','Certificate-Thumbprint.txt','PFX-SHA256.txt','Recovery-Instructions.txt')
foreach ($dir in @($primary,$secondary)) {
    foreach ($name in $names) { if (Test-Path -LiteralPath (Join-Path $dir $name)) { throw 'Existing backup files must not be overwritten.' } }
}
if (-not $PSCmdlet.ShouldProcess($subject,'Create recoverable BYOF signing identity and two encrypted backups')) { return }
$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(5)
$thumb = $cert.Thumbprint
try {
    Export-Certificate -Cert $cert -FilePath $publicPath -Type CERT | Out-Null
    $fingerprint = (Get-FileHash -LiteralPath $publicPath -Algorithm SHA256).Hash
    $pfx = Join-Path $primary 'BYOF-Finesse.pfx'
    Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $BackupPassword -CryptoAlgorithmOption AES256_SHA256 -ChainOption EndEntityCertOnly -NoClobber | Out-Null
    $pfxHash = (Get-FileHash -LiteralPath $pfx -Algorithm SHA256).Hash
    Copy-Item -LiteralPath $pfx -Destination (Join-Path $secondary 'BYOF-Finesse.pfx')
    foreach ($dir in @($primary,$secondary)) {
        $backup = Join-Path $dir 'BYOF-Finesse.pfx'
        if ((Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash -cne $pfxHash) { throw 'Backup copy hash mismatch.' }
        Test-BYOFRecoveryFile -Path $backup -Password $BackupPassword -ExpectedCertificateSha256 $fingerprint
        Copy-Item -LiteralPath $publicPath -Destination (Join-Path $dir 'BYOF-Finesse.cer')
        Set-Content -LiteralPath (Join-Path $dir 'Certificate-SHA256.txt') -Value $fingerprint -Encoding Ascii
        Set-Content -LiteralPath (Join-Path $dir 'Certificate-Thumbprint.txt') -Value $thumb -Encoding Ascii
        Set-Content -LiteralPath (Join-Path $dir 'PFX-SHA256.txt') -Value $pfxHash -Encoding Ascii
        Set-Content -LiteralPath (Join-Path $dir 'Recovery-Instructions.txt') -Value 'Keep offline. Never upload PFX or password. Use Restore-BYOFSigningIdentity.ps1 from the official repository with independently retained certificate and PFX SHA256 values. Store password separately. Test recovery before wiping Windows.' -Encoding Ascii
        Write-Host "RECOVERY_BACKUP_VERIFIED $dir"
    }
    # Only remove the temporary exportable key after both backups prove possession.
    Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $thumb) -DeleteKey -Force
    $restored = Import-PfxCertificate -FilePath $pfx -CertStoreLocation Cert:\CurrentUser\My -Password $BackupPassword
    if ($restored.Thumbprint -ne $thumb -or -not $restored.HasPrivateKey) { throw 'Working identity import mismatch.' }
    [pscustomobject]@{
        Subject = $subject
        Thumbprint = $thumb
        CertificateSha256 = $fingerprint
        PfxSha256 = $pfxHash
        PublicCertificate = $publicPath
        BackupCount = 2
        PrivateKeyLocation = 'CurrentUser\My (imported without Exportable)'
        WindowsTrustChanged = $false
    }
} catch {
    Write-Warning 'Identity creation incomplete. Preserve all backup files and existing certificate. Do not rerun or delete the key until recovery state is inspected.'
    throw
}
