#Requires -Version 7.4
function Test-TransientDownloadError([Exception]$Exception) {
    # PowerShell can wrap transport errors in an AggregateException.
    for ($e = $Exception; $null -ne $e; $e = $e.InnerException) {
        if ($e -is [Microsoft.PowerShell.Commands.HttpResponseException]) {
            return [int]$e.Response.StatusCode -in 408, 429, 500, 502, 503, 504
        }
        if ($e -is [System.Net.Http.HttpRequestException]) {
            if ($null -ne $e.StatusCode) {
                return [int]$e.StatusCode -in 408, 429, 500, 502, 503, 504
            }
            if ($e.HttpRequestError -in 'ConnectionError','NameResolutionError','ResponseEnded') { return $true }
            if ($e.HttpRequestError -eq 'SecureConnectionError') { return $false }
        }
        if ($e -is [System.Net.Sockets.SocketException] -or
            $e -is [System.Net.Http.HttpIOException] -or
            $e -is [TimeoutException] -or $e -is [System.Threading.Tasks.TaskCanceledException]) {
            return $true
        }
    }
    return $false
}

function Save-ComponentDownload([string]$Path, [hashtable]$Request) {
    $partial = "$Path.partial"
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try {
            Invoke-WebRequest @Request -OutFile $partial -ErrorAction Stop
        } catch {
            if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -ErrorAction Stop }
            if ($attempt -eq 3 -or !(Test-TransientDownloadError $_.Exception)) { throw }
            $delay = 5 * $attempt
            Write-Warning "Transfer interrupted for $(Split-Path $Path -Leaf) (attempt $attempt of 3). Retrying in $delay seconds."
            Start-Sleep -Seconds $delay
            continue
        }
        # Local file operations and the caller's hash checks must never trigger retries.
        Move-Item -LiteralPath $partial -Destination $Path -ErrorAction Stop
        return
    }
}

function Assert-ComponentHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash -ne $Expected) {
        throw "Unexpected SHA-256 for $Path"
    }
}
