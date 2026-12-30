using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

internal static class RecoveryChecks
{
    private static void Check(bool ok)
    {
        if (!ok) throw new Exception("Finesse recovery check failed.");
    }

    private sealed class Fixture
    {
        internal Dictionary<string,object> data=new Dictionary<string,object>();
        internal DeviceSnapshot device;
        internal string inventory,boot="boot1";
        internal int changes;

        internal Fixture(DeviceProfile model,string state)
        {
            device=new DeviceSnapshot { WindowsSupported=true, Matches=1, Profile=model.Name,
                ProblemCode=0, InstanceId=model.HardwareId+@"\sample", PublishedInf="oem10.inf",
                Driver=DeviceRules.Target, Service="amdwddmg", AdrenalinVerified=true };
            inventory=state;
        }

        internal ComponentHistory Open()
        {
            return new ComponentHistory(k=>data.ContainsKey(k)?data[k]:null,
                (k,v)=>{if(v==null)data.Remove(k);else data[k]=v;},
                ()=>inventory,()=>device,boot);
        }
        internal void Change(string state,bool restart)
        {
            changes++;
            inventory=state;
            if(restart)throw new GoMetrics.RestartNeeded();
        }

        internal void Upgrade(bool sdk=false,bool audio=false)
        {
            Open().Update(device,()=>Change("2"+inventory.Substring(1),sdk),
                ()=>Change("2|1|1",audio),()=>{throw new Exception("Unexpected compensation");});
        }

        internal bool Restore(string original,long captured=1,bool remove=false,bool install=false)
        {
            return Open().Restore(device,original,captured,()=>Change("0|1|1",remove),
                ()=>Change("1|1|1",install),()=>Change("2|1|1",false));
        }

        internal void Previous()
        {
            device.Driver=DeviceProbe.PreviousDriver;
            device.PublishedInf="oem11.inf";
        }
    }

    static void Throws<T>(Action action) where T:Exception
    {
        try { action(); } catch(T) { return; }
        throw new Exception("Expected "+typeof(T).Name);
    }

    static void CheckComponents(DeviceProfile model)
    {
        const string old="1|1|1";
        var f=new Fixture(model,old);
        Throws<GoMetrics.RestartNeeded>(()=>f.Upgrade(true));
        Check(!f.data.ContainsKey("Verified") && f.changes==1);
        Throws<GoMetrics.RestartNeeded>(()=>f.Upgrade());
        f.boot="boot2";
        string id=f.device.InstanceId;
        f.device.InstanceId=id+"2";
        Throws<InvalidDataException>(()=>f.Upgrade());
        f.device.InstanceId=id;
        f.device.PublishedInf="oem12.inf";
        Throws<InvalidDataException>(()=>f.Upgrade());
        f.device.PublishedInf="oem10.inf";
        f.Upgrade();
        long stamp=(long)f.data["Verified"];
        f.Upgrade();
        Check(f.changes==1 && (string)f.data["Before"]==old && !f.data.ContainsKey(ComponentHistory.Pending));
        Check((long)f.data["Verified"]==stamp && stamp>1);
        f.Previous();
        Check(!f.Restore(old,stamp) && !f.Restore(old,stamp+1) && !f.Restore("1|0|0") && f.changes==1);
        Throws<GoMetrics.RestartNeeded>(()=>f.Restore(old,1,true));
        Check(f.inventory=="0|1|1");
        Throws<GoMetrics.RestartNeeded>(()=>f.Restore(old));
        f.boot="boot3";
        Throws<InvalidDataException>(()=>f.Restore(old,2));
        Throws<GoMetrics.RestartNeeded>(()=>f.Restore(old,1,false,true));
        f.boot="boot4";
        Check(f.Restore(old) && f.inventory==old && f.changes==3);
        Check(!f.data.ContainsKey("Verified") && !f.data.ContainsKey(ComponentHistory.Pending));
        Check(f.Restore(old) && f.changes==3);

        f=new Fixture(model,"1|0|0");
        Throws<GoMetrics.RestartNeeded>(()=>f.Upgrade(true));
        f.boot="boot2";
        Throws<GoMetrics.RestartNeeded>(()=>f.Upgrade(false,true));
        f.boot="boot3";
        f.Upgrade();
        Check((string)f.data["Before"]=="1|0|0" && f.changes==2);
        f.Previous();
        Check(!f.Restore("1|0|0") && f.inventory==old && f.changes==4);

        f=new Fixture(model,"0|0|0");
        f.Upgrade();
        f.Previous();
        Check(!f.Restore("0|0|0") && f.changes==2);
        f=new Fixture(model,"2|1|1");
        f.Previous();
        Check(!f.Restore(old) && f.changes==0);
        f=new Fixture(model,"Unknown");
        Throws<InvalidDataException>(()=>f.Upgrade());
        Check(f.changes==0 && f.data.Count==0);
        f=new Fixture(model,old);
        f.data[ComponentHistory.Pending]=new[]{"broken"};
        Throws<InvalidDataException>(()=>f.Upgrade());
        Check(f.changes==0);
        f=new Fixture(model,old);
        f.device.ProblemCode=22;
        Throws<InvalidDataException>(()=>f.Upgrade());
        Check(f.changes==0);

        f=new Fixture(model,"1|0|0");
        Throws<IOException>(()=>f.Open().Update(f.device,()=>f.Change("2|0|0",false),
            ()=>{throw new IOException("audio");},()=>f.Change("1|0|0",false)));
        Check(f.inventory=="1|0|0" && !f.data.ContainsKey(ComponentHistory.Pending));
        f=new Fixture(model,old);
        f.Upgrade();
        f.Previous();
        Throws<IOException>(()=>f.Open().Restore(f.device,old,1,()=>f.Change("0|1|1",false),
            ()=>{throw new IOException("installer");},()=>f.Change("2|1|1",false)));
        Check(f.inventory=="2|1|1" && f.Restore(old));

        // An unchanged failed or busy installer needs no compensating writes.
        foreach(int error in new[]{1603,1618})
        {
            f=new Fixture(model,old);
            Action fail=()=>{throw new IOException(error.ToString());};
            Action unexpected=()=>{throw new Exception("Unexpected write after installer failure");};
            Throws<IOException>(()=>f.Open().Update(f.device,fail,unexpected,unexpected));
            Check(f.inventory==old && !f.data.ContainsKey(ComponentHistory.Pending));
            Check(GoMetrics.Complete(0,true,true,()=>error)==(error==1618?1618:GoMetrics.Failed));
            Check(!PreviewForm.SetupResult(error));
        }
        f=new Fixture(model,old);
        Throws<GoMetrics.RestartNeeded>(()=>f.Upgrade(true));
        f.boot="boot2";
        f.inventory="2|0|1";
        Throws<InvalidDataException>(()=>f.Upgrade());
        Check(f.changes==1 && !f.data.ContainsKey("Verified"));

        // Loss of the process before an MSI response cannot establish ownership.
        f=new Fixture(model,old);
        Throws<GoMetrics.RestartNeeded>(()=>f.Upgrade(true));
        ((string[])f.data[ComponentHistory.Pending])[7]="-";
        Throws<InvalidDataException>(()=>f.Upgrade());
        Check(!f.data.ContainsKey("Verified") && f.changes==1);
        Console.WriteLine("PASS component restart and restore "+model.Name);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Unsafe software backup accepted");
    }

