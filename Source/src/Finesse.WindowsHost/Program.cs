using System.Security.Principal;
using System.Diagnostics;
using System.ComponentModel;
using System.Windows.Forms;
using Finesse.Compatibility;

namespace Finesse.WindowsHost;

internal static class Program
{
    private const string InstallWithAdrenalin = "--install-with-adrenalin";
    private const string InstallDriverOnly = "--install-driver-only";

    internal sealed record InstallRequest(bool InstallAdrenalin, string InstanceId);

    [STAThread]
    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Finesse supports Windows only.");
        FinesseRelease.Select26112Desktop();
        // Read-only CI probe: validate the actual bundled manifest before any
        // UI, identity, elevation, driver or workspace operation.
        if (args.Length == 1 && args[0] == "--verify-embedded-manifest")
        {
            try { _ = ReadOriginal194Manifest(); return 0; }
            catch { return 3; }
        }
        InstallRequest? approvedInstall = args switch
        {
            [InstallWithAdrenalin, var instance] when !string.IsNullOrWhiteSpace(instance) => new(true, instance),
            [InstallDriverOnly, var instance] when !string.IsNullOrWhiteSpace(instance) => new(false, instance),
            _ => null
        };
        if (approvedInstall is null &&
            (args.Length > 1 ||
             (args.Length == 1 && args[0] != DailyUpdateTask.Argument &&
              !PostbootDispatch.IsExactResumeCommand(args) && args[0] != "--postboot-consent" &&
              args[0] is not ("--preview-install" or "--preview-options" or "--preview-postboot" or "--preview-preparation"))))
            return 2;

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // Preview paths terminate before identity, elevation, workspace or
        // native installation dispatch. Preview forms have no mutation handlers.
        if (args.Length == 1)
        {
            switch (args[0])
            {
                case "--preview-install":
                    using (var preview = new InstallForm(preview: true)) Application.Run(preview);
                    return 0;
                case "--preview-options":
                    using (var preview = new InstallationModeDialog("Lenovo Legion Go 1 (preview)", false))
                        preview.ShowDialog();
                    return 0;
                case "--preview-preparation":
                    using (var preview = new PreparationForm(operation: null, verificationAccepted: true))
                        Application.Run(preview);
                    return 0;
                case "--preview-postboot":
                    using (var preview = new PostbootStatusForm(preview: true)) Application.Run(preview);
                    return 0;
            }
        }
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        bool elevated = new WindowsPrincipal(identity).IsInRole(
            WindowsBuiltInRole.Administrator);

        if (args is [DailyUpdateTask.Argument])
        {
            if (elevated) return 5;
            DailyUpdateTask.NotifyIfAvailable();
            return 0;
        }

        if (!elevated && approvedInstall is not null)
            return 5;

