using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.Win32.SafeHandles;

internal sealed class CatalogPreflight
{
    internal static readonly string[] GraphicsFiles = {
        "amdkmdag.sys", "amdxc32.dll", "amdxc64.dll", "amdxcffx64.dll",
        "amdxcstub32.dll", "amdxcstub64.dll", "amdxn32.dll", "amdxn64.dll",
        "amdxx32.dll", "amdxx64.dll", "atidx9loader32.dll", "atidx9loader64.dll",
        "atidxxstub32.dll", "atidxxstub64.dll"
    };
    internal string Report;
    internal int OriginalMembers, PreparedMembers, OriginalDriverPolicy, LocalAuthenticodePolicy, LocalDriverPolicy;

    internal bool CatalogChecksPassed
    {
        get { return OriginalMembers == GraphicsFiles.Length && PreparedMembers == GraphicsFiles.Length && OriginalDriverPolicy == 0; }
    }

    internal bool CandidatePolicyPassed
    {
        get { return LocalAuthenticodePolicy == 0 && LocalDriverPolicy == 0; }
    }

    internal static CatalogPreflight Check(string original, string candidate, string signed, string profile, Action<int, int> update)
    {
        var inventory = AmdExtraction.Inventory();
        var expected = AmdCandidate.ExpectedFiles(profile);
        original = FinesseRuntime.WorkspacePath(original);
        candidate = FinesseRuntime.WorkspacePath(candidate);
        signed = FinesseRuntime.WorkspacePath(signed);
        if (Directory.GetFiles(candidate, "*", SearchOption.AllDirectories).Length != expected.Count + 1)
            throw new InvalidDataException("FINESSE_STAGING_CANDIDATE_FILE_COUNT_MISMATCH");
        int total = expected.Count + GraphicsFiles.Length;
        int verified = 0;
        update(0, total);
        foreach (var entry in expected)
        {
            string file = Path.Combine(candidate, entry.Key.Replace('/', Path.DirectorySeparatorChar));
            DriverBackup.RequireOrdinaryPath(file);
            if (DriverBackup.Hash(file) != entry.Value)
                throw new InvalidDataException("FINESSE_STAGING_CANDIDATE_FILE_CHANGED: " + entry.Key);
            update(++verified, total);
        }

        const uint InfStyleWin4 = 2;
        int errorLine;
        IntPtr inf = SetupOpenInfFileW(Path.Combine(candidate, "u0206916.inf"), "Display", InfStyleWin4, out errorLine);
        if (inf == new IntPtr(-1))
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "FINESSE_SETUP_INF_OPEN_FAILED (line " + errorLine + ")");
        SetupCloseInfFile(inf);

