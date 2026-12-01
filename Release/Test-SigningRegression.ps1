#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$UnsignedExecutable,
    [Parameter(Mandatory)][string]$SignTool,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$SourceCommit
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
# Never run the disposable identity test on a maintainer workstation.
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This regression requires a disposable GitHub-hosted runner.'
}
$root = Join-Path $env:RUNNER_TEMP ('Finesse-Signing-Test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
$created = $null
function Assert-Rejected([scriptblock]$Operation, [string]$ExpectedMessage) {
    $rejected = $false
    try { & $Operation | Out-Null }
    catch {
        if ($_.Exception.Message -notlike $ExpectedMessage) { throw }
        $rejected = $true
    }
    if (-not $rejected) { throw "Expected rejection: $ExpectedMessage" }
    Write-Host "PASS: rejected $ExpectedMessage"
}
try {
    $certificate = Join-Path $root 'Disposable.cer'
    $backupA = Join-Path $root 'BackupA'
    $backupB = Join-Path $root 'BackupB'
    New-Item -ItemType Directory -Path $backupA,$backupB | Out-Null
    $password = ConvertTo-SecureString ([Guid]::NewGuid().ToString('N')) -AsPlainText -Force
    $created = & (Join-Path $PSScriptRoot 'New-BYOFSigningIdentity.ps1') -PublicCertificatePath $certificate -PrimaryBackupDirectory $backupA -SecondaryBackupDirectory $backupB -BackupPassword $password -Confirm:$false
    if ($created.BackupCount -ne 2) { throw 'Missing recovery backups.' }
    $backup = Join-Path $backupB 'BYOF-Finesse.pfx'
    Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $created.Thumbprint) -DeleteKey -Force
    $recovered = & (Join-Path $PSScriptRoot 'Restore-BYOFSigningIdentity.ps1') -PfxPath $backup -BackupPassword $password -ExpectedCertificateSha256 $created.CertificateSha256 -ExpectedPfxSha256 $created.PfxSha256 -Confirm:$false
    if ($recovered.Thumbprint -ne $created.Thumbprint) { throw 'Recovery thumbprint mismatch.' }
    Write-Host 'FINESSE_RECOVERY_ROUNDTRIP_PASS'
    $unsignedHash = (Get-FileHash -LiteralPath $UnsignedExecutable -Algorithm SHA256).Hash
    $out = Join-Path $root 'SignedCandidate'
    & (Join-Path $PSScriptRoot 'Sign-FinesseRelease.ps1') -UnsignedExecutable $UnsignedExecutable -ExpectedUnsignedSha256 $unsignedHash -ExpectedCertificateSha256 $created.CertificateSha256 -CertificateThumbprint $created.Thumbprint -SourceCommit $SourceCommit -SignTool $SignTool -OutputDirectory $out -Confirm:$false
    $signed = Join-Path $out 'Finesse.exe'
    $public = Join-Path $out 'BYOF-Finesse.cer'
    $hash = (Get-FileHash -LiteralPath $signed -Algorithm SHA256).Hash
    $verify = Join-Path $PSScriptRoot 'Test-FinesseRelease.ps1'
    $result = & $verify -Executable $signed -PublicCertificate $public -ExpectedCertificateSha256 $created.CertificateSha256 -ExpectedExecutableSha256 $hash
    if ($result.WindowsPublicTrust) { throw 'Disposable signing certificate unexpectedly trusted.' }
    if ((Get-FileHash -LiteralPath $UnsignedExecutable -Algorithm SHA256).Hash -ne $unsignedHash) { throw 'Unsigned input changed.' }
    if ($hash -eq $unsignedHash) { throw 'Signing did not change executable.' }
    Write-Host 'PASS: signed candidate verified without public trust; unsigned input unchanged'
    Assert-Rejected { & $verify -Executable $signed -PublicCertificate $public -ExpectedCertificateSha256 ('0' * 64) -ExpectedExecutableSha256 $hash } '*Public certificate SHA-256 mismatch*'
    Assert-Rejected { & $verify -Executable $signed -PublicCertificate $public -ExpectedCertificateSha256 $created.CertificateSha256 -ExpectedExecutableSha256 ('0' * 64) } '*Executable SHA-256 mismatch*'
    $tampered = Join-Path $root 'Tampered.exe'
    Copy-Item -LiteralPath $signed -Destination $tampered
    # Modify an Authenticode-covered byte in the DOS stub, not the excluded
    # PE checksum, certificate table pointer or certificate bytes.
    $stream = [IO.File]::Open($tampered, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite)
    try {
        $stream.Position = 0x40
        $original = $stream.ReadByte()
        if ($original -lt 0) { throw 'Unexpected PE size.' }
        $stream.Position = 0x40
        $stream.WriteByte([byte]($original -bxor 1))
    } finally { $stream.Dispose() }
    $tamperedHash = (Get-FileHash -LiteralPath $tampered -Algorithm SHA256).Hash
    # Supply the updated whole-file hash to exercise signature verification,
    # rather than merely proving the external checksum detects corruption.
    $rejected = $false
    try { & $verify -Executable $tampered -PublicCertificate $public -ExpectedCertificateSha256 $created.CertificateSha256 -ExpectedExecutableSha256 $tamperedHash | Out-Null }
    catch {
        if ($_.Exception.Message -notmatch 'Authenticode|Embedded signer') { throw }
        $rejected = $true
    }
    if (-not $rejected) { throw 'Tampered executable accepted with refreshed checksum.' }
    Write-Host 'PASS: Authenticode-covered modification rejected even with updated whole-file checksum'
    Assert-Rejected { & (Join-Path $PSScriptRoot 'New-BYOFSigningIdentity.ps1') -PublicCertificatePath (Join-Path $root 'Duplicate.cer') -PrimaryBackupDirectory $backupA -SecondaryBackupDirectory $backupB -BackupPassword $password -Confirm:$false } '*A BYOF identity already exists*'
    Write-Host 'FINESSE_DISPOSABLE_SIGNING_REGRESSION_PASS'
}
finally {
    if ($null -ne $created) {
        Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $created.Thumbprint) -DeleteKey -Force
    }
    Remove-Item -LiteralPath $root -Recurse -Force
}
