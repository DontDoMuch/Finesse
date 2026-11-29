using System.Security.Principal;
using System.Diagnostics;
using System.ComponentModel;
using System.Windows.Forms;
using Finesse.Compatibility;

namespace Finesse.WindowsHost;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Finesse supports Windows only.");
        if (args.Length > 1 ||
            (args.Length == 1 &&
             !M195PostbootDispatch.IsExactResumeCommand(args) && args[0] != "--postboot-consent" && args[0] != "--verify-now"))
            return 2;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        bool elevated = new WindowsPrincipal(identity).IsInRole(
            WindowsBuiltInRole.Administrator);

        if (args.Length == 1)
        {
            if (args[0] is "--postboot-consent" or "--verify-now")
            {
                try
                {
                    string exe = Environment.ProcessPath ?? throw new IOException("Executable unavailable.");
                    var state = M195WindowsPostbootRegistration.ReadStagedStateAsync(
                        exe, CancellationToken.None).GetAwaiter().GetResult();
                    if (!M195PostbootTicketContract.IsNewBoot(state.Pending.RegisteredBootIdentity,
                            M195PostbootTicketContract.CurrentBootUtc()))
                        return 21;
                    bool manual = args[0] == "--verify-now";
                    string transactionFolder = Path.GetDirectoryName(exe)!;
                    if (File.Exists(Path.Combine(transactionFolder, "Reports", "M195-Postboot-Outcome.json")))
                    {
                        if (manual) MessageBox.Show("This transaction has already completed. Review its diagnostic report.", "Finesse", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 22;
                    }
                    if (!elevated && !manual)
                    {
                        try
                        {
                            FinesseUserRetention.PublishAsync(state.SourceSessionWorkspace,
                                state.Pending.TransactionId, CancellationToken.None).GetAwaiter().GetResult();
                        }
                        catch (Exception)
                        {
                            // Retention is optional; protected originals remain available.
                        }
                    }
                    string report = Path.Combine(FinessePaths.ReportsRoot(),
                        "Finesse-ValidationDeclined-" + state.Pending.TransactionId + ".json");
                    if (!manual && File.Exists(report)) return 22;
                    bool accepted = MessageBox.Show(
                        "Finesse requires administrator permission to perform one final validation check and confirm your installation was successful. Would you like to proceed?",
                        "Finesse — Final installation verification", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question) == DialogResult.Yes;
                    while (true)
                    {
                        if (accepted && RequestElevation(M195PostbootTicketContract.ResumeArgument))
                            return 0;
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
                                UserSid = identity.User?.Value
                            });
                        }
                        catch (IOException) { /* existing or unavailable receipt; do not claim success */ }
                        catch (UnauthorizedAccessException) { }
                        accepted = MessageBox.Show(
                            "No check performed. Installation validation cannot be verified automatically. Your installation has not been modified.\n\nRetry verification now?",
                            "Finesse — Installation not verified", MessageBoxButtons.YesNo,
                            MessageBoxIcon.Information) == DialogResult.Yes;
                        if (!accepted)
                        {
                            MessageBox.Show(
                                "Installation has completed, but final verification was declined. Finesse cannot automatically confirm the installation was successful. To verify later, run the following command from Windows Run (Win+R):\n\n" +
                                "\"" + exe + "\" --verify-now",
                                "Finesse — Installation not verified", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return 22;
                        }
                    }
                }
                catch (Exception)
                {
                    MessageBox.Show("Finesse could not read the pending validation transaction.",
                        "Finesse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 21;
                }
            }
            if (!elevated) return 5;
            using var postboot = new M195PostbootStatusForm();
            Application.Run(postboot);
            return postboot.ResultCode ?? 21;
        }

        if (!elevated)
            return RequestElevation(null) ? 0 : 5;

        using var gui = new M195InstallForm();
        Application.Run(gui);
        return gui.ResultCode;
    }

    private static bool RequestElevation(string? argument)
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath ??
                throw new IOException("Executable unavailable.")) {
                UseShellExecute = true, Verb = "runas",
                WorkingDirectory = Environment.SystemDirectory
            };
            if (argument is not null) start.ArgumentList.Add(argument);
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
        const string resource = "Finesse.M195.Original194Manifest";
        using Stream stream = typeof(Program).Assembly.GetManifestResourceStream(
            resource) ?? throw new InvalidDataException(
                "The original 194-file AMD manifest is missing from this Finesse build.");
        using var reader = new StreamReader(stream);
        string original = reader.ReadToEnd();
        // The original inventory validates every source SHA before any
        // signing or driver binding. The EXE contains only SHA manifests,
        // never AMD original INF/DAT/SYS/DLL/CAT bytes.
        _ = Amd26111SourceInventory.ParsePinned26111(original);
        return original;
    }

    internal static async Task<M195WindowsFullLifecycleActions> CreateActionsAsync(
        string sessionRoot, IProgress<string>? toolProgress,
        IProgress<string>? identifiedDevice, CancellationToken token,
        IProgress<(long Copied, long Total)>? downloadProgress = null,
        bool installAdrenalin = true)
    {
        // The exact physical display adapter is read-only inspected before
        // composing its corresponding frozen 26/30/28 policy; never use a
        // manual profile selector or a wildcard hardware match.
        var gpu = M195WindowsGpuInventory.RequireUniqueExactGpu(
            await M195WindowsGpuInventory.EnumerateAsync(token));
        identifiedDevice?.Report(gpu.Profile.Id switch
        {
            "LegionGo1" => "Lenovo Legion Go 1",
            "LegionGoS-Z1Extreme" => "Lenovo Legion Go S — Z1 Extreme",
            "LegionGo2-Z2Extreme" => "Lenovo Legion Go 2 — Z2 Extreme",
            _ => gpu.Profile.Id
        });
        string policy = M195FrozenProfileRegistryPolicies.RequireAuthorized(
            gpu.Profile);
        string workspace = Path.GetFullPath(sessionRoot);
        Directory.CreateDirectory(workspace);
        M195PinnedToolBootstrap.Tools tools =
            await M195PinnedToolBootstrap.EnsureAsync(
                cacheRoot: Path.Combine(workspace, "Tools"), toolProgress, token);
        var preparer = new M195WindowsPreparationActions.Settings(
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
            UsePersistentAmdCache: true);

        var settings = new M195WindowsFullLifecycleActions.Settings(
            preparer, tools.SignToolExe,
            tools.Portable7ZipReleaseExe,
            Path.Combine(workspace, "SoftwareExtraction"),
            Path.Combine(workspace, "SoftwareInstallEvidence"),
            Path.Combine(workspace, "PrebootRecoveryEvidence"),
            Path.Combine(workspace, "ScopedCleanupEvidence"), installAdrenalin);
        return new M195WindowsFullLifecycleActions(settings);
    }

    internal static string NewSessionRoot() =>
        Path.Combine(FinessePaths.SessionsRoot(),
            "Finesse-" + Guid.NewGuid().ToString("N"));
}
