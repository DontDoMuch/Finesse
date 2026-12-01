using System.Diagnostics;
using System.Security.Cryptography;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Finesse.Compatibility;

/// <summary>26.11.1 feature restoration candidate, based on the Nov 29 Go1
/// repair. Uses the same authenticated CCC2 extraction as CNext. No ADLX
/// setter, no additional download, no driver binding or restart.</summary>
internal static class WindowsDvr26111
{
    internal static string ProductCode => FinesseRelease.Is26112
        ? "{25CDAD6A-C18B-4BA7-9380-1FCD366B8497}"
        : "{950E3302-BBCC-4AFE-9834-6AF9B8C8BBE2}";
    internal static string ProductVersion => FinesseRelease.Is26112
        ? "26.20.26320.1325"
        : "26.20.26313.2245";
    internal const string ProductName = "AMD DVR";
    internal static long MsiBytes => FinesseRelease.Is26112
        ? 47_271_936
        : 47_251_456;
    internal static string MsiSha256 => FinesseRelease.Is26112
        ? "16D7E770DF78C7B3DC0B24EAFE1BD113BD6F00F15A335A7A53784FEE58CE4413"
        : "81EA1D60FDED46BF4F6D5695216131AA16821461674E406C999EDF23B9B64A7D";
    internal const string UpgradeCode = "{C3B77F8F-F1FB-4CB6-8098-5AC21D8C5F36}";

    internal static bool MatchesSourceHash(string? hash) =>
        string.Equals(hash, MsiSha256, StringComparison.OrdinalIgnoreCase);

    internal static void RequireIdentity(WindowsAmdSettingsMsiIdentity.PackageIdentity p)
    {
        if (!p.ProductCode.Equals(ProductCode, StringComparison.OrdinalIgnoreCase) ||
            p.ProductName != ProductName || p.ProductVersion != ProductVersion ||
            !p.Manufacturer.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(p.UpgradeCode, UpgradeCode, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_DVR_MSI_IDENTITY_MISMATCH");
    }

    internal static string[] Arguments(string msi, string log) =>
        ["/i", msi, "/qn", "/norestart", "LAUNCHED_FROM_CIM=1", "/L*V", log];

    internal static string[] UninstallArguments(string log) =>
        ["/x", ProductCode, "/qn", "/norestart", "LAUNCHED_FROM_CIM=1", "/L*V", log];

    internal static readonly IReadOnlyList<string> RequiredRuntimeFiles = Array.AsReadOnly(
        new[] { "AMDRSServ.exe", "RSServCmd.exe", "amdow.exe", "amfrtlt64.dll", "awvrrt64.dll" });

    internal static string[] MissingRuntimeFiles(string root) =>
        RequiredRuntimeFiles.Where(name => !File.Exists(Path.Combine(root, name))).ToArray();

    internal enum DvrAction { PreserveRelated, PreserveHealthy, ReinstallExact, Install }

    internal static DvrAction Decide(bool exactInstalled,
        IReadOnlyList<AmdSettings26111.RegisteredProduct> related, bool runtimeHealthy)
    {
        var target = Version.Parse(ProductVersion);
        if (related.Any(p => !p.Installed || !p.RelatedByExactUpgradeCode ||
            p.Name != ProductName ||
            !p.Publisher.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) ||
            !Version.TryParse(p.Version, out var v) || v > target))
            return DvrAction.PreserveRelated;
        var exact = related.Where(p => p.Code.Equals(ProductCode,
            StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length != (exactInstalled ? 1 : 0) ||
            exact.Any(p => p.Version != ProductVersion) ||
            (exactInstalled && related.Count != 1))
            return DvrAction.PreserveRelated;
        return !exactInstalled ? DvrAction.Install :
            runtimeHealthy ? DvrAction.PreserveHealthy : DvrAction.ReinstallExact;
    }

    [SupportedOSPlatform("windows")]
    private static bool StartupTaskHealthy(string root)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ??
            throw new InvalidOperationException("FINESSE_DVR_SCHEDULER_UNAVAILABLE");
        dynamic scheduler = Activator.CreateInstance(type) ??
            throw new InvalidOperationException("FINESSE_DVR_SCHEDULER_UNAVAILABLE");
        try
        {
            scheduler.Connect();
            dynamic folder = scheduler.GetFolder(@"\");
            try
            {
                dynamic task;
                try { task = folder.GetTask("StartDVR"); }
                catch (System.Runtime.InteropServices.COMException e)
                    when (e.HResult == unchecked((int)0x80070002)) { return false; }
                try
                {
                    if (!(bool)task.Enabled) return false;
                    dynamic definition = task.Definition;
                    dynamic actions = definition.Actions;
                    dynamic triggers = definition.Triggers;
                    if ((int)actions.Count != 1 || (int)triggers.Count != 1) return false;
                    dynamic action = actions.Item(1);
                    dynamic trigger = triggers.Item(1);
                    return (int)action.Type == 0 && (int)trigger.Type == 9 &&
                        (bool)trigger.Enabled &&
                        string.IsNullOrWhiteSpace((string)action.Arguments) &&
                        string.Equals(Path.GetFullPath(((string)action.Path).Trim('"')),
                            Path.Combine(root, "RSServCmd.exe"), StringComparison.OrdinalIgnoreCase);
                }
                finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(task); }
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(folder); }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(scheduler); }
    }

    [SupportedOSPlatform("windows")]
    private static async Task StopDvrUiAsync(string root)
    {
        foreach (string name in new[] { "RadeonSoftware", "cncmd", "AMDRSServ", "RSServCmd" })
            foreach (var process in Process.GetProcessesByName(name))
                using (process)
                {
                    try
                    {
                        if (!string.Equals(process.MainModule?.FileName,
                            Path.Combine(root, name + ".exe"), StringComparison.OrdinalIgnoreCase))
                            continue;
                        process.Kill();
                        await process.WaitForExitAsync(CancellationToken.None);
                    }
                    catch (InvalidOperationException) when (process.HasExited) { }
                }
    }

    private static async Task<int> RunMsiAsync(string[] args)
    {
        var start = new ProcessStartInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "msiexec.exe")) {
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ??
            throw new IOException("FINESSE_DVR_MSI_DID_NOT_START");
        await process.WaitForExitAsync(CancellationToken.None);
        return process.ExitCode;
    }