        string originalCatalog = Path.Combine(original, "u0206916.cat");
        DriverBackup.RequireOrdinaryPath(originalCatalog);
        DriverBackup.RequireOrdinaryPath(signed);
        string originalDigest = DriverBackup.Hash(originalCatalog);
        string signedDigest = DriverBackup.Hash(signed);
        if (originalDigest != inventory["u0206916.cat"] || (originalDigest == signedDigest) != DeviceProfile.IsNative(profile))
            throw new InvalidDataException("FINESSE_CATALOG_PREFLIGHT_IDENTITY_MISMATCH");
        string publisher = RequireOfficial(originalCatalog, inventory["u0206916.cat"]);
        const int originalPolicy = 0;
        var result = new CatalogPreflight {
            OriginalDriverPolicy = AmdExtraction.WindowsSignatureStatus(originalCatalog, true),
            LocalAuthenticodePolicy = AmdExtraction.WindowsSignatureStatus(signed),
            LocalDriverPolicy = AmdExtraction.WindowsSignatureStatus(signed, true)
        };
        var evidence = new XElement("FinesseCatalogPreflight",
            new XAttribute("createdUtc", DateTimeOffset.UtcNow.ToString("O")),
            new XElement("OriginalCatalog", new XAttribute("sha256", originalDigest),
                new XAttribute("publisher", publisher), new XAttribute("authenticode", Status(originalPolicy)),
                new XAttribute("driverPolicy", Status(result.OriginalDriverPolicy))),
            new XElement("PreviewCatalog", new XAttribute("sha256", signedDigest),
                new XAttribute("authenticode", Status(result.LocalAuthenticodePolicy)),
                new XAttribute("driverPolicy", Status(result.LocalDriverPolicy))),
            new XElement("DriverStoreRegistration", "Not measured by this preview"));
        IntPtr amd = OpenCatalog(originalCatalog);
        try
        {
            IntPtr local = OpenCatalog(signed);
            try
            {
                IntPtr admin = OpenCatalogAdmin();
                try
                {
                    int done = verified;
                    foreach (string name in GraphicsFiles)
                    {
                        string relative = "B026907/" + name;
                        string path = Path.Combine(candidate, "B026907", name);
                        DriverBackup.RequireOrdinaryPath(path);
                        using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            if (DriverBackup.Hash(path) != inventory[relative])
                                throw new InvalidDataException("FINESSE_CATALOG_GRAPHICS_FILE_CHANGED: " + relative);
                            string tag = CatalogTag(admin, file.SafeFileHandle);
                            bool inOriginal = CryptCATGetMemberInfo(amd, tag) != IntPtr.Zero;
                            bool inLocal = CryptCATGetMemberInfo(local, tag) != IntPtr.Zero;
                            if (inOriginal) result.OriginalMembers++;
                            if (inLocal) result.PreparedMembers++;
                            evidence.Add(new XElement("File", new XAttribute("path", relative),
                                new XAttribute("originalMember", inOriginal), new XAttribute("previewMember", inLocal)));
                        }
                        update(++done, total);
                    }
                }
                finally { CryptCATAdminReleaseContext(admin, 0); }
            }
            finally { CryptCATClose(local); }
        }
        finally { CryptCATClose(amd); }
        evidence.Add(new XElement("CandidatePayload", new XAttribute("profile", profile),
            new XAttribute("verifiedFiles", verified), new XAttribute("infSha256", expected["u0206916.inf"]),
            new XAttribute("setupInfOpened", true), new XAttribute("staging", "Not attempted")));
        evidence.Add(new XElement("SigningPrerequisites",
            new XAttribute("catalogChecksPassed", result.CatalogChecksPassed),
            new XAttribute("candidatePolicyPassed", result.CandidatePolicyPassed)));
        result.Report = Path.Combine(Path.GetDirectoryName(signed), "Finesse-CatalogPreflight.xml");
        using (var file = new FileStream(result.Report, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            evidence.Save(file);
        return result;
    }

    internal static string RequireOfficial(string originalCatalog, string pin)
    {
        if (DriverBackup.Hash(originalCatalog) != pin)
            throw new InvalidDataException("FINESSE_ORIGINAL_CATALOG_HASH_MISMATCH");
        int originalPolicy = AmdExtraction.WindowsSignatureStatus(originalCatalog);
        if (originalPolicy != 0) throw new InvalidDataException("FINESSE_ORIGINAL_CATALOG_AUTHENTICODE: " + Status(originalPolicy));
        string publisher;
        using (var signer = X509Certificate.CreateFromSignedFile(originalCatalog))
        using (var certificate = new X509Certificate2(signer))
            publisher = certificate.GetNameInfo(X509NameType.SimpleName, false);
        if (publisher != "Microsoft Windows Hardware Compatibility Publisher")
            throw new InvalidDataException("FINESSE_ORIGINAL_CATALOG_PUBLISHER: " + publisher);

        if (AmdExtraction.WindowsSignatureStatus(originalCatalog, true) != 0)
            throw new InvalidDataException("FINESSE_ORIGINAL_CATALOG_DRIVER_POLICY");
        return publisher;
    }

    internal static string Status(int status) { return "0x" + status.ToString("X8"); }

    internal static IntPtr OpenCatalogAdmin()
    {
        var policy = new Guid("F750E6C3-38EE-11D1-85E5-00C04FC295EE");
        IntPtr admin;
        if (!CryptCATAdminAcquireContext2(out admin, ref policy, "SHA256", IntPtr.Zero, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return admin;
    }

#if FINESSE_RELEASE || FINESSE_LOCAL
    internal static void RequireModifiedMembers(string path, string profile)
    {
        if (DeviceProfile.IsNative(profile)) throw new InvalidDataException("FINESSE_NATIVE_TEMPLATE_FORBIDDEN");
        IntPtr handle = OpenCatalog(path);
        try
        {
            var expected = AmdCandidate.ExpectedFiles(profile);
            foreach (string file in new[] { "u0206916.inf", "B026907/amdgcf.dat" })
                if (CryptCATGetMemberInfo(handle, expected[file]) == IntPtr.Zero)
                    throw new InvalidDataException("The signed catalog does not cover " + file + " for " + profile);
        }
        finally { CryptCATClose(handle); }
    }
#endif
    private static IntPtr OpenCatalog(string path)
    {
        IntPtr result = CryptCATOpen(path, 0, IntPtr.Zero, 0x200, 0);
        if (result == IntPtr.Zero || result == new IntPtr(-1))
            throw new Win32Exception(Marshal.GetLastWin32Error(), path);
        return result;
    }

    private static string CatalogTag(IntPtr admin, SafeFileHandle file)
    {
        return BitConverter.ToString(CatalogHash(admin, file)).Replace("-", "");
    }

    internal static byte[] CatalogHash(IntPtr admin, SafeFileHandle file)
    {
        int length = 0;
        if (!CryptCATAdminCalcHashFromFileHandle2(admin, file, ref length, null, 0) || length != 32)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var hash = new byte[length];
        if (!CryptCATAdminCalcHashFromFileHandle2(admin, file, ref length, hash, 0) || length != hash.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return hash;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr SetupOpenInfFileW(string path, string infClass, uint infStyle, out int errorLine);
    [DllImport("setupapi.dll", ExactSpelling = true)]
    private static extern void SetupCloseInfFile(IntPtr inf);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CryptCATOpen(string path, uint flags, IntPtr provider, uint version, uint encoding);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern bool CryptCATClose(IntPtr catalog);
    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CryptCATGetMemberInfo(IntPtr catalog, string reference);
    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CryptCATAdminAcquireContext2(out IntPtr admin, ref Guid subsystem, string algorithm, IntPtr policy, uint flags);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    internal static extern bool CryptCATAdminReleaseContext(IntPtr admin, uint flags);
    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin, SafeFileHandle file, ref int length, [Out] byte[] hash, uint flags);
}