    private static void CheckSoftware(DeviceProfile model)
    {
        foreach (string driver in new[] { DeviceRules.Target, DeviceProbe.PreviousDriver })
        {
            string receipt = "receipt-" + model.HardwareId;
            var legacy = new XElement("AdrenalinBackup", new XAttribute("driver", driver),
                new XAttribute("driverReceipt", receipt));
            int original = driver == DeviceRules.Target ? 0 : 1;
            Check(AdrenalinRollback.ReadPackages(legacy, driver, receipt).All(id => id == original));
            foreach (int apps in new[] {0,1})
            foreach (int manager in new[] {0,1})
            {
                int[] ids = {apps, apps, manager};
                var xml = AdrenalinRollback.SoftwareManifest(driver, receipt, ids);
                Func<XElement,int[]> read = x => AdrenalinRollback.ReadPackages(x, driver, receipt);
                Check(read(XElement.Parse(xml.ToString())).SequenceEqual(ids));
                Reject(() => AdrenalinRollback.ReadPackages(xml, driver, receipt + "changed"));
                Reject(() => AdrenalinRollback.ReadPackages(xml, "unknown", receipt));
                foreach (string attribute in new[] {"product","version","sha256","index"})
                {
                    var bad = new XElement(xml);
                    bad.Elements("Package").Last().SetAttributeValue(attribute, "changed");
                    Reject(() => read(bad));
                }
                var missing = new XElement(xml);
                missing.Elements("Package").Last().Remove();
                Reject(() => read(missing));
                var duplicate = new XElement(xml);
                duplicate.Add(new XElement(xml.Elements("Package").First()));
                Reject(() => read(duplicate));
                xml.SetAttributeValue("schema", "9");
                Reject(() => read(xml));
            }
            Reject(() => AdrenalinRollback.SoftwareManifest(driver, receipt, new[]{0,1,0}));
            Reject(() => AdrenalinRollback.SoftwareManifest(driver, receipt, new[]{1,1,-1}));
        }
        Console.WriteLine("PASS mixed software backup " + model.Name);
    }

