#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$UnsignedExecutable,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedUnsignedSha256,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedCertificateSha256,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$CertificateThumbprint,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$SourceCommit,
    [Parameter(Mandatory)][string]$SignTool,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$inputExe = (Get-Item -LiteralPath $UnsignedExecutable).FullName
$tool = (Get-Item -LiteralPath $SignTool).FullName
if ([IO.Path]::GetFileName($tool) -ine 'signtool.exe') { throw 'Supply the Windows SDK signtool.exe.' }
$toolSig = Get-AuthenticodeSignature -LiteralPath $tool
if ($toolSig.Status -ne 'Valid' -or $toolSig.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)') { throw 'SignTool must have a valid Microsoft signature.' }
if ((Get-AuthenticodeSignature -LiteralPath $inputExe).Status -ne 'NotSigned') { throw 'Input must be unsigned.' }
if ((Get-FileHash -LiteralPath $inputExe -Algorithm SHA256).Hash -ine $ExpectedUnsignedSha256) { throw 'Unsigned build hash mismatch.' }
$cert = Get-Item -LiteralPath ("Cert:\CurrentUser\My\" + $CertificateThumbprint)
if (-not $cert.HasPrivateKey -or $cert.Subject -ne 'CN=BYOF Finesse' -or $cert.NotAfter -le (Get-Date) -or $cert.NotBefore -gt (Get-Date)) { throw 'Expected usable BYOF signing identity required.' }
$sha = [Security.Cryptography.SHA256]::Create()
try { $certHash = [BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '') }
finally { $sha.Dispose() }
if ($certHash -ine $ExpectedCertificateSha256) { throw 'BYOF certificate fingerprint mismatch.' }
$outDir = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $outDir) { throw 'Use a new release output directory.' }
if (-not $PSCmdlet.ShouldProcess($outDir, 'Sign a copy of the approved unsigned executable')) { return }
$stage = $outDir + '.partial-' + [Guid]::NewGuid().ToString('N')
try {
    New-Item -ItemType Directory -Path $stage | Out-Null
    $signed = Join-Path $stage 'Finesse.exe'
    Copy-Item -LiteralPath $inputExe -Destination $signed
    if ((Get-FileHash -LiteralPath $signed -Algorithm SHA256).Hash -ine $ExpectedUnsignedSha256) { throw 'Unsigned copy hash mismatch.' }
    & $tool sign /fd SHA256 /sha1 $CertificateThumbprint /s My $signed
    if ($LASTEXITCODE -ne 0) { throw "SignTool signing failed: $LASTEXITCODE" }
    $public = Join-Path $stage 'BYOF-Finesse.cer'
    Export-Certificate -Cert $cert -FilePath $public -Type CERT | Out-Null
    $signedHash = (Get-FileHash -LiteralPath $signed -Algorithm SHA256).Hash
    $verified = & (Join-Path $PSScriptRoot 'Test-FinesseRelease.ps1') -Executable $signed -PublicCertificate $public -ExpectedCertificateSha256 $ExpectedCertificateSha256 -ExpectedExecutableSha256 $signedHash
    Set-Content -LiteralPath (Join-Path $stage 'SHA256SUMS.txt') -Value "$signedHash  Finesse.exe" -Encoding Ascii
    [ordered]@{
        Schema = 'Finesse.ReleaseVerification.v1'
        Version = '26.11.1'
        SourceCommit = $SourceCommit.ToLowerInvariant()
        UnsignedExecutableSha256 = $ExpectedUnsignedSha256.ToUpperInvariant()
        SignedExecutableSha256 = $signedHash
        CertificateSha256 = $certHash
        CertificateThumbprint = $cert.Thumbprint
        SignatureVerification = $verified
        Timestamped = $false
        AttestationVerified = $false
        PhysicalAcceptanceVerifiedByScript = $false
        IndependentBuildMatchVerifiedByScript = $false
        Published = $false
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $stage 'Finesse-Verification.json') -Encoding UTF8
    [IO.Directory]::Move($stage,$outDir)
    Write-Host "Signed candidate created: $outDir"
}
finally { if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force } }
