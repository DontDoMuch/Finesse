#Requires -Version 5.1
function Test-BYOFRecoveryFile {
    param([string]$Path,[securestring]$Password,[string]$ExpectedCertificateSha256)
    $flags = [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet
    $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($Path,$Password,$flags)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $fingerprint = [BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-','') }
        finally { $sha.Dispose() }
        if ($fingerprint -cne $ExpectedCertificateSha256 -or -not $cert.HasPrivateKey) { throw 'Recovery certificate identity mismatch or missing key.' }
        $private = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
        $public = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
        try {
            $challenge = [Guid]::NewGuid().ToByteArray()
            $signature = $private.SignData($challenge,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
            if (-not $public.VerifyData($challenge,$signature,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)) { throw 'Recovery key challenge failed.' }
        } finally { if ($null -ne $private) { $private.Dispose() }; if ($null -ne $public) { $public.Dispose() } }
    } finally { $cert.Dispose() }
}
