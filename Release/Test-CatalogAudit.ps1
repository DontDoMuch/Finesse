#Requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Audit,[Parameter(Mandatory)][string]$Executable)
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
if($r.LocalName -cne 'FinesseInstalledCatalogAudit' -or $r.executableSha256 -ne $exe -or
    $r.driverVersion -ne '32.0.32031.5009' -or $r.problemCode -ne '0' -or
    $r.OriginalCatalog.sha256 -ne 'DDAB25412F41B375EC251A915186D989AFA51D845BC3F9D2DA73C47FF7B8AF01' -or
    $r.DriverStoreCatalog.authenticode -ne '0x00000000' -or
    $r.DriverStoreCatalog.sha256 -notmatch '^[0-9A-F]{64}$' -or
    $r.DriverStoreCatalog.sha256 -eq $r.OriginalCatalog.sha256){throw 'Wrong executable, driver or catalog status'}
$names='amdkmdag.sys','amdxc32.dll','amdxc64.dll','amdxcffx64.dll','amdxcstub32.dll','amdxcstub64.dll','amdxn32.dll','amdxn64.dll','amdxx32.dll','amdxx64.dll','atidx9loader32.dll','atidx9loader64.dll','atidxxstub32.dll','atidxxstub64.dll'
$files=@($r.SelectNodes('File'))
if($files.Count -ne $names.Count){throw 'Expected exactly 14 graphics files'}
foreach($name in $names){
    $match=@($files | Where-Object { $_.path -eq "B026907/$name" })
    if($match.Count -ne 1 -or $match[0].originalRegistered -cne 'true' -or $match[0].activeRegistered -cne 'true'){
        throw "Missing dual catalog registration for $name"
    }
}
# Keep paths, device identifiers and the XML on the test machine.
"DualCatalog.v1/$exe/14/14/$([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)))"
