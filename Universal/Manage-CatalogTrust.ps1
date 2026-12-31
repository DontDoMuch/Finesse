#Requires -Version 7.4
# Operator tool for locally staged catalogs. No mutation without an exact
# machine-owned identity, external backup review, rescan and confirmation.
[CmdletBinding(SupportsShouldProcess, ConfirmImpact='High')]
param(
    [ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$RemoveDigest,
    [switch]$ExternalBackupsReviewed,
    [string]$InventoryRoot,
    [switch]$SelfTest
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-RetentionReason($Owned, $Paired, $Private, $Pending, $Published, $Prepared, $Backups) {
    if (!$Owned) { return 'Keep: ownership unknown' }
    if (!$Paired -or $Private) { return 'Keep: unexpected store state' }
    if ($Pending) { return 'Keep: work pending' }
    if ($Published) { return 'Keep: Driver Store' }
    if ($Prepared) { return 'Keep: staging files' }
    if ($Backups) { return 'Keep: backups' }
    return 'Review'
}

function Get-Digest([byte[]]$Bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes))
}

function Get-CatalogInventory {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SOFTWARE\BYOF.Finesse.Go1.Staging')
    $owned = @{}
    $pending = $false
    if ($key) {
        try {
            $pending = $null -ne $key.GetValue('PendingV1')
            $ledger = $key.OpenSubKey('OwnedV1')
            if ($ledger) {
                try {
                    foreach ($name in $ledger.GetValueNames()) {
                        $value = $ledger.GetValue($name)
                        if ($name -cnotmatch '^[A-F0-9]{64}$' -or $value -cnotmatch '^[A-F0-9]{64}$') {
                            throw 'Invalid machine ownership record.'
                        }
                        $owned[$name] = $value
                    }
                } finally { $ledger.Dispose() }
            }
        } finally { $key.Dispose() }
    }
    $pending = $pending -or (@(Get-Process | Where-Object ProcessName -in 'pnputil','Finesse').Count -gt 0)
    $refs = @{}
    if ($InventoryRoot) { $root = (Resolve-Path -LiteralPath $InventoryRoot).Path }
    else {
        $downloads = (Get-ItemPropertyValue -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders' -Name '{374DE290-123F-4565-9164-39C4925E467B}')
        $root = Join-Path ([Environment]::ExpandEnvironmentVariables($downloads)) 'Finesse'
    }
    $locations = [ordered]@{
        Published = Join-Path ([Environment]::SystemDirectory) 'DriverStore\FileRepository'
        Prepared = Join-Path $root 'Preparation'
        Backups = Join-Path $root 'Backups'
    }
    foreach ($source in $locations.Keys) {
        $folder = $locations[$source]
        $entry = Get-Item -Force -LiteralPath $folder
        while ($entry) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked directory: $entry" }
            $entry = $entry.Parent
        }
        # Count even incomplete exports. A damaged receipt cannot authorize deletion.
        $dirs = [Collections.Generic.Stack[string]]::new()
        $dirs.Push($folder)
        while ($dirs.Count) {
            $dir = $dirs.Pop()
            foreach ($item in [IO.DirectoryInfo]::new($dir).EnumerateFileSystemInfos()) {
                if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked item: $item" }
                if ($item -is [IO.DirectoryInfo]) {
                    if ($source -ne 'Published' -or $dir -eq $folder) { $dirs.Push($item.FullName) }
                    continue
                }
                if ($item.Extension -ne '.cat') { continue }
                $hash = (Get-FileHash -LiteralPath $item.FullName).Hash
                if (!$refs.ContainsKey($hash)) {
                    $signers = @()
                    if ($item.Name -match '^u[0-9]+\.cat$' -or $owned.ContainsValue($hash)) {
                        $cms = [Security.Cryptography.Pkcs.SignedCms]::new()
                        $cms.Decode([IO.File]::ReadAllBytes($item.FullName))
                        foreach ($info in $cms.SignerInfos) {
                            if (!$info.Certificate) { throw "Unknown signer in $item" }
                            $signers += Get-Digest $info.Certificate.RawData
                        }
                    }
                    $refs[$hash] = @{ Published=0; Prepared=0; Backups=0; Signers=$signers }
                }
                $refs[$hash][$source]++
            }
        }
    }
    $items = @{}
    foreach ($store in 'Root','TrustedPublisher') {
        foreach ($cert in Get-ChildItem -LiteralPath "Cert:\LocalMachine\$store") {
            if ($cert.Subject -cne 'CN=BYOF Finesse Catalog Preview' -or $cert.Issuer -cne $cert.Subject) { continue }
            $id = Get-Digest $cert.RawData
            if (!$items.ContainsKey($id)) {
                $items[$id] = [ordered]@{ Digest=$id; Thumbprint=$cert.Thumbprint; Expires=$cert.NotAfter
                    Stores=@(); Private=$false; Published=0; Prepared=0; Backups=0; Decision='' }
            }
            $items[$id].Stores += $store
            $items[$id].Private = $items[$id].Private -or $cert.HasPrivateKey
        }
    }
    foreach ($id in $items.Keys) {
        $row = $items[$id]
        foreach ($hash in $refs.Keys) {
            $ref = $refs[$hash]
            if ($id -in $ref.Signers -or $owned[$id] -eq $hash) {
                foreach ($source in $locations.Keys) { $row[$source] += $ref[$source] }
            }
        }
        $row.Decision = Get-RetentionReason ($owned.ContainsKey($id)) ($row.Stores.Count -eq 2) $row.Private $pending $row.Published $row.Prepared $row.Backups
        [pscustomobject]$row
    }
}

