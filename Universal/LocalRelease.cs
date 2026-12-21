using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

// The BYOF publisher and per-install driver certificate have separate purposes.
internal static class LocalRelease
{
    internal const string Publisher = "DFD146DA843AAA3CD5F0EDAED2D0BC10CF8AE1A28756733EC0315DE00F7F7BA6";
    internal const string TemplateHash = "8600F3C6AFC9E3A371AD800F43215A6336D4C8F98E7370D8E1B2D4CC576B76D2";

    internal static string Digest(byte[] bytes)
    {
        using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
    }

    internal static bool VerifyPublisher(string file)
    {
        try
        {
            // The 26.11.2 verifier requires the exact BYOF certificate and an intact Authenticode signature.
            using (var raw = X509Certificate.CreateFromSignedFile(file))
            using (var cert = new X509Certificate2(raw))
            {
                if (Digest(cert.RawData) != Publisher || cert.Subject != "CN=BYOF Finesse" ||
                    DateTime.Now < cert.NotBefore || DateTime.Now > cert.NotAfter) return false;
                int status = AmdExtraction.WindowsSignatureStatus(file);
                return status == 0 || status == unchecked((int)0x800B0109);
            }
        }
        catch (CryptographicException) { return false; }
    }

    private static DeviceProfile Identity(string profile)
    {
        var identity = DeviceProfile.Supported.SingleOrDefault(p => p.Name == profile);
        if (identity == null) throw new InvalidDataException("Unsupported hardware profile.");
        return identity;
    }

    internal static string HashFor(string profile)
    {
        switch (Identity(profile).Suffix)
        {
            case "Go1": return TemplateHash;
            case "GoS": return "108CE037ACCA5F29220A4BA7EA4771C3AB4499D4B0F17C139AE3B7A7EA525B20";
            case "Go2": return "0654E8D83191443B311A220DDC16E24551BE5C42DB692DF2B1EF736E3F47F6C7";
            default: throw new InvalidDataException("No matching catalog.");
        }
    }

    internal static byte[] Template(string profile)
    {
        using (var source = typeof(LocalRelease).Assembly.GetManifestResourceStream("Finesse." + Identity(profile).Suffix + ".template.cat"))
        using (var buffer = new MemoryStream())
        {
            if (source == null) throw new InvalidDataException("Missing device catalog template.");
            source.CopyTo(buffer);
            byte[] data = buffer.ToArray();
            if (Digest(data) != HashFor(profile)) throw new InvalidDataException("device catalog template mismatch.");
            return data;
        }
    }

    internal static string Extract(string folder, string profile)
    {
        Identity(profile);
        string path = FinesseRuntime.WorkspacePath(Path.Combine(folder, "u0206916.cat"));
        var data = Template(profile);
        using (var output = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            output.Write(data, 0, data.Length);
        CatalogPreflight.RequireModifiedMembers(path, profile);
        return path;
    }

    internal static void CheckBackupDate(string path)
    {
        var cms = new SignedCms();
        cms.Decode(File.ReadAllBytes(path));
        foreach (SignerInfo info in cms.SignerInfos)
        {
            var cert = info.Certificate;
            if (cert == null || cert.Issuer != cert.Subject ||
                (cert.Subject != "CN=BYOF Finesse Catalog Preview" &&
                 !cert.Subject.StartsWith("CN=Finesse-Local-Live-", StringComparison.Ordinal))) continue;
            RequireCurrent(cert, DateTime.UtcNow);
        }
    }

    internal static void RequireCurrent(X509Certificate2 cert, DateTime utc)
    {
        if (utc < cert.NotBefore.ToUniversalTime() || utc > cert.NotAfter.ToUniversalTime())
            throw new InvalidDataException(Strings.Get("localDate"));
    }

    internal static bool MatchesStage(ActivationPreview plan)
    {
        string path = Path.Combine(Path.GetDirectoryName(plan.StoreInf), "u0206916.cat");
        var bytes = File.ReadAllBytes(path);
        if (Digest(bytes) != plan.CatalogHash) return false;
        var signed = new SignedCms();
        var template = new SignedCms();
        signed.Decode(bytes);
        template.Decode(Template(plan.Profile));
        signed.CheckSignature(true);
        return signed.SignerInfos.Count == 1 && signed.ContentInfo.ContentType.Value == template.ContentInfo.ContentType.Value &&
            signed.ContentInfo.Content.SequenceEqual(template.ContentInfo.Content) &&
            AmdExtraction.WindowsSignatureStatus(path) == 0;
    }
}
