using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

internal static class AdrenalinPreview
{
    internal const int ComponentConflict = 60001;
    internal const int SettingsRestart = 60002;
    internal const int DriverRestart = 60003;
    internal const string PreviousSettings = "{E3BB2460-DEAA-497C-AE8F-C32498867CB7}";
    internal const string PreviousDvr = "{25CDAD6A-C18B-4BA7-9380-1FCD366B8497}";
    private static readonly string[] UpgradeCodes = {
        "{A837E2B7-5BA6-4286-BC21-A002FCDD9A85}", "{C3B77F8F-F1FB-4CB6-8098-5AC21D8C5F36}", InstallManager.Family
    };
    internal static readonly string[] ComponentNames = { "AMD Settings", "AMD DVR", InstallManager.Name };

    internal sealed class Conflict
    {
        internal readonly string Component, Product, Version;
        internal readonly bool KnownSettings;

        internal Conflict(string component, string product, string version, bool knownSettings)
        {
            Component = component;
            Product = product;
            Version = version;
            KnownSettings = knownSettings;
        }
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint index, StringBuilder product);

    internal static Conflict FindConflict()
    {
        return PreferredConflict(RegisteredConflicts());
    }

    internal static Conflict PreferredConflict(IEnumerable<Conflict> conflicts)
    {
        Conflict known = null;
        foreach (var conflict in conflicts)
        {
            if (conflict == null) continue;
            if (!conflict.KnownSettings) return conflict;
            known = conflict;
        }
        return known;
    }

    private static IEnumerable<Conflict> RegisteredConflicts()
    {
        for (int component = 0; component < UpgradeCodes.Length; component++)
        {
            if (component == InstallManager.Index)
            {
                InstallManager.Inspect(InstallManager.Version);
                continue;
            }
            var target = DeviceProbe.InspectMsi(DeviceProbe.Products[component], DeviceProbe.Versions[component]);
            if (target.RequireReadable(ComponentNames[component])) continue;
            var products = new List<string>(RelatedProducts(component));
            RequireConsistentRegistration(target, DeviceProbe.Products[component], products);
            foreach (string product in products)
            {
                string version = DeviceProbe.MsiVersion(product);
                var conflict = CheckComponent(component, product, version);
                // The target AMD DVR MSI handles older products within its own UpgradeCode.
                // Never pass the predecessor's product code to msiexec or use it for rollback.
                if (conflict != null && CanUpgradeLegacyDvr(component, products.Count, product, version,
                    DeviceProbe.IsMsiInstalled, DeviceProbe.MsiProperty)) continue;
                yield return conflict;
            }
        }
    }

    internal static void RequireConsistentRegistration(MsiCheck check, string product, IEnumerable<string> related)
    {
        check.RequireReadable(product);
        bool listed = related.Any(id => String.Equals(id, product, StringComparison.OrdinalIgnoreCase));
        if (listed != (check.State != MsiState.Missing)) throw new MsiReadException(product);
    }

    // Only called for products enumerated under the pinned UpgradeCode above.
    internal static bool CanUpgradeLegacyDvr(int component, int count, string product, string version,
        Func<string, string, bool> installed, Func<string, string, string> property)
    {
        Guid id;
        return component == 1 && count == 1 && version == "26.20.26288.1800" &&
            Guid.TryParseExact(product, "B", out id) && id != Guid.Empty &&
            !String.Equals(product, DeviceProbe.Products[1], StringComparison.OrdinalIgnoreCase) &&
            !String.Equals(product, PreviousDvr, StringComparison.OrdinalIgnoreCase) &&
            installed(product, version) && property(product, "InstalledProductName") == "AMD DVR" &&
            property(product, "Publisher") == "Advanced Micro Devices, Inc." &&
            property(product, "Language") == "1033" && property(product, "AssignmentType") == "1" &&
            String.Equals(property(product, "PackageName"), "amddvr64.msi", StringComparison.OrdinalIgnoreCase);
    }

    internal static IEnumerable<string> RelatedProducts(int component)
    {
        for (uint index = 0; ; index++)
        {
            var code = new StringBuilder(39);
            uint status = MsiEnumRelatedProducts(UpgradeCodes[component], 0, index, code);
            if (status == 259) yield break;
            if (status != 0) throw new MsiReadException(ComponentNames[component] + " (" + status + ")");
            yield return code.ToString();
        }
    }