function Remove-ReviewedCertificate([string]$Id) {
    $candidate = @(Get-CatalogInventory | Where-Object Digest -eq $Id)
    if ($candidate.Count -ne 1 -or $candidate[0].Decision -ne 'Review') { throw 'Certificate is missing or protected.' }
    # Remove only the exact public certificate. Restore prior entries on failure.
    $handles = @()
    $removed = @()
    try {
        foreach ($name in 'TrustedPublisher','Root') {
            $store = [Security.Cryptography.X509Certificates.X509Store]::new([Security.Cryptography.X509Certificates.StoreName]$name,[Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine)
            $handles += $store
            $store.Open([Security.Cryptography.X509Certificates.OpenFlags]'ReadWrite,OpenExistingOnly')
            $matchesFound = @($store.Certificates | Where-Object { (Get-Digest $_.RawData) -eq $Id })
            if ($matchesFound.Count -ne 1 -or $matchesFound[0].HasPrivateKey) { throw 'Store changed during review.' }
            $cert = $matchesFound[0]
            $store.Remove($cert)
            $removed += @{ Store=$store; Cert=$cert }
            if (@($store.Certificates | Where-Object { (Get-Digest $_.RawData) -eq $Id }).Count) { throw 'Removal failed.' }
        }
        $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SOFTWARE\BYOF.Finesse.Go1.Staging\OwnedV1',$true)
        try { $key.DeleteValue($Id,$true) } finally { if ($key) { $key.Dispose() } }
    } catch {
        foreach ($old in $removed) { $old.Store.Add($old.Cert) }
        throw
    } finally { foreach ($handle in $handles) { $handle.Dispose() } }
}

if ($SelfTest) {
    if ($RemoveDigest) { throw 'Self-test never removes certificates.' }
    foreach ($bits in 0..127) {
        $state = foreach ($i in 0..6) { [bool]($bits -band (1 -shl $i)) }
        $result = Get-RetentionReason @state
        if (($result -eq 'Review') -ne ($bits -eq 3)) { throw "Unexpected retention result for $bits" }
    }
    'PASS Finesse.CertificateRetention.v1 (128 combinations)'
    return
}
if (!$RemoveDigest) { Get-CatalogInventory; return }
if ($InventoryRoot) { throw 'Custom paths are for inventory only.' }
if (!$ExternalBackupsReviewed) { throw 'Check all other users, offline archives and external backups first.' }
if (![Environment]::Is64BitProcess -or !([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Removal requires elevated 64-bit PowerShell.'
}
$review = @(Get-CatalogInventory | Where-Object Digest -eq $RemoveDigest)
if ($review.Count -ne 1 -or $review[0].Decision -ne 'Review') { throw 'No eligible certificate.' }
if (!$PSCmdlet.ShouldProcess($RemoveDigest,'Remove this Finesse certificate from machine TrustedPublisher and Root')) { return }
if (!$PSCmdlet.ShouldContinue("Remove $RemoveDigest from both machine stores? This can affect restores.",'Confirm certificate removal')) { return }
$gate = [Threading.Mutex]::new($false,'Global\BYOF.Finesse.Go1.Staging.v1')
try {
    if (!$gate.WaitOne(0)) { throw 'Finesse staging is busy.' }
    try { Remove-ReviewedCertificate $RemoveDigest } finally { $gate.ReleaseMutex() }
} finally { $gate.Dispose() }
