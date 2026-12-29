# Check tracked file names and text without dumping file contents into public logs.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$paths = @(& git -C $root -c core.quotepath=false ls-files)
if ($LASTEXITCODE -ne 0 -or $paths.Count -eq 0) { throw 'Could not list the source files.' }
$patterns = @(
    '(?i)(?<![a-z0-9])m[0-9]{2,3}(?![0-9])',
    '(?i)(?<![a-z0-9])rc[0-9]+(?![a-z0-9])',
    '(?i)regress(?:ion)'
)
$problems = @()
foreach ($path in $paths) {
    $file = Join-Path $root $path
    if ($path -match ($patterns -join '|')) { $problems += $path }
    if ($path -match '\.(cat|png|ico|jpg|jpeg|webp|gif|pdf)$') { continue }
    $body = [IO.File]::ReadAllText($file)
    foreach ($expression in $patterns) {
        if ($body -match $expression) { $problems += $path; break }
    }
}
if ($problems.Count) {
    $problems | Sort-Object -Unique | ForEach-Object { Write-Host "Review public wording in $_" }
    throw 'Use descriptive Finesse names before publication.'
}
Write-Host "Finesse public wording checked in $($paths.Count) files."
