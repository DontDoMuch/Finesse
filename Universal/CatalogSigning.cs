using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

internal static class CatalogSigning
{
    private const string CatalogContentOid = "1.3.6.1.4.1.311.10.1";
    private const string CodeSigningOid = "1.3.6.1.5.5.7.3.3";
    private const string Sha256Oid = "2.16.840.1.101.3.4.2.1";

    internal static string SignIsolatedCopy(string catalog, Action verifying)
    {
        catalog = FinesseRuntime.WorkspacePath(catalog);
        byte[] signed = SignContent(File.ReadAllBytes(catalog), verifying);
        string parent = Path.GetDirectoryName(Path.GetDirectoryName(catalog));
        string folder = Path.Combine(parent, "SigningPreview-" + Guid.NewGuid().ToString("N"));
        FinesseRuntime.WorkspacePath(folder);
        Directory.CreateDirectory(folder);
        string output = Path.Combine(folder, Path.GetFileName(catalog));
        using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(signed, 0, signed.Length);
        int status = AmdExtraction.WindowsSignatureStatus(output);
        if (status != unchecked((int)0x800B0109))
            throw new InvalidDataException("FINESSE_PREVIEW_WINDOWS_TRUST_UNEXPECTED: 0x" + status.ToString("X8"));
        return output;
    }

    internal static byte[] SignContent(byte[] template, Action verifying)
    {
        var original = new SignedCms();
        original.Decode(template);
        if (original.ContentInfo.ContentType.Value != CatalogContentOid || original.SignerInfos.Count != 0)
            throw new InvalidDataException("FINESSE_SIGNING_INPUT_NOT_UNSIGNED_DRIVER_CATALOG");

        byte[] content = (byte[])original.ContentInfo.Content.Clone();
        byte[] signed;
        string thumbprint;
        using (var rsa = new RSACng(2048))
        {
            var request = new CertificateRequest("CN=BYOF Finesse Catalog Preview", rsa,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection {
                new Oid(CodeSigningOid)
            }, true));
            DateTimeOffset now = DateTimeOffset.UtcNow;
#if FINESSE_LOCAL
            // Only the public certificate is retained. The per-stage signing key is ephemeral.
            DateTimeOffset expires = now.AddYears(5);
#else
            DateTimeOffset expires = now.AddDays(30);
#endif
            using (var certificate = request.CreateSelfSigned(now.AddMinutes(-5), expires))
            {
                var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, certificate) {
                    DigestAlgorithm = new Oid(Sha256Oid), IncludeOption = X509IncludeOption.EndCertOnly
                };
                original.ComputeSignature(signer, true);
                signed = original.Encode();
                thumbprint = certificate.Thumbprint;
            }
        }

        verifying();
        var check = new SignedCms();
        check.Decode(signed);
        if (check.ContentInfo.ContentType.Value != CatalogContentOid ||
            !check.ContentInfo.Content.SequenceEqual(content) || check.SignerInfos.Count != 1 ||
            check.SignerInfos[0].DigestAlgorithm.Value != Sha256Oid ||
            check.SignerInfos[0].Certificate == null || check.SignerInfos[0].Certificate.Thumbprint != thumbprint)
            throw new InvalidDataException("FINESSE_SIGNED_CATALOG_CONTENT_OR_SIGNER_MISMATCH");
        check.CheckSignature(true);

        return signed;
    }
}
