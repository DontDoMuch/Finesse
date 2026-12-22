using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Xml.Linq;

internal static partial class DeviceProbe
{
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Child(out uint child, uint parent, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Sibling(out uint sibling, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_IDW(uint node, StringBuilder id, uint length, uint flags);

    private static readonly Dictionary<string, string> ComponentFiles =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "AMDOCL", "amdocl/amdocl.inf" }, { "AMDOGL", "amdogl/amdogl.inf" },
            { "AMDVLK", "amdvlk/amdvlk.inf" }, { "AMDWIN", "amdwin/amdwin-u0206916.inf" }
        };

    internal sealed class GraphicsChild
    {
        internal string Name, Instance, Inf, Version;
        internal bool Healthy, Repairable;
        internal bool Generic { get { return String.Equals(Inf, "c_swcomponent.inf", StringComparison.OrdinalIgnoreCase); } }
    }

    internal static string ComponentName(string instance)
    {
        const string prefix = @"SWD\DRIVERENUM\";
        if (!instance.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string name = instance.Substring(prefix.Length).Split('&')[0].ToUpperInvariant();
        return ComponentFiles.ContainsKey(name) ? name : null;
    }

    // Source identification only. Never use these legacy packages as install or rollback media.
    // 26.10.1 v5.0.1 Internal/V4-Unchanged-190.json and amd-26.11.1-components.sha256.
    private static readonly Dictionary<string, string> OctoberInf =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "AMDOCL", "9AECFFD8DDDEA99013317BF7BBFDE34D878989E39534C2EEAB23F9E9EC259B00" },
            { "AMDOGL", "698C316C33816CE419AA1AE4739FE53E8D47C264369FE5F805CDAE6ECF63F619" },
            { "AMDVLK", "EAD541CFA0330DC1528016D64BE1FDD256F2F78C29E88F36CD4512CD0AA9265A" },
            { "AMDWIN", "9B3D030C2C57B639C9C6675EBFA9589F9C065120B732AF80C19DC84E1EE4B768" }
        };
    private static readonly Dictionary<string, string> NovemberInf =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "AMDOCL", "3E54D77B5C7FACF1D6F8F8F182F3F17D0007C62F5E968DC7955FB51188C937A2" },
            { "AMDOGL", "23D943A0CE5ECDA294DDF4E0807C573909A9E878EE36854953270E45128E4438" },
            { "AMDVLK", "2139ABCDB085E1195BD4FDA47130A46E42D49C34F537704375A69AE03DD24125" },
            { "AMDWIN", "5C1515C43AEA51EEE13F22B27162D7AFFAFBC244613B0771B751CF072441F282" }
        };

    internal static bool LegacySource(GraphicsChild child, string target, Func<GraphicsChild, string> publishedHash)
    {
        if (target != DeviceRules.Target || !child.Healthy) return false;
        var pins = child.Version == "32.0.32015.7029" ? OctoberInf :
                   child.Version == "32.0.32015.16001" ? NovemberInf : null;
        string expected;
        return pins != null && pins.TryGetValue(child.Name, out expected) && publishedHash(child) == expected;
    }

    // Restrict selection to immediate children of this handheld's display adapter.
    internal static IEnumerable<GraphicsChild> GraphicsChildren(string instance)
    {
        uint parent, node;
        if (CM_Locate_DevNodeW(out parent, instance, 0) != 0 || CM_Get_Child(out node, parent, 0) != 0)
            yield break;
        do
        {
            var id = new StringBuilder(512);
            if (CM_Get_Device_IDW(node, id, 512, 0) != 0) continue;
            string name = ComponentName(id.ToString());
            if (name == null) continue;
            uint status, problem;
            yield return new GraphicsChild {
                Name = name, Instance = id.ToString(), Inf = DriverProperty(node, 5), Version = DriverProperty(node, 3),
                Healthy = CM_Get_DevNode_Status(out status, out problem, node, 0) == 0 && problem == 0
            };
        } while (CM_Get_Sibling(out node, node, 0) == 0);
    }

    internal static string[] InvalidComponents(IEnumerable<GraphicsChild> children, Func<GraphicsChild, bool> matches, string version = DeviceRules.Target)
    {
        var groups = children.ToLookup(c => c.Name, StringComparer.OrdinalIgnoreCase);
        return ComponentFiles.Keys.Where(name =>
        {
            var group = groups[name];
            if (group.Count() != 1) return true;
            var child = group.Single();
            return !child.Generic && !child.Repairable && (!child.Healthy || child.Version != version || !matches(child));
        }).ToArray();
    }

    private static string PublishedHash(GraphicsChild child)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(child.Inf ?? "", @"\Aoem[0-9]+\.inf\z",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return null;
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", child.Inf);
        return File.Exists(file) ? DriverBackup.Hash(file) : null;
    }

    private static string ComponentSource(string name, Dictionary<string, string> inventory, string version)
    {
        string file = ComponentFile(name, version);
        string catalog = Path.ChangeExtension(file, ".cat");
        string infRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        foreach (string path in Directory.EnumerateFiles(infRoot, "oem*.inf"))
        {
            if (DriverBackup.Hash(path) != inventory[file]) continue;
            string source = DriverBackup.ResolveDriverStoreInf(Path.GetFileName(path));
            string cat = Path.ChangeExtension(source, ".cat");
            DriverBackup.RequireOrdinaryPath(cat);
            if (DriverBackup.Hash(source) == inventory[file] && DriverBackup.Hash(cat) == inventory[catalog] &&
                AmdExtraction.WindowsSignatureStatus(cat) == 0) return source;
        }
        return null;
    }

    internal static int InstallGraphicsChildren(string published, string hash, string names)
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        var device = Read();
        var plan = ActivationPreview.Find(device);
        if (plan == null || !plan.IsActive(device) || plan.PublishedInf != published || plan.CatalogHash != hash ||
            plan.RestartPending() || device.InvalidComponents.Length != 0 || device.RepairComponents.Length == 0 ||
            String.Join(",", device.RepairComponents) != names) return 13;
        var receipt = new XElement("GraphicsComponents", new XAttribute("driver", published),
            new XAttribute("submittedUtc", DateTimeOffset.UtcNow.ToString("O")));
        string report = FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports",
            "GraphicsComponents-" + Guid.NewGuid().ToString("N") + ".xml"));
        Directory.CreateDirectory(Path.GetDirectoryName(report));
        try
        {
            int result = BindComponents(device, receipt, d => plan.IsActive(d));
            receipt.SetElementValue("ExitCode", result);
            return result;
        }
        catch (Exception ex) { receipt.Add(new XElement("Error", ex.Message)); return 13; }
        finally
        {
            receipt.SetAttributeValue("completedUtc", DateTimeOffset.UtcNow.ToString("O"));
            ActivationPreview.SaveReceipt(receipt, report);
        }
    }

    internal const string PreviousDriver = "32.0.32029.2010";
    internal static Dictionary<string,string> ComponentInventory(string version)
    {
        if (version == DeviceRules.Target) return AmdExtraction.Inventory();
        if (version == PreviousDriver) return AmdExtraction.ReadInventory("AMD26112Components",
            "02D480365E46BC1DC2A9F77462E89DC1D3054AB32E4FBDB6BA9266FE5538D014", 41, false);
        throw new InvalidDataException("No verified component inventory for driver " + version);
    }

    internal static string ComponentFile(string name, string version)
    {
        return name == "AMDWIN" && version == PreviousDriver ? "amdwin/amdwin-u0206168.inf" : ComponentFiles[name];
    }

    internal static void ClassifyComponents(DeviceSnapshot device, GraphicsChild[] children, Func<GraphicsChild, string> publishedHash)
    {
        var inventory = ComponentInventory(device.Driver);
        string other = device.Driver == PreviousDriver ? DeviceRules.Target : PreviousDriver;
        foreach (var child in children)
        {
            if (!ComponentFiles.ContainsKey(child.Name)) continue;
            child.Repairable = child.Generic || LegacySource(child, device.Driver, publishedHash) ||
                (child.Healthy && child.Version == other &&
                 publishedHash(child) == ComponentInventory(other)[ComponentFile(child.Name, other)]);
        }
        device.InvalidComponents = InvalidComponents(children,
            c => publishedHash(c) == inventory[ComponentFile(c.Name, c.Version)], device.Driver);
        device.RepairComponents = children.Where(c => c.Repairable && !device.InvalidComponents.Contains(c.Name))
            .Select(c => c.Name).OrderBy(n => n).ToArray();
        device.ComponentDetails = String.Join(", ", device.InvalidComponents.Select(name => {
            var matches = children.Where(c => c.Name == name).ToArray();
            if (matches.Length != 1) return name + " (x" + matches.Length + ")";
            var c1 = matches[0];
            return name + " (" + (c1.Version ?? "?") + ", " + (c1.Inf ?? "?") +
                (c1.Healthy ? "" : ", !") + ")";
        }));
    }

    // Re-enumerate for UI reviews only. Never wait in an elevated selection callback.
    internal static DeviceSnapshot ReadForReview()
    {
        return SettleComponents(Read(), Read, Thread.Sleep);
    }

    internal static DeviceSnapshot SettleComponents(DeviceSnapshot first, Func<DeviceSnapshot> read, Action<int> delay)
    {
        var current = first;
        for (int i = 0; i < 4 && current.InvalidComponents.Length > 0 && current.Driver == DeviceRules.Target; i++)
        {
            delay(750);
            current = read();
            if (current.InstanceId != first.InstanceId || current.PublishedInf != first.PublishedInf ||
                current.Driver != first.Driver || current.ProblemCode != 0 || current.Matches != 1 ||
                current.Backup != BackupStatus.Eligible)
                throw new IOException(Strings.Get("checkCurrent"));
        }
        return current;
    }

    private static void InspectComponents(DeviceSnapshot device)
    {
        ClassifyComponents(device, GraphicsChildren(device.InstanceId).ToArray(), PublishedHash);
    }

    private static string Media(string version)
    {
        return FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Preparation",
            "Components-" + version, "Packages", "Drivers", "Display", "WT6A_INF"));
    }

    private static void CheckMedia(string version, Dictionary<string,string> inventory)
    {
        foreach (var pair in inventory.Where(p => ComponentFiles.Keys.Contains(p.Key.Split('/')[0], StringComparer.OrdinalIgnoreCase)))
        {
            string path = FinesseRuntime.WorkspacePath(Path.Combine(Media(version), pair.Key));
            DriverBackup.RequireOrdinaryPath(path);
            if (DriverBackup.Hash(path) != pair.Value ||
                (path.EndsWith(".cat", StringComparison.OrdinalIgnoreCase) && AmdExtraction.WindowsSignatureStatus(path) != 0))
                throw new InvalidDataException("Unexpected graphics component file: " + pair.Key);
        }
    }

    internal static void PrepareRestoreComponents(string version)
    {
        var inventory = ComponentInventory(version);
        if (ComponentFiles.Keys.All(n => ComponentSource(n, inventory, version) != null)) return;
        string root = DriverBackup.FinesseRoot();
        string dir = FinesseRuntime.WorkspacePath(Path.Combine(root, "Preparation", "Components-" + version));
        if (!Directory.Exists(dir))
        {
            using (var package = AmdPackage.Acquire((phase, done, total) => {}, recovery: version == PreviousDriver))
            {
                string tool = PortableDependencies.GetExtractor(root, () => {});
                using (File.OpenRead(tool))
                {
                    PortableDependencies.VerifyExtractor(tool);
                    string temp = FinesseRuntime.WorkspacePath(dir + "-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(temp);
                    string entries = String.Join(" ", ComponentFiles.Keys.Select(n =>
                        "\"Packages\\Drivers\\Display\\WT6A_INF\\" + n.ToLowerInvariant() + "\\*\""));
                    using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tool,
                        "x -y \"-o" + temp + "\" \"" + package.Path + "\" " + entries) {
                        UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = temp }))
                    {
                        if (process == null) throw new IOException("Cannot start component extraction.");
                        process.WaitForExit();
                        if (process.ExitCode != 0) throw new IOException("Component extraction failed.");
                    }
                    Directory.Move(temp, dir);
                }
                if (package.NeedsPublishing) package.Publish();
            }
        }
        CheckMedia(version, inventory);
    }

    internal static void StageRestoreComponents(string version, XElement evidence)
    {
        var inventory = ComponentInventory(version);
        var missing = ComponentFiles.Keys.Where(n => ComponentSource(n, inventory, version) == null).ToArray();
        if (missing.Length == 0) return;
        CheckMedia(version, inventory);
        foreach (string name in missing)
        {
            string source = FinesseRuntime.WorkspacePath(Path.Combine(Media(version), ComponentFile(name, version)));
            var stage = new XElement("StageComponent", new XAttribute("name", name));
            evidence.Add(stage);
            if (DriverRestore.StageBackup(source, stage) != 0 || ComponentSource(name, inventory, version) == null)
                throw new IOException("Could not stage the signed package for " + name);
        }
    }

    internal static int BindRestoreComponents(DeviceSnapshot device, XElement evidence)
    {
        if (device.InvalidComponents.Length != 0)
            throw new InvalidDataException("Unknown or missing graphics components: " + String.Join(", ", device.InvalidComponents));
        Func<DeviceSnapshot,bool> active = d => d.ProblemCode == 0 &&
            DriverRestore.IsExpectedDevice(d, device.PublishedInf, device.Driver, device.InstanceId);
        int result = BindComponents(device, evidence, active);
        evidence.Add(new XElement("ComponentsConfirmed", result == 0));
        evidence.SetElementValue("RestartRequested", result == 3010);
        return result;
    }

    private static int BindComponents(DeviceSnapshot device, XElement receipt, Func<DeviceSnapshot,bool> active)
    {
        var inventory = ComponentInventory(device.Driver);
        // Recheck the exact rows we will bind, including the predecessor hashes.
        var rows = GraphicsChildren(device.InstanceId).ToArray();
        var fresh = new DeviceSnapshot { Driver = device.Driver };
        ClassifyComponents(fresh, rows, PublishedHash);
        if (fresh.InvalidComponents.Length != 0 || !fresh.RepairComponents.SequenceEqual(device.RepairComponents)) return 13;
        var targets = rows.Where(c => device.RepairComponents.Contains(c.Name)).ToArray();
        var sources = targets.ToDictionary(c => c.Name, c => ComponentSource(c.Name, inventory, device.Driver));
        foreach (var child in targets)
        {
            string source = sources[child.Name];
            if (source == null) throw new IOException("Missing verified component: " + child.Name);
            DriverRestore.SelectStagedDriver(child.Instance, device.Driver, source);
        }
        foreach (var child in targets)
        {
            string source = sources[child.Name];
            bool restart = DriverRestore.SelectStagedDriver(child.Instance, device.Driver, source, () =>
                active(Read()) && GraphicsChildren(device.InstanceId).Any(c => c.Instance == child.Instance &&
                    c.Version == child.Version && c.Inf == child.Inf));
            var entry = new XElement("Component", new XAttribute("name", child.Name), new XAttribute("restart", restart));
            receipt.Add(entry);
            if (restart)
            {
                File.WriteAllText(ComponentRestartFile(), ActivationPreview.BootTime());
                return 3010;
            }
            bool confirmed = false;
            for (int retry = 0; retry < 12 && !confirmed; retry++)
            {
                if (retry > 0) Thread.Sleep(250);
                var current = GraphicsChildren(device.InstanceId).SingleOrDefault(c => c.Instance == child.Instance);
                confirmed = current != null && current.Healthy && current.Version == device.Driver &&
                    !String.IsNullOrEmpty(current.Inf) && String.Equals(DriverBackup.ResolveDriverStoreInf(current.Inf),
                        source, StringComparison.OrdinalIgnoreCase);
                if (confirmed) entry.Add(new XAttribute("activeInf", current.Inf));
            }
            if (!confirmed) throw new IOException("Could not confirm " + child.Name);
        }
        var after = Read();
        return active(after) && after.ComponentsReady ? 0 : 13;
    }

    private static string ComponentRestartFile()
    {
        return FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports", "GraphicsRestart.txt"));
    }

    internal static bool ComponentRestartPending()
    {
        string file = ComponentRestartFile();
        return File.Exists(file) && File.ReadAllText(file) == ActivationPreview.BootTime();
    }
}
