using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

internal static class ProductionCatalog
{
    private static Stream Open(string profile)
    {
        var device = DeviceProfile.Supported.Single(d => d.Name == profile);
        var stream = typeof(ProductionCatalog).Assembly.GetManifestResourceStream("Finesse." + device.Suffix + ".cat");
        if (stream == null) throw new InvalidDataException("Missing production catalog for " + profile);
        return stream;
    }

    internal static string Extract(string candidate, string profile)
    {
        string file = FinesseRuntime.WorkspacePath(Path.Combine(candidate, "u0206916.cat"));
        using (var input = Open(profile))
        using (var output = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            input.CopyTo(output);
        Require(file, profile);
        return file;
    }

    internal static void Require(string path, string profile)
    {
        using (var input = Open(profile))
        using (var sha = SHA256.Create())
            if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != DriverBackup.Hash(path))
                throw new InvalidDataException("The driver catalog does not match this release.");
        RequirePublisher(path);
        CatalogPreflight.RequireModifiedMembers(path, profile);
    }

    internal static void RequireRestorePublisher(string inf)
    {
        string catalog = Path.Combine(Path.GetDirectoryName(inf), DriverBackup.CatalogName(inf));
        try { RequirePublisher(catalog); }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException(Strings.Get("backupPublisher"), ex);
        }
    }

    internal static void RequirePublisher(string path)
    {
        if (AmdExtraction.WindowsSignatureStatus(path) != 0 || AmdExtraction.WindowsSignatureStatus(path, true) != 0)
            throw new InvalidDataException("Windows did not approve the driver catalog.");
        using (var signer = X509Certificate.CreateFromSignedFile(path))
        using (var cert = new X509Certificate2(signer))
            if (cert.Issuer == cert.Subject ||
                cert.GetNameInfo(X509NameType.SimpleName, false) != "Microsoft Windows Hardware Compatibility Publisher")
                throw new InvalidDataException("Unexpected driver catalog publisher.");
    }
}
