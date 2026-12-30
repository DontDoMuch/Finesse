#Requires -Version 7.4
[CmdletBinding()]param(
    [Parameter(Mandatory)][string]$WorkDirectory,
    [string]$ComponentDirectory,
    [string]$PackageDirectory,
    [switch]$FetchComponents
)
$ErrorActionPreference = 'Stop'
if (([int][bool]$ComponentDirectory + [int][bool]$PackageDirectory + [int][bool]$FetchComponents) -gt 1) {
    throw 'Choose one component source.'
}
$output = (New-Item -ItemType Directory -Path (Join-Path $WorkDirectory 'RepairComponents')).FullName
$pins = [ordered]@{
    'RyzenMasterSDK.msi' = 'F55AEDC007CA86FBA281221FDFB2ECFE4D17EEB9B241A6C2F09CD7C276FFC032'
    'PreviousSDK.msi' = 'D168317085D0FCBE1F175E2FE76FCE2029D84ECFBF2BDAA102831D872E87234A'
    'amdsafd.inf' = 'BBD6573E1CE8332763E23E062FCCF8DF7F2DB4E73589C8DCDBE49A8241EF07E4'
    'amdsafd.sys' = '6E6665E1FF49C3A32453F483F24F93E1876EA9C0FD4DD54521C9CEAB42EB7582'
    'amdsafd.cat' = '4B1718AE0ABED25E571354D83DD8D30229A5BC1CA1932A8E075DB54075D9B822'
}
function Assert-ComponentHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash -ne $Expected) {
        throw "Unexpected SHA-256 for $Path"
    }
}
if ($ComponentDirectory) {
    foreach ($name in $pins.Keys) {
        Copy-Item -LiteralPath (Join-Path $ComponentDirectory $name) -Destination $output
    }
} else {
    if (!$PackageDirectory) {
        if (!$FetchComponents -and $env:GITHUB_ACTIONS -ne 'true') {
            throw 'Use -PackageDirectory, -ComponentDirectory or -FetchComponents. See Universal/README.md.'
        }
        $PackageDirectory = (New-Item -ItemType Directory -Path (Join-Path $WorkDirectory 'BuildInputs')).FullName
        $FetchComponents = $true
    }
    $tool = Join-Path $PackageDirectory '7zr.exe'
    if ($FetchComponents) {
        Invoke-WebRequest 'https://github.com/ip7z/7zip/releases/download/26.04/7zr.exe' -OutFile $tool
    }
    Assert-ComponentHash $tool '256FECA8E274E5DA655E2A284FABAFD9F554365EB164862089DACD4E8276D282'
    $packages = [ordered]@{
        '26.12.1' = '876578EE3941104C10415A7691873FF8A597600ADAE3D020D765AE7B68001B29'
        '26.11.2' = 'D110847BEAC0A0F7356104531EBAE119C0140AB16BBBF0BDF596FBC71A29E36B'
    }
    foreach ($version in $packages.Keys) {
        $file = "whql-amd-software-adrenalin-edition-$version-win11-c.exe"
        $package = Join-Path $PackageDirectory $file
        if ($FetchComponents) {
            Invoke-WebRequest "https://drivers.amd.com/drivers/$file" -OutFile $package -Headers @{
                Referer = 'https://www.amd.com/en/support/download/drivers.html'
            } -UserAgent 'Finesse/26.12.1 (Windows 11)'
        }
        Assert-ComponentHash $package $packages[$version]
        $folder = Join-Path $WorkDirectory $version
        $files = @('Packages\Apps\RyzenMasterSDK\RyzenMasterSDK.msi')
        if ($version -eq '26.12.1') {
            $files += @('inf','sys','cat') | ForEach-Object { "Packages\Drivers\Audio\safd\wt64a\amdsafd.$_" }
        }
        & $tool e $package "-o$folder" -y @files | Out-Host
        if ($LASTEXITCODE) { throw "Extraction failed for $file" }
        foreach ($entry in $files) {
            $leaf = Split-Path $entry -Leaf
            $name = if ($version -eq '26.11.2') { 'PreviousSDK.msi' } else { $leaf }
            Copy-Item -LiteralPath (Join-Path $folder $leaf) -Destination (Join-Path $output $name)
        }
    }
}
foreach ($name in $pins.Keys) {
    Assert-ComponentHash (Join-Path $output $name) $pins[$name]
}
return $output
