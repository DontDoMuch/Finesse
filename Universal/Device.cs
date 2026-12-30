using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

internal enum BackupStatus { Eligible, BasicDisplay, Unhealthy, Unverified }
internal enum InstallNeed { None, Driver, Software, Both, Unverified }
internal enum MsiState { Unverified, Missing, Different, Current }

internal sealed class MsiReadException : InvalidOperationException
{
    internal const int ExitCode = 60004;
    internal readonly string Detail;
    internal MsiReadException(string detail) : base(Strings.Get("msiUnreadable") + " " + detail) { Detail = detail; }
}

internal sealed class MsiCheck
{
    internal readonly MsiState State;
    internal readonly string Detail;
    private MsiCheck(MsiState state, string detail) { State = state; Detail = detail; }

    internal static MsiCheck Classify(int state, uint error, string actual, string expected)
    {
        // An unknown state alone can also mean the calling token lacks access.
        if (state == -1 && error == 1605) return new MsiCheck(MsiState.Missing, null);
        Version parsed;
        if (state != 5 || error != 0 || !Version.TryParse(actual, out parsed))
            return new MsiCheck(MsiState.Unverified, "MSI (" + state + ", " + error + ")");
        return new MsiCheck(actual == expected ? MsiState.Current : MsiState.Different, null);
    }

    internal bool RequireReadable(string name)
    {
        if (State == MsiState.Unverified) throw new MsiReadException(name + " " + Detail);
        return State == MsiState.Current;
    }
}

internal sealed class DeviceProfile
{
    internal const string NativeZ2 = "Legion Go 2 (Z2)";
    internal static bool IsNative(string profile) { return profile == NativeZ2; }

    internal static readonly DeviceProfile[] Supported = {
        new DeviceProfile("Legion Go 1", "780M", "Go1", "Phoenix", 0x15BF, 0x04, "3812", ""),
#if !FINESSE_GO1_ONLY
        new DeviceProfile("Legion Go S (Z1 Extreme)", "780M", "GoS", "Phoenix", 0x15BF, 0x04, "380C", "S"),
        new DeviceProfile("Legion Go 2 (Z2 Extreme)", "890M Graphics", "Go2", "Strix", 0x150E, 0xC5, "381C", "2"),
        // 83N1, Legion Go 8AHP2. AMD already ships this exact mapping.
        new DeviceProfile(NativeZ2, "780M Graphics", "Go2Z2", "Phoenix", 0x1900, 0xB9, "3803", "")
#endif
    };

    internal readonly string Name, GraphicsName, Suffix, Family, HardwareId, Section;
    internal readonly int Device, Revision;

    private DeviceProfile(string name, string graphicsModel, string suffix, string family, int device, int revision, string subsystem, string sectionSuffix)
    {
        Name = name;
        GraphicsName = (IsNative(name) ? "AMD Radeon " : "AMD Radeon(TM) ") + graphicsModel;
        Suffix = suffix;
        Family = family;
        Device = device;
        Revision = revision;
        HardwareId = String.Format(@"PCI\VEN_1002&DEV_{0:X4}&SUBSYS_{1}17AA&REV_{2:X2}", device, subsystem, revision);
        Section = "ati2mtag_" + family + (IsNative(name) ? "" : "_LegionGo" + sectionSuffix);
    }
}

internal static class DeviceRules
{
    internal const string Target = "32.0.32031.5009";
    internal static bool DriverMatches(string version) { return version == Target; }
    internal static InstallNeed Needed(DeviceSnapshot device, bool includeSoftware = true)
    {
        bool healthy = DriverMatches(device.Driver) && device.ProblemCode == 0 && !device.NeedsProfileUpdate;
        if (!includeSoftware) return healthy ? InstallNeed.None : InstallNeed.Driver;
        if (device.MsiIssue != null) return InstallNeed.Unverified;
        return healthy ? (device.AdrenalinVerified ? InstallNeed.None : InstallNeed.Software)
                       : (device.AdrenalinVerified ? InstallNeed.Driver : InstallNeed.Both);
    }
    internal static bool WindowsSupported(uint product, uint build) { return product == 1 && build >= 22000; }

    internal static BackupStatus Backup(uint? problemCode, string service, string publishedInf)
    {
        if (String.Equals(service, "BasicDisplay", StringComparison.OrdinalIgnoreCase) ||
            String.Equals(publishedInf, "basicdisplay.inf", StringComparison.OrdinalIgnoreCase))
            return BackupStatus.BasicDisplay;
        if (problemCode.HasValue && problemCode.Value != 0)
            return BackupStatus.Unhealthy;
        return problemCode == 0 && !String.IsNullOrWhiteSpace(service) &&
            System.Text.RegularExpressions.Regex.IsMatch(publishedInf ?? "", @"\Aoem[0-9]+\.inf\z",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)
            ? BackupStatus.Eligible : BackupStatus.Unverified;
    }

