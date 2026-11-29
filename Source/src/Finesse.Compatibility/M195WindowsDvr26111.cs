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
internal static class M195WindowsDvr26111
{
    internal const string ProductCode = "{950E3302-BBCC-4AFE-9834-6AF9B8C8BBE2}";
    internal const string ProductVersion = "26.20.26313.2245";
    internal const string ProductName = "AMD DVR";
    internal const long MsiBytes = 47_251_456;
    internal const string MsiSha256 = "81EA1D60FDED46BF4F6D5695216131AA16821461674E406C999EDF23B9B64A7D";
    internal const string UpgradeCode = "{C3B77F8F-F1FB-4CB6-8098-5AC21D8C5F36}";

    internal static bool MatchesSourceHash(string? hash) =>
        string.Equals(hash, MsiSha256, StringComparison.OrdinalIgnoreCase);

    internal static void RequireIdentity(M195WindowsAmdSettingsMsiIdentity.PackageIdentity p)
    {
        if (!p.ProductCode.Equals(ProductCode, StringComparison.OrdinalIgnoreCase) ||
            p.ProductName != ProductName || p.ProductVersion != ProductVersion ||
            !p.Manufacturer.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(p.UpgradeCode, UpgradeCode, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("M195_DVR_MSI_IDENTITY_MISMATCH");
    }

    internal static string[] Arguments(string msi, string log) =>
        ["/i", msi, "/qn", "/norestart", "LAUNCHED_FROM_CIM=1", "/L*V", log];

    internal static bool IsDisplayDriverKey(string? key) =>
        key is not null && Regex.IsMatch(key,
            @"^\{4d36e968-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [SupportedOSPlatform("windows")]
    internal static async Task RunAsync(
        M195LifecycleSequence.Device device,
        M195LifecycleSequence.BoundDriver assigned,
        M195AmdSettingsMsiPreparation.Prepared prepared,
        string evidenceRoot, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        string status = "NOT_STARTED";
        string? hash = null, error = null, upgrade = null;
        int? exit = null;
        bool configured = false;
        string log = Path.Combine(evidenceRoot, "M195-DVR-MSI.log");
        try
        {
            token.ThrowIfCancellationRequested();
            if ((await M195WindowsPrebootObservation.ObserveAsync(device, assigned, token))
                .Classification == M195LifecycleSequence.PrebootState.Reject)
                throw new InvalidDataException("M195_DVR_GPU_CHANGED");
            string msi = prepared.DvrMsiPath;
            if (!File.Exists(msi) || new FileInfo(msi).Length != MsiBytes ||
                (File.GetAttributes(msi) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("M195_DVR_SOURCE_MISSING_OR_WRONG_SIZE");
            using (var input = File.OpenRead(msi))
                hash = Convert.ToHexString(SHA256.HashData(input));
            if (!MatchesSourceHash(hash))
                throw new InvalidDataException("FINESSE_DVR_MSI_SHA256_MISMATCH");
            var sig = OfficialAmdInstallerVerifier.InspectWindowsSignature(msi, token);
            if (!sig.Trusted || !sig.Subject.Contains("Advanced Micro Devices",
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("M195_DVR_SIGNATURE_INVALID");
            var package = M195WindowsAmdSettingsMsiIdentity.ReadExactMsiProperties(msi);
            RequireIdentity(package);
            upgrade = package.UpgradeCode;
            if (M195WindowsAmdSettingsMsiIdentity.IsProductInstalled(ProductCode))
                status = "EXACT_DVR_ALREADY_INSTALLED";
            else
            {
                var related = M195WindowsAmdSettingsMsiIdentity.EnumerateRelatedProducts(upgrade);
                var target = Version.Parse(ProductVersion);
                if (related.Any(p => !Version.TryParse(p.Version, out var v) || v > target))
                {
                    status = "PRESERVED_NEWER_OR_UNCLASSIFIED_DVR";
                    return;
                }
                var start = new ProcessStartInfo(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    "System32", "msiexec.exe")) {
                    UseShellExecute = false, CreateNoWindow = true
                };
                foreach (string arg in Arguments(msi, log)) start.ArgumentList.Add(arg);
                token.ThrowIfCancellationRequested();
                using var process = Process.Start(start) ??
                    throw new IOException("M195_DVR_MSI_DID_NOT_START");
                // Once MSI has started, wait for its real result before the
                // lifecycle can reboot. Never kill or retry the MSI.
                await process.WaitForExitAsync(CancellationToken.None);
                exit = process.ExitCode;
                if (!M195AmdSettings26111.IsTargetMsiSuccess(exit.Value) ||
                    !M195WindowsAmdSettingsMsiIdentity.IsProductInstalled(ProductCode))
                    throw new InvalidDataException("M195_DVR_INSTALL_NOT_VERIFIED");
                status = exit == 3010 ? "DVR_INSTALLED_RESTART_DEFERRED" : "DVR_INSTALLED";
            }
            token.ThrowIfCancellationRequested();
            if ((await M195WindowsPrebootObservation.ObserveAsync(device, assigned, token))
                .Classification == M195LifecycleSequence.PrebootState.Reject)
                throw new InvalidDataException("M195_DVR_GPU_CHANGED_AFTER_MSI");

            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var node = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + device.InstanceId);
            string? key = node?.GetValue("Driver") as string;
            if (!IsDisplayDriverKey(key))
                throw new InvalidDataException("M195_DVR_GPU_REGISTRY_PATH_INVALID");
            using var gpu = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + key, true)
                ?? throw new IOException("M195_DVR_GPU_REGISTRY_MISSING");
            if (!string.Equals(gpu.GetValue("InfPath") as string, assigned.PublishedInf,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(gpu.GetValue("DriverVersion") as string, assigned.TargetDriverVersion,
                    StringComparison.Ordinal))
                throw new InvalidDataException("M195_DVR_GPU_REGISTRY_IDENTITY_CHANGED");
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
            await File.WriteAllTextAsync(Path.Combine(evidenceRoot, "M195-DVR-RegistryBefore.json"),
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
                await File.WriteAllTextAsync(Path.Combine(evidenceRoot, "M195-DVR-FeatureRestoration.json"),
                    JsonSerializer.Serialize(new {
                        Status = status, Error = error, MsiSha256 = hash, UpgradeCode = upgrade,
                        ProductCode, ProductVersion, MsiExit = exit, RegistryConfigured = configured,
                        Log = File.Exists(log) ? log : null,
                        AdlxSetterUsed = false, FeatureRenderingVerified = false,
                        RestartRequested = false
                    }, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None);
            }
            catch (Exception e) { Trace.TraceWarning("M195 DVR evidence write failed: " + e.Message); }
        }
    }
}
