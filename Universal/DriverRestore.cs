using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;

internal static class DriverRestore
{
    private const uint EnumerateSingleInf = 0x00010000;
    private const uint CompatibleDrivers = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        internal uint Size;
        internal Guid Class;
        internal uint Instance;
        internal IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct InstallParams
    {
        internal uint Size, Flags, FlagsEx;
        internal IntPtr Parent, Callback, Context, FileQueue, ClassReserved;
        internal uint Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        internal string DriverPath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DriverInfo
    {
        internal uint Size, Type;
        internal IntPtr Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        internal string Description;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        internal string Manufacturer;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        internal string Provider;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Date;
        internal ulong Version;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr parent);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiOpenDeviceInfo(IntPtr set, string instance, IntPtr parent, uint flags, ref DeviceInfo device);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstallParams(IntPtr set, ref DeviceInfo device, ref InstallParams parameters);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiSetDeviceInstallParams(IntPtr set, ref DeviceInfo device, ref InstallParams parameters);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref DeviceInfo device, uint type);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiSelectBestCompatDrv(IntPtr set, ref DeviceInfo device);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetSelectedDriver(IntPtr set, ref DeviceInfo device, ref DriverInfo driver);
    [DllImport("newdev.dll", SetLastError = true)]
    private static extern bool DiInstallDevice(IntPtr parent, IntPtr set, ref DeviceInfo device, ref DriverInfo driver,
        uint flags, [MarshalAs(UnmanagedType.Bool)] out bool restart);

    private static bool Matches(DeviceSnapshot device, BackupReceipt backup, string publishedInf)
    {
        return device.WindowsSupported && device.Matches == 1 && device.ProblemCode == 0 &&
            device.InstanceId == backup.InstanceId && device.PublishedInf == publishedInf &&
            device.Driver == backup.DriverVersion;
    }

    internal static string ReportPath(Guid attempt)
    {
        return Path.Combine(DriverBackup.FinesseRoot(), "Reports", "Finesse-Restore-" + attempt.ToString("N") + ".xml");
    }

    internal static int Restore(DeviceSnapshot before, BackupReceipt backup, Guid attempt)
    {
        string args = String.Format("--restore-staged-backup \"{0}\" {1} {2} \"{3}\" {4} {5}",
            Path.GetFileName(backup.Folder), before.PublishedInf, before.Driver, before.InstanceId,
            backup.ReceiptHash, attempt.ToString("N"));
        using (var worker = FinesseRuntime.StartElevatedWorker(args))
        {
            if (worker == null) throw new IOException("The Finesse restore worker did not start.");
            worker.WaitForExit();
            return worker.ExitCode;
        }
    }

