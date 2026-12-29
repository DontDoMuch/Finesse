using System;
using System.Collections.Generic;
using System.IO;

internal static class RecoveryChecks
{
    private static void Check(bool ok)
    {
        if (!ok) throw new Exception("Finesse recovery check failed.");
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
        Console.WriteLine("PASS Finesse.Recovery.v1");
    }
}