        if (args.Length == 1)
        {
            if (args[0] == "--postboot-consent")
            {
                try
                {
                    using var runtimeLease = FinesseRuntimeWorkspace.AcquireUserRootLease(create: false);
                    string exe = Environment.ProcessPath ?? throw new IOException("Executable unavailable.");
                    var state = WindowsPostbootRegistration.ReadStagedStateAsync(
                        exe, CancellationToken.None).GetAwaiter().GetResult();
                    if (!PostbootTicketContract.IsNewBoot(state.Pending.RegisteredBootIdentity,
                            PostbootTicketContract.CurrentBootUtc()))
                        return 21;
                    string transactionFolder = Path.GetDirectoryName(exe)!;
                    if (File.Exists(Path.Combine(transactionFolder, "Reports", "Finesse-Postboot-Outcome.json")))
                    {
                        return 22;
                    }
                    string report = Path.Combine(FinessePaths.ReportsRoot(),
                        "Finesse-ValidationDeclined-" + state.Pending.TransactionId + ".json");
                    if (File.Exists(report)) return 22;
                    bool accepted = MessageBox.Show(
                        "Finesse requires administrator permission to perform one final validation check and confirm your installation was successful. Would you like to proceed?",
                        "Finesse — Final installation verification", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question) == DialogResult.Yes;
                    if (!elevated)
                    {
                        try
                        {
                            using var preparing = new PreparationForm(
                                () => FinesseUserRetention.PublishAsync(state.SourceSessionWorkspace,
                                    state.Pending.TransactionId, CancellationToken.None), accepted);
                            Application.Run(preparing);
                        }
                        catch (Exception)
                        {
                            // Retention is optional; protected originals remain available.
                        }
                    }
                    if (accepted && RequestElevation(PostbootTicketContract.ResumeArgument))
                        return 0;
                    bool taskRemoved = false;
                    string? cleanupWarning = null;
                    try
                    {
                        WindowsPostbootRegistration.UnregisterVerifiedTaskAsync(
                            state, CancellationToken.None).GetAwaiter().GetResult();
                        taskRemoved = true;
                    }
                    catch (Exception error)
                    {
                        cleanupWarning = error.GetType().Name + ": " + error.Message;
                    }
                    try
                    {
                        Directory.CreateDirectory(FinessePaths.ReportsRoot());
                        using var receipt = new FileStream(report, FileMode.CreateNew, FileAccess.Write);
                        System.Text.Json.JsonSerializer.Serialize(receipt, new {
                            state.Pending.TransactionId,
                            Status = "ValidationNotPerformed",
                            Reason = accepted ? "ElevationDeclined" : "UserDeclined",
                            RecordedUtc = DateTimeOffset.UtcNow,
                            DriverVerified = false,
                            RecoveryAttempted = false,
                            StartupRegistrationRemoved = taskRemoved,
                            StartupCleanupWarning = cleanupWarning,
                            UserSid = identity.User?.Value
                        });
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    MessageBox.Show(
                        "Installation has completed, but final verification was declined. Finesse cannot automatically confirm the installation was successful.",
                        "Finesse — Installation not verified", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 22;
                }
                catch (Exception)
                {
                    MessageBox.Show("Finesse could not read the pending validation transaction.",
                        "Finesse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 21;
                }
            }
            if (!elevated) return 5;
            try
            {
                using var runtimeLease = FinesseRuntimeWorkspace.AcquireUserRootLease(create: false);
                using var postboot = new PostbootStatusForm();
                Application.Run(postboot);
                return postboot.ResultCode ?? 21;
            }
            catch (Exception)
            {
                MessageBox.Show("Finesse could not access the protected validation workspace.",
                    "Finesse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 21;
            }
        }

        using var gui = new InstallForm(elevated: elevated, approvedInstall: approvedInstall);
        Application.Run(gui);
        return gui.ResultCode;
    }

    internal static bool RequestInstallElevation(bool installAdrenalin, string instanceId) =>
        RequestElevation(installAdrenalin ? InstallWithAdrenalin : InstallDriverOnly, instanceId);

    private static bool RequestElevation(params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath ??
                throw new IOException("Executable unavailable.")) {
                UseShellExecute = true, Verb = "runas",
                WorkingDirectory = Environment.SystemDirectory
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using Process? child = Process.Start(start);
            return child is not null;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223)
        {
            return false;
        }
    }

    internal static string ReadOriginal194Manifest()
    {
        const string resource = "Finesse.Original194Manifest";
        using Stream stream = typeof(Program).Assembly.GetManifestResourceStream(
            resource) ?? throw new InvalidDataException(
                "The original 194-file AMD manifest is missing from this Finesse build.");
        using var reader = new StreamReader(stream);
        string original = reader.ReadToEnd();
        // The original inventory validates every source SHA before any
        // signing or driver binding. The EXE contains only SHA manifests,
        // never AMD original INF/DAT/SYS/DLL/CAT bytes.
        _ = FinesseRelease.ParseDesktopManifest(original);
        return original;
    }

    internal static async Task<WindowsFullLifecycleActions> CreateActionsAsync(
        string sessionRoot, IProgress<string>? toolProgress,
        IProgress<string>? identifiedDevice, CancellationToken token,
        IProgress<(long Copied, long Total)>? downloadProgress = null,
        bool installAdrenalin = true, string? expectedDeviceInstance = null, string? expectedProfile = null,
        IProgress<(string Phase, int Done, int Total)>? preparationProgress = null,
        IProgress<(string Phase, long Copied, long Total)>? acquisitionProgress = null)
    {
        // The exact physical display adapter is read-only inspected before
        // composing its corresponding frozen 26/30/28 policy; never use a
        // manual profile selector or a wildcard hardware match.
        var gpu = WindowsGpuInventory.RequireUniqueExactGpu(
            await WindowsGpuInventory.EnumerateAsync(token));
        if (expectedDeviceInstance is not null &&
            (!string.Equals(gpu.Display.InstanceId, expectedDeviceInstance, StringComparison.OrdinalIgnoreCase) ||
             !string.Equals(gpu.Profile.Id, expectedProfile, StringComparison.Ordinal)))
            throw new InvalidDataException("FINESSE_DEVICE_CHANGED_AFTER_SELECTION");
        identifiedDevice?.Report(DeviceLabel(gpu.Profile));
        string policy = FrozenProfileRegistryPolicies.RequireAuthorized(
            gpu.Profile);
        string workspace = Path.GetFullPath(sessionRoot);
        FinesseRuntimeWorkspace.CreateFreshSession(workspace);
        PinnedToolBootstrap.Tools tools =
            await PinnedToolBootstrap.EnsureAsync(
                cacheRoot: Path.Combine(workspace, "Tools"), toolProgress, token);
        var preparer = new WindowsPreparationActions.Settings(
            Path.Combine(workspace, "OriginalDriverBackup"),
            Path.Combine(workspace, "OfficialAmdDownload"),
            Path.Combine(workspace, "OriginalAmdExtraction"),
            Path.Combine(workspace, "UnsignedCandidate"),
            tools.SevenZrExe,
            tools.Inf2CatExe,
            ReadOriginal194Manifest(),
            policy,
            LocalOfficialAmdInstaller: null,
            FreshPostbootEvidenceRoot:
                Path.Combine(workspace, "PostbootRegistration"),
            DownloadProgress: downloadProgress,
            UsePersistentAmdCache: true, PreparationProgress: preparationProgress,
            AcquisitionProgress: acquisitionProgress);

        var settings = new WindowsFullLifecycleActions.Settings(
            preparer, tools.SignToolExe,
            tools.Portable7ZipReleaseExe,
            Path.Combine(workspace, "SoftwareExtraction"),
            Path.Combine(workspace, "SoftwareInstallEvidence"),
            Path.Combine(workspace, "PrebootRecoveryEvidence"),
            Path.Combine(workspace, "ScopedCleanupEvidence"), installAdrenalin);
        return new WindowsFullLifecycleActions(settings);
    }

    internal static string DeviceLabel(HandheldProfile profile)
    {
        return profile.Id switch
        {
            "LegionGo1" => "Lenovo Legion Go 1",
            "LegionGoS-Z1Extreme" => "Lenovo Legion Go S — Z1 Extreme",
            "LegionGo2-Z2Extreme" => "Lenovo Legion Go 2 — Z2 Extreme",
            _ => profile.Id
        };
    }

    internal static string NewSessionRoot() =>
        Path.Combine(FinessePaths.SessionsRoot(),
            "Finesse-" + Guid.NewGuid().ToString("N"));
}
