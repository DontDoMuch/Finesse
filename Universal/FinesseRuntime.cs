using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

internal static class FinesseRuntime
{
    internal static string WorkspaceRoot { get; private set; }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    internal static bool IsUnder(string root, string path)
    {
        if (!Path.IsPathRooted(path)) return false;
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string RequireUnder(string root, string path)
    {
        if (!IsUnder(root, path))
            throw new InvalidOperationException("Finesse requires a path under " + root + ".");
        string fullPath = Path.GetFullPath(path);
        DriverBackup.RequireOrdinaryPath(fullPath);
        return fullPath;
    }

    internal static string WorkspacePath(string path)
    {
        return RequireUnder(DriverBackup.FinesseRoot(), path);
    }

    internal static bool IsDownload(string executable, string root)
    {
        if (String.IsNullOrEmpty(executable) || !Path.IsPathRooted(executable) ||
            !String.Equals(Path.GetExtension(executable), ".exe", StringComparison.OrdinalIgnoreCase)) return false;
        string full = Path.GetFullPath(executable);
        string downloads = Path.GetDirectoryName(root);
        // Permit extracted Downloads subfolders and the Finesse root itself.
        // Never bootstrap from a managed subdirectory (including the installed copy).
        return IsUnder(downloads, full) && (!IsUnder(root, full) ||
            String.Equals(Path.GetDirectoryName(full), root, StringComparison.OrdinalIgnoreCase));
    }

    // Only the interactive entry point may bootstrap. Elevated workers still require Applications.
    internal static bool LaunchDownload(string executable)
    {
        string root = DriverBackup.ResolveFinesseRoot(IntPtr.Zero);
        if (!IsDownload(executable, root)) return false;
        DriverBackup.RequireOrdinaryPath(executable);
        string hash = DriverBackup.Hash(executable);
        string folder = Path.Combine(root, "Applications", hash);
        string target = Path.Combine(folder, "Finesse.exe");
        DriverBackup.RequireOrdinaryPath(target);
        Directory.CreateDirectory(folder);
        if (!File.Exists(target))
        {
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                File.Copy(executable, temporary);
                if (DriverBackup.Hash(temporary) != hash) throw new InvalidDataException("Installer copy failed verification.");
                try { File.Move(temporary, target); }
                catch (IOException) { if (!File.Exists(target)) throw; }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        DriverBackup.RequireOrdinaryPath(target);
        using (var locked = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (DriverBackup.Hash(target) != hash) throw new InvalidDataException("Installed copy failed verification.");
            using (var child = Process.Start(new ProcessStartInfo(target) {
                UseShellExecute = false, WorkingDirectory = folder
            }))
                if (child == null) throw new IOException("Could not start Finesse.");
        }
        return true;
    }

    internal static string SelectWorkspace(string executable, string currentRoot, Func<string> interactiveRoot)
    {
        if (IsUnder(Path.Combine(currentRoot, "Applications"), executable) || interactiveRoot == null)
            return currentRoot;
        return interactiveRoot();
    }

    internal static void Initialize(string executable, bool worker = false)
    {
        Func<string> interactiveRoot = worker ? new Func<string>(ResolveInteractiveWorkspace) : null;
        string root = SelectWorkspace(executable, DriverBackup.ResolveFinesseRoot(IntPtr.Zero), interactiveRoot);
        string app = RequireUnder(Path.Combine(root, "Applications"), executable);
        string scratch = RequireUnder(root, Path.Combine(root, "Scratch"));
        Directory.CreateDirectory(scratch);
        Environment.CurrentDirectory = Path.GetDirectoryName(app);
        Environment.SetEnvironmentVariable("TEMP", scratch, EnvironmentVariableTarget.Process);
        Environment.SetEnvironmentVariable("TMP", scratch, EnvironmentVariableTarget.Process);
        WorkspaceRoot = root;
    }

    internal static string ResolveInteractiveWorkspace()
    {
        try { return ReadDesktopWorkspace(); }
        catch (Win32Exception ex)
        {
            if (ex.NativeErrorCode != 5) throw;
            // Windows can require debug privilege to query another account's process token.
            Process.EnterDebugMode();
            try { return ReadDesktopWorkspace(); }
            finally { Process.LeaveDebugMode(); }
        }
    }

    private static string ReadDesktopWorkspace()
    {
        const uint queryProcess = 0x1000;
        const uint knownFolderTokenAccess = 0x0008 | 0x0004 | 0x0002; // Query, impersonate, duplicate
        uint processId;
        IntPtr shell = GetShellWindow();
        if (shell == IntPtr.Zero || GetWindowThreadProcessId(shell, out processId) == 0)
            throw new InvalidOperationException("Finesse could not identify the original user's Windows desktop.");
        IntPtr process = OpenProcess(queryProcess, false, processId);
        if (process == IntPtr.Zero) throw new Win32Exception();
        try
        {
            IntPtr token;
            if (!OpenProcessToken(process, knownFolderTokenAccess, out token)) throw new Win32Exception();
            try { return DriverBackup.ResolveFinesseRoot(token); }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    internal static Process StartElevatedWorker(string arguments)
    {
        string applications = Path.Combine(DriverBackup.FinesseRoot(), "Applications");
        string app = RequireUnder(applications, typeof(Program).Assembly.Location);
        return Process.Start(new ProcessStartInfo(app, arguments) {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(app)
        });
    }
}