    internal static Conflict CheckComponent(int component, string product, string version)
    {
        product = product.ToUpperInvariant();
        if (product == DeviceProbe.Products[component] && version == DeviceProbe.Versions[component]) return null;
        if (component == 1 && product == PreviousDvr && version == "26.20.26320.1325") return null;
        return new Conflict(ComponentNames[component], product, version,
            component == 0 && product == PreviousSettings && version == "2026.1116.1328.2112");
    }

    // Stored (uncompressed) NSIS entries. Only valid for the pinned 26.12.1 container.
    private const string Container = "B026907/ccc2_install.exe";
    private static readonly int[] Offsets = { 71600762, 24322929 };
    private static readonly int[] Sizes = { 155631616, 47276032 };

    internal static readonly string[] Files = {
        @"CN\cnext\cnext64\ccc-next64.msi", @"CN\amddvr\amddvr64\amddvr64.msi", InstallManager.FileName
    };
    internal static readonly string[] Hashes = {
        "545AF0D8C02F9D41ACAE4937B01E2E7B995F876D60ED41DAFACBC31C926FB7C3",
        "2D0E986445E1B1546D9A304124954D7E86160A51770FC72A7FDEF8F787D426F6", InstallManager.Digest
    };

    internal static string Payload()
    {
        return Path.Combine(DriverBackup.FinesseRoot(), "Preparation", "Adrenalin-26.12.1");
    }

    internal static void Prepare(string display, string destination, Action<string> status)
    {
        string source = Path.Combine(display, Container.Replace('/', '\\'));
        FinesseRuntime.WorkspacePath(source);
        destination = FinesseRuntime.WorkspacePath(destination);
        status("Checking the AMD Software package");
        using (var stream = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (DriverBackup.Hash(source) != AmdExtraction.Inventory()[Container])
                throw new InvalidDataException("The AMD Software package does not match 26.12.1.");
            status(InstallManager.Name);
            InstallManager.Prepare(Path.Combine(display, InstallManager.RelativePath(DeviceRules.Target)),
                Path.Combine(destination, InstallManager.FileName), InstallManager.Digest);
            for (int i = 0; i < Offsets.Length; i++)
            {
                status(i == 0 ? "Preparing and verifying AMD Settings" : "Preparing and verifying AMD DVR");
                PrepareEmbeddedMsi(stream, Path.Combine(destination, Files[i]), Offsets[i], Sizes[i], Hashes[i]);
            }
        }
    }

    internal static void PrepareEmbeddedMsi(Stream stream, string path, int offset, int size, string hash)
    {
        FinesseRuntime.WorkspacePath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (File.Exists(path) && DriverBackup.Hash(path) == hash && AmdExtraction.WindowsSignatureStatus(path) == 0) return;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".msi";
        try
        {
            stream.Position = offset;
            using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[1024 * 1024];
                for (int left = size; left > 0;)
                {
                    int count = stream.Read(buffer, 0, Math.Min(left, buffer.Length));
                    if (count == 0) throw new EndOfStreamException();
                    output.Write(buffer, 0, count);
                    left -= count;
                }
            }
            if (DriverBackup.Hash(temp) != hash || AmdExtraction.WindowsSignatureStatus(temp) != 0)
                throw new InvalidDataException("AMD installer verification failed for " + Path.GetFileName(path));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static bool Available()
    {
        for (int i = 0; i < Files.Length; i++)
        {
            if (DeviceProbe.HasComponent(i)) continue;
            string path = Path.Combine(Payload(), Files[i]);
            DriverBackup.RequireOrdinaryPath(path);
            if (!File.Exists(path) || DriverBackup.Hash(path) != Hashes[i] ||
                AmdExtraction.WindowsSignatureStatus(path) != 0) return false;
        }
        return true;
    }

    internal static string RestartFile()
    {
        return FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports", "AdrenalinRestart.txt"));
    }

    internal static bool RestartPending()
    {
        string path = RestartFile();
        return AdrenalinRollback.UpgradeRestartPending() ||
            (File.Exists(path) && File.ReadAllText(path) == ActivationPreview.BootTime());
    }

    internal static bool CanUpdate(DeviceSnapshot d, string inf, string instance)
    {
        return d != null && !String.IsNullOrWhiteSpace(inf) && Matches(d,inf,instance) && !d.NeedsProfileUpdate && d.ComponentsReady &&
            d.AdrenalinVerified && d.MsiIssue == null && d.SupportedHandheld;
    }

    // Updates never stage the graphics driver or reinstall core MSIs.
    internal static int UpdateExisting(string inf,string instance)
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        var d = DeviceProbe.Read();
        if (!CanUpdate(d,inf,instance)) return 13;
        var plan=ActivationPreview.Find(d);
        if (plan == null && DeviceProfile.IsNative(d.Profile)) return 13;
        if (plan != null ? plan.RestartPending() : DeviceProbe.ComponentRestartPending()) return DriverRestart;
        if (RestartPending()) return 3010;
        if (AdrenalinRollback.PendingProfiles()!=null || AdrenalinRollback.UpgradeNeedsResume()) return 13;
        var receipt=new XElement("HandheldUpdate",new XAttribute("driverInf",inf));
        string path=Path.Combine(DriverBackup.FinesseRoot(),"Reports","Update-"+Guid.NewGuid().ToString("N"));
        DriverBackup.RequireOrdinaryPath(path);
        Directory.CreateDirectory(path);
        try
        {
            int result=AdrenalinRollback.FinishHandheldSetup(0,true,instance,inf,receipt);
            receipt.Add(new XElement("Result",result));
            return result;
        }
        finally { ActivationPreview.SaveReceipt(receipt,Path.Combine(path,"InstallResult.xml")); }
    }

