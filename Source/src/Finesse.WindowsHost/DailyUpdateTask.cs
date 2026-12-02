using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Finesse.Compatibility;

namespace Finesse.WindowsHost;

internal static class DailyUpdateTask
{
    internal const string Argument = "--check-daily-update";

    internal static bool Enabled()
    {
        string sid = CurrentSid();
        return FindTask(RootFolder(), sid) is not null;
    }

    internal static void Enable(WindowsPostbootRegistration.DurableState verified)
    {
        string sid = CurrentSid();
        if (sid != verified.RegisteredPrincipalSid)
            throw new UnauthorizedAccessException("The verified installation belongs to another Windows account.");

        string exe = FinesseRuntimeWorkspace.PreserveVerifiedUpdateHost(
            verified.StagedExecutablePath, verified.ExecutableSha256);
        dynamic scheduler = Connect();
        dynamic root = scheduler.GetFolder("\\");
        _ = FindTask(root, sid); // Refuse to replace a task with a different purpose or identity.
        dynamic definition = scheduler.NewTask(0);
        definition.RegistrationInfo.Description = "Checks once a day for verified Finesse releases and may show a notification.";
        definition.Principal.UserId = sid;
        definition.Principal.LogonType = 3; // Interactive token
        definition.Principal.RunLevel = 0; // Limited
        definition.Settings.StartWhenAvailable = true;
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.ExecutionTimeLimit = "PT5M";
        definition.Settings.MultipleInstances = 2; // Ignore overlapping checks
        dynamic trigger = definition.Triggers.Create(2); // Daily
        trigger.StartBoundary = DateTime.Today.AddDays(1).AddHours(12)
            .ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        trigger.DaysInterval = 1;
        dynamic action = definition.Actions.Create(0);
        action.Path = exe;
        action.Arguments = Argument;
        action.WorkingDirectory = Environment.SystemDirectory;
        string security = $"O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x00130089;;;{sid})";
        const int createOrUpdate = 6;
        const int keepExactAccessRules = 16;
        root.RegisterTaskDefinition(TaskName(sid), definition, createOrUpdate | keepExactAccessRules,
            sid, null, 3, security);
        dynamic? task = FindTask(root, sid);
        if (task is null || !string.Equals((string)task.Definition.Actions.Item(1).Path,
                exe, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Windows did not confirm the daily update task.");
    }

    internal static void Disable()
    {
        string sid = CurrentSid();
        dynamic root = RootFolder();
        if (FindTask(root, sid) is not null)
            root.DeleteTask(TaskName(sid), 0);
        if (FindTask(root, sid) is not null)
            throw new IOException("Windows did not remove the daily update task.");
    }

    internal static void NotifyIfAvailable()
    {
        FinesseUpdater.VerifiedUpdate? update;
        try
        {
            if (!Enabled()) return;
            using var updater = new FinesseUpdater();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            update = Task.Run(() => updater.CheckAsync(typeof(DailyUpdateTask).Assembly.GetName().Version!,
                timeout.Token)).GetAwaiter().GetResult();
            if (update is not null && !Enabled()) return;
        }
        catch (Exception error) when (FinesseUpdater.IsUpdateError(error) || error is COMException)
        {
            return;
        }
        if (update is null) return;

        bool open = false;
        using (var context = new ApplicationContext())
        using (var icon = new NotifyIcon { Icon = SystemIcons.Information, Text = "Finesse", Visible = true })
        using (var timer = new System.Windows.Forms.Timer { Interval = 20_000 })
        {
            icon.BalloonTipClicked += (_, _) => { open = true; context.ExitThread(); };
            timer.Tick += (_, _) => context.ExitThread();
            icon.ShowBalloonTip(15_000, "Finesse update available",
                $"Finesse {update.Version} is available. Open Finesse to review the update.", ToolTipIcon.Info);
            timer.Start();
            Application.Run(context);
        }

        if (open)
        {
            using var gui = new InstallForm(openUpdates: true);
            Application.Run(gui);
        }
    }

    private static string CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new UnauthorizedAccessException("Windows account unavailable.");
    }

    private static string TaskName(string sid) => $"BYOF Finesse Daily Updates {sid}";

    private static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic scheduler = Activator.CreateInstance(type)!;
        scheduler.Connect();
        return scheduler;
    }

    private static dynamic RootFolder() => Connect().GetFolder("\\");

    private static dynamic? FindTask(dynamic root, string sid)
    {
        dynamic task;
        try { task = root.GetTask(TaskName(sid)); }
        catch (COMException ex) when ((uint)ex.HResult == 0x80070002) { return null; }

        dynamic definition = task.Definition;
        string principal = definition.Principal.UserId;
        if (!principal.StartsWith("S-1-", StringComparison.Ordinal))
            principal = new NTAccount(principal).Translate(typeof(SecurityIdentifier)).Value;
        if (principal != sid || definition.Principal.RunLevel != 0 || definition.Principal.LogonType != 3 ||
            definition.Triggers.Count != 1 || definition.Triggers.Item(1).Type != 2 ||
            definition.Triggers.Item(1).DaysInterval != 1 || definition.Actions.Count != 1 ||
            definition.Actions.Item(1).Arguments != Argument)
            throw new InvalidDataException("The daily update task has an unexpected definition.");
        string path = definition.Actions.Item(1).Path;
        string? parent = Path.GetDirectoryName(path);
        if (parent is null || Path.GetFileName(path) != "Finesse.exe" ||
            !PostbootTicketContract.IsSha(Path.GetFileName(parent)) ||
            !string.Equals(Path.GetDirectoryName(parent), Path.Combine(FinessePaths.RuntimeRoot(), "DailyUpdate"),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The daily update task points outside the Finesse update folder.");
        return task;
    }
}
