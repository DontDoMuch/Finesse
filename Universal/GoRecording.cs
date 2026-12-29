using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

// Only the adapter capability is machine-wide. Never edit the elevated user's profile.
internal static class GoRecording
{
    private const string Capability = "091577a6-b219-4adf-a77f-9effa5a8dbf2";
    private const string Profile = @"SOFTWARE\AMD\DVR";

    internal static bool Eligible(DeviceSnapshot device)
    {
        return device != null && device.SupportedHandheld && device.ProblemCode == 0 &&
            device.AdrenalinVerified && device.MsiIssue == null && DeviceRules.DriverMatches(device.Driver);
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

    internal static bool OffersRate(DeviceSnapshot device)
    {
        return device != null && device.SupportedHandheld && device.ProblemCode == 0 &&
            DeviceRules.DriverMatches(device.Driver) && device.MsiIssue == null;
    }

    internal static string RateKey(string profile)
    {
        switch (profile)
        {
            case "Low": case "Medium": case "High": return "File" + profile + "ApuFrameRate";
            case "Custom": return "FileCustomFrameRate";
            default: throw new IOException("Unknown AMD recording profile. Check Record & Stream.");
        }
    }

    internal static void ApplyRate(int fps, Func<string> active, Func<string,object> read, Action<string,object> write, bool landscape = false, Action finish = null)
    {
        if (fps == 0 && !landscape) { if (finish != null) finish(); return; }
        if (fps != 0 && fps != 30 && fps != 60 && ((fps != 120 && fps != 144) || !landscape)) throw new ArgumentOutOfRangeException("fps");
        bool high = fps == 120 || fps == 144;
        string rate = RateKey(high ? "Custom" : active());
        var wanted = new Dictionary<string,object>();
        if (landscape)
        {
            wanted[rate.Replace("FrameRate","Resolution")] = "InGame";
            wanted["UsePrivatePrimaryForDWM"] = 0;
        }
        const string marker = "FinesseOverrideFps";
        const string legacy = "FinesseOverride120";
        const string global = "OverrideEncodeFps";
        var owner = read(marker);
        var previous = read(legacy);
        var current = read(global);
        bool migrate = owner == null && Object.Equals(previous,1) && Object.Equals(current,120);
        bool owned = migrate || (previous == null && Object.Equals(owner,current) &&
            (Object.Equals(current,120) || Object.Equals(current,144)));
        if (fps != 0 && !owned && (owner != null || previous != null || current != null))
            throw new IOException("Existing FPS override detected. No override was changed.");
        if (fps != 0 && migrate) wanted[legacy] = null;
        if (high)
        {
            // AMD needs a normal base rate. A direct 144 FPS profile can produce no files.
            wanted["FileEncoderType"] = "AV1";
            wanted["FileCustomBitrate"] = 15000;
            wanted[rate] = 60;
            wanted["UserProfileApuFile"] = "Custom";
            wanted[marker] = fps;
            wanted[global] = fps;
        }
        else if (fps != 0)
        {
            wanted[rate] = fps;
            if (owned) { wanted[global] = null; wanted[marker] = null; }
        }
        var old = new Dictionary<string,object>();
        foreach (var pair in wanted)
        {
            var v = read(pair.Key);
            if (v != null && v.GetType() != (pair.Value ?? 0).GetType()) throw new IOException("Unexpected type for " + pair.Key);
            old[pair.Key] = v;
        }
        if (fps != 0 && (!Object.Equals(read(marker), owner) || !Object.Equals(read(legacy), previous) ||
            !Object.Equals(read(global), current))) throw new IOException("Recording override changed.");
        var changed = new Stack<string>();
        try
        {
            foreach (var pair in wanted)
            {
                if (Object.Equals(old[pair.Key],pair.Value)) continue;
                if (!Object.Equals(read(pair.Key),old[pair.Key])) throw new IOException("Recording settings changed.");
                changed.Push(pair.Key);
                write(pair.Key,pair.Value);
            }
            if (RateKey(active()) != rate) throw new IOException("Recording profile changed.");
            foreach (var pair in wanted)
                if (!Object.Equals(read(pair.Key),pair.Value)) throw new IOException("Check " + pair.Key);
            if (finish != null) finish();
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> {failure};
            foreach (string key in changed)
            {
                try {
                    if (Object.Equals(read(key),wanted[key])) write(key,old[key]);
                    if (!Object.Equals(read(key),old[key])) throw new IOException("Check restoration for " + key);
                } catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count > 1) throw new AggregateException(errors);
            throw;
        }
    }

    internal static void Configure(DeviceSnapshot device)
    {
        ConfigureUser(device, false);
    }

    // Run only in the interactive process. Never use the elevated worker's HKCU.
    internal static void ConfigureUser(DeviceSnapshot device, bool afterRepair, int fps = 0, bool landscape = false)
    {
        if (!Eligible(device)) throw new InvalidOperationException("Check the current display driver and Adrenalin installation.");
        if ((fps != 0 || landscape) && (!afterRepair || !OffersRate(device) || (fps != 0 && fps != 30 && fps != 60 && ((fps != 120 && fps != 144) || !landscape))))
            throw new InvalidOperationException("Unsupported recording rate or device.");
        if (afterRepair)
        {
            var current = DeviceProbe.Read();
            if (!Eligible(current) || current.InstanceId != device.InstanceId || current.PublishedInf != device.PublishedInf)
                throw new IOException("The display adapter changed during repair.");
        }
        using (var defaults = Registry.LocalMachine.OpenSubKey(Profile))
        using (var key = afterRepair ? Registry.CurrentUser.CreateSubKey(Profile) : Registry.CurrentUser.OpenSubKey(Profile, true))
        {
            if (key == null) throw new IOException("Open Adrenalin once, close it and retry.");
            foreach (string name in new[] { "DesktopRecordingEnabled", "InstantReplayEnabled", "InGameReplayEnabled",
                "InstantGifEnabled", "CameraEnabled", "AudioInputCaptureEnabled" })
            {
                var value = Read(key, name) ?? (defaults == null ? null : Read(defaults, name));
                if (value != null && !Object.Equals(value, 0))
                    throw new IOException("Turn off capture and replay before applying recording defaults. Check " + name + ".");
            }
            Action<string,object> write = (name, value) => {
                if (value == null) key.DeleteValue(name, false);
                else key.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
            };
            if (fps != 0 && defaults != null && Read(defaults,"OverrideEncodeFps") != null)
                throw new IOException("A machine-wide recording override is already configured.");
            Func<string,object> read = name => {
                object value = Read(key,name);
                bool text = name.EndsWith("Resolution",StringComparison.Ordinal) ||
                    name == "FileEncoderType" || name == "UserProfileApuFile";
                if (value != null && key.GetValueKind(name) != (text ? RegistryValueKind.String : RegistryValueKind.DWord))
                    throw new IOException("Unexpected registry type for " + name);
                return value;
            };
            ApplyRate(fps, () => (read("UserProfileApuFile") ??
                (defaults == null ? null : Read(defaults,"UserProfileApuFile"))) as string,
                read, write, landscape, () => ApplyDefaults(read, write, () => {
                    if (afterRepair)
                    {
                        using (var adapter = Registry.LocalMachine.OpenSubKey(AdapterPreferences.DriverKey(device.InstanceId)))
                            return adapter != null && Object.Equals(Read(adapter,Capability),1) &&
                                String.Equals(Read(adapter,"InfPath") as string,device.PublishedInf,StringComparison.OrdinalIgnoreCase) ? 0 : 87;
                    }
                    using (var session = new InstallSession())
                        return session.Run(InstallSession.Step.Recording, device.InstanceId, device.PublishedInf);
                }));
        }
    }

    internal static int Enable(string instance, string inf)
    {
        var d = DeviceProbe.Read();
        if (!Eligible(d) || d.InstanceId != instance || d.PublishedInf != inf ||
            !InstalledCatalogAudit.Check(d, (n,total) => {}).Complete) return 87;
        return EnableVerified(instance,inf);
    }

    internal static int EnableVerified(string instance,string inf)
    {
        var d = DeviceProbe.Read();
        if (!Eligible(d) || d.InstanceId != instance || d.PublishedInf != inf) return 87;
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
