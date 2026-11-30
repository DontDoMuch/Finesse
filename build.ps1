#Requires -Version 5.1
<#
Public Finesse 26.11.1 source build. Uses the system .NET 10 SDK.
Builds and tests only; never executes the installer or changes Windows trust.
#>
[CmdletBinding()]
param(
    [ValidateSet('Release','Debug')]
    [string]$Configuration = 'Release',
    [switch]$Ci
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = $PSScriptRoot
$project = Join-Path $repoRoot 'Source\src\Finesse.WindowsHost\Finesse.WindowsHost.csproj'
$tests = Join-Path $repoRoot 'Source\test\Finesse.Compatibility.OfflineTests\Finesse.Compatibility.OfflineTests.csproj'
$audit = Join-Path $repoRoot 'verify-public-source.ps1'
$dist = Join-Path $repoRoot 'dist'
$tools = @('Finesse.DatVerifier','Finesse.CandidateVerifier','Finesse.SourceFirstVerifier','Finesse.OfficialSourcePreparation')
$toolProjects = @($tools | ForEach-Object { Join-Path $repoRoot ("Source\tools\{0}\{0}.csproj" -f $_) })
$dotnetExe = (Get-Command 'dotnet' -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source

function Invoke-Dotnet {
    param([Parameter(Mandatory=$true)][string[]]$ArgsToRun)
    & $script:dotnetExe @ArgsToRun
    if ($LASTEXITCODE -ne 0) {
        throw ("dotnet {0} failed with exit code {1}." -f ($ArgsToRun -join ' '), $LASTEXITCODE)
    }
}

foreach ($required in @($project,$tests,$audit) + $toolProjects) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "FINESSE_REQUIRED_PUBLIC_SOURCE_MISSING: $required"
    }
}
if (Test-Path -LiteralPath $dist) {
    throw 'FINESSE_BUILD_OUTPUT_EXISTS: Move the previous dist directory before building. Existing output is preserved.'
}

$stage = Join-Path $repoRoot ('dist.partial-' + [Guid]::NewGuid().ToString('N'))
Push-Location $repoRoot
try {
    $sdkLines = @(& $dotnetExe --version)
    if ($LASTEXITCODE -ne 0 -or $sdkLines.Count -eq 0) { throw 'FINESSE_SYSTEM_DOTNET_UNAVAILABLE' }
    $sdk = $sdkLines[-1].Trim()
    if ($sdk -notmatch '^10\.') { throw "FINESSE_REQUIRE_SYSTEM_NET10: $sdk" }
    Write-Host "System .NET SDK: $sdk"
    & $audit
    Invoke-Dotnet -ArgsToRun @('run','--project',$tests,'--configuration',$Configuration,'--no-launch-profile')
    foreach ($toolProject in $toolProjects) {
        Invoke-Dotnet -ArgsToRun @('build',$toolProject,'--configuration',$Configuration)
    }
    Invoke-Dotnet -ArgsToRun @('publish',$project,'--configuration',$Configuration,
        '--runtime','win-x64','--self-contained','true',
        '-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:PublishReadyToRun=false','-p:PublishTrimmed=false','-p:DebugType=None',
        '--output',$stage)
    $exe = Join-Path $stage 'Finesse.exe'
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'FINESSE_NO_EXE' }
    $unexpected = @(Get-ChildItem -LiteralPath $stage -File -Recurse |
        Where-Object { $_.FullName -ne $exe -and $_.Extension -ne '.pdb' })
    if ($unexpected.Count -ne 0) { throw 'FINESSE_UNEXPECTED_STANDALONE_DEPENDENCIES' }
    $size = (Get-Item -LiteralPath $exe).Length
    if ($size -lt 10000000) { throw 'FINESSE_NOT_SELF_CONTAINED' }
    $hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
    $signature = Get-AuthenticodeSignature -LiteralPath $exe
    if ($signature.Status -ne 'NotSigned') { throw 'FINESSE_EXPECTED_UNSIGNED_BUILD' }
    Set-Content -LiteralPath (Join-Path $stage 'Finesse.exe.sha256') -Value ("$hash *Finesse.exe") -Encoding ascii
    [System.IO.Directory]::Move($stage,$dist)
    Write-Host "FINESSE_PUBLIC_BUILD_PASS bytes=$size SHA256=$hash"
    Write-Host 'FINESSE_HARDWARE_NOT_TESTED=TRUE'
    Write-Host 'FINESSE_DRIVER_INSTALL_NOT_EXECUTED=TRUE'
    Write-Host "Output: $(Join-Path $dist 'Finesse.exe')"
}
finally {
    Pop-Location
    if (Test-Path -LiteralPath $stage -PathType Container) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
