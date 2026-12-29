using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// A separate, explicitly requested adapter operation. Never take a registry
// path, value name, type or value from the UI or a user-writable report.
internal static class AdapterPreferences
{
    internal static Dictionary<string,object> Defaults()
    {
        var values = new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
        foreach (string row in AmdProfilePolicies.Software)
        {
            var fields = row.Split(new[] { ',' }, 5);
            if (fields[0] != "HKR" || (fields[1] != "" && fields[1] != "\"UMD\\DXVA\"") ||
                !Regex.IsMatch(fields[2], @"\A[A-Za-z0-9_]+\z")) throw new InvalidDataException();
            object value;
            if (fields[3] == "%REG_DWORD%") value = Convert.ToInt32(fields[4], 16);
            else if (fields[3] == "%REG_SZ%") value = fields[4].Trim('"');
            else throw new InvalidDataException();
            values.Add((fields[1] == "" ? "" : @"UMD\DXVA\") + fields[2], value);
        }
        return values;
    }

    internal static void Update(Func<string,object> read, Action<string,object> write, Action verify, bool missingOnly = false)
    {
        var undo = new Stack<KeyValuePair<string,object>>();
        try
        {
            foreach (var item in Defaults())
            {
                object before = read(item.Key);
                if (Object.Equals(before, item.Value)) continue;
                if (before != null && before.GetType() != item.Value.GetType()) throw new InvalidDataException(item.Key);
                if (missingOnly && before != null) continue;
                undo.Push(new KeyValuePair<string,object>(item.Key, before));
                write(item.Key, item.Value);
                if (!Object.Equals(read(item.Key), item.Value)) throw new IOException(item.Key);
            }
            verify();
        }
        catch (Exception error)
        {
            var errors = new List<Exception> { error };
            while (undo.Count > 0)
            {
                var item = undo.Pop();
                try { if (Object.Equals(read(item.Key), Defaults()[item.Key])) write(item.Key, item.Value); }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count > 1) throw new AggregateException(errors);
            throw;
        }
    }

    internal static string DriverKey(string instance)
    {
        using (var device = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instance))
        {
            string driver = device == null ? null : device.GetValue("Driver") as string;
            if (!Regex.IsMatch(driver ?? "", @"\A\{4d36e968-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw new InvalidDataException();
            return @"SYSTEM\CurrentControlSet\Control\Class\" + driver;
        }
    }

    internal static bool Present(DeviceSnapshot device)
    {
        using(var adapter=Registry.LocalMachine.OpenSubKey(DriverKey(device.InstanceId)))
            return adapter!=null && String.Equals(adapter.GetValue("InfPath") as string,device.PublishedInf,StringComparison.OrdinalIgnoreCase)
                && System.Linq.Enumerable.All(Defaults(),item=>{
                    object value=SettingRecovery.Read(adapter,item.Key);
                    return value!=null && value.GetType()==item.Value.GetType();
                });
    }

    internal static int Apply(string instance, string inf, bool missingOnly = false)
    {
        var current = DeviceProbe.Read();
        if (!current.WindowsSupported || current.Matches != 1 || current.ProblemCode != 0 ||
            current.InstanceId != instance || current.PublishedInf != inf || !DeviceRules.DriverMatches(current.Driver) ||
            !InstalledCatalogAudit.Check(current, (n,total) => {}).Complete) return 87;
        string path = DriverKey(current.InstanceId);
        using (var adapter = Registry.LocalMachine.OpenSubKey(path, true))
        {
            if (adapter == null || !String.Equals(adapter.GetValue("InfPath") as string, inf, StringComparison.OrdinalIgnoreCase))
                return 87;
            using (var dxva = adapter.CreateSubKey(@"UMD\DXVA"))
            {
                Func<string,RegistryKey> key = name => name.Contains("\\") ? dxva : adapter;
                Update(name => {
                    var target = key(name);
                    string value = Path.GetFileName(name);
                    object old = target.GetValue(value, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (old != null && target.GetValueKind(value) != (old is int ? RegistryValueKind.DWord : RegistryValueKind.String))
                        throw new InvalidDataException(name);
                    return old;
                }, (name, value) => {
                    if (DriverKey(instance)!=path || !String.Equals(adapter.GetValue("InfPath") as string,inf,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException();
                    if (missingOnly && value!=null && SettingRecovery.Read(adapter,name)!=null) throw new IOException(name);
                    SettingRecovery.Change(false,instance,name,value,()=>{
                        if (value == null) key(name).DeleteValue(Path.GetFileName(name), false);
                        else key(name).SetValue(Path.GetFileName(name), value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
                    },()=>SettingRecovery.Read(adapter,name));
                }, () => {
                    var after = DeviceProbe.Read();
                    if (after.Matches != 1 || after.InstanceId != instance || after.PublishedInf != inf ||
                        after.ProblemCode != 0 || after.Driver != current.Driver || DriverKey(instance) != path)
                        throw new InvalidDataException();
                },missingOnly);
            }
        }
        return 0;
    }
}