    internal static int FinishExtras(string inf,string instance)
    {
        var active=DeviceProbe.Read();
        if(!CanUpdate(active,inf,instance))return GoMetrics.Failed;
        if(GoMetrics.Current(active))return 0;
        int code=GoMetrics.Complete(0,true,true,()=>GoMetrics.Run(inf,instance));
        if (code==3010) File.WriteAllText(RestartFile(),ActivationPreview.BootTime());
        if (code!=0) return code;
        active=DeviceProbe.Read();
        return CanUpdate(active,inf,instance) && GoMetrics.Current(active) ? 0 : GoMetrics.Failed;
    }

    internal static int Install(string publishedInf, string instance, string upgradeRecovery)
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        var before = DeviceProbe.Read();
        if (!Matches(before, publishedInf, instance)) return 13;
        var plan = ActivationPreview.Find(before);
        if (plan == null && DeviceProfile.IsNative(before.Profile)) return 13;
        if (plan != null ? plan.RestartPending() : DeviceProbe.ComponentRestartPending()) return DriverRestart;
        if (RestartPending()) return 3010;
        if (!before.ComponentsReady) return 13;
        if (before.MsiIssue != null) return MsiReadException.ExitCode;
        if (before.AdrenalinVerified) return UpdateExisting(publishedInf,instance);
        string folder = Path.Combine(DriverBackup.FinesseRoot(), "Reports", "Adrenalin-" + Guid.NewGuid().ToString("N"));
        DriverBackup.RequireOrdinaryPath(folder);
        Directory.CreateDirectory(folder);
        var receipt = new XElement("AdrenalinInstallation", new XAttribute("driverInf", publishedInf),
            new XAttribute("submittedUtc", DateTimeOffset.UtcNow.ToString("O")));
        try
        {
            var conflict = FindConflict();
            if (RecordConflict(receipt, conflict, upgradeRecovery != null)) return ComponentConflict;
            if (upgradeRecovery == null && AdrenalinRollback.UpgradeNeedsResume()) return ComponentConflict;
            if (!Available())
            {
                receipt.Add(new XElement("Error", "A required AMD installer is missing or failed verification."));
                return 13;
            }
            int result = InstallComponents(DeviceProbe.HasComponent,
                i => InstallComponent(i, folder, receipt, upgradeRecovery), receipt);
            if (result == SettingsRestart || result == 3010)
            {
                receipt.Add(new XElement("RestartRequested", true));
                if (result == 3010) File.WriteAllText(RestartFile(), ActivationPreview.BootTime());
                return 3010;
            }
            if (result != 0) return result;
            var after = DeviceProbe.Read();
            if (after.MsiIssue != null) throw new MsiReadException(after.MsiIssue);
            bool verified = Matches(after, publishedInf, instance) && after.ComponentsReady && after.AdrenalinVerified;
            receipt.Add(new XElement("Verified", verified), new XElement("RestartRequested", false));
            if (!verified) return 13;
            if (!CanUpdate(after,publishedInf,instance)) return 13;
            int status=AdrenalinRollback.FinishHandheldSetup(0,true,instance,publishedInf,receipt);
            receipt.Add(new XElement("Result",status));
            if(status==3010)receipt.SetElementValue("RestartRequested",true);
            return status;
        }
        catch (Exception ex)
        {
            receipt.Add(new XElement("Error", ex.Message));
            throw;
        }
        finally
        {
            receipt.SetAttributeValue("completedUtc", DateTimeOffset.UtcNow.ToString("O"));
            ActivationPreview.SaveReceipt(receipt, Path.Combine(folder, "InstallResult.xml"));
        }
    }

    internal static int InstallComponents(Func<int, bool> installed, Func<int, int> install, XElement receipt)
    {
        // Check all registrations before the first change, then recheck at each step.
        for (int i = 0; i < Files.Length; i++) installed(i);
        for (int i = 0; i < Files.Length; i++)
        {
            if (installed(i))
            {
                receipt.Add(new XElement("AlreadyInstalled", new XAttribute("product", DeviceProbe.Products[i]),
                    new XAttribute("version", DeviceProbe.Versions[i])));
                continue;
            }
            int result = install(i);
            if (result != 0 || !installed(i))
            {
                receipt.Add(new XElement("StoppedAt", new XAttribute("component", ComponentNames[i]),
                    new XAttribute("result", result == 0 ? 13 : result)));
                return result == 0 ? 13 : result;
            }
        }
        return 0;
    }

    private static int InstallComponent(int i, string folder, XElement receipt, string upgradeRecovery)
    {
        string path = Path.Combine(Payload(), Files[i]);
        DriverBackup.RequireOrdinaryPath(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (DriverBackup.Hash(path) != Hashes[i] || AmdExtraction.WindowsSignatureStatus(path) != 0)
                return 13;
            var conflict = FindConflict();
            if (RecordConflict(receipt, conflict, i == 0 && upgradeRecovery != null)) return ComponentConflict;
            if (DeviceProbe.HasComponent(i)) return 0;
            string log = Path.Combine(folder, Path.GetFileName(path) + ".log");
            if (i == 0 && upgradeRecovery != null)
                return AdrenalinRollback.UpgradeSettings(upgradeRecovery, path, folder, receipt, conflict != null);
            string reinstall = i == InstallManager.Index && InstallManager.Inspect(InstallManager.Version) == 'R'
                ? " REINSTALL=ALL REINSTALLMODE=amus" : "";
            int result = RunMsi("/i \"" + path + "\"" + reinstall, i, log);
            receipt.Add(new XElement("Installer", new XAttribute("file", Files[i]), new XAttribute("exitCode", result)));
            return result;
        }
    }

    internal static int RunMsi(string operation, int component, string log)
    {
        string args = operation + " /qn /norestart REBOOT=ReallySuppress MSIFASTINSTALL=3" +
            (component == 1 || component == InstallManager.Index ? " LAUNCHED_FROM_CIM=1" : "") + " /L*v \"" + log + "\"";
        using (var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), args) {
            UseShellExecute = false, CreateNoWindow = true
        }))
        {
            if (process == null) throw new IOException("Windows Installer did not start.");
            process.WaitForExit();
            return process.ExitCode;
        }
    }

    private static bool RecordConflict(XElement receipt, Conflict conflict, bool approvedReplacement)
    {
        if (conflict == null || (approvedReplacement && conflict.KnownSettings)) return false;
        receipt.Add(new XElement("BlockedComponent", new XAttribute("name", conflict.Component),
            new XAttribute("product", conflict.Product), new XAttribute("version", conflict.Version ?? ""),
            new XAttribute("knownSettingsConflict", conflict.KnownSettings)));
        return true;
    }

    private static bool Matches(DeviceSnapshot device, string inf, string instance)
    {
        return device.WindowsSupported && device.Matches == 1 && device.InstanceId == instance &&
            device.PublishedInf == inf && device.ProblemCode == 0 && DeviceRules.DriverMatches(device.Driver);
    }
}
