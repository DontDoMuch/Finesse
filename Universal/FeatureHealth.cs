using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;
using System.Xml.Linq;

// The application owns preferences. Finesse checks availability and fills missing
// defaults only. Existing settings, including disabled switches, are valid.
internal static class FeatureHealth
{
    internal static bool Complete(int status,bool verified)
    {
        return status==0 && verified;
    }

    internal static bool Ready(DeviceSnapshot d)
    {
        try
        {
            return GoRecording.Eligible(d) && d.ComponentsReady && GoMetrics.Current(d) &&
                AdapterPreferences.Present(d) && HandheldModes.Ready(d) &&
                GoRecording.CapabilityPresent(d) && GoRecording.UserReady();
        }
        catch(Exception ex) { System.Diagnostics.Debug.WriteLine(ex); return false; }
    }

    internal static string Toggle(object value)
    {
        if(Object.Equals(value,1) || Object.Equals(value,"true"))return Strings.Get("onState");
        if(Object.Equals(value,0) || Object.Equals(value,"false"))return Strings.Get("offState");
        return Strings.Get("unknown");
    }

    internal static string Summary(DeviceSnapshot d)
    {
        if(!GoRecording.Eligible(d))return "";
        try
        {
            string status=Ready(d)?Strings.Get("featuresReady"):Strings.Get("featuresReview");
            using(var key=Registry.CurrentUser.OpenSubKey(GoRecording.Profile))
            {
                if(key==null)return status;
                string preset=GoRecording.ActivePreset(name=>SettingRecovery.Read(key,name));
                if(preset.Length!=0)status+=" · "+preset;
                return status + Environment.NewLine + String.Format(Strings.Get("recordingChoices"),
                    Toggle(SettingRecovery.Read(key,"DesktopRecordingEnabled")),
                    Toggle(SettingRecovery.Read(key,"InstantReplayEnabled")),
                    Toggle(SettingRecovery.Read(key,"AudioInputCaptureEnabled")));
            }
        }
        catch(Exception){return Strings.Get("featuresReview");}
    }

    // Finish pending user settings before Adrenalin reopens during an upgrade.
    // Revalidate independently, including when the user resumes after a restart.
    internal static void ResumeUser()
    {
        try
        {
            var d=DeviceProbe.Read();
            if(GoRecording.Eligible(d) && d.ComponentsReady && GoMetrics.Current(d) &&
                GoRecording.CapabilityPresent(d) && !GoRecording.UserReady() &&
                InstalledCatalogAudit.Check(d,(n,total)=>{}).Complete)GoRecording.ConfigureUser(d);
        }
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
    }

    internal static bool Finish(DeviceSnapshot expected,int status)
    {
        bool ready=false;
        try
        {
            if(!PreviewForm.SetupResult(status))return false;
            var current=DeviceProbe.Read();
            if(expected==null || expected.InstanceId!=current.InstanceId || expected.PublishedInf!=current.PublishedInf ||
                !GoRecording.Eligible(current) || !current.ComponentsReady || AdrenalinRollback.PendingProfiles()!=null)
                return false;
            if(status==0 || status==AdrenalinRollback.DisplaySkipped)
                GoRecording.ConfigureUser(current);
            ready=Complete(status,Ready(current));
            return ready;
        }
        catch(Exception ex) { System.Diagnostics.Debug.WriteLine(ex); return false; }
        finally
        {
            try
            {
                string dir=Path.Combine(DriverBackup.FinesseRoot(),"Reports","Setup-"+Guid.NewGuid().ToString("N"));
                DriverBackup.RequireOrdinaryPath(dir);
                Directory.CreateDirectory(dir);
                var receipt=new XElement("FeatureCheck",new XAttribute("version",1),
                    new XAttribute("driver",expected.Driver??""),new XAttribute("result",status),
                    new XAttribute("complete",ready),new XAttribute("checkedUtc",DateTime.UtcNow.ToString("O")));
                ActivationPreview.SaveReceipt(receipt,Path.Combine(dir,"Setup.xml"));
            }
            catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
        }
    }
}
