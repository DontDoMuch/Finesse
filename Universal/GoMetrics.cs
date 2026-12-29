#if FINESSE_LOCAL && FINESSE_INTERNAL
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Diagnostics;
using System.Security.Principal;
using System.Security.AccessControl;
using Microsoft.Win32;

internal static class GoMetrics
{
    const string Product = "{43EC191D-FC00-40FF-9B13-405C949B61A9}";
    const string Version = "26.20.26347.2308";
    const string Digest = "F55AEDC007CA86FBA281221FDFB2ECFE4D17EEB9B241A6C2F09CD7C276FFC032";

    internal static bool FilesMatch(bool installed) { return Match(installed ? 2 : 0); }
    static bool Match(int generation)
    {
        var system = Environment.SystemDirectory;
        var panel = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"AMD\CNext\CNext");
        var files = new [] {
            new { Path = Path.Combine(system, "AMDRyzenMasterDriver.sys"), Hash = "2580552296BFDF750DF74E5FCD7AC6FF50286D5F076AFD03436B5F2345A51070" },
            new { Path = Path.Combine(panel, "CPUMetricsServer.exe"), Hash = "01F108F76D0600F21F542B6510FF165066110EAE123FB6C6935FB3E45EB9DA1B" },
            new { Path = Path.Combine(panel, "Device.dll"), Hash = "1C137349927C5F64E2F8EC9CF185EFAD729BA45BDCB6DA7231ACCB1DAADDC40B" },
            new { Path = Path.Combine(system, "Device.dll"), Hash = "1C137349927C5F64E2F8EC9CF185EFAD729BA45BDCB6DA7231ACCB1DAADDC40B" },
            new { Path = Path.Combine(panel, "Platform.dll"), Hash = "DEABF26A21640849211CC2D95FF1984EDF0AAC77312CB5957431E01C90D2385F" },
            new { Path = Path.Combine(system, "Platform.dll"), Hash = "DEABF26A21640849211CC2D95FF1984EDF0AAC77312CB5957431E01C90D2385F" },
        };
        foreach (var file in files)
        {
            DriverBackup.RequireOrdinaryPath(file.Path);
            if (generation != 0 ? !File.Exists(file.Path) || DriverBackup.Hash(file.Path) != (generation == 1 ? Previous(file.Hash) : file.Hash) :
                File.Exists(file.Path) || Directory.Exists(file.Path)) return false;
        }
        return true;
    }


    const string OldProduct = "{732131AD-B49A-46EA-A365-EBDF6D975A82}";
    const string OldVersion = "26.20.26322.0049";
    const string Root = @"Root\AMDSAFD&FUN_01&REV_01";
    static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static readonly string Pnp = Path.Combine(Environment.SystemDirectory,"pnputil.exe");
    static readonly string[] Names = {"RyzenMasterSDK","PreviousSDK","amdsafd.inf","amdsafd.sys","amdsafd.cat"};
    static readonly string[] Pins = {Digest,
        "D168317085D0FCBE1F175E2FE76FCE2029D84ECFBF2BDAA102831D872E87234A",
        "BBD6573E1CE8332763E23E062FCCF8DF7F2DB4E73589C8DCDBE49A8241EF07E4",
        "6E6665E1FF49C3A32453F483F24F93E1876EA9C0FD4DD54521C9CEAB42EB7582",
        "4B1718AE0ABED25E571354D83DD8D30229A5BC1CA1932A8E075DB54075D9B822"};
    static string Previous(string hash)
    {
        switch(hash.Substring(0,8)){
        case "01F108F7":return "DC26724632B7833FE5EC056529406302CDB2EAE2836FED27756CDBA290EA7ED3";
        case "1C137349":return "DB73556EFBBCCFC3032543AE28E0E55D693F4476F001EB35ABE9B4722B2E34BE";
        case "DEABF26A":return "470A84AE52AB4A319330B4D15DB734C98BF8CC5B073FABDD7BC88192A430E647";
        default:return hash;
        }
    }
    static string dir;
    static string FileAt(int n){return Path.Combine(dir,Names[n]+(n<2?".msi":""));}
    static void Require(bool good,string reason){if(!good)throw new InvalidOperationException(reason);}
    static void Log(string s){
        Console.WriteLine(s);
        if(dir!=null)File.AppendAllText(Path.Combine(dir,"events.log"),DateTime.Now.ToString("O")+" "+s+Environment.NewLine);
    }
    internal static bool Current()
    {
        try { return SDK()==2 && HasAudio(); }
        catch (Exception) { return false; } // Elevated preflight rechecks before changing anything.
    }
    internal const int Failed = 60005;
    internal static int Complete(int coreCode, bool target, bool ready, Func<int> apply)
    {
        if (!target || !ready || (coreCode!=0 && coreCode!=3010)) return coreCode;
        int result = apply();
        if (result==0) return coreCode;
        return result==3010 || result==1618 ? result : Failed;
    }
    static void Preflight(bool restoring=false)
    {
        Require(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator),"Elevation required");
        var d=DeviceProbe.Read();
        Require(restoring ? d.SupportedHandheld && d.ProblemCode==0 && d.ComponentsReady && d.Driver==DeviceProbe.PreviousDriver : AdrenalinPreview.CanUpdate(d,d.PublishedInf,d.InstanceId),
            "Handheld preflight failed "+d.Driver+" software="+d.AdrenalinVerified+" components="+d.ComponentsReady);
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        foreach(var role in new[]{WellKnownSidType.BuiltinAdministratorsSid,WellKnownSidType.LocalSystemSid})
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(role,null),FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        var folder=Path.Combine(Win,"Temp","FinesseGo-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder,acl);
        DriverBackup.RequireOrdinaryPath(folder);
        dir=folder;
        Log("Payload and MSI logs "+dir);
        for(int i=0;i<Names.Length;i++){
            using(var input=typeof(GoMetrics).Assembly.GetManifestResourceStream("Finesse.Components."+Names[i]))
            using(var output=File.Open(FileAt(i),FileMode.CreateNew,FileAccess.Write,FileShare.None))input.CopyTo(output);
            Require(DriverBackup.Hash(FileAt(i))==Pins[i] && (i==2 || AmdExtraction.WindowsSignatureStatus(FileAt(i))==0),"Payload "+Names[i]);
        }
    }
    static string Exec(string exe,string args,bool query=false)
    {
        var info=new ProcessStartInfo(exe,args){WorkingDirectory=dir ?? Environment.SystemDirectory,UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
        using(var p=Process.Start(info)){
            string output=p.StandardOutput.ReadToEnd(); p.WaitForExit();
            if(!query || p.ExitCode!=0)Log(Path.GetFileName(exe)+" "+args+" exit="+p.ExitCode+" "+output.Trim());
            if(p.ExitCode==3010)throw new RestartNeeded();
            Require(p.ExitCode==0,"Process error "+p.ExitCode);
            return output;
        }
    }
    internal sealed class RestartNeeded : Exception {}
    static int SDK()
    {
        var a=DeviceProbe.InspectMsi(Product,Version);
        var b=DeviceProbe.InspectMsi(OldProduct,OldVersion);
        int n=a.State==MsiState.Current && b.State==MsiState.Missing ? 2 :
            a.State==MsiState.Missing && b.State==MsiState.Current ? 1 :
            a.State==MsiState.Missing && b.State==MsiState.Missing ? 0 : -1;
        Require(n>=0 && Match(n),"Unknown or partial SDK "+a.State+" "+b.State);
        return n;
    }
    static void MSI(string command)
    {
        Exec(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),command+" /qn /norestart REBOOT=ReallySuppress /L*v \""+
            Path.Combine(dir,Guid.NewGuid().ToString("N")+".log")+"\"");
        Thread.Sleep(2000);
    }
    static void SetSDK(int desired)
    {
        int now=SDK();
        if(now==desired)return;
        if(now>desired){
            MSI("/x "+(now==2?Product:OldProduct));
            Require(SDK()==0,"Incomplete removal");
        }
        if(desired>0)MSI("/i \""+FileAt(desired==2?0:1)+"\" MSIFASTINSTALL=3");
        Require(SDK()==desired,"SDK verification failed");
        Log("Verified SDK generation "+desired);
    }
    const string SystemKey = @"SYSTEM\CurrentControlSet\";
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out uint status,out uint problem,uint node,uint flags);

    static string Audio(out string inf)
    {
        inf = null;
        using(var acpi = Registry.LocalMachine.OpenSubKey(SystemKey + @"Enum\ACPI\AMDI0203"))
            Require(acpi == null || acpi.SubKeyCount == 0,"OEM audio device present");
        string found = null;
        using(var media = Registry.LocalMachine.OpenSubKey(SystemKey + @"Enum\ROOT\MEDIA")) {
            if(media == null) return null;
            foreach(string key in media.GetSubKeyNames()) {
                using(var entry = media.OpenSubKey(key)) {
                    var ids = entry.GetValue("HardwareID") as string[];
                    if(ids == null || !ids.Contains(Root,StringComparer.OrdinalIgnoreCase)) continue;
                    Require(found == null && Regex.IsMatch(key,@"^\d{4}$"),"Ambiguous audio devices");
                    found = @"ROOT\MEDIA\" + key;
                    uint node,status,problem;
                    Require(CM_Locate_DevNodeW(out node,found,0)==0 &&
                        CM_Get_DevNode_Status(out status,out problem,node,0)==0 &&
                        (status & 8)!=0 && problem==0,"Audio device is not started");
                    var driver=entry.GetValue("Driver") as string;
                    Require(Regex.IsMatch(driver??"", @"^\{4d36e96c-e325-11ce-bfc1-08002be10318\}\\\d{4}$",RegexOptions.IgnoreCase),"Unexpected audio class");
                    using(var soft=Registry.LocalMachine.OpenSubKey(SystemKey+@"Control\Class\"+driver))
                        inf=soft.GetValue("InfPath") as string;
                    Require(Regex.IsMatch(inf??"", @"^oem\d+\.inf$",RegexOptions.IgnoreCase) &&
                        DriverBackup.Hash(Path.Combine(Win,"INF",inf))==Pins[2] && Staged(),"Unrecognized audio driver");
                }
            }
        }
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DeviceInfo { public int Size; public Guid Class; public uint Node; public IntPtr Reserved; }
    [DllImport("setupapi.dll",SetLastError=true)]
    static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid cls, IntPtr window);
    [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool SetupDiCreateDeviceInfoW(IntPtr set,string name,ref Guid cls,string text,IntPtr window,uint flags,ref DeviceInfo info);
    [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set,ref DeviceInfo info,uint property,byte[] value,int length);
    [DllImport("setupapi.dll",SetLastError=true)]
    static extern bool SetupDiCallClassInstaller(uint action,IntPtr set,ref DeviceInfo info);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("newdev.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr window,string hardware,string file,uint flags,out bool restart);
    static void CheckNative(bool ok) {
        if(!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    static void CreateAudio() {
        var cls=new Guid("4d36e96c-e325-11ce-bfc1-08002be10318");
        var set=SetupDiCreateDeviceInfoList(ref cls,IntPtr.Zero);
        CheckNative(set!=new IntPtr(-1));
        var info=new DeviceInfo {Size=Marshal.SizeOf(typeof(DeviceInfo))};
        try {
            CheckNative(SetupDiCreateDeviceInfoW(set,"MEDIA",ref cls,null,IntPtr.Zero,1,ref info));
            byte[] ids=Encoding.Unicode.GetBytes(Root+"\0\0");
            CheckNative(SetupDiSetDeviceRegistryPropertyW(set,ref info,1,ids,ids.Length));
            CheckNative(SetupDiCallClassInstaller(0x19,set,ref info)); // DIF_REGISTERDEVICE
            try {
                bool restart;
                CheckNative(UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero,Root,FileAt(2),4,out restart));
                if(restart)throw new RestartNeeded();
                Thread.Sleep(4000);
                Require(HasAudio(),"New audio device failed verification");
            } catch(RestartNeeded) {throw;}
            catch {
                CheckNative(SetupDiCallClassInstaller(5,set,ref info)); // DIF_REMOVE only our new instance
                throw;
            }
        } finally { SetupDiDestroyDeviceInfoList(set); }
    }
    static bool Staged()
    {
        var packages=Directory.GetDirectories(Path.Combine(Environment.SystemDirectory,@"DriverStore\FileRepository"),"amdsafd.inf_*");
        if(packages.Length==0)return false;
        Require(packages.Length==1,"Competing audio packages");
        for(int i=2;i<5;i++)Require(DriverBackup.Hash(Path.Combine(packages[0],Names[i]))==Pins[i],"Unknown staged filter");
        return true;
    }
    static bool HasAudio(){string inf;return Audio(out inf)!=null;}
    static void SetAudio(bool wanted,bool keepPackage)
    {
        string inf;
        var id=Audio(out inf);
        if(wanted && id==null){
            Staged();
            CreateAudio();
        }
        if(!wanted && id!=null){
            Exec(Pnp,"/remove-device \""+id+"\"");
            Thread.Sleep(2000);
            Require(!HasAudio(),"Device still present");
            if(!keepPackage && Staged()){
                Require(DriverBackup.Hash(Path.Combine(Win,"INF",inf))==Pins[2],"Package changed");
                Exec(Pnp,"/delete-driver "+inf);
                Require(!Staged(),"Package still present");
            }
        }
        Require(HasAudio()==wanted,"Audio verification failed");
    }
    static void State(string phase,int sdk,bool audio)
    {
        var n=SDK(); string inf;var id=Audio(out inf);
        Log(phase+" SDK="+n+" audio="+(id??"absent")+" "+inf+" staged="+Staged());
        Require(n==sdk && (id!=null)==audio,"Unexpected state in "+phase);
    }
    sealed class SimulatedFailure : Exception {}
    internal static string Inventory()
    {
        try { return SDK()+"|"+(HasAudio()?"1":"0")+"|"+(Staged()?"1":"0"); }
        catch(Exception ex) { Debug.WriteLine(ex); return "Unknown"; }
    }

    const string Changes=@"SOFTWARE\Finesse\ComponentChanges\";
    // Never remove a shared component solely because a historical backup lacks it.
    // Only a verified, Finesse-owned upgrade from the embedded predecessor can be reversed.
    internal static bool RestoreKnown(string before, DeviceSnapshot target, long captured)
    {
        if (String.IsNullOrEmpty(before) || before=="Unknown") return false;
        if (Inventory()==before) return true;
        using(var change=Registry.LocalMachine.OpenSubKey(Changes+target.InstanceId))
        {
            if (change==null || (long)change.GetValue("Verified",0L)<=captured ||
                !Object.Equals(change.GetValue("Before"),before) ||
                !Object.Equals(change.GetValue("After"),Inventory()) ||
                !before.StartsWith("1|",StringComparison.Ordinal) || target.Driver!=DeviceProbe.PreviousDriver)
                return false;
        }
        using(var gate=new Mutex(false,@"Global\FinesseGo1Components"))
        {
            if(!gate.WaitOne(0))return false;
            try
            {
                Preflight(true);
                var now=DeviceProbe.Read();
                if (now.InstanceId!=target.InstanceId || now.PublishedInf!=target.PublishedInf ||
                    now.Driver!=target.Driver || SDK()!=2) return false;
                try { SetSDK(1); }
                catch(RestartNeeded){ throw; }
                catch { if(SDK()==0) SetSDK(2); throw; }
                return Inventory()==before;
            }
            finally {gate.ReleaseMutex();}
        }
    }

    static void Apply(bool simulate=false)
    {
        int before=SDK();
        bool had=HasAudio(),staged=Staged();
        Log("Baseline SDK="+before+" device="+had+" package="+staged);
        try{
            SetSDK(2);
            SetAudio(true,true);
            State("Installed",2,true);
            if(simulate)throw new SimulatedFailure();
        } catch(RestartNeeded){throw;}
        catch{
            try{if(!had)SetAudio(false,staged);}
            finally{SetSDK(before);}
            State("Rolled back",before,had);
            throw;
        }
    }
    internal static int Run()
    {
        using(var gate=new Mutex(false,@"Global\FinesseGo1Components")){
            if(!gate.WaitOne(0))return 1618;
            try{
                Preflight();
                var device=DeviceProbe.Read();
                using(var change=Registry.LocalMachine.CreateSubKey(Changes+device.InstanceId))
                {
                    change.DeleteValue("Verified",false);
                    change.SetValue("Before",Inventory());
                    change.Flush();
                    Apply();
                    change.SetValue("After",Inventory());
                    change.SetValue("Verified",DateTime.UtcNow.Ticks,RegistryValueKind.QWord);
                    change.Flush();
                }
                return 0;
            }catch(RestartNeeded){Log("Restart required, verify state before continuing");return 3010;}
            catch(Exception ex){Log(ex.ToString());return 1;}
            finally{gate.ReleaseMutex();}
        }
    }
}
#endif
