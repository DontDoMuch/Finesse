using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace Finesse.Compatibility;

/// <summary>Release-specific FSR upscaling backend for Phoenix handhelds.
/// No frontend capability spoof, ML frame generation change, or AMD binary edit.</summary>
internal static class WindowsFsr26111
{
    internal static string ProviderSha256 => FinesseRelease.Is26112
        ? "E892012E6CCD53ED51986B9EAD9CB10D965E28CE1F45E6FF80BCF3474636AD36"
        : "95176889A16DFDC1F1DFF4C3C535301065F2DC1761519A0C92FE2067EDBC6218";
    internal static string ProviderRelative => FinesseRelease.Is26112
        ? "B026806/amdxcffx64.dll"
        : "B026778/amdxcffx64.dll";

    internal static bool RequiresOverride(HandheldProfile profile) =>
        profile == HandheldProfiles.Go1 || profile == HandheldProfiles.GoS;

    internal static bool MatchesProvider(string? hash) =>
        string.Equals(hash, ProviderSha256, StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyDictionary<string, string> DesiredValues(string providerPath) =>
        new Dictionary<string, string> {
            ["FsrOverride"] = "1", ["FsrOtaIndex"] = "1",
            ["FsrOvrDLLPath"] = providerPath
        };

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    [SupportedOSPlatform("windows")]
    internal static async Task RunAsync(LifecycleSequence.Device device,
        LifecycleSequence.BoundDriver assigned,
        Amd26111ArchiveExtraction.VerifiedExtraction originalExtraction,
        string evidenceRoot, CancellationToken token)
    {
        string status = "NOT_STARTED";
        string? providerPath = null, sourceHash = null, installedHash = null,
            providerVersion = null, error = null, driverKey = null;
        Dictionary<string, object?>? before = null, after = null;
        var changed = new List<string>();
        try
        {
            token.ThrowIfCancellationRequested();
            if (!RequiresOverride(device.Profile))
            {
                status = "NATIVE_CONFIGURATION_PRESERVED";
                return;
            }
            if (originalExtraction.SourceManifestSha256 != FinesseRelease.ManifestSha256 ||
                assigned.TargetDriverVersion != AmdSettings26111.TargetDriverVersion ||
                (await WindowsPrebootObservation.ObserveAsync(device, assigned, token))
                    .Classification == LifecycleSequence.PrebootState.Reject)
                throw new InvalidDataException("FINESSE_FSR_SOURCE_OR_GPU_IDENTITY_MISMATCH");

            string source = Path.Combine(originalExtraction.DisplayRoot,
                ProviderRelative.Replace('/', Path.DirectorySeparatorChar));
            sourceHash = Hash(source);
            if (!MatchesProvider(sourceHash))
                throw new InvalidDataException("FINESSE_FSR_ORIGINAL_PROVIDER_HASH_MISMATCH");
            var package = WindowsDriverStoreLocator.Locate(assigned.PublishedInf);
            if (!string.Equals(Path.GetFileName(package.DriverStoreInfPath), FinesseRelease.Source.OriginalInfRelative,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Hash(Path.Combine(package.DriverStoreRoot, FinesseRelease.Source.OriginalMainCatalogRelative)),
                    assigned.MainSignedCatalogSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("FINESSE_FSR_ASSIGNED_PACKAGE_MISMATCH");
            providerPath = Path.Combine(package.DriverStoreRoot,
                ProviderRelative.Replace('/', Path.DirectorySeparatorChar));
            installedHash = Hash(providerPath);
            if (!MatchesProvider(installedHash))
                throw new InvalidDataException("FINESSE_FSR_INSTALLED_PROVIDER_HASH_MISMATCH");
            providerVersion = FileVersionInfo.GetVersionInfo(providerPath).FileVersion;

            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var node = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + device.InstanceId);
            driverKey = node?.GetValue("Driver") as string;
            if (!WindowsDvr26111.IsDisplayDriverKey(driverKey))
                throw new InvalidDataException("FINESSE_FSR_GPU_REGISTRY_PATH_INVALID");
            using var gpu = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + driverKey, true)
                ?? throw new IOException("FINESSE_FSR_GPU_REGISTRY_MISSING");
            if (!string.Equals(gpu.GetValue("InfPath") as string, assigned.PublishedInf,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(gpu.GetValue("DriverVersion") as string, assigned.TargetDriverVersion,
                    StringComparison.Ordinal))
                throw new InvalidDataException("FINESSE_FSR_GPU_REGISTRY_IDENTITY_CHANGED");
            using var umd = gpu.OpenSubKey("UMD", true)
                ?? throw new IOException("FINESSE_FSR_UMD_MISSING");
            var desired = DesiredValues(providerPath);
            var existing = new HashSet<string>(umd.GetValueNames(), StringComparer.OrdinalIgnoreCase);
            var snapshot = desired.Keys.ToDictionary(name => name, name =>
                (Exists: existing.Contains(name),
                 Kind: existing.Contains(name) ? umd.GetValueKind(name) : RegistryValueKind.Unknown,
                 Value: umd.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)));
            before = snapshot.ToDictionary(x => x.Key, x => (object?)new {
                x.Value.Exists, Kind = x.Value.Kind.ToString(), x.Value.Value
            });
            await File.WriteAllTextAsync(Path.Combine(evidenceRoot, "Finesse-FSR-RegistryBefore.json"),
                JsonSerializer.Serialize(before), token);
            token.ThrowIfCancellationRequested();
            try
            {
                foreach (var pair in desired)
                {
                    var prior = snapshot[pair.Key];
                    if (prior.Exists && prior.Kind == RegistryValueKind.String &&
                        string.Equals(prior.Value as string, pair.Value, StringComparison.Ordinal))
                        continue;
                    changed.Add(pair.Key);
                    umd.SetValue(pair.Key, pair.Value, RegistryValueKind.String);
                }
                after = desired.Keys.ToDictionary(name => name, name => (object?)new {
                    Kind = umd.GetValueKind(name).ToString(), Value = umd.GetValue(name)
                });
                foreach (var pair in desired)
                    if (umd.GetValueKind(pair.Key) != RegistryValueKind.String ||
                        !string.Equals(umd.GetValue(pair.Key) as string, pair.Value, StringComparison.Ordinal))
                        throw new InvalidDataException("FINESSE_FSR_REGISTRY_READBACK_MISMATCH");
            }
            catch
            {
                foreach (string name in changed.AsEnumerable().Reverse())
                {
                    var prior = snapshot[name];
                    if (prior.Exists)
                        umd.SetValue(name, prior.Value ?? throw new InvalidDataException("FINESSE_FSR_RESTORE_VALUE_MISSING"), prior.Kind);
                    else umd.DeleteValue(name, false);
                }
                throw;
            }
            status = changed.Count == 0 ? "FSR_BACKEND_ALREADY_CONFIGURED" : "FSR_BACKEND_CONFIGURED";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            status = "FSR_BACKEND_INCOMPLETE";
            error = e.GetType().Name + ": " + e.Message;
        }
        finally
        {
            try
            {
                await File.WriteAllTextAsync(Path.Combine(evidenceRoot, "Finesse-FSR-Backend.json"),
                    JsonSerializer.Serialize(new {
                        Status = status, Error = error, Profile = device.Profile.Id,
                        assigned.PublishedInf, assigned.TargetDriverVersion, DriverKey = driverKey,
                        ProviderPath = providerPath, SourceSha256 = sourceHash,
                        InstalledSha256 = installedHash, ProviderFileVersion = providerVersion,
                        Before = before, After = after, AttemptedChanges = changed,
                        AlgorithmVersionVerified = false, RenderingVerified = false,
                        FrontendOverrideChanged = false, MlfiOverrideChanged = false,
                        RestartRequested = false
                    }, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None);
            }
            catch (Exception e) { Trace.TraceWarning("Finesse FSR evidence write failed: " + e.Message); }
        }
    }
}
