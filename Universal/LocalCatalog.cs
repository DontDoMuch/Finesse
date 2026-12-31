#if FINESSE_LOCAL
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

// Compare signed content, not certificate display names or version numbers.
// This path never imports trust. It is limited to this build's modified profiles.
internal static class LocalCatalog
{
    const string Catalog = "u0206916.cat";
    const string Inf = "u0206916.inf";

    internal static bool MatchesTemplate(byte[] bytes, string profile, Func<X509Certificate2,bool> trusted)
    {
        if (!AmdCandidate.Profiles.Contains(profile)) return false;
        var signed = new SignedCms();
        var template = new SignedCms();
        signed.Decode(bytes);
        template.Decode(LocalRelease.Template(profile));
        if (signed.SignerInfos.Count != 1 ||
            signed.ContentInfo.ContentType.Value != template.ContentInfo.ContentType.Value ||
            !signed.ContentInfo.Content.SequenceEqual(template.ContentInfo.Content)) return false;
        var info = signed.SignerInfos[0];
        var cert = info.Certificate;
        if (cert == null || cert.HasPrivateKey || cert.Subject != "CN=BYOF Finesse Catalog Preview" ||
            cert.Subject != cert.Issuer || info.DigestAlgorithm.Value != "2.16.840.1.101.3.4.2.1") return false;
        LocalRelease.RequireCurrent(cert, DateTime.UtcNow);
        signed.CheckSignature(true);
        return trusted(cert);
    }

    internal static byte[] ReadTrusted(string path, string hash, string profile)
    {
        DriverBackup.RequireOrdinaryPath(path);
        if (new FileInfo(path).Length > 16 * 1024 * 1024) return null;
        byte[] bytes = File.ReadAllBytes(path);
        if (LocalRelease.Digest(bytes) != hash || !MatchesTemplate(bytes, profile, LocalTrust.InBothStores) ||
            AmdExtraction.WindowsSignatureStatus(path) != 0) return null;
        CatalogPreflight.RequireModifiedMembers(path, profile);
        return DriverBackup.Hash(path) == hash ? bytes : null;
    }

    // Only reuse intact, still trusted, successful stage output. Never trust a
    // certificate because a user-writable report claims that it was installed.
    internal static byte[] Reusable(string preparation, string profile)
    {
        if (!AmdCandidate.Profiles.Contains(profile) || !Directory.Exists(preparation)) return null;
        foreach (string dir in Directory.GetDirectories(preparation,"Stage-*").OrderByDescending(Directory.GetLastWriteTimeUtc))
        {
            string file = Path.Combine(dir, Catalog);
            string report = Path.Combine(dir, "StageResult.xml");
            if (!File.Exists(report) || !File.Exists(file)) continue;
            try
            {
                DriverBackup.RequireOrdinaryPath(report);
                var e = ActivationPreview.ReadHistory(report);
                if (e == null || e.Name != "DriverStage" || (string)e.Attribute("profile") != profile ||
                    (string)e.Element("ExitCode") != "0" || (string)e.Element("ActiveDriverUnchanged") != "true" ||
                    e.Element("Error") != null) continue;
                var bytes = ReadTrusted(file, (string)e.Attribute("catalogSha256"), profile);
                if (bytes != null)
                {
                    var cms = new SignedCms();
                    cms.Decode(bytes);
                    if (cms.SignerInfos[0].Certificate.NotAfter.ToUniversalTime() > DateTime.UtcNow.AddDays(30))
                        return bytes;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                ex is CryptographicException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
            { System.Diagnostics.Debug.WriteLine(ex); }
        }
        return null;
    }

    internal static bool Equivalent(BackupReceipt backup, string sourceInf, string storeInf,
        string original, string copy, string installedHash, string savedHash)
    {
        var device = DeviceRules.Profile(backup.InstanceId);
        if (!backup.Records(copy, savedHash) || device == null || DeviceProfile.IsNative(device.Name) || !DeviceRules.DriverMatches(backup.DriverVersion) ||
            !String.Equals(Path.GetFileName(sourceInf), Inf, StringComparison.OrdinalIgnoreCase) ||
            !String.Equals(original, Path.Combine(Path.GetDirectoryName(storeInf), Catalog), StringComparison.OrdinalIgnoreCase) ||
            !String.Equals(copy, Path.Combine(Path.GetDirectoryName(sourceInf), Catalog), StringComparison.OrdinalIgnoreCase))
            return false;

        var expected = AmdCandidate.ExpectedFiles(device.Name);
        if (DriverBackup.Hash(sourceInf) != expected[Inf] || DriverBackup.Hash(storeInf) != expected[Inf]) return false;
        var root = Path.GetDirectoryName(storeInf);
        var saved = Path.GetDirectoryName(sourceInf);
        // Require every known driver file present in the store on both sides.
        // Runtime logs are outside the pinned AMD file inventory.
        foreach (var entry in expected)
        {
            string current = Path.Combine(root, entry.Key);
            string archived = Path.Combine(saved, entry.Key);
            if (!File.Exists(current) && !File.Exists(archived) &&
                !entry.Key.Equals("B026907/amdgcf.dat", StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(current) || !File.Exists(archived)) return false;
            DriverBackup.RequireOrdinaryPath(current);
            DriverBackup.RequireOrdinaryPath(archived);
            if (!backup.Records(archived, entry.Value) || DriverBackup.Hash(current) != entry.Value) return false;
        }
        return ReadTrusted(original, installedHash, device.Name) != null &&
            ReadTrusted(copy, savedHash, device.Name) != null;
    }
}
#endif
