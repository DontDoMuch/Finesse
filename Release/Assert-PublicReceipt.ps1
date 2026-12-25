#requires -Version 7.2
# Validate the downloaded public receipt before approving a draft.
# New public fields must be reviewed here. Never print untrusted receipt text.
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
$hash = '\A[0-9a-fA-F]{64}\z'
$flag = 'boolean'
$rules = @{
    Schema = '\AFinesse\.ReleaseVerification\.v1\z'
    Version = '\A[0-9]+\.[0-9]+\.[0-9]+\z'
    SourceCommit = '\A[0-9a-fA-F]{40}\z'
    CertificateSha256 = $hash
    CertificateThumbprint = '\A[0-9a-fA-F]{40}\z'
    SignedExecutableSha256 = $hash
    UnsignedExecutableSha256 = $hash
    UpdateSignature = 'signature'
    Devices = 'devices'
    TemplateSha256 = @{
        'Finesse.Go1.template.cat' = $hash
        'Finesse.GoS.template.cat' = $hash
        'Finesse.Go2.template.cat' = $hash
    }
    SignatureVerification = @{
        ExecutableSha256 = $hash
        CertificateSha256 = $hash
        AuthenticodeWinVerifyTrust = '\A0x(00000000|800[Bb]0109)\z'
        WindowsPublicTrust = $flag
        WindowsTrustOnThisMachine = $flag
        SignatureStatus = '\A(Valid|NotTrusted|UnknownError)\z'
    }
    Timestamped = $flag
    AttestationVerified = $flag
    PhysicalAcceptanceVerifiedByScript = $flag
    IndependentBuildMatchVerifiedByScript = $flag
    Published = $flag
}

function Assert-PublicField($node, $rule, $location) {
    $kind = $node.ValueKind.ToString()
    if ($rule -is [hashtable]) {
        if ($kind -ne 'Object') { throw "Expected object at $location." }
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($property in $node.EnumerateObject()) {
            $name = $property.Name
            if (!$seen.Add($name)) { throw "Duplicate field under $location." }
            if ($name -in @('LocalSourceCommit','SourceMapping')) {
                throw 'Keep local build references and source notes outside the public receipt.'
            }
            if ($rule.Keys -cnotcontains $name -or !$rule.ContainsKey($name)) {
                throw "Unapproved field under $location. Review the public schema before adding fields."
            }
            Assert-PublicField $property.Value $rule[$name] "$location.$name"
        }
        return
    }
    if ($rule -eq 'devices') {
        if ($kind -ne 'Array') { throw 'Expected a list of supported devices.' }
        foreach ($item in $node.EnumerateArray()) {
            Assert-PublicField $item '\ALegion Go (1( \(Z1 Extreme\))?|S \(Z1 Extreme\)|2 \(Z2( Extreme)?\))\z' $location
        }
        return
    }
    if ($rule -eq 'boolean') {
        if ($kind -notin @('True','False')) { throw "Expected boolean at $location." }
        return
    }
    if ($kind -ne 'String') { throw "Expected string at $location." }
    $value = $node.GetString()
    if ($rule -eq 'signature') {
        try { $bytes = [Convert]::FromBase64String($value) }
        catch { throw 'Invalid update signature encoding.' }
        if ($bytes.Length -notin @(256,384,512) -or [Convert]::ToBase64String($bytes) -cne $value) {
            throw 'Expected a canonical RSA signature.'
        }
    } elseif ($value -cnotmatch $rule) {
        throw "Invalid public value at $location. Remove development labels and use the release format."
    }
}

try { $doc = [System.Text.Json.JsonDocument]::Parse([IO.File]::ReadAllText((Resolve-Path -LiteralPath $Path).Path)) }
catch { throw 'Cannot read verification receipt as strict JSON.' }
try {
    Assert-PublicField $doc.RootElement $rules 'receipt'
    $element = [System.Text.Json.JsonElement]::new()
    foreach ($key in 'Schema','Version','SourceCommit','CertificateSha256','SignedExecutableSha256','UnsignedExecutableSha256') {
        if (!$doc.RootElement.TryGetProperty($key, [ref]$element)) { throw "Missing public field $key." }
    }
} finally { $doc.Dispose() }
