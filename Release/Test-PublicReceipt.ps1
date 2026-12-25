#requires -Version 7.2
$ErrorActionPreference = 'Stop'
$validator = Join-Path $PSScriptRoot 'Assert-PublicReceipt.ps1'
$file = [IO.Path]::GetTempFileName()
try {
    $valid = [ordered]@{
        Schema = 'Finesse.ReleaseVerification.v1'
        Version = '26.12.1'
        SourceCommit = 'a' * 40
        CertificateSha256 = 'b' * 64
        SignedExecutableSha256 = 'c' * 64
        UnsignedExecutableSha256 = 'd' * 64
        Devices = @('Legion Go 1','Legion Go S (Z1 Extreme)','Legion Go 2 (Z2)','Legion Go 2 (Z2 Extreme)')
        Published = $false
        SignatureVerification = @{ SignatureStatus = 'UnknownError'; WindowsPublicTrust = $false }
        UpdateSignature = [Convert]::ToBase64String([byte[]]::new(384))
    } | ConvertTo-Json -Compress
    [IO.File]::WriteAllText($file,$valid)
    & $validator -Path $file
    $invalid = @(
        $valid.Replace('26.12.1','26.12.1-rc.9')
        $valid.Replace('Legion Go 1','Legion Go 1 (test build)')
        $valid.Replace('UnknownError','private')
        $valid.Replace('WindowsPublicTrust','InternalNotes')
        $valid.Replace('Published','LocalSourceCommit')
        $valid.Replace('Published','SourceMapping')
        $valid.Replace('Published','Source\u004dapping')
        $valid.Replace('"Published":','"Published":true,"Published":')
        $valid.Replace('false','"false"')
        $valid.Replace('Schema','schema')
        '{}'
        '{'
    )
    foreach ($sample in $invalid) {
        [IO.File]::WriteAllText($file,$sample)
        try { & $validator -Path $file } catch { continue }
        throw 'An invalid public receipt was accepted.'
    }
    Write-Host "Public receipt checks passed (1 allowed, $($invalid.Count) blocked)."
} finally { [IO.File]::Delete($file) }
