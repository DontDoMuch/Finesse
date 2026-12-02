using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Finesse.Compatibility;

/// <summary>
/// Frozen M182 / M155 postboot one-shot registration. Internal only, NOT
/// invoked by the public GUI. No restart occurs during RegisterAsync.
/// </summary>
internal static class WindowsPostbootRegistration
{
    internal sealed record DurableState(
        LifecycleSequence.PendingPostboot Pending,
        string ExecutableSha256, string StagedExecutablePath,
        string TaskName, string RegisteredPrincipalSid,
        string RegisteredAtUtc, bool TaskReadbackVerified,
        string? SourceSessionWorkspace = null);

    internal sealed record Registration(
        LifecycleSequence.RegisteredPostboot Result,
        string TaskName, string StagedExecutable, string StateFile,
        string ReceiptFile, string ExecutableSha256);

    internal static async Task<Registration> RegisterAsync(
        LifecycleSequence.PendingPostboot pending,
        LifecycleSequence.AssignedDriver original,
        LifecycleSequence.Baseline baseline,
        string evidenceRoot, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Step 11 requires Windows.");
        PostbootTicketContract.RequireValid(pending);
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(baseline);
        if (pending.OriginalPublishedInf != original.PublishedInf ||
            pending.OriginalDriverVersion != original.Version ||
            (baseline.Verified &&
             (!string.Equals(pending.VerifiedBackupDirectory,
                 baseline.VerifiedExportDirectory, StringComparison.OrdinalIgnoreCase) ||
              !string.Equals(baseline.RecoveryInf, original.PublishedInf,
                 StringComparison.OrdinalIgnoreCase))) ||
            (!baseline.Verified && pending.VerifiedBackupDirectory is not null))
            throw new InvalidDataException("FINESSE_STEP11_ORIGINAL_DRIVER_OR_BACKUP_TICKET_DRIFT");
        using (var user = WindowsIdentity.GetCurrent())
        {
            if (!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                throw new UnauthorizedAccessException("FINESSE_STEP11_ADMIN_REQUIRED");
        }
        string sid = WindowsIdentity.GetCurrent().User?.Value ??
            throw new InvalidDataException("FINESSE_STEP11_USER_SID_UNAVAILABLE");
        string running = Environment.ProcessPath ??
            throw new InvalidDataException("FINESSE_STEP11_CURRENT_EXECUTABLE_UNKNOWN");
        running = Path.GetFullPath(running);
        PostbootTicketContract.RequireFinesseHostImage(running);
        RequireNoReparse(running);
        if (!File.Exists(running) ||
            !string.Equals(Path.GetExtension(running), ".exe",
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_STEP11_CURRENT_EXE_REQUIRED");
        string sha = Hash(running);
        string root = Path.Combine(
            FinessePaths.RuntimeRoot(), "Postboot", sha, pending.TransactionId);
        RequireNoReparse(Path.GetDirectoryName(root)!);
        if (Directory.Exists(root) || File.Exists(root))
            throw new IOException("FINESSE_STEP11_TRANSACTION_ALREADY_STAGED");
        string task = PostbootTicketContract.TaskName(pending.TransactionId);
        string evidenceFolder = Path.GetFullPath(evidenceRoot);
        RequireNoReparse(Path.GetDirectoryName(evidenceFolder)!);
        string sessionWorkspace = Path.GetDirectoryName(evidenceFolder) ??
            throw new InvalidDataException("FINESSE_STEP11_SESSION_ROOT_MISSING");
        string allowedSessionBase = Path.GetFullPath(FinessePaths.SessionsRoot()) + Path.DirectorySeparatorChar;
        if (!sessionWorkspace.StartsWith(allowedSessionBase,
                StringComparison.OrdinalIgnoreCase) ||
            !Directory.Exists(sessionWorkspace))
            throw new InvalidDataException("FINESSE_STEP11_UNEXPECTED_SESSION_WORKSPACE");
        RequireNoReparse(sessionWorkspace);
        if (Directory.Exists(evidenceFolder) || File.Exists(evidenceFolder))
            throw new IOException("FINESSE_STEP11_EVIDENCE_ALREADY_EXISTS");
        Directory.CreateDirectory(evidenceFolder);
        FinesseRuntimeWorkspace.CreateFreshPostboot(root);
        string stagedExe = Path.Combine(root, PostbootTicketContract.ExecutableName);
        string stateFile = Path.Combine(root, PostbootTicketContract.StateFileName);
        string receiptFile = Path.Combine(evidenceFolder, "Finesse-Step11-Registration.json");
        string status = "STAGING";
        string stdout = "", stderr = "";
        int? exit = null;
        var state = new DurableState(pending, sha, stagedExe, task,
            sid, DateTimeOffset.UtcNow.ToString("O"), false, sessionWorkspace);
        try
        {
            File.Copy(running, stagedExe, overwrite: false);
            if (!string.Equals(Hash(stagedExe), sha, StringComparison.Ordinal))
                throw new InvalidDataException("FINESSE_STEP11_STAGED_EXECUTABLE_SHA_MISMATCH");
            await WriteNewAsync(stateFile, state, token);
            FinesseRuntimeWorkspace.VerifyPostbootFiles(stagedExe, stateFile);
            if (!File.Exists(stateFile))
                throw new InvalidDataException("FINESSE_STEP11_PENDING_TICKET_NOT_DURABLE");
            var reread = JsonSerializer.Deserialize<DurableState>(
                await File.ReadAllTextAsync(stateFile, token));
            if (reread is null || reread.Pending != pending ||
                reread.ExecutableSha256 != sha ||
                reread.TaskName != task || reread.RegisteredPrincipalSid != sid ||
                !string.Equals(reread.SourceSessionWorkspace, sessionWorkspace,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("FINESSE_STEP11_TICKET_READBACK_CHANGED");
            status = "REGISTERING_TASK";
            EnsureSilentLauncher();
            var executed = await RunPowerShellAsync(BuildRegistrationScript(
                SystemScriptHostPath(), task, sid),
                TimeSpan.FromMinutes(3), token, BuildScheduledLauncherArguments(state));
            exit = executed.ExitCode;
            stdout = executed.Stdout;
            stderr = executed.Stderr;
            if (exit != 0 ||
                !stdout.Contains("FINESSE_POSTBOOT_TASK_VERIFIED=", StringComparison.Ordinal))
                throw new InvalidDataException("FINESSE_STEP11_TASK_NOT_VERIFIED");
            // The staging receipt cannot claim a verified task before the
            // actual native scheduler readback. Promote only after success.
            string confirmed = stateFile + ".confirmed";
            await WriteNewAsync(confirmed, state with { TaskReadbackVerified = true },
                CancellationToken.None);
            File.Move(confirmed, stateFile, overwrite: true);
            FinesseRuntimeWorkspace.VerifyPostbootFiles(stagedExe, stateFile);
            if (Hash(stateFile) != ConfirmedStateSha256(state))
                throw new InvalidDataException("FINESSE_POSTBOOT_CONFIRMED_STATE_HASH_MISMATCH");
            await VerifyRegisteredTaskAsync(state, CancellationToken.None);
            status = "REGISTERED_PENDING_SINGLE_RESTART";
            await WriteNewAsync(receiptFile, new {
                Schema = "Finesse.Step11Registration.v1",
                Status = status, Pending = pending, TaskName = task,
                StagedExecutable = stagedExe, ExecutableSha256 = sha,
                StateFile = stateFile, SourceSessionWorkspace = sessionWorkspace,
                PrincipalSid = sid, TaskExitCode = exit,
                TaskStdout = stdout[..Math.Min(stdout.Length, 20000)],
                TaskStderr = stderr[..Math.Min(stderr.Length, 20000)],
                RestartRequested = false, AmdSoftwareRequested = pending.InstallAdrenalin,
                AmdSoftwareVerifiedBeforeRegistration = pending.InstallAdrenalin ? (bool?)true : null,
                FirstPostbootObservationCaptured = false
            }, CancellationToken.None);
            return new Registration(new(pending.TransactionId, true),
                task, stagedExe, stateFile, receiptFile, sha);
        }
        catch (Exception error)
        {
            status = "FAILED_OR_INCOMPLETE_NO_RESTART";
            // A native Task Scheduler command may succeed then fail during
            // readback or evidence writing. Do not orphan an elevated logon
            // task if the preboot transaction is going to abort/recover.
            bool taskCleanupVerified = false;
            string? taskCleanupWarning = null;
            try
            {
                await UnregisterVerifiedTaskAsync(state, CancellationToken.None);
                taskCleanupVerified = true;
            }
            catch (Exception cleanupError)
            {
                taskCleanupWarning = cleanupError.GetType().Name + ": " +
                    cleanupError.Message;
            }
            try
            {
                await WriteNewAsync(Path.Combine(evidenceFolder,
                    "Finesse-Step11-Registration-Failure.json"), new {
                    Schema = "Finesse.Step11RegistrationFailure.v1",
                    Status = status, Failure = error.ToString(),
                    TaskName = task, StateFile = stateFile,
                    RegistrationExitCode = exit,
                    TaskCleanupVerified = taskCleanupVerified,
                    TaskCleanupWarning = taskCleanupWarning,
                    TaskStdout = stdout[..Math.Min(stdout.Length, 20000)],
                    TaskStderr = stderr[..Math.Min(stderr.Length, 20000)],
                    RestartRequested = false
                }, CancellationToken.None);
            }
            catch { /* never hide the original failure */ }
            throw;
        }
    }

    internal static async Task RequestSingleRestartAsync(
        Registration registered, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Restart requires Windows.");
        ArgumentNullException.ThrowIfNull(registered);
        if (!registered.Result.RegistrationVerified ||
            !File.Exists(registered.StateFile) ||
            !File.Exists(registered.StagedExecutable) ||
            Hash(registered.StagedExecutable) != registered.ExecutableSha256)
            throw new InvalidDataException("FINESSE_STEP11_REGISTERED_BINARY_NOT_VERIFIED");
        string ledger = Path.Combine(
            Path.GetDirectoryName(registered.ReceiptFile)!,
            "Finesse-Step11-SingleRestartRequest.json");
        // CreateNew means a second request in the same transaction is forbidden,
        // including when Windows' response to the first request was uncertain.
        await WriteNewAsync(ledger, new {
            Schema = "Finesse.OneRestartRequest.v1",
            RegisteredTransaction = registered.Result.TransactionId,
            CreatedUtc = DateTimeOffset.UtcNow,
            TaskName = registered.TaskName, RestartCommand = "shutdown /r /t 10",
            AcceptedByWindows = (bool?)null, MayAlreadyBeScheduled = true
        }, token);
        string shutdown = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "shutdown.exe");
        using var process = Process.Start(new ProcessStartInfo(shutdown) {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "/r", "/t", "10",
                "/c", "Finesse: restarting once for final graphics driver verification." }
        }) ?? throw new IOException("FINESSE_STEP11_SHUTDOWN_DID_NOT_START");
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0)
            throw new IOException("FINESSE_STEP11_SHUTDOWN_REJECTED_" + process.ExitCode);
        string accepted = ledger + ".accepted";
        await WriteNewAsync(accepted, new {
            Schema = "Finesse.RestartAccepted.v1",
            RegisteredTransaction = registered.Result.TransactionId,
            AcceptedUtc = DateTimeOffset.UtcNow,
            ShutdownExitCode = process.ExitCode
        }, CancellationToken.None);
    }

    internal static async Task<DurableState> ReadStagedStateAsync(
        string runningExecutable, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Postboot state requires Windows.");
        string exe = Path.GetFullPath(runningExecutable);
        RequireNoReparse(exe);
        string directory = Path.GetDirectoryName(exe) ??
            throw new InvalidDataException("FINESSE_STEP12_EXE_DIRECTORY_MISSING");
        string root = Path.GetFullPath(Path.Combine(
            FinessePaths.RuntimeRoot(), "Postboot")) + Path.DirectorySeparatorChar;
        if (!exe.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(exe) != PostbootTicketContract.ExecutableName)
            throw new InvalidDataException("FINESSE_STEP12_NOT_STAGED_EXECUTABLE");
        string statePath = Path.Combine(directory,
            PostbootTicketContract.StateFileName);
        string legacyPath = Path.Combine(directory, PostbootTicketContract.LegacyStateFileName);
        bool currentExists = File.Exists(statePath);
        bool legacyExists = File.Exists(legacyPath);
        if (currentExists == legacyExists)
            throw new InvalidDataException("FINESSE_POSTBOOT_STATE_MISSING_OR_AMBIGUOUS");
        if (legacyExists) statePath = legacyPath;
        RequireNoReparse(statePath);
        FinesseRuntimeWorkspace.VerifyPostbootFiles(exe, statePath);
        var state = JsonSerializer.Deserialize<DurableState>(
            await File.ReadAllTextAsync(statePath, token)) ??
            throw new InvalidDataException("FINESSE_STEP12_STATE_EMPTY");
        PostbootTicketContract.RequireValid(state.Pending);
        string sid = WindowsIdentity.GetCurrent().User?.Value ??
            throw new InvalidDataException("FINESSE_STEP12_NO_USER_SID");
        if (!string.Equals(Path.GetFileName(directory), state.Pending.TransactionId, StringComparison.Ordinal) ||
            !string.Equals(Path.GetFileName(Path.GetDirectoryName(directory)), state.ExecutableSha256, StringComparison.Ordinal) ||
            !state.TaskReadbackVerified ||
            !PostbootTicketContract.MatchesTaskName(state.TaskName, state.Pending.TransactionId, legacyExists) ||
            !state.StagedExecutablePath.Equals(exe, StringComparison.OrdinalIgnoreCase) ||
            !state.RegisteredPrincipalSid.Equals(sid, StringComparison.Ordinal) ||
            !PostbootTicketContract.IsSha(state.ExecutableSha256) ||
            !string.Equals(Hash(exe), state.ExecutableSha256,
                StringComparison.Ordinal))
            throw new InvalidDataException("FINESSE_STEP12_BINARY_OR_TASK_IDENTITY_CHANGED");
        if (!string.IsNullOrWhiteSpace(state.SourceSessionWorkspace))
        {
            string allowed = Path.GetFullPath(FinessePaths.SessionsRoot()) + Path.DirectorySeparatorChar;
            string original = Path.GetFullPath(state.SourceSessionWorkspace);
            if (!original.StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("FINESSE_STEP12_PREBOOT_WORKSPACE_OUTSIDE_SESSION");
            RequireNoReparse(original);
            FinesseRuntimeWorkspace.VerifySession(original);
        }
        if (Hash(statePath) != ConfirmedStateSha256(state))
            throw new InvalidDataException("FINESSE_POSTBOOT_STATE_HASH_MISMATCH");
        await VerifyRegisteredTaskAsync(state, token);
        return state;
    }

    internal static async Task WriteNewAsync(string path, object data,
        CancellationToken token)
    {
        using var file = new FileStream(path, FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
        await JsonSerializer.SerializeAsync(file, data,
            new JsonSerializerOptions { WriteIndented = true }, token);
        await file.FlushAsync(token);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunPowerShellAsync(
        string script, TimeSpan timeout, CancellationToken token, string? taskArguments = null)
    {
        string ps = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        var info = new ProcessStartInfo(ps) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (taskArguments is not null) info.Environment["FINESSE_TASK_ACTION_ARGUMENTS"] = taskArguments;
        foreach (string argument in new[] {
            "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ??
            throw new IOException("FINESSE_STEP11_POWERSHELL_DID_NOT_START");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(limit.Token));
            return (process.ExitCode, output.Result, errors.Result);
        }
        catch
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync(CancellationToken.None);
            }
            throw;
        }
    }

    private static string SystemPowerShellPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "System32", "WindowsPowerShell", "v1.0", "powershell.exe");

    internal static string ConfirmedStateSha256(DurableState state) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            state with { TaskReadbackVerified = true },
            new JsonSerializerOptions { WriteIndented = true })));

    internal static string BuildPostbootLauncherArguments(DurableState state)
    {
        static string Enc(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        // The existing limited task contains the independent hash pins.
        // Hold read handles denying file writes/deletion during consent.
        const string script = """
            $ErrorActionPreference='Stop'
            function Decode([string]$v) {[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($v))}
            $exe=Decode('@EXE@')
            $state=Decode('@STATE@')
            $h1=$null
            $h2=$null
            $sha=$null
            try {
              $h1=[IO.File]::Open($exe,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
              $h2=[IO.File]::Open($state,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
              $sha=[Security.Cryptography.SHA256]::Create()
              $exeHash=[BitConverter]::ToString($sha.ComputeHash($h1)).Replace('-','')
              $stateHash=[BitConverter]::ToString($sha.ComputeHash($h2)).Replace('-','')
              if($exeHash -cne '@EXEHASH@' -or $stateHash -cne '@STATEHASH@') {throw 'FINESSE_POSTBOOT_LAUNCH_HASH_MISMATCH'}
              $child=Start-Process -FilePath $exe -ArgumentList '--postboot-consent' -WorkingDirectory ([Environment]::SystemDirectory) -PassThru
              try {$child.WaitForExit()} finally {$child.Dispose()}
            } finally {
              if($sha) {$sha.Dispose()}
              if($h2) {$h2.Dispose()}
              if($h1) {$h1.Dispose()}
            }
            """;
        string expanded = script.Replace("@EXE@", Enc(state.StagedExecutablePath), StringComparison.Ordinal)
            .Replace("@STATE@", Enc(Path.Combine(Path.GetDirectoryName(state.StagedExecutablePath)!,
                PostbootTicketContract.StateFileName)), StringComparison.Ordinal)
            .Replace("@EXEHASH@", state.ExecutableSha256, StringComparison.Ordinal)
            .Replace("@STATEHASH@", ConfirmedStateSha256(state), StringComparison.Ordinal);
        return "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " +
            Convert.ToBase64String(Encoding.Unicode.GetBytes(expanded));
    }

    // WScript is a GUI-subsystem Windows host. The fixed, admin-owned
    // wrapper only launches the existing independently pinned PowerShell
    // action with SW_HIDE and waits; it never runs the installer directly.
    internal const string SilentLauncherScript = """
        if (WScript.Arguments.length !== 1) WScript.Quit(2);
        var payload = String(WScript.Arguments.Item(0));
        if (!/^[A-Za-z0-9+\/]+={0,2}$/.test(payload)) WScript.Quit(2);
        var fs = new ActiveXObject("Scripting.FileSystemObject");
        var shell = new ActiveXObject("WScript.Shell");
        var ps = fs.BuildPath(fs.GetParentFolderName(WScript.FullName),
            "WindowsPowerShell\\v1.0\\powershell.exe");
        WScript.Quit(shell.Run('"' + ps + '" -NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand ' + payload, 0, true));
        """;

    private static string SystemScriptHostPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "wscript.exe");

    private static string SilentLauncherPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Finesse-PostbootLauncher-v1", "Launch.js");

    internal static string BuildScheduledLauncherArguments(DurableState state) =>
        "//B //Nologo //E:JScript \"" + SilentLauncherPath() + "\" " +
        BuildPostbootLauncherArguments(state).Split(' ')[^1];

    private static void EnsureSilentLauncher()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        string path = SilentLauncherPath();
        string directory = Path.GetDirectoryName(path)!;
        string parent = Path.GetDirectoryName(directory)!;
        RequireNoReparse(parent);
        FinesseRuntimeCleanup.RequireProtectedAcl(new DirectoryInfo(parent), false, false);
        if (!Directory.Exists(directory))
        {
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            var acl = new System.Security.AccessControl.DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.SetOwner(admins);
            foreach (var sid in new[] { admins, system, users })
                acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(sid,
                    sid.Equals(users) ? System.Security.AccessControl.FileSystemRights.ReadAndExecute :
                        System.Security.AccessControl.FileSystemRights.FullControl,
                    System.Security.AccessControl.InheritanceFlags.ContainerInherit |
                        System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                    System.Security.AccessControl.PropagationFlags.None,
                    System.Security.AccessControl.AccessControlType.Allow));
            System.IO.FileSystemAclExtensions.Create(new DirectoryInfo(directory), acl);
        }
        RequireNoReparse(directory);
        FinesseRuntimeCleanup.RequireProtectedAcl(new DirectoryInfo(directory), true, false);
        if (!File.Exists(path))
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(Encoding.ASCII.GetBytes(SilentLauncherScript));
            var file = new FileInfo(path);
            var acl = System.IO.FileSystemAclExtensions.GetAccessControl(file);
            acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            System.IO.FileSystemAclExtensions.SetAccessControl(file, acl);
        }
        VerifySilentLauncher();
    }

    private static void VerifySilentLauncher()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        string path = SilentLauncherPath();
        RequireNoReparse(path);
        string directory = Path.GetDirectoryName(path)!;
        FinesseRuntimeCleanup.RequireProtectedAcl(new DirectoryInfo(Path.GetDirectoryName(directory)!), false, false);
        FinesseRuntimeCleanup.RequireProtectedAcl(new DirectoryInfo(directory), true, false);
        FinesseRuntimeCleanup.RequireProtectedAcl(new FileInfo(path), true, false);
        if (!File.Exists(SystemScriptHostPath()) || !File.Exists(SystemPowerShellPath()) ||
            !File.ReadAllBytes(path).SequenceEqual(Encoding.ASCII.GetBytes(SilentLauncherScript)))
            throw new InvalidDataException("FINESSE_POSTBOOT_SILENT_LAUNCHER_CHANGED");
    }

    private static async Task VerifyRegisteredTaskAsync(DurableState state, CancellationToken token)
    {
        VerifySilentLauncher();
        static string Enc(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        const string script = """
            $ErrorActionPreference='Stop'
            function Decode([string]$v) {[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($v))}
            $taskName=Decode('@TASK@')
            $exe=Decode('@EXE@')
            $arguments=$env:FINESSE_TASK_ACTION_ARGUMENTS
            $sid=Decode('@SID@')
            $scheduler=New-Object -ComObject 'Schedule.Service'
            $scheduler.Connect()
            $task=$scheduler.GetFolder('\').GetTask($taskName)
            $descriptor=[Security.AccessControl.RawSecurityDescriptor]::new([string]$task.GetSecurityDescriptor(5))
            if($descriptor.Owner.Value -notin @('S-1-5-18','S-1-5-32-544') -or -not $descriptor.DiscretionaryAcl) {throw 'FINESSE_TASK_UNTRUSTED_OWNER'}
            $userReadDelete=$false
            foreach($ace in $descriptor.DiscretionaryAcl) {
              if($ace -isnot [Security.AccessControl.CommonAce] -or $ace.AceQualifier -ne [Security.AccessControl.AceQualifier]::AccessAllowed) {throw 'FINESSE_TASK_UNEXPECTED_ACE'}
              $who=$ace.SecurityIdentifier.Value
              if($who -in @('S-1-5-18','S-1-5-32-544')) {continue}
              if($who -ne $sid -or $ace.AccessMask -ne 0x00130089) {throw 'FINESSE_TASK_UNTRUSTED_WRITE_ACCESS'}
              $userReadDelete=$true
            }
            if(-not $userReadDelete) {throw 'FINESSE_TASK_USER_PERMISSION_MISSING'}
            $definition=$task.Definition
            if($definition.Actions.Count -ne 1 -or
               $definition.Actions.Item(1).Path -ine $exe -or
               $definition.Actions.Item(1).Arguments -cne $arguments -or
               $definition.Principal.RunLevel -ne 0 -or
               $definition.Principal.LogonType -ne 3) {throw 'FINESSE_TASK_LAUNCH_ANCHOR_CHANGED'}
            $principal=[string]$definition.Principal.UserId
            if($principal -notmatch '^S-1-\d+(?:-\d+)+$') {
              $principal=([Security.Principal.NTAccount]::new($principal)).Translate([Security.Principal.SecurityIdentifier]).Value
            }
            if($principal -ne $sid) {throw 'FINESSE_TASK_PRINCIPAL_CHANGED'}
            Write-Output 'FINESSE_TASK_LAUNCH_ANCHOR_VERIFIED'
            """;
        string expanded = script.Replace("@TASK@", Enc(state.TaskName), StringComparison.Ordinal)
            .Replace("@EXE@", Enc(SystemScriptHostPath()), StringComparison.Ordinal)
            .Replace("@SID@", Enc(state.RegisteredPrincipalSid), StringComparison.Ordinal);
        var result = await RunPowerShellAsync(expanded, TimeSpan.FromMinutes(1), token,
            BuildScheduledLauncherArguments(state));
        if (result.ExitCode != 0 || !result.Stdout.Contains("FINESSE_TASK_LAUNCH_ANCHOR_VERIFIED", StringComparison.Ordinal))
            throw new InvalidDataException("FINESSE_POSTBOOT_SCHEDULER_ANCHOR_NOT_VERIFIED");
    }

    private static string BuildRegistrationScript(
        string exe, string task, string sid)
    {
        static string Enc(string value) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        const string script = """
            $ErrorActionPreference='Stop'
            function Decode([string]$value) {
              [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($value))
            }
            $exe=Decode('@EXE@')
            $arguments=$env:FINESSE_TASK_ACTION_ARGUMENTS
            $taskName=Decode('@TASK@')
            $expectedSid=Decode('@SID@')
            $sessionId=(Get-Process -Id $PID).SessionId
            $shellSids=@()
            try {
              $shellSids=@(Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" -ErrorAction Stop |
                Where-Object { $_.SessionId -eq $sessionId } | ForEach-Object {
                  $owner=Invoke-CimMethod -InputObject $_ -MethodName GetOwnerSid -ErrorAction Stop
                  if($owner.ReturnValue -eq 0 -and $owner.Sid) {[string]$owner.Sid}
                } | Sort-Object -Unique)
            } catch { $shellSids=@() }
            if($shellSids.Count -gt 1) {throw 'FINESSE_STEP11_DESKTOP_IDENTITY_AMBIGUOUS'}
            $sid=$expectedSid
            if($shellSids.Count -eq 1) {$sid=[string]$shellSids[0]}
            if($sid -ne $expectedSid -or
               [Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne $expectedSid) {
              throw 'FINESSE_STEP11_INTERACTIVE_USER_DIFFERS_FROM_ELEVATED_ACCOUNT'
            }
            $already=Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
            if($already) {throw 'FINESSE_STEP11_TASK_ALREADY_EXISTS'}
            $action=New-ScheduledTaskAction -Execute $exe -Argument $arguments -WorkingDirectory (Split-Path -Parent $exe)
            $trigger=New-ScheduledTaskTrigger -AtLogOn -User $sid
            $expires=[DateTimeOffset]::UtcNow.AddHours(24)
            $trigger.EndBoundary=$expires.ToString("yyyy-MM-ddTHH:mm:ss'Z'",[Globalization.CultureInfo]::InvariantCulture)
            $principal=New-ScheduledTaskPrincipal -UserId $sid -LogonType Interactive -RunLevel Limited
            $settings=New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 20) -DeleteExpiredTaskAfter (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
            Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -ErrorAction Stop | Out-Null
            # Only the new transaction task is changed. The exact user gets
            # read/delete, not write or ownership; SYSTEM and administrators own it.
            $scheduler=New-Object -ComObject 'Schedule.Service'
            $scheduler.Connect()
            $taskObject=$scheduler.GetFolder('\').GetTask($taskName)
            $sddl='O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x00130089;;;'+$sid+')'
            $taskObject.SetSecurityDescriptor($sddl,16)
            $actualDescriptor=[Security.AccessControl.RawSecurityDescriptor]::new([string]$taskObject.GetSecurityDescriptor(5))
            if($actualDescriptor.Owner.Value -notin @('S-1-5-18','S-1-5-32-544')) {throw 'FINESSE_TASK_UNTRUSTED_OWNER'}
            $actualAllow=@($actualDescriptor.DiscretionaryAcl | Where-Object {
              $_ -is [Security.AccessControl.CommonAce] -and
              $_.AceQualifier -eq [Security.AccessControl.AceQualifier]::AccessAllowed -and
              $_.SecurityIdentifier.Value -eq $sid -and
              $_.AccessMask -eq 0x00130089
            })
            if($actualAllow.Count -ne 1) {throw 'FINESSE_TASK_DELETE_PERMISSION_NOT_VERIFIED'}
            foreach($ace in $actualDescriptor.DiscretionaryAcl) {
              if($ace -isnot [Security.AccessControl.CommonAce] -or $ace.AceQualifier -ne [Security.AccessControl.AceQualifier]::AccessAllowed) {throw 'FINESSE_TASK_UNEXPECTED_ACE'}
              if($ace.SecurityIdentifier.Value -in @('S-1-5-18','S-1-5-32-544')) {continue}
              if($ace.SecurityIdentifier.Value -ne $sid -or $ace.AccessMask -ne 0x00130089) {throw 'FINESSE_TASK_UNTRUSTED_WRITE_ACCESS'}
            }
            $r=Get-ScheduledTask -TaskName $taskName -ErrorAction Stop
            $actualExpiry=[DateTimeOffset]::Parse([string]$r.Triggers[0].EndBoundary,[Globalization.CultureInfo]::InvariantCulture)
            if([Math]::Abs(($actualExpiry-$expires).TotalSeconds) -gt 2 -or
               [Xml.XmlConvert]::ToTimeSpan([string]$r.Settings.DeleteExpiredTaskAfter).TotalSeconds -ne 60 -or
               $r.Settings.DisallowStartIfOnBatteries -or $r.Settings.StopIfGoingOnBatteries) {
              throw 'FINESSE_TASK_EXPIRATION_OR_POWER_POLICY_NOT_VERIFIED'
            }
            Write-Output ('FINESSE_TASK_EXPIRATION_UTC='+$actualExpiry.ToUniversalTime().ToString('O'))
            Write-Output 'FINESSE_TASK_DELETE_ACE_VERIFIED=TRUE'
            if(@($r.Actions).Count -ne 1 -or @($r.Triggers).Count -ne 1 -or
               [string]$r.Actions[0].Execute -ine $exe -or
               [string]$r.Actions[0].Arguments -cne $arguments -or
               [string]$r.Principal.RunLevel -notin @('Limited','0') -or
               [string]$r.Principal.LogonType -notin @('Interactive','InteractiveToken','3')) {
               throw 'FINESSE_STEP11_TASK_READBACK_FAILED'
            }
            $readbackSid=[string]$r.Principal.UserId
            if($readbackSid -notmatch '^S-1-\d+(?:-\d+)+$') {
              $readbackSid=([Security.Principal.NTAccount]::new($readbackSid)).Translate(
                [Security.Principal.SecurityIdentifier]).Value
            }
            if($readbackSid -ne $expectedSid) {throw 'FINESSE_STEP11_TASK_PRINCIPAL_DRIFT'}
            Write-Output ('FINESSE_POSTBOOT_TASK_VERIFIED='+$taskName)
            """;
        return script.Replace("@EXE@", Enc(exe), StringComparison.Ordinal)
            .Replace("@TASK@", Enc(task), StringComparison.Ordinal)
            .Replace("@SID@", Enc(sid), StringComparison.Ordinal);
    }

    internal static async Task UnregisterVerifiedTaskAsync(DurableState state, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Task cleanup requires Windows.");
        string ps = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        static string Enc(string value) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        string script = """
            $ErrorActionPreference='Stop'
            function Decode([string]$x) {
              [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($x))
            }
            $taskName=Decode('@TASK@')
            $exe=Decode('@EXE@')
            $expectedArguments=$env:FINESSE_TASK_ACTION_ARGUMENTS
            $sid=Decode('@SID@')
            $task=Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
            if(-not $task) {
              # Distinguish an absent task from a failed scheduler query.
              $all=@(Get-ScheduledTask -TaskPath '\' -ErrorAction Stop)
              if(@($all | Where-Object {$_.TaskName -eq $taskName}).Count -ne 0) {
                throw 'FINESSE_TASK_QUERY_INCONSISTENT'
              }
              Write-Output 'FINESSE_TASK_ABSENT'
              return
            }
            if(@($task.Actions).Count -ne 1 -or
               [string]$task.Actions[0].Execute -ine $exe -or
               [string]$task.Actions[0].Arguments -cne $expectedArguments -or
               [string]$task.Principal.RunLevel -notin @('Limited','0')) {
              throw 'FINESSE_STEP12_TASK_CLEANUP_IDENTITY_MISMATCH'
            }
            $taskSid=[string]$task.Principal.UserId
            if($taskSid -notmatch '^S-1-\d+(?:-\d+)+$') {
              $taskSid=([Security.Principal.NTAccount]::new($taskSid)).Translate(
                [Security.Principal.SecurityIdentifier]).Value
            }
            if($taskSid -ne $sid) {throw 'FINESSE_STEP12_TASK_CLEANUP_PRINCIPAL_CHANGED'}
            Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false -ErrorAction Stop
            $remaining=@(Get-ScheduledTask -TaskPath '\' -ErrorAction Stop | Where-Object {$_.TaskName -eq $taskName})
            if($remaining.Count -ne 0) {throw 'FINESSE_TASK_REMOVAL_NOT_VERIFIED'}
            Write-Output 'FINESSE_TASK_ABSENT'
            """;
        script = script.Replace("@TASK@", Enc(state.TaskName), StringComparison.Ordinal)
            .Replace("@EXE@", Enc(SystemScriptHostPath()), StringComparison.Ordinal)
            .Replace("@SID@", Enc(state.RegisteredPrincipalSid), StringComparison.Ordinal);
        var start = new ProcessStartInfo(ps) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in new[] {
            "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            start.ArgumentList.Add(arg);
        start.Environment["FINESSE_TASK_ACTION_ARGUMENTS"] = BuildScheduledLauncherArguments(state);
        using Process child = Process.Start(start) ??
            throw new IOException("FINESSE_STEP12_TASK_CLEANUP_DID_NOT_START");
        var output = child.StandardOutput.ReadToEndAsync(token);
        var errors = child.StandardError.ReadToEndAsync(token);
        await Task.WhenAll(output, errors, child.WaitForExitAsync(token));
        if (child.ExitCode != 0 || !output.Result.Contains("FINESSE_TASK_ABSENT", StringComparison.Ordinal))
            throw new InvalidDataException(
                "FINESSE_STEP12_TASK_CLEANUP_FAILED_" + child.ExitCode + ":" +
                errors.Result[..Math.Min(1024, errors.Result.Length)]);
    }
    private static string Hash(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f));
    }
    private static void RequireNoReparse(string path)
    {
        string? cursor = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(cursor))
        {
            if ((File.Exists(cursor) || Directory.Exists(cursor)) &&
                (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FINESSE_POSTBOOT_REPARSE_PATH_REJECTED");
            string? parent = Path.GetDirectoryName(cursor);
            if (string.Equals(cursor, parent, StringComparison.OrdinalIgnoreCase))
                break;
            cursor = parent;
        }
    }
}
