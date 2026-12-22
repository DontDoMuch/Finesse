#Requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Audit,[Parameter(Mandatory)][string]$Executable,[switch]$NativeZ2)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$bytes=[IO.File]::ReadAllBytes((Get-Item -LiteralPath $Audit).FullName)
if($bytes.Length -gt 131072){ throw 'Unexpected audit size' }
$xml=[Xml.XmlDocument]::new()
$xml.XmlResolver=$null
$settings=[Xml.XmlReaderSettings]::new()
$settings.DtdProcessing='Prohibit'
$stream=[IO.MemoryStream]::new($bytes)
$reader=[Xml.XmlReader]::Create($stream,$settings)
try { $xml.Load($reader) } finally { $reader.Dispose(); $stream.Dispose() }
$r=$xml.DocumentElement
$exe=(Get-FileHash -LiteralPath $Executable).Hash
$isZ2 = $r.GetAttribute('device') -match '\APCI\\VEN_1002&DEV_1900&SUBSYS_380317AA&REV_B9\\[^\\]+\z'
if($NativeZ2){
    if(!$isZ2 -or $r.GetAttribute('nativeAmd') -cne 'true' -or
       $r.ActiveInf.sha256 -ne '2B19FD184A066C871E243A1E24EF9CE6CF398A62F827F9CA6FB1F4F5738F89AA'){
        throw 'Expected the exact Z2 B9 device and original AMD INF'
    }
} elseif($isZ2 -or $r.GetAttribute('nativeAmd') -eq 'true'){
    throw 'Native Z2 evidence cannot satisfy the dual catalog requirement'
}
if($r.LocalName -cne 'FinesseInstalledCatalogAudit' -or $r.executableSha256 -ne $exe -or
    $r.driverVersion -ne '32.0.32031.5009' -or $r.problemCode -ne '0' -or
    $r.OriginalCatalog.sha256 -ne 'DDAB25412F41B375EC251A915186D989AFA51D845BC3F9D2DA73C47FF7B8AF01' -or
    $r.DriverStoreCatalog.authenticode -ne '0x00000000' -or
    $r.DriverStoreCatalog.sha256 -notmatch '^[0-9A-F]{64}$' -or
    ($r.DriverStoreCatalog.sha256 -eq $r.OriginalCatalog.sha256) -ne $NativeZ2.IsPresent){throw 'Wrong executable, driver or catalog status'}
$names='amdkmdag.sys','amdxc32.dll','amdxc64.dll','amdxcffx64.dll','amdxcstub32.dll','amdxcstub64.dll','amdxn32.dll','amdxn64.dll','amdxx32.dll','amdxx64.dll','atidx9loader32.dll','atidx9loader64.dll','atidxxstub32.dll','atidxxstub64.dll'
$files=@($r.SelectNodes('File'))
if($files.Count -ne $names.Count){throw 'Expected exactly 14 graphics files'}
foreach($name in $names){
    $match=@($files | Where-Object { $_.path -eq "B026907/$name" })
    if($match.Count -ne 1 -or $match[0].originalRegistered -cne 'true' -or $match[0].activeRegistered -cne 'true'){
        throw "Missing catalog registration for $name"
    }
}
# Keep paths, device identifiers and the XML on the test machine.
$contract = if($NativeZ2){"NativeCatalog.v1/$exe/14"}else{"DualCatalog.v1/$exe/14/14"}
"$contract/$([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)))"