    internal static bool IsDisplayDriverKey(string? key) =>
        key is not null && Regex.IsMatch(key,
            @"^\{4d36e968-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [SupportedOSPlatform("windows")]
    internal static async Task RunAsync(
        LifecycleSequence.Device device,
        LifecycleSequence.BoundDriver assigned,
        AmdSettingsMsiPreparation.Prepared prepared,
        string evidenceRoot, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        string status = "NOT_STARTED";
        string? hash = null, error = null, upgrade = null;
        int? exit = null, uninstallExit = null;
        string[]? missingBefore = null, missingAfter = null;
        bool? taskBefore = null, taskAfter = null;
        string uninstallLog = Path.Combine(evidenceRoot, "Finesse-DVR-Uninstall.log");
        bool configured = false;
        string log = Path.Combine(evidenceRoot, "Finesse-DVR-MSI.log");
        try
        {
            token.ThrowIfCancellationRequested();
            if ((await WindowsPrebootObservation.ObserveAsync(device, assigned, token))
                .Classification == LifecycleSequence.PrebootState.Reject)
                throw new InvalidDataException("FINESSE_DVR_GPU_CHANGED");
            string msi = prepared.DvrMsiPath;
            if (!File.Exists(msi) || new FileInfo(msi).Length != MsiBytes ||
                (File.GetAttributes(msi) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FINESSE_DVR_SOURCE_MISSING_OR_WRONG_SIZE");
            using (var input = File.OpenRead(msi))
                hash = Convert.ToHexString(SHA256.HashData(input));
            if (!MatchesSourceHash(hash))
                throw new InvalidDataException("FINESSE_DVR_MSI_SHA256_MISMATCH");
            var sig = OfficialAmdInstallerVerifier.InspectWindowsSignature(msi, token);
            if (!sig.Trusted || !sig.Subject.Contains("Advanced Micro Devices",
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("FINESSE_DVR_SIGNATURE_INVALID");
            var package = WindowsAmdSettingsMsiIdentity.ReadExactMsiProperties(msi);
            RequireIdentity(package);
            upgrade = package.UpgradeCode;
            string runtime = Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFiles), "AMD", "CNext", "CNext");
            bool exactInstalled = WindowsAmdSettingsMsiIdentity.IsProductInstalled(ProductCode);
            var related = WindowsAmdSettingsMsiIdentity.EnumerateRelatedProducts(upgrade);
            missingBefore = MissingRuntimeFiles(runtime);
            taskBefore = exactInstalled && StartupTaskHealthy(runtime);
            var decision = Decide(exactInstalled, related,
                missingBefore.Length == 0 && taskBefore == true);
            if (decision == DvrAction.PreserveRelated)
            {
                status = "PRESERVED_NEWER_OR_UNCLASSIFIED_DVR";
                return;
            }
            token.ThrowIfCancellationRequested();
            if (decision == DvrAction.ReinstallExact)
            {
                await StopDvrUiAsync(runtime);
                uninstallExit = await RunMsiAsync(UninstallArguments(uninstallLog));
                if (!AmdSettings26111.IsTargetMsiSuccess(uninstallExit.Value) ||
                    WindowsAmdSettingsMsiIdentity.IsProductInstalled(ProductCode))
                    throw new InvalidDataException("FINESSE_DVR_UNINSTALL_NOT_VERIFIED");
                // Complete the scoped transaction even if cancellation arrives
                // after removal; do not leave the exact product deliberately absent.
                using (var input = File.OpenRead(msi))
                    if (!MatchesSourceHash(Convert.ToHexString(SHA256.HashData(input))))
                        throw new InvalidDataException("FINESSE_DVR_SOURCE_CHANGED_AFTER_REMOVAL");
                if ((await WindowsPrebootObservation.ObserveAsync(device, assigned, CancellationToken.None))
                    .Classification == LifecycleSequence.PrebootState.Reject)
                    throw new InvalidDataException("FINESSE_DVR_GPU_CHANGED_AFTER_REMOVAL");
            }
            if (decision != DvrAction.PreserveHealthy)
            {
                exit = await RunMsiAsync(Arguments(msi, log));
                if (!AmdSettings26111.IsTargetMsiSuccess(exit.Value) ||
                    !WindowsAmdSettingsMsiIdentity.IsProductInstalled(ProductCode))
                    throw new InvalidDataException("FINESSE_DVR_INSTALL_NOT_VERIFIED");
                status = decision == DvrAction.ReinstallExact ? "DVR_REINSTALLED" : "DVR_INSTALLED";
                if (exit == 3010 || uninstallExit == 3010) status += "_RESTART_DEFERRED";
            }
            else status = "EXACT_DVR_HEALTHY";
            missingAfter = MissingRuntimeFiles(runtime);
            taskAfter = StartupTaskHealthy(runtime);
            if (missingAfter.Length != 0 || taskAfter != true)
                throw new InvalidDataException("FINESSE_DVR_RUNTIME_NOT_VERIFIED");
            token.ThrowIfCancellationRequested();
            if ((await WindowsPrebootObservation.ObserveAsync(device, assigned, token))
                .Classification == LifecycleSequence.PrebootState.Reject)
                throw new InvalidDataException("FINESSE_DVR_GPU_CHANGED_AFTER_MSI");

            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var node = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + device.InstanceId);
            string? key = node?.GetValue("Driver") as string;
            if (!IsDisplayDriverKey(key))
                throw new InvalidDataException("FINESSE_DVR_GPU_REGISTRY_PATH_INVALID");
            using var gpu = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + key, true)
                ?? throw new IOException("FINESSE_DVR_GPU_REGISTRY_MISSING");
            if (!string.Equals(gpu.GetValue("InfPath") as string, assigned.PublishedInf,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(gpu.GetValue("DriverVersion") as string, assigned.TargetDriverVersion,
                    StringComparison.Ordinal))
                throw new InvalidDataException("FINESSE_DVR_GPU_REGISTRY_IDENTITY_CHANGED");
            using var dvr = machine.CreateSubKey(@"SOFTWARE\AMD\DVR");
            // Preserve existing user preferences. Initialize missing values
            // only; the runtime availability flag is the explicit repair.
            // This reduced configuration is a new physical-test candidate.
            var values = new Dictionary<string, int> {
                ["DrvFrameGenEnabled"] = 1, ["KMD_USUEnable"] = 1,
                ["KMD_USUSharpeningDegree"] = 0x3F800000
            };
            var hotkeys = new Dictionary<string, string> {
                ["ToggleRsHotkey"] = "Alt,R", ["ToggleRsPerfUiHotkey"] = "Ctrl+Shift,O",
                ["ToggleFrameGen"] = "Alt+Shift,G"
            };
            var before = new {
                DriverKey = key,
                Graphics = values.Keys.Append("imagesharpening_runtime_component_na")
                    .ToDictionary(n => n, n => gpu.GetValue(n)),
                Hotkeys = hotkeys.Keys.ToDictionary(n => n, n => dvr.GetValue(n))
            };
            await File.WriteAllTextAsync(Path.Combine(evidenceRoot, "Finesse-DVR-RegistryBefore.json"),
                JsonSerializer.Serialize(before), token);
            foreach (var pair in values)
                if (gpu.GetValue(pair.Key) is null)
                    gpu.SetValue(pair.Key, pair.Value, RegistryValueKind.DWord);
            gpu.SetValue("imagesharpening_runtime_component_na", "false", RegistryValueKind.String);
            foreach (var pair in hotkeys)
                if (dvr.GetValue(pair.Key) is null)
                    dvr.SetValue(pair.Key, pair.Value, RegistryValueKind.String);
            configured = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            // Feature restoration is not an extra driver rollback gate.
            error = e.GetType().Name + ": " + e.Message;
            status = "FEATURE_RESTORATION_INCOMPLETE";
        }
        finally
        {
            try
            {
                await File.WriteAllTextAsync(Path.Combine(evidenceRoot, "Finesse-DVR-FeatureRestoration.json"),
                    JsonSerializer.Serialize(new {
                        Status = status, Error = error, MsiSha256 = hash, UpgradeCode = upgrade,
                        ProductCode, ProductVersion, MsiExit = exit, UninstallExit = uninstallExit,
                        UninstallLog = File.Exists(uninstallLog) ? uninstallLog : null,
                        MissingRuntimeBefore = missingBefore, MissingRuntimeAfter = missingAfter,
                        StartupTaskBefore = taskBefore, StartupTaskAfter = taskAfter,
                        RegistryConfigured = configured,
                        Log = File.Exists(log) ? log : null,
                        AdlxSetterUsed = false, FeatureRenderingVerified = false,
                        RestartRequested = false
                    }, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None);
            }
            catch (Exception e) { Trace.TraceWarning("Finesse DVR evidence write failed: " + e.Message); }
        }
    }
}
