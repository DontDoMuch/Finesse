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
    internal const string TemplateHash = "C873DD8EA8E5610691D6ACE482CC1E57186D0A58CC0A21732527E5B58C478019";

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
            case "GoS": return "9CF3E1998C937C7E941CF601A140CDEB9EF5B4B176830BA78A90A5DCC602041F";
            case "Go2": return "BE47F8F919558BD27D7E5DC4761050269C2A07B51BA1CDEEF0F76A5C0D7E7F30";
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
        if (DeviceProfile.IsNative(plan.Profile))
        {
            CatalogPreflight.RequireOfficial(path, AmdExtraction.Inventory()["u0206916.cat"]);
            return true;
        }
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
