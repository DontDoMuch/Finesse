#Requires -Version 7.4
[CmdletBinding()]param(
    [string]$ComponentDirectory,
    [string]$PackageDirectory,
    [switch]$FetchComponents
)
$ErrorActionPreference='Stop'
$s=$PSScriptRoot
& "$s\Manage-CatalogTrust.ps1" -SelfTest | Out-Host
$u=Join-Path (Split-Path $s -Parent) ('Rebuild-'+[guid]::NewGuid().ToString('N').Substring(0,8))
$w="$u\Finesse"
$app="$w\Applications\QA"
[void][IO.Directory]::CreateDirectory($app)
$components = & "$s\Get-RepairComponents.ps1" -WorkDirectory $u -ComponentDirectory $ComponentDirectory -PackageDirectory $PackageDirectory -FetchComponents:$FetchComponents
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products '*' -version '[17.0,)' -requires Microsoft.Component.MSBuild -property installationPath
if (!$vs) {throw 'Visual Studio 2022 or newer MSBuild is required'}
$csc=Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
Write-Host "Roslyn compiler $csc $((Get-Item $csc).VersionInfo.ProductVersion)"
$code=[IO.File]::ReadAllText("$s\DriverBackup.cs")
$start=$code.IndexOf('const uint doNotVerifyFolderExists')
$last='finally { Marshal.FreeCoTaskMem(pointer); }'
$end=$code.IndexOf($last,$start)
if($start -lt 0 -or $end -lt 0){throw 'Cannot isolate tests'}
[IO.File]::WriteAllText("$u\DriverBackup.cs",$code.Substring(0,$start)+'return @"'+$w+'";'+$code.Substring($end+$last.Length))
$flags=@('/nologo','/deterministic+','/debug-','/optimize+','/codepage:65001','/platform:x64','/reference:System.Management.dll','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll','/reference:System.Xml.Linq.dll','/reference:System.IO.Compression.dll','/reference:System.Security.dll','/reference:System.Web.Extensions.dll','/resource:amd-26.12.1-original-195.sha256,AMD26121Inventory','/define:FINESSE_INTERNAL;FINESSE_LOCAL','/resource:amd-26.11.2-components.sha256,AMD26112Components','/resource:Release\Go1.template.cat,Finesse.Go1.template.cat');
Push-Location $s
try{
Set-Location $s
$flags+=@('/resource:Release\GoS.template.cat,Finesse.GoS.template.cat','/resource:Release\Go2.template.cat,Finesse.Go2.template.cat')
foreach($name in 'RyzenMasterSDK','PreviousSDK','amdsafd.inf','amdsafd.sys','amdsafd.cat'){
    $file=if($name.EndsWith('SDK')){"$name.msi"}else{$name}
    $flags+="/resource:$components\$file,Finesse.Components.$name"
}
$src=Get-ChildItem *.cs -Name|Sort-Object -CaseSensitive|Where-Object {$_ -notin 'DriverBackup.cs','Tests.cs','LocalTrustTests.cs','ProductionCatalog.cs','DriverCatalog.cs','DriverStoreCleanup.cs'}
& $csc @flags /define:FINESSE_RATE_TESTS /main:Tests "/out:$app\Tests.exe" @src "$u\DriverBackup.cs" Tests.cs LocalTrustTests.cs Checks\CatalogRegistrationTests.cs Checks\RecoveryChecks.cs DriverCatalog.cs DriverStoreCleanup.cs
if($LASTEXITCODE){throw 'test compilation'}
& "$app\Tests.exe" 2>&1|Tee-Object "$u\Tests.log"|Select-Object -Last 5
if($LASTEXITCODE -or !(Select-String -Path "$u\Tests.log" -SimpleMatch 'PASS Finesse.CatalogIdentity.v1' -Quiet) -or !(Select-String -Path "$u\Tests.log" -Pattern '^PASS Finesse\.MixedBackup\.v1$' -Quiet) -or !(Select-String -Path "$u\Tests.log" -Pattern '^PASS Finesse\.ComponentRestart\.v1$' -Quiet) -or !(Select-String -Path "$u\Tests.log" -Pattern '^PASS Finesse\.Recovery\.v1$' -Quiet) -or !(Select-String -Path "$u\Tests.log" -SimpleMatch 'PASS Finesse.InstallManager.v1' -Quiet) -or !(Select-String -Path "$u\Tests.log" -SimpleMatch 'PASS Finesse.AdrenalinRepair.v1' -Quiet) -or !(Select-String -Path "$u\Tests.log" -Pattern '^PASS Finesse\.DualCatalog\.v1$' -Quiet) -or !(Select-String -Path "$u\Tests.log" -Pattern '^PASS Finesse\.MsiDetection\.v1$' -Quiet) -or (Get-Content "$u\Tests.log" -Tail 1) -ne 'Preview checks passed.'){throw 'Tests failed'}
[void][IO.Directory]::CreateDirectory("$u\Unsigned")
& $csc @flags /target:winexe /win32manifest:app.manifest "/out:$u\Unsigned\Finesse.exe" @src DriverBackup.cs
if($LASTEXITCODE){throw 'candidate compilation'}
$probe = Join-Path $u 'Probe.exe'
& $csc /nologo /platform:x64 "/out:$probe" "$s\Checks\Probe.cs"
if ($LASTEXITCODE) {throw 'Could not build the artifact probe'}
& $probe "$u\Unsigned\Finesse.exe" $u
if ($LASTEXITCODE) {throw 'Artifact launch path or profile checks failed'}
(Get-FileHash "$u\Unsigned\Finesse.exe").Hash
$u
}finally{Pop-Location}
