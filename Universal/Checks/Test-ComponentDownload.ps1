#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../ComponentDownload.ps1"

# Only the transport and timer are simulated. Exercise real file cleanup and hashing.
function Start-Sleep([int]$Seconds) {
    $script:delays += $Seconds
}
function Invoke-WebRequest {
    [CmdletBinding()]param($Uri, $OutFile)
    $script:calls++
    if (Test-Path -LiteralPath $OutFile) { throw 'Previous partial file was retained' }
    [IO.File]::WriteAllText($OutFile, 'partial')
    switch ($script:scenario) {
        'recover' {
            if ($script:calls -lt 3) {
                $reset = [Net.Sockets.SocketException]::new(10054)
                throw [AggregateException]::new([IO.IOException]::new('Transfer interrupted', $reset))
            }
        }
        'timeout' { throw [TimeoutException]::new('Timed out') }
        'missing' { throw [Net.Http.HttpRequestException]::new('Missing', $null, [Net.HttpStatusCode]::NotFound) }
        'busy' { throw [Net.Http.HttpRequestException]::new('Busy', $null, [Net.HttpStatusCode]::ServiceUnavailable) }
        'disk' { throw [IO.IOException]::new('Local write failed') }
        'mismatch' { return }
    }
    [IO.File]::WriteAllText($OutFile, 'abc')
}

$work = (New-TemporaryFile).FullName
try {
    foreach ($scenario in 'success','recover','timeout','missing','busy','disk','mismatch') {
        $script:calls = 0
        $script:delays = @()
        $path = "$work.$scenario"
        $failure = $null
        try {
            Save-ComponentDownload -Path $path -Request @{ Uri = 'https://example.invalid/test' }
            Assert-ComponentHash $path 'BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD'
        } catch { $failure = $_.Exception.Message }
        $retry = $scenario -in 'recover','timeout','busy'
        $expectedCalls = if ($retry) { 3 } else { 1 }
        $expectedDelays = if ($retry) { '5,10' } else { '' }
        $expectedFailure = @{
            timeout = 'Timed out'; missing = 'Missing'; busy = 'Busy'
            disk = 'Local write failed'; mismatch = "Unexpected SHA-256 for $path"
        }[$scenario]
        if ($calls -ne $expectedCalls -or ($delays -join ',') -ne $expectedDelays -or
            $failure -ne $expectedFailure -or (Test-Path -LiteralPath "$path.partial") -or
            ((Test-Path -LiteralPath $path) -ne ($scenario -in 'success','recover','mismatch'))) {
            throw "Failed $scenario with $calls calls, delays $delays, error $failure"
        }
        Write-Host "PASS download $scenario"
    }
} finally {
    foreach ($item in $work, "$work.success", "$work.recover", "$work.mismatch") {
        if (Test-Path -LiteralPath $item) { Remove-Item -LiteralPath $item }
    }
}
