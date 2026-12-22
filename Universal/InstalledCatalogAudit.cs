using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml.Linq;

internal sealed class InstalledCatalogAudit
{
    internal string Report, PublishedInf;
    internal int OriginalMembers, ActiveMembers, ActiveCatalogPolicy;
    internal bool NativeAmd, BridgeCatalogMatches, BridgeCatalogInSeparatePackage;

    internal static InstalledCatalogAudit Check(DeviceSnapshot expected, Action<int, int> progress)
    {
        DeviceSnapshot current = DeviceProbe.Read();
        if (current.Matches != 1 || !DeviceRules.DriverMatches(current.Driver) ||
            current.InstanceId != expected.InstanceId || String.IsNullOrWhiteSpace(current.PublishedInf) ||
            !System.Text.RegularExpressions.Regex.IsMatch(current.PublishedInf, @"\Aoem[0-9]+\.inf\z",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            throw new InvalidDataException("FINESSE_AUDIT_TARGET_DRIVER_NOT_ACTIVE");

        var inventory = AmdExtraction.Inventory();
        var prepared = AmdCandidate.ExpectedFiles(current.Profile);
        const string mainCatalog = "u0206916.cat";
        const string bridgeCatalog = "amdpcibridge/amdpcibridgeextension.cat";
        string inf = DriverBackup.ResolveDriverStoreInf(current.PublishedInf);
        string driverStore = Path.GetDirectoryName(inf);
        string catalog = Path.Combine(driverStore, mainCatalog);
        string bridge = Path.Combine(driverStore, bridgeCatalog.Replace('/', '\\'));
        DriverBackup.RequireOrdinaryPath(catalog);
        DriverBackup.RequireOrdinaryPath(bridge);
        string infHash = DriverBackup.Hash(inf);
        string publishedPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", current.PublishedInf);
        if (infHash != prepared["u0206916.inf"] || DriverBackup.Hash(publishedPath) != infHash)
            throw new InvalidDataException("FINESSE_AUDIT_ACTIVE_INF_DOES_NOT_MATCH_PROFILE");
        string activeSha = DriverBackup.Hash(catalog);
        string originalSha = inventory[mainCatalog];
        bool native = DeviceProfile.IsNative(current.Profile);
        string bridgeSha = File.Exists(bridge) ? DriverBackup.Hash(bridge) : null;
        string separateBridge = bridgeSha == prepared[bridgeCatalog] ? null :
            FindMatchingBridge(Path.GetDirectoryName(driverStore), prepared[bridgeCatalog]);
        var result = new InstalledCatalogAudit {
            PublishedInf = current.PublishedInf, ActiveCatalogPolicy = AmdExtraction.WindowsSignatureStatus(catalog),
            BridgeCatalogMatches = bridgeSha == prepared[bridgeCatalog] || separateBridge != null,
            BridgeCatalogInSeparatePackage = separateBridge != null
        };
        var receipt = new XElement("FinesseInstalledCatalogAudit", new XAttribute("nativeAmd", native), new XAttribute("createdUtc", DateTimeOffset.UtcNow.ToString("O")),
            new XAttribute("executableSha256", DriverBackup.Hash(typeof(InstalledCatalogAudit).Assembly.Location)),
            new XAttribute("device", current.InstanceId), new XAttribute("publishedInf", current.PublishedInf),
            new XAttribute("driverVersion", current.Driver), new XAttribute("problemCode", current.ProblemCode.ToString()),
            new XElement("ActiveInf", new XAttribute("sha256", infHash)),
            new XElement("OriginalCatalog", new XAttribute("sha256", originalSha)),
            new XElement("DriverStoreCatalog", new XAttribute("sha256", activeSha),
                new XAttribute("authenticode", CatalogPreflight.Status(result.ActiveCatalogPolicy))),
            new XElement("BridgeCatalog", new XAttribute("matchesCandidate", result.BridgeCatalogMatches),
                new XAttribute("expectedSha256", prepared[bridgeCatalog]), new XAttribute("displayPackageSha256", bridgeSha ?? ""),
                new XAttribute("matchingSeparateCatalog", separateBridge ?? "")));
        result.Measure(driverStore, originalSha, activeSha, receipt, progress, native);
        DeviceSnapshot after = DeviceProbe.Read();
        if (after.InstanceId != current.InstanceId || after.PublishedInf != current.PublishedInf ||
            after.Driver != current.Driver || after.ProblemCode != current.ProblemCode)
            throw new InvalidDataException("FINESSE_AUDIT_ACTIVE_DRIVER_CHANGED");
        string reports = Path.Combine(DriverBackup.FinesseRoot(), "Reports");
        DriverBackup.RequireOrdinaryPath(reports);
        Directory.CreateDirectory(reports);
        result.Report = Path.Combine(reports, "Finesse-InstalledCatalogAudit-" + Guid.NewGuid().ToString("N") + ".xml");
        using (var stream = new FileStream(result.Report, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            receipt.Save(stream);
        return result;
    }

    internal bool Complete
    {
        get { return ActiveCatalogPolicy == 0 && ActiveMembers == CatalogPreflight.GraphicsFiles.Length &&
                     OriginalMembers == CatalogPreflight.GraphicsFiles.Length; }
    }

    internal bool CanRegisterOriginal
    {
        get { return !NativeAmd && ActiveCatalogPolicy == 0 && ActiveMembers == CatalogPreflight.GraphicsFiles.Length &&
                     OriginalMembers >= 0 && OriginalMembers < CatalogPreflight.GraphicsFiles.Length; }
    }

    internal void Measure(string driverStore, string originalSha, string activeSha, XElement receipt, Action<int,int> progress, bool native = false)
    {
        OriginalMembers = ActiveMembers = 0;
        var inventory = AmdExtraction.Inventory();
        string catalog = Path.Combine(driverStore, "u0206916.cat");
        DriverBackup.RequireOrdinaryPath(catalog);
        NativeAmd = native;
        if (native) CatalogPreflight.RequireOfficial(catalog, inventory["u0206916.cat"]);
        if (DriverBackup.Hash(catalog) != activeSha || (activeSha == originalSha) != native)
            throw new InvalidDataException("FINESSE_ACTIVE_CATALOG_CHANGED");
        ActiveCatalogPolicy = AmdExtraction.WindowsSignatureStatus(catalog);
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IntPtr admin = CatalogPreflight.OpenCatalogAdmin();
        try
        {
            int done = 0;
            progress(0, CatalogPreflight.GraphicsFiles.Length);
            foreach (string name in CatalogPreflight.GraphicsFiles)
            {
                string relative = "B026907/" + name;
                string member = Path.Combine(driverStore, "B026907", name);
                DriverBackup.RequireOrdinaryPath(member);
                using (var stream = File.Open(member, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (DriverBackup.Hash(member) != inventory[relative])
                        throw new InvalidDataException("FINESSE_INSTALLED_GRAPHICS_FILE_CHANGED: " + relative);
                    byte[] tag = CatalogPreflight.CatalogHash(admin, stream.SafeFileHandle);
                    var registered = RegisteredDigests(admin, tag, known);
                    bool original = registered.Contains(originalSha), active = registered.Contains(activeSha);
                    if (original) OriginalMembers++;
                    if (active) ActiveMembers++;
                    receipt.Add(new XElement("File", new XAttribute("path", relative), new XAttribute("originalRegistered", original),
                        new XAttribute("activeRegistered", active), new XAttribute("catalogsFound", registered.Count)));
                }
                progress(++done, CatalogPreflight.GraphicsFiles.Length);
            }
        }
        finally { CatalogPreflight.CryptCATAdminReleaseContext(admin, 0); }
    }

    private static string FindMatchingBridge(string repository, string expectedHash)
    {
        DriverBackup.RequireOrdinaryPath(repository);
        foreach (string directory in Directory.EnumerateDirectories(repository, "amdpcibridgeextension.inf_amd64_*"))
        {
            string catalog = Path.Combine(directory, "amdpcibridgeextension.cat");
            DriverBackup.RequireOrdinaryPath(catalog);
            if (File.Exists(catalog) && DriverBackup.Hash(catalog) == expectedHash) return catalog;
        }
        return null;
    }

    private static HashSet<string> RegisteredDigests(IntPtr admin, byte[] hash, IDictionary<string, string> known)
    {
        var digests = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IntPtr current = IntPtr.Zero;
        try
        {
            while ((current = CryptCATAdminEnumCatalogFromHash(admin, hash, hash.Length, 0, ref current)) != IntPtr.Zero)
            {
                var info = new CatalogInfo { Size = Marshal.SizeOf(typeof(CatalogInfo)) };
                if (!CryptCATCatalogInfoFromContext(current, ref info, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!seen.Add(info.File) || seen.Count > 256)
                    throw new InvalidDataException("FINESSE_REGISTERED_CATALOG_LIST_INVALID");
                string digest;
                if (!known.TryGetValue(info.File, out digest))
                {
                    DriverBackup.RequireOrdinaryPath(info.File);
                    digest = DriverBackup.Hash(info.File);
                    known.Add(info.File, digest);
                }
                digests.Add(digest);
            }
        }
        finally
        {
            if (current != IntPtr.Zero) CryptCATAdminReleaseCatalogContext(admin, current, 0);
        }
        return digests;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CatalogInfo
    {
        internal int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string File;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr admin, byte[] hash, int length, uint flags, ref IntPtr previous);
    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool CryptCATCatalogInfoFromContext(IntPtr catalog, ref CatalogInfo info, uint flags);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern bool CryptCATAdminReleaseCatalogContext(IntPtr admin, IntPtr catalog, uint flags);
}
