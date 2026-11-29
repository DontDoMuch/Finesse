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
             !M195PostbootDispatch.IsExactResumeCommand(args)))
            return 2;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        bool elevated = new WindowsPrincipal(identity).IsInRole(
            WindowsBuiltInRole.Administrator);

        if (args.Length == 1)
        {
            // A limited logon task displays consent before requesting elevation.
            // The protected staged host and SID-bound ticket are checked even
            // before consent; the elevated child independently checks again.
            if (!elevated)
            {
                try
                {
                    string exe = Environment.ProcessPath ?? throw new IOException("Executable unavailable.");
                    var state = M195WindowsPostbootRegistration.ReadStagedStateAsync(
                        exe, CancellationToken.None).GetAwaiter().GetResult();
                    if (!M195PostbootTicketContract.IsNewBoot(state.Pending.RegisteredBootIdentity,
                            M195PostbootTicketContract.CurrentBootUtc()))
                        return 21;
                    if (MessageBox.Show("Finesse requires administrator permission for one final validation check. Would you like to proceed?",
                        "Finesse — Final installation verification", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        if (RequestElevation(M195PostbootTicketContract.ResumeArgument))
                            return 0;
                    }
                    MessageBox.Show("No check performed. Installation validation cannot be verified automatically. Your installation has not been modified. You may verify later by running the pending Finesse validation again.",
                        "Finesse — Installation not verified", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    // Keep the limited task for a later retry. No elevated
                    // cleanup or recovery is authorized by declining.
                    return 22;
                }
                catch (Exception)
                {
                    MessageBox.Show("Finesse could not read the pending validation transaction.",
                        "Finesse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 21;
                }
            }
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
        M195PinnedToolBootstrap.Tools tools =
            await M195PinnedToolBootstrap.EnsureAsync(
                cacheRoot: null, toolProgress, token);

        string workspace = Path.GetFullPath(sessionRoot);
        Directory.CreateDirectory(workspace);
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
            DownloadProgress: downloadProgress);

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
        Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.CommonApplicationData),
            "Finesse", "Sessions",
            "M195-" + Guid.NewGuid().ToString("N"));
}
