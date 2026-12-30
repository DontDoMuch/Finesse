using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Separate from the signed INF. This never writes the restricted-mode table.
internal static class HandheldModes
{
    internal const string Table = "DALNonStandardModesBCD5";
    internal const string Backup = "FinesseOriginalModesV1";

    internal static int[] Widths(DeviceProfile p)
    {
        if (p == null || !DeviceProfile.Supported.Contains(p)) throw new InvalidDataException();
        switch (p.Suffix)
        {
            case "Go1": return new[] {1280,1600,1920,2560};
            case "GoS": case "Go2": case "Go2Z2": return new[] {1280,1600,1920};
            default: throw new InvalidDataException();
        }
    }


    [DllImport("user32.dll", ExactSpelling=true)]
    static extern bool EnumDisplaySettingsW(IntPtr name,int index,[In,Out] byte[] mode);

    internal static string Label(DeviceProfile p)
    {
        var widths=Widths(p);
        string fallback=String.Join(", ", widths.Select(w=>w+" x "+(w*5/8)));
        try { Panel(p); } catch(IOException) { return fallback; }
        var rows=new System.Collections.Generic.List<int[]>();
        int rotation=-1;
        for(int i=-1;i<4096;i++){
            var mode=new byte[220]; mode[68]=220;
            if(!EnumDisplaySettingsW(IntPtr.Zero,i,mode)) break;
            if(i<0) { rotation=BitConverter.ToInt32(mode,84); continue; }
            if(BitConverter.ToInt32(mode,84)!=rotation || BitConverter.ToInt32(mode,168)!=32 ||
               (BitConverter.ToInt32(mode,180)&2)!=0) continue;
            rows.Add(new[]{BitConverter.ToInt32(mode,172),BitConverter.ToInt32(mode,176),BitConverter.ToInt32(mode,184)});
        }
        return rows.Count==0 ? fallback : RateLabel(p,rows);
    }

    internal static string RateLabel(DeviceProfile p,System.Collections.Generic.IEnumerable<int[]> rows)
    {
        return "Current display rates (Hz)" + Environment.NewLine +
            String.Join(Environment.NewLine,Widths(p).Select(w=>{
                int h=w*5/8;
                var hz=rows.Where(r=>r[0]==w && r[1]==h && r[2]>1).Select(r=>r[2]).Distinct().OrderBy(v=>v).ToArray();
                return w+" x "+h+"   "+(hz.Length==0?"Unavailable":String.Join(" / ",hz));
            }));
    }

