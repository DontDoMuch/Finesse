using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

internal static class DriverBackup
{
    private static readonly Guid Downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, IntPtr token, out IntPtr path);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupGetInfDriverStoreLocation(string inf, IntPtr alternatePlatform,
        string locale, StringBuilder storeInf, int capacity, out int required);

    internal static string Export(DeviceSnapshot expected, Action<bool> onVerifying,
        Func<string, string, int> exportStep = null)
    {
        var current = DeviceProbe.Read();
        if (!current.WindowsSupported || current.Matches != 1 || current.Backup != BackupStatus.Eligible ||
            current.InstanceId != expected.InstanceId || current.PublishedInf != expected.PublishedInf ||
            current.Driver != expected.Driver)
            throw new InvalidOperationException("FINESSE_BACKUP_ACTIVE_DRIVER_CHANGED");

        string root = Path.Combine(FinesseRoot(), "Backups");
        string destination = Path.Combine(root, current.PublishedInf + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            RequireOrdinaryPath(destination);
            Directory.CreateDirectory(destination);
            RequireOrdinaryPath(destination);
            string sourceInf = ResolveDriverStoreInf(current.PublishedInf);

            if (exportStep != null)
            {
                int code = exportStep(current.PublishedInf, destination);
                if (code != 0) throw new IOException("Finesse backup worker exit code: " + code + ".");
            }
            else using (var process = FinesseRuntime.StartElevatedWorker(
                "--export-backup " + current.PublishedInf + " \"" + destination + "\""))
            {
                if (process == null) throw new IOException("FINESSE_BACKUP_EXPORT_DID_NOT_START");
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new IOException("Finesse backup worker exit code: " + process.ExitCode);
            }

            RequireOrdinaryPath(destination);
            onVerifying(true);
            var hashes = VerifyExport(sourceInf, destination);
            BackupReceipt.Save(destination, current, hashes);
#if FINESSE_RELEASE
            // Keep the export, but never report success if this build cannot restore its catalog.
            var saved = System.Linq.Enumerable.Single(BackupReceipt.List(root, current.InstanceId),
                item => item.Folder == destination);
            ProductionCatalog.RequireRestorePublisher(saved.VerifyRestorePackage());
#endif
            return destination;
        }
        catch (Win32Exception ex)
        {
            if (ex.NativeErrorCode == 1223)
                throw new IOException(destination + Environment.NewLine + ex.Message, ex);
            throw new Win32Exception(ex.NativeErrorCode, destination + Environment.NewLine + ex.Message);
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
            throw new IOException(destination + Environment.NewLine + ex.Message, ex);
        }
    }

    internal static string ResolveDriverStoreInf(string publishedInf)
    {
        var source = new StringBuilder(32768);
        int required;
        string published = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", publishedInf);
        if (!SetupGetInfDriverStoreLocation(published, IntPtr.Zero, null, source, source.Capacity, out required))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        string path = source.ToString();
        RequireOrdinaryPath(path);
        return path;
    }

    internal static string FinesseRoot()
    {
        return FinesseRuntime.WorkspaceRoot ?? ResolveFinesseRoot(IntPtr.Zero);
    }

    internal static string ResolveFinesseRoot(IntPtr token)
    {
        const uint doNotVerifyFolderExists = 0x4000;
        Guid downloads = Downloads;
        IntPtr pointer;
        int result = SHGetKnownFolderPath(ref downloads, doNotVerifyFolderExists, token, out pointer);
        try
        {
            if (result < 0) Marshal.ThrowExceptionForHR(result);
            return Path.Combine(Marshal.PtrToStringUni(pointer), "Finesse");
        }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    internal static int RunWorker(string publishedInf, string destination, string expectedDevice=null)
    {
        try
        {
            using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
                if (!new System.Security.Principal.WindowsPrincipal(identity).IsInRole(
                    System.Security.Principal.WindowsBuiltInRole.Administrator)) return 5;

            var current = DeviceProbe.Read();
            if (!current.WindowsSupported || current.Matches != 1 || current.Backup != BackupStatus.Eligible ||
                current.PublishedInf != publishedInf || (expectedDevice!=null && current.InstanceId!=expectedDevice)) return 13;
            string root = Path.Combine(FinesseRoot(), "Backups");
            string expectedParent = Path.GetDirectoryName(Path.GetFullPath(destination));
            string name = Path.GetFileName(destination);
            Guid id;
            if (!String.Equals(root, expectedParent, StringComparison.OrdinalIgnoreCase) ||
                !name.StartsWith(publishedInf + "-", StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParseExact(name.Substring(publishedInf.Length + 1), "N", out id))
                return 13;
            RequireOrdinaryPath(destination);
            if (!Directory.Exists(destination) || Directory.GetFileSystemEntries(destination).Length != 0)
                return 13;
            using (var process = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "pnputil.exe"),
                "/export-driver " + publishedInf + " \"" + destination + "\"") {
                UseShellExecute = false, CreateNoWindow = true
            }))
            {
                if (process == null) return 31;
                process.WaitForExit();
                int result = process.ExitCode;
                if (result == 0)
                {
                    var after = DeviceProbe.Read();
                    if (after.InstanceId != current.InstanceId || after.Driver != current.Driver ||
                        after.PublishedInf != publishedInf) return 13;
                    // A missing optional snapshot is handled as a partial backup in the UI.
                    try { SettingRecovery.SaveMachine(destination, after); }
                    catch (Exception ex) { Debug.WriteLine(ex); }
                }
                return result;
            }
        }
        catch (Exception ex) { return ex.HResult; }
    }

    internal static System.Collections.Generic.Dictionary<string, string> VerifyExport(string sourceInf, string destination,
        bool hasReceipt = false, BackupReceipt restore = null)
    {
        string infName = Path.GetFileName(sourceInf);
        string exported = destination;
        if (!File.Exists(Path.Combine(exported, infName)))
        {
            string[] folders = Directory.GetDirectories(destination);
            if (folders.Length != 1 || !File.Exists(Path.Combine(folders[0], infName)))
                throw new IOException("FINESSE_BACKUP_INF_MISSING: " + infName);
            exported = folders[0];
        }
        string catalog = CatalogName(sourceInf);
        if (!File.Exists(Path.Combine(exported, catalog)))
            throw new IOException("FINESSE_BACKUP_CATALOG_MISSING: " + catalog);
        var hashes = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        VerifyFiles(Path.GetDirectoryName(sourceInf), exported, root, hashes,
            hasReceipt ? Path.Combine(root, BackupReceipt.ReceiptName) : null, restore, sourceInf, Path.Combine(exported, infName));
        return hashes;
    }

    internal static string CatalogName(string inf)
    {
        var catalog = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(inf),
            @"(?im)^\s*CatalogFile(?:\.NTamd64)?\s*=\s*([\w.-]+\.cat)\s*(?:;[^\r\n]*)?$");
        if (!catalog.Success) throw new InvalidDataException("The backed-up driver has no catalog entry.");
        return catalog.Groups[1].Value;
    }

    internal static void RequireOrdinaryPath(string path)
    {
        for (var item = new DirectoryInfo(path); item != null; item = item.Parent)
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(item.FullName); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("FINESSE_BACKUP_REPARSE_PATH: " + item.FullName);
        }
    }

    private static void VerifyFiles(string source, string exported, string root,
        System.Collections.Generic.Dictionary<string, string> hashes, string receipt,
        BackupReceipt restore, string storeInf, string savedInf)
    {
        RequireOrdinaryPath(source);
        RequireOrdinaryPath(exported);
        foreach (string copy in Directory.GetFiles(exported))
        {
            if (String.Equals(copy, receipt, StringComparison.OrdinalIgnoreCase)) continue;
            string original = Path.Combine(source, Path.GetFileName(copy));
            if (!File.Exists(original) || (File.GetAttributes(copy) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("FINESSE_BACKUP_FILE_MISSING_OR_DIFFERENT: " + Path.GetFileName(original));
            string hash = Hash(copy);
            string installed = Hash(original);
            if (installed != hash)
            {
#if FINESSE_LOCAL
                if (restore == null || receipt == null ||
                    !LocalCatalog.Equivalent(restore, savedInf, storeInf, original, copy, installed, hash))
#endif
                    throw new IOException("FINESSE_BACKUP_FILE_MISSING_OR_DIFFERENT: " + Path.GetFileName(original));
            }
            hashes.Add(copy.Substring(root.Length), hash);
        }
        foreach (string folder in Directory.GetDirectories(exported))
            VerifyFiles(Path.Combine(source, Path.GetFileName(folder)), folder, root, hashes, receipt, restore, storeInf, savedInf);
    }

    internal static string Hash(string path)
    {
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }
}
