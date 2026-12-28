using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

// Only the adapter capability is machine-wide. Never edit the elevated user's profile.
internal static class GoRecording
{
    private const string Capability = "091577a6-b219-4adf-a77f-9effa5a8dbf2";
    private const string Profile = @"SOFTWARE\AMD\DVR";

    internal static bool Target(string instance, string family, string cpu)
    {
        var model = DeviceRules.Profile(instance ?? "");
        return model != null && model.Suffix == "Go1" && (family ?? "").Trim() == "Legion Go 8APU1"
            && (cpu ?? "").Trim() == "AMD Ryzen Z1 Extreme";
    }

    internal static bool Eligible(DeviceSnapshot device)
    {
        if (device == null || !device.WindowsSupported || device.Matches != 1 || device.ProblemCode != 0 ||
            !device.AdrenalinVerified || !DeviceRules.DriverMatches(device.Driver) ||
            device.Profile != "Legion Go 1") return false;
        return Target(device.InstanceId,
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemFamily", null) as string,
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string);
    }

    private static object Read(RegistryKey key, string name)
    {
        object value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value == null && Array.Exists(key.GetValueNames(), n => String.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(name);
        return value;
    }

    internal static void ApplyDefaults(Func<string,object> read, Action<string,object> write, Func<int> enable)
    {
        var added = new Stack<KeyValuePair<string,object>>();
        try
        {
            foreach (var item in new Dictionary<string,object> {
                { "FileEncoderType", "AV1" }, { "FileLowApuResolution", "InGame" },
                { "UsePrivatePrimaryForDWM", 0 }
            })
            {
                if (read(item.Key) != null) continue;
                added.Push(item);
                write(item.Key, item.Value);
                if (!Object.Equals(read(item.Key), item.Value)) throw new IOException(item.Key);
            }
            int status = enable();
            if (status != 0) throw new IOException("Recording capability check failed (0x" + status.ToString("X8") + ").");
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> { failure };
            foreach (var item in added)
            {
                try
                {
                    if (Object.Equals(read(item.Key), item.Value)) write(item.Key, null);
                }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count > 1) throw new AggregateException(errors);
            throw;
        }
    }

    internal static void Configure(DeviceSnapshot device)
    {
        if (!Eligible(device)) throw new InvalidOperationException("Check the current Go 1 driver and Adrenalin installation.");
        using (var key = Registry.CurrentUser.OpenSubKey(Profile, true))
        {
            if (key == null) throw new IOException("Open Adrenalin once, close it and retry.");
            foreach (string name in new[] { "DesktopRecordingEnabled", "InstantReplayEnabled", "InGameReplayEnabled",
                "InstantGifEnabled", "CameraEnabled", "AudioInputCaptureEnabled" })
            {
                var value = Read(key, name);
                if (value != null && !Object.Equals(value, 0))
                    throw new IOException("Turn off capture and replay before applying recording defaults. Check " + name + ".");
            }
            ApplyDefaults(name => Read(key, name), (name, value) => {
                if (value == null) key.DeleteValue(name, false);
                else key.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
            }, () => {
                using (var session = new InstallSession())
                    return session.Run(InstallSession.Step.Recording, device.InstanceId, device.PublishedInf);
            });
        }
    }

    internal static int Enable(string instance, string inf)
    {
        var d = DeviceProbe.Read();
        if (!Eligible(d) || d.InstanceId != instance || d.PublishedInf != inf ||
            !InstalledCatalogAudit.Check(d, (n,total) => {}).Complete) return 87;
        var path = AdapterPreferences.DriverKey(instance);
        using (var adapter = Registry.LocalMachine.OpenSubKey(path, true))
        {
            if (adapter == null || !String.Equals(Read(adapter,"InfPath") as string, inf, StringComparison.OrdinalIgnoreCase)
                || !String.Equals(Read(adapter,"MatchingDeviceId") as string, DeviceRules.Profile(instance).HardwareId, StringComparison.OrdinalIgnoreCase)
                || !Object.Equals(Read(adapter,"DVRInstallEligible"), 1)
                || !Object.Equals(Read(adapter,"dvr_runtime_component_na"), "false")
                || !Object.Equals(Read(adapter,"dvr_ui_component_na"), "false")) return 87;
            var old = Read(adapter, Capability);
            if (old != null) return Object.Equals(old, 1) ? 0 : 87;
            try
            {
                adapter.SetValue(Capability, 1, RegistryValueKind.DWord);
                adapter.Flush();
                if (!Object.Equals(Read(adapter, Capability), 1) || AdapterPreferences.DriverKey(instance) != path)
                    throw new IOException("Adapter changed during configuration.");
                return 0;
            }
            catch
            {
                if (Object.Equals(Read(adapter, Capability), 1)) adapter.DeleteValue(Capability, false);
                throw;
            }
        }
    }
}