    internal static byte[] Encode(DeviceProfile p, bool rotated)
    {
        var widths = Widths(p);
        // Native timing comes from the panel. DAL dimensions use scanout orientation.
        return widths.Take(widths.Length - 1).SelectMany(w => {
            int h = w * 5 / 8;
            return new[] { rotated ? h : w, rotated ? w : h, 0, 0 }
                .SelectMany(v => new[] { Bcd(v / 100), Bcd(v % 100) });
        }).ToArray();
    }
    private static byte Bcd(int v) { return checked((byte)(16 * (v / 10) + v % 10)); }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] data, ref uint modes, byte[] info, IntPtr topology);

    internal static bool Panel(DeviceProfile p)
    {
        uint paths, modes;
        if (GetDisplayConfigBufferSizes(2,out paths,out modes)!=0 || paths!=1 || modes>64)
            throw new IOException("Use the internal display only.");
        var path=new byte[72];
        var info=new byte[64*modes];
        if (QueryDisplayConfig(2,ref paths,path,ref modes,info,IntPtr.Zero)!=0 || paths!=1)
            throw new IOException("Display topology changed.");
        int technology=BitConverter.ToInt32(path,36), rotation=BitConverter.ToInt32(path,40);
        if ((technology!=Int32.MinValue && technology!=11 && technology!=6 && technology!=13) ||
            rotation<1 || rotation>4) throw new IOException("Internal panel not identified.");
        bool rotated=rotation==2 || rotation==4;
        int w=Widths(p).Last(), h=w*5/8;
        bool source=false, target=false;
        for(int i=0;i<modes;i++)
        {
            int offset=i*64, type=BitConverter.ToInt32(info,offset);
            if(type!=1 && type!=2) continue;
            int k=offset+(type==1 ? 16 : 40);
            if(BitConverter.ToInt32(info,k)!=(rotated?h:w) || BitConverter.ToInt32(info,k+4)!=(rotated?w:h))
                throw new IOException("Return the handheld to native landscape resolution.");
            if(type==1) source=true; else target=true;
        }
        if(!source || !target) throw new IOException("Missing panel mode.");
        return rotated;
    }

    private static bool Same(byte[] a,byte[] b) { return a==null ? b==null : b!=null && a.SequenceEqual(b); }
    private static bool Known(DeviceProfile p, byte[] b, bool legacyBackup=false)
    {
        if(b==null) return true;
        // Only accept tables seen in the corresponding installer, never arbitrary backup data.
        // Native Z2 has no injected mode table. Preserve unfamiliar panel data.
        // Earlier saved backups used the Extreme table, which remains readable.
        if(DeviceProfile.IsNative(p.Name) && !legacyBackup)return false;
        int index=Array.IndexOf(AmdCandidate.Profiles,DeviceProfile.IsNative(p.Name)?"Legion Go 2 (Z2 Extreme)":p.Name);
        string prefix="HKR,,"+Table+",%REG_BINARY%,";
        string row=AmdProfilePolicies.ForProfile(index).Single(x=>x.StartsWith(prefix,StringComparison.Ordinal));
        return Same(b,row.Substring(prefix.Length).Split(',').Select(x=>Convert.ToByte(x,16)).ToArray());
    }

    // The display class key can be recreated during a driver switch. Store only
    // the orientation and validated original table under the exact PnP instance.
    private const string Preferences = @"SOFTWARE\Finesse\DisplayProfilesV1";
    internal const string Selection = "SelectedProfile";
    internal enum Operation { Apply, Reset, Remember, Resume, Inspect }

    private static byte[] Original(DeviceProfile p, byte[] saved)
    {
        if (saved == null || saved.Length < 1 || saved[0] != (saved.Length == 1 ? 0 : 1))
            throw new InvalidDataException("Invalid display backup.");
        byte[] original = saved.Length == 1 ? null : saved.Skip(1).ToArray();
        if (!Known(p, original,true)) throw new InvalidDataException("Unrecognized display backup.");
        return original;
    }

    internal static string Update(DeviceProfile p, Operation op, bool rotated,
        Func<string,byte[]> read, Action<string,byte[]> write)
    {
        byte[] selected = read(Selection), saved = read(Backup), current = read(Table);
        bool automatic = op == Operation.Resume || op == Operation.Inspect;
        if (selected == null && (automatic || (op == Operation.Remember && saved == null)))
            return "NotSelected";
        byte[] prior = saved;
        if (selected != null)
        {
            if (selected.Length < 2 || selected[0] > 1) throw new InvalidDataException("Invalid display preference.");
            prior = selected.Skip(1).ToArray();
            Original(p, prior);
            if (saved != null && !Same(prior, saved)) throw new IOException("Display backups differ.");
            if (automatic) rotated = selected[0] == 1;
        }
        if (saved != null) Original(p, saved);
        bool portrait = Same(current, Encode(p,true)), landscape = Same(current, Encode(p,false));
        if (!portrait && !landscape && !Known(p,current))
        {
            if (automatic || op == Operation.Remember) return "Custom";
            throw new IOException("Custom display table detected.");
        }
        if (op == Operation.Remember)
        {
            if (selected != null) return "Remembered";
            // Migrate only an actively applied profile with a verified backup.
            if (!portrait && !landscape) return "NotSelected";
            rotated = portrait;
        }
        if (prior == null && (portrait || landscape)) throw new IOException("Original display list unavailable.");
        byte[] desired = Encode(p,rotated);
        if (op == Operation.Inspect)
            return Same(current,desired) && saved != null ? "Current" : "Pending";
        if (op == Operation.Reset && prior == null) return "NotSelected";
        if (prior == null) prior = current == null ? new byte[]{0} : new byte[]{1}.Concat(current).ToArray();
        byte[] preference = new byte[]{(byte)(rotated ? 1 : 0)}.Concat(prior).ToArray();
        bool reset = op == Operation.Reset;
        byte[] target = reset ? Original(p,prior) : desired;
        var undo = new System.Collections.Generic.Stack<Action>();
        Action<string,byte[],byte[]> change = (name, before, after) => {
            if (!Same(read(name),before)) throw new IOException("Display configuration changed during update.");
            if (Same(before,after)) return;
            undo.Push(() => { if (Same(read(name),after)) write(name,before); });
            write(name,after);
            if (!Same(read(name),after)) throw new IOException("Display setting verification failed.");
        };
        try
        {
            if (!reset) change(Backup,saved,prior);
            change(Table,current,target);
            change(Selection,selected,reset ? null : preference);
            if (reset) change(Backup,saved,null);
            return reset ? "Restored" : op == Operation.Remember ? "Remembered" : Same(current,target) ? "Current" : "Applied";
        }
        catch
        {
            bool failed = false;
            while (undo.Count != 0) try { undo.Pop()(); } catch { failed = true; }
            if (failed) throw new IOException("Display recovery incomplete. Check the saved profile.");
            throw;
        }
    }

    private static byte[] Binary(RegistryKey key, string name)
    {
        if (key == null) return null;
        object v = key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (v == null && !key.GetValueNames().Contains(name,StringComparer.OrdinalIgnoreCase)) return null;
        if (!(v is byte[]) || key.GetValueKind(name) != RegistryValueKind.Binary) throw new InvalidDataException();
        return (byte[])v;
    }

    private static void Put(RegistryKey key,string name,byte[] data)
    {
        if (data == null) key.DeleteValue(name,false);
        else key.SetValue(name,data,RegistryValueKind.Binary);
        key.Flush();
    }

    private static string Access(DeviceSnapshot d, Operation op, bool rotated = false)
    {
        var p = DeviceRules.Profile(d.InstanceId);
        if (p == null || !d.WindowsSupported || d.Matches != 1 || d.ProblemCode != 0 || d.Profile != p.Name)
            throw new InvalidDataException("Unexpected display adapter.");
        string path = AdapterPreferences.DriverKey(d.InstanceId);
        using (var key = Registry.LocalMachine.OpenSubKey(path,op != Operation.Inspect))
        {
            Func<bool> matches = () => key != null && AdapterPreferences.DriverKey(d.InstanceId) == path &&
                String.Equals(key.GetValue("InfPath") as string,d.PublishedInf,StringComparison.OrdinalIgnoreCase) &&
                String.Equals(key.GetValue("MatchingDeviceId") as string,p.HardwareId,StringComparison.OrdinalIgnoreCase);
            if (!matches()) throw new IOException("Display adapter changed.");
            return Update(p,op,rotated,name => {
                if (name != Selection) return Binary(key,name);
                using (var prefs = Registry.LocalMachine.OpenSubKey(Preferences))
                    return Binary(prefs,d.InstanceId);
            }, (name,data) => {
                if (op == Operation.Inspect || !matches()) throw new IOException("Display adapter changed.");
                if (name == Selection)
                {
                    using (var prefs = Registry.LocalMachine.CreateSubKey(Preferences))
                        Put(prefs,d.InstanceId,data);
                }
                else Put(key,name,data);
            });
        }
    }

    // An explicit return to stock survives subsequent repairs and upgrades.
    const string Stock=@"SOFTWARE\Finesse\StockDisplay";
    internal static bool KeepStock(DeviceSnapshot d)
    {
        using(var key=Registry.LocalMachine.OpenSubKey(Stock))
            return key!=null && Object.Equals(key.GetValue(d.InstanceId),1);
    }

    internal static bool Ready(DeviceSnapshot d)
    {
        return KeepStock(d) || Access(d,Operation.Inspect)=="Current";
    }

    internal static bool Ensure(DeviceSnapshot d)
    {
        return Ready(d) || ApplyVerified(d.InstanceId,d.PublishedInf,false)==0;
    }

    internal static bool Pending(DeviceSnapshot d)
    {
        try { return !KeepStock(d) && Access(d,Operation.Inspect) == "Pending"; }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); return false; }
    }

    internal static bool Track(DeviceSnapshot d, Operation op, System.Xml.Linq.XElement report)
    {
        try
        {
            string result = Access(d,op);
            report.Add(new System.Xml.Linq.XElement("DisplayProfile" + op,result));
            return result == "Remembered" || result == "Current" || result == "Applied";
        }
        catch (Exception ex)
        {
            // A display preference error must not undo a successful driver binding.
            report.Add(new System.Xml.Linq.XElement("DisplayProfile" + op,ex.GetType().Name));
            return false;
        }
    }

    internal static int Resume(string instance,string inf)
    {
        var d = DeviceProbe.Read();
        if (d.InstanceId != instance || d.PublishedInf != inf || !Pending(d)) return 87;
        return Access(d,Operation.Resume) == "Applied" || Access(d,Operation.Inspect) == "Current" ? 0 : 13;
    }

    internal static int Run(string instance,string inf,bool restore)
    {
        var d=DeviceProbe.Read();
        var p=DeviceRules.Profile(instance);
        if(p==null || !d.WindowsSupported || d.Matches!=1 || d.ProblemCode!=0 || d.InstanceId!=instance ||
            d.PublishedInf!=inf || !DeviceRules.DriverMatches(d.Driver) || d.Profile!=p.Name ||
            !InstalledCatalogAudit.Check(d,(n,total)=>{}).Complete) return 87;
        int result=ApplyVerified(instance,inf,restore);
        if(result==0)using(var key=Registry.LocalMachine.CreateSubKey(Stock))
        {
            if(restore)key.SetValue(d.InstanceId,1);
            else key.DeleteValue(d.InstanceId,false);
        }
        return result;
    }

    internal static int ApplyVerified(string instance,string inf,bool restore)
    {
        var d = DeviceProbe.Read();
        var p = DeviceRules.Profile(instance);
        if (!d.SupportedHandheld || d.InstanceId != instance || d.PublishedInf != inf ||
            d.ProblemCode != 0 || !DeviceRules.DriverMatches(d.Driver)) return 87;
        Access(d,restore ? Operation.Reset : Operation.Apply,!restore && Panel(p));
        return 0;
    }
}
