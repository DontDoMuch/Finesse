# Windows PowerShell 5.1+, read-only driver-source inventory.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [Parameter(Mandatory=$true)][string]$Extractor
)
$ErrorActionPreference = 'Stop'
$Installer = (Resolve-Path -LiteralPath $Installer).ProviderPath
$Extractor = (Resolve-Path -LiteralPath $Extractor).ProviderPath
$expectedInstaller = 'D110847BEAC0A0F7356104531EBAE119C0140AB16BBBF0BDF596FBC71A29E36B'
$expectedExtractor = '256FECA8E274E5DA655E2A284FABAFD9F554365EB164862089DACD4E8276D282'
if ((Get-FileHash -LiteralPath $Installer -Algorithm SHA256).Hash -ne $expectedInstaller) {
    throw 'FINESSE_INSTALLER_SHA256_MISMATCH'
}
if ((Get-FileHash -LiteralPath $Extractor -Algorithm SHA256).Hash -ne $expectedExtractor) {
    throw 'FINESSE_EXTRACTOR_SHA256_MISMATCH'
}
$sig = Get-AuthenticodeSignature -LiteralPath $Installer
if ([int]$sig.Status -ne 0) { throw 'FINESSE_INSTALLER_SIGNATURE_INVALID' }
$shell = New-Object -ComObject Shell.Application
$downloads = $shell.NameSpace('shell:Downloads')
if (-not $downloads -or -not $downloads.Self.Path) { throw 'FINESSE_DOWNLOADS_PATH_UNAVAILABLE' }
$reports = Join-Path $downloads.Self.Path 'Finesse\Reports'
$root = Join-Path $reports ('Finesse-ExtensionSource-' + [guid]::NewGuid().ToString('N'))
$files = Join-Path $root 'Extracted'
New-Item -ItemType Directory -Path $files | Out-Null
# Extract INF and CAT metadata from the entire authenticated installer, not
# merely the existing 194-file display selection. Do not execute any payload.
& $Extractor x '-y' "-o$files" '-ir!*.inf' '-ir!*.cat' $Installer 2>&1 |
    Out-File -LiteralPath (Join-Path $root 'Extraction.txt') -Encoding UTF8
$exitCode = $LASTEXITCODE
$inventory = @(Get-ChildItem -LiteralPath $files -Recurse -File |
    Where-Object { $_.Extension -in @('.inf','.cat') } |
    ForEach-Object {
        [pscustomobject]@{
            RelativePath = $_.FullName.Substring($files.Length + 1)
            SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
            Bytes = $_.Length
        }
    })
$candidates = @(Get-ChildItem -LiteralPath $files -Recurse -File -Filter '*.inf' |
    Where-Object {
        $_.Name -ieq 'amduw23e.inf' -or
        ((Select-String -LiteralPath $_.FullName -Pattern '^\s*Class\s*=\s*Extension\s*(;.*)?$|^\s*ClassGuid\s*=\s*\{e2f84ce7-8efa-411c-aa69-97454ca4cb57\}' -Quiet) -and
         (Select-String -LiteralPath $_.FullName -Pattern 'VEN_1002&DEV_(150E|15BF)&SUBSYS_(381C17AA|381217AA|380C17AA)' -Quiet))
    } |
    ForEach-Object {
        [pscustomobject]@{
            RelativePath = $_.FullName.Substring($files.Length + 1)
            SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
            Evidence = @(Select-String -LiteralPath $_.FullName -Pattern '^\s*(Class|ClassGuid|ExtensionId|DriverVer|CatalogFile(?:\.[^=]+)?)\s*=|VEN_1002&DEV_(150E|15BF)&SUBSYS_(381C17AA|381217AA|380C17AA)' |
                ForEach-Object { $_.Line })
        }
    })
$inventory | Export-Csv -LiteralPath (Join-Path $root 'Inventory.csv') -Encoding UTF8 -NoTypeInformation
[ordered]@{
    InstallerSHA256 = $expectedInstaller
    ExtractorSHA256 = $expectedExtractor
    UICulture = (Get-UICulture).Name
    Culture = (Get-Culture).Name
    ExtractionExitCode = $exitCode
    ExtractedFileCount = $inventory.Count
    Candidates = $candidates
    DriverChanges = $false
    SourceAbsenceProven = $false
} | ConvertTo-Json -Depth 8 | Out-File -LiteralPath (Join-Path $root 'Summary.json') -Encoding UTF8
# Ship metadata only, not the extracted vendor INF/CAT files.
$zip = "$root.zip"
Compress-Archive -LiteralPath @((Join-Path $root 'Inventory.csv'),(Join-Path $root 'Summary.json'),(Join-Path $root 'Extraction.txt')) -DestinationPath $zip
Write-Host "ZIP: $zip"
Write-Host "SHA256: $((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash)"
Start-Process explorer.exe -ArgumentList "/select,`"$zip`""
if ($exitCode -ne 0) { throw "FINESSE_EXTRACTION_REVIEW_REQUIRED:$exitCode" }
