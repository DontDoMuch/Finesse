using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Finesse.Compatibility;

internal static class ReleaseUpdateProof
{
    internal const string PublisherCertificateSha256 =
        "DFD146DA843AAA3CD5F0EDAED2D0BC10CF8AE1A28756733EC0315DE00F7F7BA6";

    internal static Version? ParseVersion(string? value)
    {
        if (!Version.TryParse(value, out var version) || version.Build < 0 ||
            version.Revision != -1 || version.ToString(3) != value)
            return null;
        return version;
    }

    internal static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    internal static byte[] SignedBytes(string version, string sha256) =>
        Encoding.ASCII.GetBytes($"Finesse.Update.v1\n{version}\n{sha256.ToUpperInvariant()}\n");

    internal static bool Verify(string version, string sha256, byte[] signature,
        byte[] certificate, string certificatePin)
    {
        if (ParseVersion(version) is null || !IsSha256(sha256) ||
            !string.Equals(Convert.ToHexString(SHA256.HashData(certificate)), certificatePin,
                StringComparison.OrdinalIgnoreCase))
            return false;

        using var publisher = X509CertificateLoader.LoadCertificate(certificate);
        using var key = publisher.GetRSAPublicKey();
        return key is not null && key.VerifyData(SignedBytes(version, sha256),
            signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }
}
