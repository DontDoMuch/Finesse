#if FINESSE_INTERNAL
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

// Use the rollback inventory so the active display version, never the app version,
// selects both product IDs, both installer digests and the source of recovery media.
internal sealed partial class AdrenalinRollback
{
    private static readonly string[] RuntimeFiles = {
        "RadeonSoftware.exe", "AMDRSSrcExt.exe", "AMDRSServ.exe", "amdow.exe"
    };
    private static readonly string[] CurrentRuntime = {
        "9386F0C4FC497632733136F46C638D30714099EB4FCEAFB0B146528E100FBE48",
        "4845294895539328973EDB1E54F981C60E6AF226AC2F82E53286F6913B9602AE",
        "A398E58BFC24F8FEE196215DC0F35D3282C1914AB49B7149A677334F70C0100D",
        "0D9FC67E28F060A8BE774702C62365E88090B4A1EECBA50950CEA31F5EBCFA42"
    };
    private static readonly string[] PriorRuntime = {
        "13D938F858D0B11DFC3E4A378AC4245C25412C21B8AA490F38D1FAC0022D12D1",
        "F6DD152D3AD3DF8E0A6E3AC63B70FC176DDA921FA157B0A0AAEFC8366036F547",
        "3F1F9CE1BC5AEFF6F51A1CD649B01CBA45606F3B26D609CB4B8173B91DBE848C",
        "D4B749A52E7123A367EA182BB28D404AF19183DA10E780F6D66C71342FC8E8B1"
    };

    internal static string RepairVersion(DeviceSnapshot d)
    {
        if (d == null || !d.WindowsSupported || d.Matches != 1 || d.ProblemCode != 0 ||
            d.Backup != BackupStatus.Eligible || !d.ComponentsReady ||
            String.IsNullOrEmpty(d.InstanceId) || String.IsNullOrEmpty(d.PublishedInf)) return null;
        var target = Releases.SingleOrDefault(r => r.Driver == d.Driver);
        return target == null ? null : target.Name;
    }