    internal static int RunWorker(string folder, string currentInf, string currentVersion, string instance,
        string receiptHash, string attempt)
    {
        Guid id;
        if (!Guid.TryParseExact(attempt, "N", out id)) return 87;
        string report = null;
        XElement evidence = null;
        try
        {
            using (var identity = WindowsIdentity.GetCurrent())
                if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;

            string path = FinesseRuntime.WorkspacePath(ReportPath(id));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            evidence = new XElement("FinesseRestore", new XAttribute("backupReceiptSha256", receiptHash),
                new XElement("PreviousInf", currentInf), new XElement("PreviousVersion", currentVersion));
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                evidence.Save(output);
            report = path;
            RestoreProgress.Write(path + ".progress", Strings.Get("verifySource"));
            var current = DeviceProbe.Read();
            if (!IsExpectedDevice(current, currentInf, currentVersion, instance))
                throw new InvalidOperationException("The active graphics driver changed before restore.");
            var backup = BackupReceipt.List(Path.Combine(DriverBackup.FinesseRoot(), "Backups"), instance)
                .SingleOrDefault(item => Path.GetFileName(item.Folder) == folder);
            if (backup == null || backup.ReceiptHash != receiptHash)
                throw new InvalidDataException("The selected backup changed. Return to the backup list and verify it again.");
            evidence.Add(new XElement("ExpectedVersion", backup.DriverVersion));
            string sourceInf = backup.VerifyRestorePackage();
#if FINESSE_LOCAL
            LocalTrust.RecoverPending();
#endif
#if FINESSE_RELEASE
            ProductionCatalog.RequireRestorePublisher(sourceInf);
#endif
            RestoreProgress.Write(path + ".progress", Strings.Get("checkStage"));
            DeviceProbe.StageRestoreComponents(backup.DriverVersion, evidence);
            if (Matches(current, backup, current.PublishedInf) &&
                VerifyPublishedBackup(backup, sourceInf, current.PublishedInf) != null)
            {
                evidence.Add(new XElement("ActiveInf", current.PublishedInf), new XElement("BindingConfirmed", true));
                return DeviceProbe.BindRestoreComponents(current, evidence);
            }
            string published = EnsureStaged(() => FindPublishedBackup(backup, sourceInf), () =>
            {
                if (!IsExpectedDevice(DeviceProbe.Read(), currentInf, currentVersion, instance))
                    throw new InvalidOperationException("The active graphics driver changed before staging.");
                RestoreProgress.Write(path + ".progress", Strings.Get("stageStore"));
                return StageBackup(sourceInf, evidence);
            });
            evidence.Add(new XElement("SelectedPublishedInf", published));
            string storeInf = VerifyPublishedBackup(backup, sourceInf, published);
            if (storeInf == null) throw new InvalidDataException("The staged driver no longer matches the backup.");
            RestoreProgress.Write(path + ".progress", String.Format(Strings.Get("switchDriver"), published));
            bool keepModes = HandheldModes.Track(current, HandheldModes.Operation.Remember, evidence);
            bool restart = SelectStagedDriver(backup.InstanceId, backup.DriverVersion, storeInf, () =>
                IsExpectedDevice(DeviceProbe.Read(), currentInf, currentVersion, instance));
            RestoreProgress.Write(path + ".progress", Strings.Get("checkCurrent"));
            var after = DeviceProbe.Read();
            for (int retry = 0; retry < 8 && !Matches(after, backup, published); retry++)
            {
                System.Threading.Thread.Sleep(500);
                after = DeviceProbe.Read();
            }
            bool verified = Matches(after, backup, published);
            if (verified && keepModes) HandheldModes.Track(after, HandheldModes.Operation.Resume, evidence);
            evidence.Add(new XElement("ActiveInf", after.PublishedInf), new XElement("BindingConfirmed", verified),
                new XElement("RestartRequested", restart), new XElement("ProblemCode", after.ProblemCode));
            return restart ? 3010 : verified ? DeviceProbe.BindRestoreComponents(after, evidence) : 13;
        }
        catch (Exception ex)
        {
            if (evidence != null) evidence.Add(new XElement("Error", ex.Message));
            var windowsError = ex as Win32Exception;
            return windowsError == null ? 13 : windowsError.NativeErrorCode;
        }
        finally
        {
            if (report != null)
            {
                try { ActivationPreview.SaveReceipt(evidence, report); }
                catch (Exception ex) { Debug.WriteLine(ex); }
            }
        }
    }

    internal static bool IsExpectedDevice(DeviceSnapshot device, string inf, string version, string instance)
    {
        return device.WindowsSupported && device.Matches == 1 &&
            (device.Backup == BackupStatus.Eligible || device.CanUseBasicDisplay) &&
            device.PublishedInf == inf && device.Driver == version && device.InstanceId == instance;
    }

    internal static bool CheckBackup(BackupReceipt backup, DeviceSnapshot device)
    {
        string sourceInf = backup.VerifyRestorePackage();
#if FINESSE_RELEASE
        ProductionCatalog.RequireRestorePublisher(sourceInf);
#endif
        SelectStagedDriver(backup.InstanceId, backup.DriverVersion, sourceInf);
        return device != null && device.ComponentsReady && Matches(device, backup, device.PublishedInf) &&
            VerifyPublishedBackup(backup, sourceInf, device.PublishedInf) != null;
    }

    internal static string EnsureStaged(Func<string> find, Func<int> stage)
    {
        string published = find();
        if (published != null) return published;
        int code = stage();
        if (code != 0) throw new Win32Exception(code);
        published = find();
        if (published == null)
            throw new InvalidDataException("Windows did not stage the verified backup and its catalog.");
        return published;
    }

