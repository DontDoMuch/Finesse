# Read-only GPU/extension policy evidence; Windows PowerShell 5.1.
# Run elevated as the interactive user. No driver, registry or trust changes.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]::new($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'FINESSE_ADMIN_REQUIRED'
}
$shell = New-Object -ComObject Shell.Application
$downloads = $shell.NameSpace('shell:Downloads')
if (-not $downloads -or -not $downloads.Self.Path) { throw 'FINESSE_DOWNLOADS_PATH_UNAVAILABLE' }
$reports = Join-Path $downloads.Self.Path 'Finesse\Reports'
$folder = Join-Path $reports ('Finesse-OEMPolicy-' + [guid]::NewGuid().ToString('N'))
for ($p = $folder; $p; $p = [IO.Path]::GetDirectoryName($p)) {
    if (Test-Path -LiteralPath $p) {
        if ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'FINESSE_STORAGE_REPARSE_PATH'
        }
    }
}
New-Item -ItemType Directory -Path $folder | Out-Null
function Write-Json($name, $value) {
    ConvertTo-Json -InputObject $value -Depth 12 | Set-Content -LiteralPath (Join-Path $folder $name) -Encoding UTF8
}
function Prop($instance, $key) {
    (Get-PnpDeviceProperty -InstanceId $instance -KeyName $key -ErrorAction Stop).Data
}
function Hash($path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
$profiles = @{
    '15BF&SUBSYS_381217AA' = @{ Id='Go1'; Count=26; Section='ati2mtag_Phoenix_LegionGo'; H1='5F49F240CBDA41F7BD6E30867751507ACF38386B7AA3E0848639BCD002FE691A'; H2='ECC0B26F916DE9B8FCE97C0798BFF9D34CFEE68AFA0EE640964035494B7364B2' }
    '15BF&SUBSYS_380C17AA' = @{ Id='GoS'; Count=30; Section='ati2mtag_Phoenix_LegionGoS'; H1='E2B0809F3E3D135BFD03F1E0D97D1140BD6A05557024CE1D3EB604DFDAA90071'; H2='5E4E9005664506BB70D5274BD41521A6894B76EDCC3C140625DDD3228B13B8C1' }
    '150E&SUBSYS_381C17AA' = @{ Id='Go2'; Count=28; Section='ati2mtag_Strix_LegionGo2'; H1='A355187F07FEEE5A0E0EDCC772A95C68E4F54B04323DE3D45634FFBE447CCBA3'; H2='082FC2BB6A78C390ABD502A56E0DC27DD6364764D6E5D47CF5A2C1F9135570CC' }
}
$gpus = @(Get-CimInstance Win32_PnPEntity | Where-Object {
    $_.ClassGuid -eq '{4d36e968-e325-11ce-bfc1-08002be10318}' -and
    $_.PNPDeviceID -match '^PCI\\VEN_1002&DEV_(15BF&SUBSYS_(381217AA|380C17AA)|150E&SUBSYS_381C17AA)(?:&REV_[0-9A-F]{2})?\\'
})
if ($gpus.Count -ne 1) { throw 'FINESSE_EXACT_GPU_NOT_UNIQUE' }
$gpu = $gpus[0]
$instance = [string]$gpu.PNPDeviceID
$profileKey = [regex]::Match($instance,'DEV_([0-9A-F]{4}&SUBSYS_[0-9A-F]{8})','IgnoreCase').Groups[1].Value
$profile = $profiles[$profileKey]
$hardware = @(Prop $instance 'DEVPKEY_Device_HardwareIds')
$compatible = @(Prop $instance 'DEVPKEY_Device_CompatibleIds')
$inf = [string](Prop $instance 'DEVPKEY_Device_DriverInfPath')
$section = [string](Prop $instance 'DEVPKEY_Device_DriverInfSection')
$driverKey = [string](Prop $instance 'DEVPKEY_Device_Driver')
if ($inf -notmatch '^oem[0-9]+\.inf$' -or $driverKey -notmatch '^\{4d36e968-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}$') { throw 'FINESSE_GPU_DRIVER_IDENTITY_INVALID' }
$infPath = Join-Path $env:windir ('INF\' + $inf)
$infHash = Hash $infPath
$release = if ($infHash -eq $profile.H1) {'26.11.1'} elseif ($infHash -eq $profile.H2) {'26.11.2'} else {'UNRECOGNIZED'}
$regRoot = 'SYSTEM\CurrentControlSet\Control\Class\' + $driverKey
Write-Json '01-GPU.json' ([ordered]@{
    Profile=$profile.Id; InstanceId=$instance; HardwareIds=$hardware; CompatibleIds=$compatible
    PublishedInf=$inf; InfSHA256=$infHash; RecognizedRelease=$release; Section=$section
    ExpectedSection=$profile.Section; DriverKey=$driverKey; ProblemCode=$gpu.ConfigManagerErrorCode
    Version=(Prop $instance 'DEVPKEY_Device_DriverVersion'); UICulture=(Get-UICulture).Name; Culture=(Get-Culture).Name
})
Copy-Item -LiteralPath $infPath -Destination (Join-Path $folder 'ActiveBase.inf')
# Audit the exact pinned policy block, not arbitrary registry settings.
$rows = @()
$inside = $false
$headers = 0
foreach ($line in Get-Content -LiteralPath $infPath) {
    if ($line -match '^\s*\[([^\]]+)\]') {
        $inside = $Matches[1] -ieq ('LegionGo_Finesse_' + $profile.Id + '_Policy')
        if ($inside) { $headers++ }
        continue
    }
    if ($inside -and $line -match '^\s*HKR,') { $rows += $line }
}
$trusted = $release -ne 'UNRECOGNIZED' -and $section -ieq $profile.Section -and $headers -eq 1 -and $rows.Count -eq $profile.Count
$results = @(foreach ($row in $rows) {
    $m = [regex]::Match($row,'^HKR,("[^"]*"|[^,]*),([^,]+),\s*%REG_(DWORD|SZ|BINARY)%,(.*)$','IgnoreCase')
    if (-not $m.Success) { [pscustomobject]@{ Row=$row; Status='UNSUPPORTED_ROW' }; continue }
    $sub = $m.Groups[1].Value.Trim('"')
    $name = $m.Groups[2].Value.Trim()
    $kind = $m.Groups[3].Value.ToUpperInvariant()
    $raw = $m.Groups[4].Value.Trim()
    $expected = switch ($kind) {
        'DWORD' { if ($raw -match '^0x') { [Convert]::ToUInt32($raw.Substring(2),16) } else { [Convert]::ToUInt32($raw,10) } }
        'SZ' { $raw.Trim('"') }
        'BINARY' { (($raw.Split(',') | ForEach-Object { $_.Trim().ToUpperInvariant() }) -join '') }
    }
    $keyPath = if ($sub) { $regRoot + '\' + $sub } else { $regRoot }
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($keyPath,$false)
    $actual = $null; $actualKind = $null; $status = 'MISSING'
    try {
        if ($key -and $key.GetValueNames() -icontains $name) {
            $actualKind = $key.GetValueKind($name).ToString()
            $actual = $key.GetValue($name,$null,[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            if ($actualKind -eq 'DWord') { $actual = [BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$actual),0) }
            if ($actualKind -eq 'Binary') { $actual = [BitConverter]::ToString([byte[]]$actual).Replace('-','') }
            $wantedKind = @{DWORD='DWord';SZ='String';BINARY='Binary'}[$kind]
            $status = if ($actualKind -ne $wantedKind) {'TYPE_MISMATCH'} elseif ($actual -ceq $expected) {'MATCH'} else {'VALUE_MISMATCH'}
        }
    } finally { if ($key) { $key.Dispose() } }
    [pscustomobject]@{ Name=$name; Subkey=$sub; ExpectedKind=$kind; Expected=$expected; ActualKind=$actualKind; Actual=$actual; Status=$status }
})
Write-Json '02-BasePolicy.json' ([ordered]@{ PinnedBaseVerified=$trusted; RowCount=$rows.Count; ExpectedCount=$profile.Count; Rows=$results })
# Enumerate all staged extension INFs; matching IDs are textual candidates,
# not proof of Windows model decoration/rank selection or active application.
$ids = @($hardware + $compatible | Where-Object { $_ } | Sort-Object -Unique)
$extDir = Join-Path $folder 'Extensions'
New-Item -ItemType Directory -Path $extDir | Out-Null
$extensions = @(foreach ($file in Get-ChildItem -LiteralPath (Join-Path $env:windir 'INF') -Filter 'oem*.inf' -File) {
    $text = [IO.File]::ReadAllText($file.FullName)
    if ($text -notmatch '(?im)^\s*ClassGuid\s*=\s*\{e2f84ce7-8efa-411c-aa69-97454ca4cb57\}') { continue }
    $hits = @($ids | Where-Object { $text -match ('(?i)(?<![A-Z0-9_&\\])' + [regex]::Escape($_) + '(?![A-Z0-9_&\\])') })
    if ($hits.Count -eq 0 -and $text -notmatch '(?i)VEN_1002&DEV_(15BF|150E)') { continue }
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $extDir $file.Name)
    [pscustomobject]@{
        PublishedInf=$file.Name; SHA256=(Hash $file.FullName); TextualHardwareMatches=$hits
        Metadata=@([regex]::Matches($text,'(?im)^\s*(?:Class|ClassGuid|ExtensionId|DriverVer|CatalogFile(?:\.[^=]+)?)\s*=.*$') | ForEach-Object {$_.Value.Trim()})
    }
})
Write-Json '03-ExtensionCandidates.json' $extensions
# Native output retained as evidence only, never parse localized text.
& pnputil.exe /enum-devices /instanceid $instance /drivers 2>&1 | Out-File -LiteralPath (Join-Path $folder '04-PnpDrivers.txt') -Encoding UTF8
$pnpExit = $LASTEXITCODE
& pnputil.exe /enum-drivers /class '{e2f84ce7-8efa-411c-aa69-97454ca4cb57}' /files 2>&1 | Out-File -LiteralPath (Join-Path $folder '05-ExtensionStore.txt') -Encoding UTF8
$storeExit = $LASTEXITCODE
$setupLog = Join-Path $env:windir 'INF\setupapi.dev.log'
if (Test-Path -LiteralPath $setupLog) {
    # Complete matching transaction blocks, rather than isolated log lines.
    $log = [IO.File]::ReadAllText($setupLog)
    $blocks = @([regex]::Split($log,'(?m)(?=^>>>\s+\[)') | Where-Object { $_.IndexOf($instance,[StringComparison]::OrdinalIgnoreCase) -ge 0 })
    $blocks | Out-File -LiteralPath (Join-Path $folder '06-SetupAPI-GPU.txt') -Encoding UTF8
}
Write-Json '07-Summary.json' ([ordered]@{
    Profile=$profile.Id; BaseRelease=$release; PinnedBaseVerified=$trusted
    ExpectedRows=$profile.Count; ActualRows=$rows.Count
    Matches=@($results | Where-Object Status -eq 'MATCH').Count
    NonMatches=@($results | Where-Object Status -ne 'MATCH').Count
    ExtensionCandidates=$extensions.Count; PnpExitCode=$pnpExit; ExtensionStoreExitCode=$storeExit
    CompleteExtensionSemanticClosureProven=$false; ActiveExtensionSelectionProven=$false
    DriverChanges=$false; RegistryChanges=$false; RebootRequested=$false
})
$zip = $folder + '.zip'
Compress-Archive -Path (Join-Path $folder '*') -DestinationPath $zip
Write-Host "ZIP=$zip"
Write-Host "SHA256=$(Hash $zip)"
Start-Process explorer.exe -ArgumentList ('/select,"' + $zip + '"')