    private static bool RuntimeMatches(Release target, int component)
    {
        var hashes = target.Driver == DeviceRules.Target ? CurrentRuntime : PriorRuntime;
        for (int i = component * 2; i < component * 2 + 2; i++)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"AMD\CNext\CNext", RuntimeFiles[i]);
            if (!File.Exists(path) || DriverBackup.Hash(path) != hashes[i]) return false;
        }
        return true;
    }

    // C = healthy, M = missing, R = registered but runtime damaged, L = verified legacy DVR, U = Manager upgrade.
    internal static char RepairAction(int index, MsiCheck check, string expected, string[] related,
        Func<bool> runtime, Func<string,bool> legacy)
    {
        string name = AdrenalinPreview.ComponentNames[index];
        AdrenalinPreview.RequireConsistentRegistration(check, expected, related);
        if (related.Length == 0) return 'M';
        if (related.Length == 1)
        {
            if (check.State == MsiState.Current) return runtime() ? 'C' : 'R';
            if (check.State == MsiState.Missing && index == 1 && legacy(related[0])) return 'L';
        }
        throw new InvalidOperationException(String.Format(Strings.Get("blockedBy"), name));
    }

    private static string InspectRepair(Release target)
    {
        var result = new char[InstallManager.Count];
        for (int i = 0; i < InstallManager.Count; i++)
        {
            if (i == InstallManager.Index)
            {
                result[i] = InstallManager.Inspect(target.Versions[i]);
                continue;
            }
            string id = target.Products[i];
            var check = DeviceProbe.InspectMsi(id, target.Versions[i]);
            var related = AdrenalinPreview.RelatedProducts(i).ToArray();
            result[i] = RepairAction(i, check, id, related, () => RuntimeMatches(target, i),
                product => AdrenalinPreview.CanUpgradeLegacyDvr(i, related.Length, product,
                    DeviceProbe.MsiVersion(product), DeviceProbe.IsMsiInstalled, DeviceProbe.MsiProperty));
        }
        return new string(result);
    }

    private static Release RequireRepairTarget(string driver, string inf, string instance)
    {
        var d = DeviceProbe.Read();
        if (RepairVersion(d) == null || d.Driver != driver || d.PublishedInf != inf || d.InstanceId != instance)
            throw new InvalidOperationException(Strings.Get("repairUnsupported"));
        if (d.MsiIssue != null) throw new MsiReadException(d.MsiIssue);
        var active = driver == DeviceRules.Target ? ActivationPreview.Find(d) : null;
        if ((active != null ? active.RestartPending() : DeviceProbe.ComponentRestartPending()) ||
            AdrenalinPreview.RestartPending() || UpgradeNeedsResume() || PendingProfiles()!=null)
            throw new InvalidOperationException(Strings.Get("repairPending"));
        return Releases.Single(r => r.Driver == driver);
    }

    internal static string PlanRepair(DeviceSnapshot d)
    {
        return InspectRepair(RequireRepairTarget(d.Driver, d.PublishedInf, d.InstanceId));
    }

    private static string RepairSource(Release target, int index)
    {
        // An interrupted 26.11.2 install may already have extracted its signed MSIs.
        if (target.Driver == DeviceProbe.PreviousDriver)
        {
            string path = FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(),
                "Preparation", "Adrenalin-26.11.2", AdrenalinPreview.Files[index]));
            if (File.Exists(path) && DriverBackup.Hash(path) == target.Hashes[index]) return path;
        }
        return Source(target, index);
    }

    internal static void PrepareRepair(DeviceSnapshot d, string plan)
    {
        var target = RequireRepairTarget(d.Driver, d.PublishedInf, d.InstanceId);
        if (InspectRepair(target) != plan) throw new InvalidOperationException(Strings.Get("checkCurrent"));
        bool missing = false;
        for (int i = 0; i < InstallManager.Count; i++)
        {
            if (plan[i] == 'C') continue;
            string file = RepairSource(target, i);
            if (!File.Exists(file) || DriverBackup.Hash(file) != target.Hashes[i]) missing = true;
        }
        if (missing)
        {
            if (target.Driver == DeviceProbe.PreviousDriver) PrepareUpgradeMedia(s => {});
            else using (var package = AmdPackage.Acquire((phase, done, total) => {}))
            {
                string display = AmdExtraction.Extract(package, (phase, done, total) => {});
                AdrenalinPreview.Prepare(display, AdrenalinPreview.Payload(), s => {});
                package.Publish();
            }
        }
        for (int i = 0; i < InstallManager.Count; i++)
            if (plan[i] != 'C') VerifyMsi(RepairSource(target, i), target, i);
        string dir = FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Backups",
            "AdrenalinRepair-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(dir);
        var profiles = new XElement("Profiles", new XAttribute("release", target.Name));
        if (Directory.Exists(ProfileFolder())) CaptureProfiles(ProfileFolder(), dir, profiles);
        ActivationPreview.SaveReceipt(profiles, Path.Combine(dir, "Profiles.xml"));
    }

    internal static int RepairSteps(string approved, Func<string> inspect, Func<int,char,int> run)
    {
        if (approved == null || approved.Length != InstallManager.Count) return 87;
        string expected = approved;
        for (int i = 0; i < InstallManager.Count; i++)
        {
            if (inspect() != expected) return AdrenalinPreview.ComponentConflict;
            if (expected[i] == 'C') continue;
            int code = run(i, expected[i]);
            if (code != 0) return code;
            expected = new string('C', i + 1) + expected.Substring(i + 1);
            if (inspect() != expected) return 13;
        }
        return inspect() == "CCC" ? 0 : 13;
    }

    internal const int DisplaySkipped = -101, RecordingSkipped = -102, BothSkipped = -103, AuditStopped = -104;

    internal static bool IncludesSettings(DeviceSnapshot device)
    {
        return device != null && device.SupportedHandheld && DeviceRules.DriverMatches(device.Driver);
    }

    internal static int CompleteRepair(int core, bool settings, Func<bool> audit,
        Func<bool> display, Func<bool> recording, XElement receipt)
    {
        if (core != 0 || !settings) return core;
        Func<string,Func<bool>,bool> check = (name, action) => {
            try
            {
                bool verified = action();
                receipt.Add(new XElement(name, new XAttribute("verified",verified)));
                return verified;
            }
            catch (Exception ex)
            {
                receipt.Add(new XElement(name,new XAttribute("verified",false),ex.Message));
                return false;
            }
        };
        if (!check("CatalogCheck", audit)) return AuditStopped;
        bool modes = check("DisplayProfile", display);
        bool capture = check("RecordingCapability", recording);
        return modes ? (capture ? 0 : RecordingSkipped) : (capture ? DisplaySkipped : BothSkipped);
    }

    // Shared elevated completion for install, update and repair. No HKCU access here.
    internal static int FinishHandheldSetup(int code, bool settings, string instance, string inf, XElement receipt)
    {
        var selected=DeviceProbe.Read();
        if(code==0 && settings)
        {
            if(!AdrenalinPreview.CanUpdate(selected,inf,instance) ||
                !InstalledCatalogAudit.Check(selected,(n,total)=>{}).Complete)
            {
                receipt.Add(new XElement("CatalogCheck",new XAttribute("verified",false)));
                return AuditStopped;
            }
            code=AdrenalinPreview.FinishExtras(inf,instance);
            receipt.Add(new XElement("HandheldComponents",new XAttribute("result",code)));
            if(code!=0)return code;
        }
        return CompleteRepair(code, settings, () => {
                var d = DeviceProbe.Read();
                return IncludesSettings(d) && d.InstanceId == instance && d.PublishedInf == inf &&
                    GoRecording.Eligible(d) && d.ComponentsReady &&
                    InstalledCatalogAudit.Check(d,(n,total)=>{}).Complete;
            }, () => HandheldModes.Ensure(selected),
               () => (AdapterPreferences.Present(selected) || AdapterPreferences.Apply(instance,inf,true)==0) &&
            GoRecording.EnableVerified(instance,inf) == 0, receipt);
    }

    internal static int RunRepair(string driver, string inf, string instance, string plan)
    {
        var target = RequireRepairTarget(driver, inf, instance);
        bool settings = DeviceRules.DriverMatches(driver) && DeviceRules.Profile(instance) != null;
        if ((!settings && plan == "CCC") || InspectRepair(target) != plan) return AdrenalinPreview.ComponentConflict;
        string dir = FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports",
            "AdrenalinRepair-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(dir);
        var receipt = new XElement("AdrenalinRepair", new XAttribute("release", target.Name),
            new XAttribute("plan", plan), new XAttribute("driverInf", inf));
        var locks = new FileStream[InstallManager.Count];
        try
        {
            for (int i = 0; i < InstallManager.Count; i++)
            {
                if (plan[i] == 'C') continue;
                string path = RepairSource(target, i);
                DriverBackup.RequireOrdinaryPath(path);
                locks[i] = File.OpenRead(path);
                VerifyMsi(path, target, i);
            }
            int code = RepairSteps(plan, () => InspectRepair(RequireRepairTarget(driver, inf, instance)),
                (i, action) => {
                    string operation = "/i \"" + locks[i].Name + "\"" +
                        (action == 'R' ? " REINSTALL=ALL REINSTALLMODE=amus" : "");
                    int result = AdrenalinPreview.RunMsi(operation, i, Path.Combine(dir, MsiName(i) + ".log"));
                    receipt.Add(new XElement("Installer", new XAttribute("file", MsiName(i)), new XAttribute("result", result)));
                    return result;
                });
            if (code == 3010) File.WriteAllText(AdrenalinPreview.RestartFile(), ActivationPreview.BootTime());
            code = FinishHandheldSetup(code, settings, instance, inf, receipt);
            receipt.Add(new XElement("Result", code));
            return code;
        }
        finally
        {
            foreach (var file in locks) if (file != null) file.Dispose();
            ActivationPreview.SaveReceipt(receipt, Path.Combine(dir, "Repair.xml"));
        }
    }
}
#endif