    internal static DeviceProfile Profile(string instance)
    {
        string id = (instance ?? "").Split('\\').Length == 3
            ? instance.Substring(0, instance.LastIndexOf('\\')).ToUpperInvariant() : "";
        return DeviceProfile.Supported.FirstOrDefault(item => item.HardwareId == id);
    }
}

internal sealed class DeviceSnapshot
{
    internal bool WindowsSupported;
    internal int Matches;
    internal string Profile;
    internal string GraphicsName;
    internal string Driver;
    internal uint? ProblemCode;
    internal string Service;
    internal string PublishedInf;
    internal string InstanceId;
    internal bool NeedsProfileUpdate;
    internal BackupStatus Backup { get { return DeviceRules.Backup(ProblemCode, Service, PublishedInf); } }
    internal bool SupportedHandheld
    {
        get
        {
            var model = DeviceRules.Profile(InstanceId);
            return WindowsSupported && Matches == 1 && model != null && model.Name == Profile &&
                !InstanceId.EndsWith("\\", StringComparison.Ordinal);
        }
    }
    internal bool CanUseBasicDisplay
    {
        get
        {
            var hardware = DeviceRules.Profile(InstanceId);
            return WindowsSupported && Matches == 1 && hardware != null && hardware.Name == Profile &&
                ProblemCode == 0 && !String.IsNullOrWhiteSpace(Driver) &&
                String.Equals(Service, "BasicDisplay", StringComparison.OrdinalIgnoreCase) &&
                (String.Equals(PublishedInf, "display.inf", StringComparison.OrdinalIgnoreCase) ||
                 String.Equals(PublishedInf, "basicdisplay.inf", StringComparison.OrdinalIgnoreCase));
        }
    }
    internal bool AdrenalinVerified;
    internal string MsiIssue;
#if FINESSE_INTERNAL
    internal bool PreviousAdrenalinVerified;
    internal string[] RepairComponents = new string[0];
    internal string ComponentDetails;
    internal string[] InvalidComponents = new string[0];
    internal bool ComponentsReady { get { return RepairComponents.Length == 0 && InvalidComponents.Length == 0; } }
#endif
    internal string AdrenalinFileVersion;
}

internal static partial class DeviceProbe
{
    // Win32_PnPSignedDriver can keep the old package after a successful live switch.
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { internal Guid Format; internal uint Id; }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string instance, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type,
        [Out] byte[] buffer, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

    private static string DriverProperty(uint node, uint property)
    {
        var key = new PropertyKey { Format = new Guid("A8B865DD-2E3D-4094-AD97-E593A70C75D6"), Id = property };
        byte[] buffer = new byte[2048];
        uint size = (uint)buffer.Length, type;
        if (CM_Get_DevNode_PropertyW(node, ref key, out type, buffer, ref size, 0) != 0 ||
            type != 18 || size < 4 || size > buffer.Length || size % 2 != 0) return null;
        return System.Text.Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
    }

    internal static readonly string[] Products = { "{57D9ECEE-33B5-4950-A238-C973BEC2CBA6}", "{1ACC760B-3092-420D-AC80-A4D2DE5181EC}", InstallManager.Product };
    internal static readonly string[] Versions = { "2026.1209.1154.2112", "26.20.26343.1150", InstallManager.Version };
    internal static bool HasComponent(int index)
    {
        return index == InstallManager.Index ? InstallManager.Inspect(InstallManager.Version) == 'C' :
            IsMsiInstalled(Products[index], Versions[index]);
    }

    internal static bool SoftwareMatches(string version, bool settings, bool dvr)
    {
        return settings && dvr && version != null && version.Replace(',', '.').Replace(" ", "") == "10.01.02.2112";
    }
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiQueryProductState(string product);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiGetProductInfo(string product, string property, System.Text.StringBuilder value, ref uint length);

    internal static bool IsMsiInstalled(string product, string version)
    {
        return InspectMsi(product, version).RequireReadable(product);
    }

    internal static MsiCheck InspectMsi(string product, string version)
    {
        int state = MsiQueryProductState(product);
        var buffer = new System.Text.StringBuilder(256);
        uint length = (uint)buffer.Capacity;
        uint error = MsiGetProductInfo(product, "VersionString", buffer, ref length);
        return MsiCheck.Classify(state, error, buffer.ToString(), version);
    }