    internal static void Run()
    {
        Check(!PreviewForm.SetupResult(AdrenalinRollback.AuditStopped));
        Check(!FeatureHealth.Complete(AdrenalinRollback.RecordingSkipped, true));
        Check(!FeatureHealth.Complete(0, false));
        Check(FeatureHealth.Complete(0, true));
        Check(!FeatureHealth.Complete(AdrenalinRollback.BothSkipped, true));
        Check(!FeatureHealth.Complete(AdrenalinRollback.DisplaySkipped, true));

        Check(SettingRecovery.Supported(DeviceRules.Target));
        Check(SettingRecovery.Supported(DeviceProbe.PreviousDriver));
        Check(!SettingRecovery.Supported("other"));
        Check(!SettingRecovery.Supported(null));
        Check(FeatureHealth.Toggle(1)==Strings.Get("onState"));
        Check(FeatureHealth.Toggle(0)==Strings.Get("offState"));
        Check(FeatureHealth.Toggle("other")==Strings.Get("unknown"));

        var repair=new InstallSession.Sequence();
        Check(repair.Accept(InstallSession.Step.Backup,new[]{"oem1.inf","folder","device","Repair"}));
        Check(!repair.Accept(InstallSession.Step.Repair,new[]{"version","oem2.inf","device","CCC"}));
        Check(!repair.Accept(InstallSession.Step.Repair,new[]{"version","oem1.inf","other","CCC"}));
        Check(!repair.Accept(InstallSession.Step.Preferences,new[]{"device","oem1.inf"}));
        Check(repair.Accept(InstallSession.Step.Repair,new[]{"version","oem1.inf","device","CCC"}));
        Check(!repair.Accept(InstallSession.Step.Repair,new[]{"version","oem1.inf","device","CCC"}));
        foreach (var model in DeviceProfile.Supported)
        {
            CheckSoftware(model);
            CheckComponents(model);
            var data = new Dictionary<string,object>();
            Func<string,object> read = k => data.ContainsKey(k) ? data[k] : null;
            Action<string,object> write = (k,v) => data[k] = v;
            data["HotkeysDisabled"] = 1;
            data["ShowRSOverlay"] = "false";
            AdapterPreferences.Update(read,write,()=>{},true);
            Check(data.Count == 12 && (int)data["HotkeysDisabled"] == 1 && (string)data["ShowRSOverlay"] == "false");
            AdapterPreferences.Update(read,(k,v)=>{throw new Exception("Duplicate write");},()=>{},true);
            Check(!GoRecording.Prerequisites(read));
            data["DVRInstallEligible"] = 1;
            data["dvr_runtime_component_na"] = "false";
            Check(GoRecording.Prerequisites(read));
            data["dvr_ui_component_na"] = "true";
            Check(!GoRecording.Prerequisites(read));
            data["FileEncoderType"] = "HEVC";
            data["FileCustomResolution"] = "720p";
            data["FileCustomFrameRate"] = 60;
            GoRecording.ApplyDefaults(read,write,()=>0);
            Check((string)read("FileEncoderType")=="HEVC" && (string)read("FileCustomResolution")=="720p");
            Check((int)read("FileCustomFrameRate")==60 && read("OverrideEncodeFps")==null);
            Check(GoRecording.Missing(read)==false);
            data["UserProfileApuFile"]="Custom";
            Check(GoRecording.ActivePreset(read)=="Custom · HEVC · 60 FPS");
            data["OverrideEncodeFps"]=1;
            Check(GoRecording.ActivePreset(read)=="Custom · HEVC");
            data["UserProfileApuFile"]="Unknown";
            Check(GoRecording.ActivePreset(read)=="");
            Check(GoRecording.MayChange(read));
            foreach(var option in new[]{"DesktopRecordingEnabled","InstantReplayEnabled",
                "InGameReplayEnabled","InstantGifEnabled","CameraEnabled","AudioInputCaptureEnabled"})
            {
                data[option]=1;
                Check(!GoRecording.MayChange(read));
                data[option]=0;
                Check(GoRecording.MayChange(read));
            }
            data["InstantReplayEnabled"]=1;
            Check(!GoRecording.MayChange(read));
            data["InstantReplayEnabled"]="unknown";
            Check(!GoRecording.MayChange(read));
            Check(!SettingRecovery.ShouldUndo("HEVC","AV1",12,10));
            Check(!SettingRecovery.ShouldUndo("AV1","AV1",9,10));
            Check(SettingRecovery.ShouldUndo("AV1","AV1",12,10));
            Check(!SettingRecovery.ShouldUndo(1,"1",12,10));
            Check(!SettingRecovery.ShouldUndo(null,null,12,10));
            Check(SettingRecovery.SameTarget(model.HardwareId,"a",model.HardwareId,"a"));
            Check(!SettingRecovery.SameTarget(model.HardwareId,"a",model.HardwareId,"b"));
            Check(!SettingRecovery.SameTarget(model.HardwareId,"a","other","a"));
        }
        Check(DeviceProfile.Supported.Length==4);
        Console.WriteLine("PASS Finesse.MixedBackup.v1");
        Console.WriteLine("PASS Finesse.ComponentRestart.v1");
        Console.WriteLine("PASS Finesse.Recovery.v1");
    }
}
