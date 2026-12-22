#if FINESSE_LOCAL
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;

// Only the exact original Microsoft-signed catalog is eligible. Never import a
// certificate, replace the staged catalog, or accept a source path from a worker argument.
internal static class OriginalCatalog
{
    internal const string Contract = "Finesse.DualCatalog.v1";
    internal static void Ensure(Func<InstalledCatalogAudit> read, Action register)
    {
        var before = read();
        if (before.Complete) return;
        if (!before.CanRegisterOriginal) throw new InvalidDataException("FINESSE_ACTIVE_CATALOG_INCOMPLETE");
        register();
        if (!read().Complete) throw new InvalidDataException("FINESSE_CATALOG_REGISTRATION_INCOMPLETE");
    }

    internal static void VerifyOrRegister(ActivationPreview plan, XElement receipt)
    {
        if (!LocalRelease.MatchesStage(plan)) throw new InvalidDataException("FINESSE_CATALOG_STAGE_MISMATCH");
        string root = Path.GetDirectoryName(plan.StoreInf);
        string original = AmdExtraction.Inventory()["u0206916.cat"];
        var audit = new XElement("CatalogRegistration", new XAttribute("contract", DeviceProfile.IsNative(plan.Profile) ? "Finesse.NativeCatalog.v1" : Contract),
            new XAttribute("originalSha256", original), new XAttribute("activeSha256", plan.CatalogHash));
        receipt.Add(audit);
        Ensure(() => {
            var result = new InstalledCatalogAudit();
            var sample = new XElement("Lookup");
            audit.Add(sample);
            result.Measure(root, original, plan.CatalogHash, sample, (done,total) => {}, DeviceProfile.IsNative(plan.Profile));
            sample.Add(new XAttribute("originalCount", result.OriginalMembers),
                new XAttribute("activeCount", result.ActiveMembers));
            return result;
        }, () => {
            string prep = FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Preparation"));
            DriverBackup.RequireOrdinaryPath(prep);
            foreach (string dir in Directory.GetDirectories(prep, "Original-" + ReleaseVersion.Current + "-*")
                .OrderByDescending(Directory.GetLastWriteTimeUtc))
            {
                string file = Path.Combine(dir, @"Extracted\Packages\Drivers\Display\WT6A_INF\u0206916.cat");
                if (!File.Exists(file)) continue;
                DriverBackup.RequireOrdinaryPath(file);
                using (var guard = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (DriverBackup.Hash(file) != original) continue;
                    CatalogPreflight.RequireOfficial(file, original);
                    Add(file);
                    audit.Add(new XElement("RegisteredOriginal", true));
                    return;
                }
            }
            throw new InvalidDataException("FINESSE_VERIFIED_AMD_CATALOG_NOT_FOUND");
        });
        audit.Add(new XElement("Verified", true));
    }

    internal static int Repair()
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        string report = FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports",
            "Finesse-CatalogRepair-" + Guid.NewGuid().ToString("N") + ".xml"));
        var receipt = new XElement("CatalogRepair", new XAttribute("utc", DateTimeOffset.UtcNow.ToString("O")));
        try
        {
            var device = DeviceProbe.Read();
            var plan = ActivationPreview.Find(device);
            if (plan == null || !plan.IsActive(device)) throw new InvalidDataException("FINESSE_ACTIVE_STAGE_REQUIRED");
            receipt.Add(new XAttribute("publishedInf", plan.PublishedInf));
            VerifyOrRegister(plan, receipt);
            return plan.IsActive(DeviceProbe.Read()) ? 0 : 13;
        }
        catch (Exception ex) { receipt.Add(new XElement("Error", ex.Message)); return 1; }
        finally { ActivationPreview.SaveReceipt(receipt, report); }
    }

    private static void Add(string path)
    {
        IntPtr admin = CatalogPreflight.OpenCatalogAdmin();
        try
        {
            // A Windows-generated unique name avoids overwriting any existing catalog.
            IntPtr added = CryptCATAdminAddCatalog(admin, path, null, 0);
            if (added == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!CryptCATAdminReleaseCatalogContext(admin, added, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { CatalogPreflight.CryptCATAdminReleaseContext(admin, 0); }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CryptCATAdminAddCatalog(IntPtr admin, string path, string name, uint flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool CryptCATAdminReleaseCatalogContext(IntPtr admin, IntPtr catalog, uint flags);
}
#endif
