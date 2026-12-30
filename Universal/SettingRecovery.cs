using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Principal;
using Microsoft.Win32;

// The export folder supplies only a validated identifier. A file in Downloads
// can never supply a registry path, a machine setting, or a command to run.
internal static class SettingRecovery
{
    const string Root = @"SOFTWARE\Finesse\Recovery\1\";
    static string UserId { get { using (var id=WindowsIdentity.GetCurrent()) return id.User.Value; } }

    static string Point(string folder)
    {
        string leaf = Path.GetFileName(folder);
        Guid id;
        if (leaf == null || !Guid.TryParseExact(leaf.Substring(leaf.LastIndexOf('-')+1),"N",out id))
            throw new InvalidDataException(Strings.Get("backupFailed"));
        return Root + @"Points\" + id.ToString("N");
    }

    internal static bool Supported(string version)
    {
        return version==DeviceRules.Target || version==DeviceProbe.PreviousDriver;
    }

    internal static bool SameTarget(string device,string driver,string expected,string version)
    {
        return !String.IsNullOrEmpty(device) && !String.IsNullOrEmpty(driver) &&
            String.Equals(device,expected,StringComparison.OrdinalIgnoreCase) && driver==version;
    }

    internal static bool ShouldUndo(object current,object applied,long written,long snapshot)
    {
        return written>snapshot && snapshot>0 && applied!=null && Object.Equals(current,applied);
    }

    static Dictionary<string,object> AdapterValues()
    {
        var values=AdapterPreferences.Defaults();
        values.Add(GoRecording.Capability,1);
        return values;
    }

    // Read only known value kinds. An unexpected kind is never treated as absent.
    internal static object Read(RegistryKey key,string name)
    {
        if(key==null)return null;
        string path=Path.GetDirectoryName(name);
        if (!String.IsNullOrEmpty(path))
            using (var child=key.OpenSubKey(path)) return Read(child,Path.GetFileName(name));
        object value=key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        if(value==null && !key.GetValueNames().Contains(name,StringComparer.OrdinalIgnoreCase))return null;
        if(value is int && key.GetValueKind(name)==RegistryValueKind.DWord)return value;
        if(value is string && ((string)value).Length<=512 && key.GetValueKind(name)==RegistryValueKind.String)return value;
        throw new InvalidDataException(Strings.Get("unknown"));
    }

    static void Save(RegistryKey root,string folder,DeviceSnapshot device,RegistryKey source,
        Dictionary<string,object> names,string binding,string components)
    {
        using(var point=root.CreateSubKey(Point(folder)))
        {
            if(point.ValueCount!=0 || point.SubKeyCount!=0)throw new IOException(Strings.Get("backupFailed"));
            point.SetValue("Device",device.InstanceId);
            point.SetValue("Driver",device.Driver);
            point.SetValue("Binding",binding);
            point.SetValue("Captured",DateTime.UtcNow.Ticks,RegistryValueKind.QWord);
            point.SetValue("Components",components);
            foreach(var item in names)
            {
                object before=Read(source,item.Key);
                if(before!=null && before.GetType()!=item.Value.GetType())throw new InvalidDataException(item.Key);
                // Record absence separately so a missing value cannot be mistaken for a deletion.
                using(var entry=point.CreateSubKey(item.Key))
                {
                    entry.SetValue("Present",before==null?0:1);
                    if(before!=null)entry.SetValue("Before",before);
                    if(!Object.Equals(Read(entry,"Before"),before))throw new IOException(item.Key);
                }
            }
            point.Flush();
            point.SetValue("Complete",1);
            point.Flush();
        }
    }

    internal static void SaveMachine(string folder,DeviceSnapshot device)
    {
        string path=AdapterPreferences.DriverKey(device.InstanceId);
        using(var adapter=Registry.LocalMachine.OpenSubKey(path))
        {
            RequireAdapter(adapter,device,path);
            Save(Registry.LocalMachine,folder,device,adapter,AdapterValues(),
                DriverBackup.Hash(DriverBackup.ResolveDriverStoreInf(device.PublishedInf)),GoMetrics.Inventory());
        }
    }

    internal static bool SaveUser(BackupReceipt backup,DeviceSnapshot device)
    {
        using(var key=Registry.CurrentUser.OpenSubKey(GoRecording.Profile))
            Save(Registry.CurrentUser,backup.Folder,device,key,GoRecording.Defaults(),backup.ReceiptHash,UserId);
        using(var point=Registry.LocalMachine.OpenSubKey(Point(backup.Folder)))
            return Valid(point,backup,DriverBackup.Hash(DriverBackup.ResolveDriverStoreInf(device.PublishedInf))) &&
                (string)point.GetValue("Components")!="Unknown";
    }

    static bool Valid(RegistryKey point,BackupReceipt backup,string binding)
    {
        return point!=null && Object.Equals(point.GetValue("Complete"),1) &&
            SameTarget(point.GetValue("Device") as string,point.GetValue("Driver") as string,backup.InstanceId,backup.DriverVersion) &&
            Object.Equals(point.GetValue("Binding"),binding);
    }

