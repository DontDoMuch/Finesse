using System;
using System.Collections.Generic;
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
    internal const string PreviousSettings = "{9E860308-0949-4D1D-BABD-980EEC7CE8CD}";
    internal const string PreviousDvr = "{950E3302-BBCC-4AFE-9834-6AF9B8C8BBE2}";
    private static readonly string[] UpgradeCodes = {
        "{A837E2B7-5BA6-4286-BC21-A002FCDD9A85}", "{C3B77F8F-F1FB-4CB6-8098-5AC21D8C5F36}"
    };
    internal static readonly string[] ComponentNames = { "AMD Settings", "AMD DVR" };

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
            if (DeviceProbe.HasComponent(component)) continue;
            foreach (string product in RelatedProducts(component))
                yield return CheckComponent(component, product, DeviceProbe.MsiVersion(product));
        }
    }

    internal static IEnumerable<string> RelatedProducts(int component)
    {
        for (uint index = 0; ; index++)
        {
            var code = new StringBuilder(39);
            uint status = MsiEnumRelatedProducts(UpgradeCodes[component], 0, index, code);
            if (status == 259) yield break;
            if (status != 0) throw new InvalidOperationException("Windows Installer could not verify " +
                ComponentNames[component] + " registrations (" + status + ").");
            yield return code.ToString();
        }
    }

    internal static Conflict CheckComponent(int component, string product, string version)
    {
        product = product.ToUpperInvariant();
        if (product == DeviceProbe.Products[component] && version == DeviceProbe.Versions[component]) return null;
        if (component == 1 && product == PreviousDvr && version == "26.20.26313.2245") return null;
        return new Conflict(ComponentNames[component], product, version,
            component == 0 && product == PreviousSettings && version == "2026.1109.2249.2112");
    }

    // Stored (uncompressed) NSIS entries. Only valid for the pinned 26.11.2 container.
    private const string Container = "B026806/ccc2_install.exe";
    private static readonly int[] Offsets = { 71596656, 24322900 };
    private static readonly int[] Sizes = { 155627520, 47271936 };

    internal static readonly string[] Files = {
        @"CN\cnext\cnext64\ccc-next64.msi", @"CN\amddvr\amddvr64\amddvr64.msi"
    };
    internal static readonly string[] Hashes = {
        "56349B7C4BEB862A11A75255A90FE0E177DC9430D00549A0334547B6057A879E",
        "16D7E770DF78C7B3DC0B24EAFE1BD113BD6F00F15A335A7A53784FEE58CE4413"
    };

    internal static string Payload()
    {
        return Path.Combine(DriverBackup.FinesseRoot(), "Preparation", "Adrenalin-26.11.2");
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
                throw new InvalidDataException("The AMD Software package does not match 26.11.2.");
            for (int i = 0; i < Files.Length; i++)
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

    private static string RestartFile()
    {
        return FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports", "AdrenalinRestart.txt"));
    }

    internal static bool RestartPending()
    {
        string path = RestartFile();
        return AdrenalinRollback.UpgradeRestartPending() ||
            (File.Exists(path) && File.ReadAllText(path) == ActivationPreview.BootTime());
    }

    internal static int Install(string publishedInf, string instance, string upgradeRecovery)
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        var before = DeviceProbe.Read();
        if (!Matches(before, publishedInf, instance) || !before.ComponentsReady) return 13;
        if (RestartPending()) return 3010;
        if (before.AdrenalinVerified) return 0;
        string folder = Path.Combine(DriverBackup.FinesseRoot(), "Reports", "Adrenalin-" + Guid.NewGuid().ToString("N"));
        DriverBackup.RequireOrdinaryPath(folder);
        Directory.CreateDirectory(folder);
        var receipt = new XElement("AdrenalinInstallation", new XAttribute("driverInf", publishedInf));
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
            bool verified = Matches(after, publishedInf, instance) && after.ComponentsReady && after.AdrenalinVerified;
            receipt.Add(new XElement("Verified", verified), new XElement("RestartRequested", false));
            return verified ? 0 : 13;
        }
        catch (Exception ex)
        {
            receipt.Add(new XElement("Error", ex.Message));
            throw;
        }
        finally { ActivationPreview.SaveReceipt(receipt, Path.Combine(folder, "InstallResult.xml")); }
    }

    internal static int InstallComponents(Func<int, bool> installed, Func<int, int> install, XElement receipt)
    {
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
            int result = RunMsi("/i \"" + path + "\"", i, log);
            receipt.Add(new XElement("Installer", new XAttribute("file", Files[i]), new XAttribute("exitCode", result)));
            return result;
        }
    }

    internal static int RunMsi(string operation, int component, string log)
    {
        string args = operation + " /qn /norestart REBOOT=ReallySuppress MSIFASTINSTALL=3" +
            (component == 1 ? " LAUNCHED_FROM_CIM=1" : "") + " /L*v \"" + log + "\"";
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