    internal static void CheckSoftware(DeviceSnapshot device, MsiCheck settings, MsiCheck dvr)
    {
        device.MsiIssue = settings.State == MsiState.Unverified ? "AMD Settings " + settings.Detail :
            dvr.State == MsiState.Unverified ? "AMD DVR " + dvr.Detail : null;
        device.AdrenalinVerified = SoftwareMatches(device.AdrenalinFileVersion,
            settings.State == MsiState.Current, dvr.State == MsiState.Current);
    }

    internal static string MsiVersion(string product)
    {
        return MsiProperty(product, "VersionString");
    }

    internal static string MsiProperty(string product, string property)
    {
        var value = new System.Text.StringBuilder(256);
        uint length = (uint)value.Capacity;
        uint error = MsiGetProductInfo(product, property, value, ref length);
        if (error != 0) throw new MsiReadException(product + " " + property + " (" + error + ")");
        return value.ToString();
    }

    internal static DeviceSnapshot Read()
    {
        var result = new DeviceSnapshot();
        string frontend = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            @"AMD\CNext\CNext\RadeonSoftware.exe");
        if (File.Exists(frontend))
            result.AdrenalinFileVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(frontend).FileVersion ?? "";
        CheckSoftware(result, InspectMsi(Products[0], Versions[0]), InspectMsi(Products[1], Versions[1]));

        using (var query = new ManagementObjectSearcher("SELECT ProductType, BuildNumber FROM Win32_OperatingSystem"))
        using (var rows = query.Get())
            foreach (ManagementObject row in rows)
                using (row)
                    result.WindowsSupported = DeviceRules.WindowsSupported(Convert.ToUInt32(row["ProductType"]), Convert.ToUInt32(row["BuildNumber"]));

        try { result.AdrenalinVerified &= HasComponent(InstallManager.Index); }
        catch (MsiReadException ex)
        {
            result.AdrenalinVerified = false;
            if (result.MsiIssue == null) result.MsiIssue = ex.Detail;
        }

        var candidates = new List<string>();
        string selected = null;
        using (var query = new ManagementObjectSearcher("SELECT DeviceID, Present, Service FROM Win32_PnPEntity WHERE ClassGuid = '{4d36e968-e325-11ce-bfc1-08002be10318}'"))
        using (var rows = query.Get())
            foreach (ManagementObject row in rows)
                using (row)
                {
                    if (!Object.Equals(row["Present"], true)) continue;
                    string id = (string)row["DeviceID"];
                    candidates.Add(id);
                    var profile = DeviceRules.Profile(id);
                    if (profile == null) continue;
                    result.Matches++;
                    result.Profile = profile.Name;
                    result.GraphicsName = profile.GraphicsName;
                    result.Service = (string)row["Service"];
                    result.InstanceId = id;
                    selected = id;
                }
        if (result.Matches != 1)
        {
            result.Profile = null;
            result.GraphicsName = null;
            result.ProblemCode = null;
            if (result.Matches != 0 || candidates.Count != 1) return result;
            selected = candidates[0];
        }

        uint node, status, problem;
        if (CM_Locate_DevNodeW(out node, selected, 0) != 0) return result;
        string inf = DriverProperty(node, 5);
        string version = DriverProperty(node, 3);
        if (String.IsNullOrEmpty(inf) || String.IsNullOrEmpty(version) || inf != DriverProperty(node, 5))
            return result;
        result.Driver = version;
        result.PublishedInf = inf;
#if FINESSE_INTERNAL
        try { result.PreviousAdrenalinVerified = AdrenalinRollback.MatchesOlderDriver(version, result.AdrenalinFileVersion); }
        catch (MsiReadException ex) { if (result.MsiIssue == null) result.MsiIssue = ex.Detail; }
#endif
        if (result.Matches == 1 && CM_Get_DevNode_Status(out status, out problem, node, 0) == 0)
            result.ProblemCode = problem;
        if (result.Backup == BackupStatus.Eligible && DeviceRules.DriverMatches(result.Driver))
        {
            string published = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", inf);
            result.NeedsProfileUpdate = AmdCandidate.IsPreviousProfile(result.Profile, DriverBackup.Hash(published));
#if FINESSE_INTERNAL
            InspectComponents(result);
#endif
        }
#if FINESSE_INTERNAL
        else if (result.Backup == BackupStatus.Eligible && result.Driver == PreviousDriver)
            InspectComponents(result);
#endif
        return result;
    }
}