    internal static int StageBackup(string sourceInf, XElement evidence)
    {
        using (var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"),
            "/add-driver \"" + sourceInf + "\"") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        }))
        {
            if (process == null) throw new IOException("Windows PnPUtil did not start.");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            evidence.Add(new XElement("StageExitCode", process.ExitCode), new XElement("StageOutput", output.Result),
                new XElement("StageErrors", errors.Result));
            return process.ExitCode;
        }
    }

    private static string FindPublishedBackup(BackupReceipt backup, string sourceInf)
    {
        if (VerifyPublishedBackup(backup, sourceInf, backup.PublishedInf) != null) return backup.PublishedInf;
        string windowsInf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        long size = new FileInfo(sourceInf).Length;
        string hash = DriverBackup.Hash(sourceInf);
        foreach (string path in Directory.EnumerateFiles(windowsInf, "oem*.inf"))
        {
            string published = Path.GetFileName(path);
            if (String.Equals(published, backup.PublishedInf, StringComparison.OrdinalIgnoreCase) ||
                new FileInfo(path).Length != size || DriverBackup.Hash(path) != hash) continue;
            if (VerifyPublishedBackup(backup, sourceInf, published) != null) return published;
        }
        return null;
    }

    private static string VerifyPublishedBackup(BackupReceipt backup, string sourceInf, string published)
    {
        if (DeviceRules.Backup(0, "Display", published) != BackupStatus.Eligible) return null;
        try
        {
            string storeInf = DriverBackup.ResolveDriverStoreInf(published);
            if (!String.Equals(Path.GetFileName(storeInf), Path.GetFileName(sourceInf), StringComparison.OrdinalIgnoreCase) ||
                DriverBackup.Hash(storeInf) != DriverBackup.Hash(sourceInf)) return null;
            DriverBackup.VerifyExport(storeInf, backup.Folder, hasReceipt: true, restore: backup);
            return storeInf;
        }
        catch (Win32Exception) { return null; }
        catch (IOException) { return null; }
    }

    // A null confirmation runs the same single-device candidate selection without installing.
    internal static bool SelectStagedDriver(string instance, string expectedVersion, string storeInf, Func<bool> confirm = null)
    {
        var set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            var device = new DeviceInfo { Size = (uint)Marshal.SizeOf(typeof(DeviceInfo)) };
            var settings = new InstallParams { Size = (uint)Marshal.SizeOf(typeof(InstallParams)) };
            var driver = new DriverInfo { Size = (uint)Marshal.SizeOf(typeof(DriverInfo)) };
            if (!SetupDiOpenDeviceInfo(set, instance, IntPtr.Zero, 0, ref device) ||
                !SetupDiGetDeviceInstallParams(set, ref device, ref settings))
                throw new Win32Exception();
            if (storeInf.Length >= 260) throw new PathTooLongException();
            settings.Flags |= EnumerateSingleInf;
            settings.DriverPath = storeInf;
            if (!SetupDiSetDeviceInstallParams(set, ref device, ref settings) ||
                !SetupDiBuildDriverInfoList(set, ref device, CompatibleDrivers) ||
                !SetupDiSelectBestCompatDrv(set, ref device) ||
                !SetupDiGetSelectedDriver(set, ref device, ref driver))
                throw new Win32Exception();
            ulong version = driver.Version;
            string selected = String.Format("{0}.{1}.{2}.{3}", version >> 48,
                (version >> 32) & 65535, (version >> 16) & 65535, version & 65535);
            if (selected != expectedVersion)
                throw new InvalidDataException("The compatible driver version differs from the selected package.");
            if (confirm == null) return false;
            if (!confirm()) throw new InvalidOperationException("The active graphics driver changed before installation.");
            bool restart;
            if (!DiInstallDevice(IntPtr.Zero, set, ref device, ref driver, 0, out restart))
                throw new Win32Exception();
            return restart;
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }
}

internal static class RestoreProgress
{
    internal static void Write(string path, string message)
    {
        try
        {
            path = FinesseRuntime.WorkspacePath(path);
            string pending = FinesseRuntime.WorkspacePath(path + ".partial");
            File.WriteAllText(pending, message);
            if (File.Exists(path)) File.Replace(pending, path, null);
            else File.Move(pending, path);
        }
        catch (IOException ex) { Debug.WriteLine(ex); }
        catch (UnauthorizedAccessException ex) { Debug.WriteLine(ex); }
    }

    internal static string Read(string path)
    {
        try
        {
            path = FinesseRuntime.WorkspacePath(path);
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