    static void RequireAdapter(RegistryKey key,DeviceSnapshot d,string path)
    {
        if(!d.SupportedHandheld || key==null || d.ProblemCode!=0 || path!=AdapterPreferences.DriverKey(d.InstanceId) ||
            !String.Equals(key.GetValue("InfPath") as string,d.PublishedInf,StringComparison.OrdinalIgnoreCase))
            throw new IOException(Strings.Get("reviewAgain"));
    }

    // Save intent before writing. Incomplete writes never establish ownership.
    internal static void Change(bool user,string device,string name,object value,Action write,Func<object> read)
    {
        var root=user?Registry.CurrentUser:Registry.LocalMachine;
        using(var change=root.CreateSubKey(Root+@"Changes\"+device+@"\"+name))
        {
            change.DeleteValue("Written",false);
            if(value!=null)change.SetValue("Applied",value);
            else change.DeleteValue("Applied",false);
            change.Flush();
            write();
            if(!Object.Equals(value,read()))throw new IOException(name);
            change.SetValue("Written",DateTime.UtcNow.Ticks,RegistryValueKind.QWord);
            change.Flush();
        }
    }

    static bool Restore(RegistryKey root,RegistryKey point,RegistryKey target,DeviceSnapshot device,
        Dictionary<string,object> defaults,Action validate)
    {
        bool complete=true;
        long captured=(long)point.GetValue("Captured");
        foreach(var item in defaults)
        using(var saved=point.OpenSubKey(item.Key))
        using(var change=root.OpenSubKey(Root+@"Changes\"+device.InstanceId+@"\"+item.Key))
        {
            if(saved==null)return false;
            object before=Read(saved,"Before");
            if(!Object.Equals(saved.GetValue("Present"),before==null?0:1))return false;
            object current=Read(target,item.Key);
            if(Object.Equals(before,current))continue;
            if(before!=null && before.GetType()!=item.Value.GetType())return false;
            if(current==null && before!=null) { complete=false; continue; }
            if(change==null || !Object.Equals(Read(change,"Applied"),item.Value) ||
                !ShouldUndo(current,item.Value,(long)change.GetValue("Written",0L),captured))continue;
            validate();
            if(!Object.Equals(current,Read(target,item.Key)))continue;
            string dir=Path.GetDirectoryName(item.Key);
            using(var sub=String.IsNullOrEmpty(dir)?null:target.OpenSubKey(dir,true))
            {
                var key=String.IsNullOrEmpty(dir)?target:sub;
                string name=Path.GetFileName(item.Key);
                if(key==null)return false;
                if(before==null)key.DeleteValue(name,false);
                else key.SetValue(name,before);
                if(!Object.Equals(Read(key,name),before))throw new IOException(name);
            }
        }
        return complete;
    }

    internal static bool RestoreMachine(BackupReceipt backup,DeviceSnapshot device)
    {
        if(!SameTarget(device.InstanceId,device.Driver,backup.InstanceId,backup.DriverVersion))return false;
        string path=AdapterPreferences.DriverKey(device.InstanceId);
        using(var point=Registry.LocalMachine.OpenSubKey(Point(backup.Folder)))
        using(var adapter=Registry.LocalMachine.OpenSubKey(path,true))
        {
            RequireAdapter(adapter,device,path);
            if(!Valid(point,backup,DriverBackup.Hash(DriverBackup.ResolveDriverStoreInf(device.PublishedInf))))return false;
            bool complete=Restore(Registry.LocalMachine,point,adapter,device,AdapterValues(),()=>RequireAdapter(adapter,device,path));
            string previous=point.GetValue("Components") as string;
            return complete && GoMetrics.RestoreKnown(previous,device,(long)point.GetValue("Captured"));
        }
    }

    internal static bool RestoreUser(BackupReceipt backup)
    {
        using(var point=Registry.CurrentUser.OpenSubKey(Point(backup.Folder)))
        {
            if(!Valid(point,backup,backup.ReceiptHash) || !Object.Equals(point.GetValue("Components"),UserId))return false;
            var d=DeviceProbe.Read();
            Action validate=()=>{
                var now=DeviceProbe.Read();
                if(!now.SupportedHandheld || now.ProblemCode!=0 || now.PublishedInf!=d.PublishedInf ||
                    !SameTarget(now.InstanceId,now.Driver,backup.InstanceId,backup.DriverVersion))
                    throw new IOException(Strings.Get("reviewAgain"));
                GoRecording.RequireIdle();
            };
            if(!d.SupportedHandheld || d.ProblemCode!=0 ||
                !SameTarget(d.InstanceId,d.Driver,backup.InstanceId,backup.DriverVersion))return false;
            using(var key=Registry.CurrentUser.CreateSubKey(GoRecording.Profile))
                return Restore(Registry.CurrentUser,point,key,d,GoRecording.Defaults(),validate);
        }
    }
}
