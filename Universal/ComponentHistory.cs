#if FINESSE_LOCAL && FINESSE_INTERNAL
using System;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

// One journal per adapter. Only the elevated worker writes it, under the component
// mutex. Never infer ownership from an installed version or an exported backup.
internal sealed class ComponentHistory
{
    internal const string Pending = "PendingV1";
    internal const string Installed = "2|1|1";
    readonly Func<string,object> read;
    readonly Action<string,object> write;
    readonly Func<string> inventory;
    readonly Func<DeviceSnapshot> probe;
    readonly string boot;

    internal ComponentHistory(RegistryKey key, string bootId)
        : this(key.GetValue, (name,value) => {
            if(value==null) key.DeleteValue(name,false);
            else key.SetValue(name,value,value is long ? RegistryValueKind.QWord :
                value is string[] ? RegistryValueKind.MultiString : RegistryValueKind.String);
            key.Flush();
        }, GoMetrics.Inventory, DeviceProbe.Read, bootId) {}

    internal ComponentHistory(Func<string,object> get,Action<string,object> set,
        Func<string> state,Func<DeviceSnapshot> device,string bootId)
    {
        Require(!String.IsNullOrWhiteSpace(bootId));
        read=get; write=set; inventory=state; probe=device; boot=bootId;
    }

    static void Require(bool ok)
    {
        if(!ok) throw new InvalidDataException("Component history or installed state changed. Review required.");
    }

    static bool Known(string state)
    {
        return state!=null && state.Length==5 && state[0]>='0' && state[0]<='2' &&
            (state.Substring(1)=="|0|0" || state.Substring(1)=="|0|1" || state.Substring(1)=="|1|1");
    }

    void Validate(DeviceSnapshot expected,bool restoring)
    {
        var current=probe();
        Require(expected!=null && current!=null && current.SupportedHandheld &&
            current.InstanceId==expected.InstanceId && current.Driver==expected.Driver &&
            current.PublishedInf==expected.PublishedInf && current.Backup==BackupStatus.Eligible &&
            current.ComponentsReady && current.MsiIssue==null &&
            (restoring ? current.Driver==DeviceProbe.PreviousDriver :
                AdrenalinPreview.CanUpdate(current,expected.PublishedInf,expected.InstanceId)));
    }

    // A single value binds the original inventory and operation to this device.
    // A checkpoint with a boot ID means Windows explicitly requested a restart.
    void Save(DeviceSnapshot d,string phase,string before,long started,long captured,bool restart)
    {
        write(Pending,new[]{phase,d.InstanceId,d.Driver,d.PublishedInf,before,
            started.ToString(CultureInfo.InvariantCulture),captured.ToString(CultureInfo.InvariantCulture),
            restart ? boot : "-"});
    }

    string[] Load(DeviceSnapshot d,long captured,out long started)
    {
        started=0;
        var raw=read(Pending);
        if(raw==null) return null;
        var p=raw as string[];
        Require(p!=null && p.Length==8 && p[1]==d.InstanceId && p[2]==d.Driver &&
            p[3]==d.PublishedInf && Known(p[4]) &&
            Int64.TryParse(p[5],NumberStyles.None,CultureInfo.InvariantCulture,out started) &&
            started>0 && p[6]==captured.ToString(CultureInfo.InvariantCulture) && !String.IsNullOrEmpty(p[7]));
        if(p[7]==boot) throw new GoMetrics.RestartNeeded();
        return p;
    }

    internal void Update(DeviceSnapshot device,Action installSdk,Action installAudio,Action compensate)
    {
        Validate(device,false);
        long started;
        var p=Load(device,0,out started);
        string live=inventory();
        Require(Known(live));
        if(p==null && live==Installed) return;
        if(p==null) started=DateTime.UtcNow.Ticks;
        string before=p==null ? live : p[4];
        string sdkReady="2"+before.Substring(1);
        // An interrupted write is not proof of a successful MSI transaction.
        // Resume only a verified checkpoint or a known restart outcome.
        if(p!=null) Require(
            (p[0]=="sdk" && (live==before || (p[7]!="-" && live==sdkReady))) ||
            (p[0]=="audio" && (live==sdkReady || (p[7]!="-" && live==Installed))) ||
            (p[0]=="verified" && live==Installed));
        string phase=live==sdkReady ? "audio" : "sdk";
        if(live!=Installed) Save(device,phase,before,started,0,false);
        write("Verified",null);
        try
        {
            if(live!=Installed)
            {
                if(live!=sdkReady) installSdk();
                Validate(device,false);
                Require(inventory()==sdkReady);
                phase="audio";
                Save(device,phase,before,started,0,false);
                if(sdkReady!=Installed) installAudio();
            }
            Validate(device,false);
            Require(inventory()==Installed);
        }
        catch(GoMetrics.RestartNeeded)
        {
            Save(device,phase,before,started,0,true);
            throw;
        }
        catch
        {
            // Undo only work done by this invocation, never an unknown device.
            Validate(device,false);
            string failed=inventory();
            if(failed!=live)
            {
                // Only revert an expected transition, never a conflicting OEM package.
                Require(Known(failed) && (failed==sdkReady || failed==Installed ||
                    failed=="0"+live.Substring(1) || (phase=="audio" && failed=="2|0|1")));
                compensate();
            }
            string recovered=inventory();
            if(recovered==before) write(Pending,null);
            else if(recovered==sdkReady) Save(device,"audio",before,started,0,false);
            throw;
        }
        Save(device,"verified",before,started,0,false);
        write("Before",before);
        write("After",Installed);
        // A backup made between reboots must not acquire ownership of the change.
        write("Verified",started);
        write(Pending,null);
    }

    internal bool Restore(DeviceSnapshot target,string before,long captured,Action removeNew,Action installOld,Action recoverNew)
    {
        Validate(target,true);
        long started;
        var p=Load(target,captured,out started);
        var live=inventory();
        if(!Known(before) || !Known(live) || captured<=0) return false;
        if(p==null && live==before) return true;
        if(before[0]!='1' || !(read("Verified") is long) || (long)read("Verified")<=captured ||
            !Object.Equals(read("Before"),before) || !Object.Equals(read("After"),Installed)) return false;
        if(p==null)
        {
            if(live!=Installed) return false;
            started=(long)read("Verified");
        }
        else Require(p[4]==before && started==(long)read("Verified") &&
            ((p[0]=="remove" && (live==Installed || (p[7]!="-" && live=="0|1|1"))) ||
             (p[0]=="restore" && (live=="0|1|1" || (p[7]!="-" && live=="1|1|1")))));
        string phase="remove";
        try
        {
            if(live==Installed)
            {
                Save(target,phase,before,started,captured,false);
                removeNew();
                Validate(target,true);
                live=inventory();
                Require(live=="0|1|1");
            }
            if(live=="0|1|1")
            {
                phase="restore";
                Save(target,phase,before,started,captured,false);
                try { installOld(); }
                catch(GoMetrics.RestartNeeded) { throw; }
                catch
                {
                    // Do not strand a healthy system without an SDK on a failed downgrade.
                    Validate(target,true);
                    if(inventory()=="0|1|1")
                    {
                        phase="remove";
                        recoverNew();
                    }
                    if(inventory()==Installed) write(Pending,null);
                    throw;
                }
            }
            Validate(target,true);
            Require(inventory()=="1|1|1");
        }
        catch(GoMetrics.RestartNeeded)
        {
            Save(target,phase,before,started,captured,true);
            throw;
        }
        write("Verified",null);
        write(Pending,null);
        // Shared audio stays installed. Report partial recovery if it differs.
        return inventory()==before;
    }
}
#endif
