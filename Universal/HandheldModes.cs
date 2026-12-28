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

    internal static string Label(DeviceProfile p)
    {
        return String.Join(", ", Widths(p).Select(w => w + " × " + (w * 5 / 8)));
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
    private static bool Known(DeviceProfile p, byte[] b)
    {
        if(b==null) return true;
        // Only accept tables seen in the corresponding installer, never arbitrary backup data.
        int index=Array.IndexOf(AmdCandidate.Profiles,DeviceProfile.IsNative(p.Name)?"Legion Go 2 (Z2 Extreme)":p.Name);
        string prefix="HKR,,"+Table+",%REG_BINARY%,";
        string row=AmdProfilePolicies.ForProfile(index).Single(x=>x.StartsWith(prefix,StringComparison.Ordinal));
        return Same(b,row.Substring(prefix.Length).Split(',').Select(x=>Convert.ToByte(x,16)).ToArray());
    }

    internal static void Change(DeviceProfile p, bool rotated, bool restore, Func<string,byte[]> read, Action<string,byte[]> write)
    {
        byte[] before=read(Table), saved=read(Backup), desired=Encode(p,rotated);
        if(saved!=null)
        {
            if(saved.Length<1 || saved[0]!=(byte)(saved.Length==1?0:1)) throw new InvalidDataException();
            byte[] original=saved.Length==1?null:saved.Skip(1).ToArray();
            if(!Known(p,original)) throw new InvalidDataException();
            if(!Same(before,original) && !Same(before,Encode(p,true)) && !Same(before,Encode(p,false)))
                throw new IOException("Display settings changed outside Finesse.");
            if(restore)
            {
                if(!Same(before,original)) write(Table,original);
                if(!Same(read(Table),original)) throw new IOException("Restore failed.");
                write(Backup,null);
                if(read(Backup)!=null) throw new IOException("Check backup.");
                return;
            }
        }
        else
        {
            if(restore || Same(before,desired)) return;
            if(!Known(p,before)) throw new IOException("Custom display table detected.");
            var copy=before==null?new byte[]{0}:new byte[]{1}.Concat(before).ToArray();
            write(Backup,copy);
            if(!Same(read(Backup),copy)) throw new IOException("Backup failed.");
        }
        if(Same(before,desired)) return;
        try
        {
            write(Table,desired);
            if(!Same(read(Table),desired)) throw new IOException("Readback failed.");
        }
        catch
        {
            if(Same(read(Table),desired)) write(Table,before);
            if(!Same(read(Table),before)) throw new IOException("Review retained backup.");
            if(saved==null) write(Backup,null);
            throw;
        }
    }

    internal static int Run(string instance,string inf,bool restore)
    {
        var d=DeviceProbe.Read();
        var p=DeviceRules.Profile(instance);
        if(p==null || !d.WindowsSupported || d.Matches!=1 || d.ProblemCode!=0 || d.InstanceId!=instance ||
            d.PublishedInf!=inf || !DeviceRules.DriverMatches(d.Driver) || d.Profile!=p.Name ||
            !InstalledCatalogAudit.Check(d,(n,total)=>{}).Complete) return 87;
        bool rotated=!restore && Panel(p);
        using(var k=Registry.LocalMachine.OpenSubKey(AdapterPreferences.DriverKey(instance),true))
        {
            if(k==null || !String.Equals(k.GetValue("InfPath") as string,inf,StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(k.GetValue("MatchingDeviceId") as string,p.HardwareId,StringComparison.OrdinalIgnoreCase)) return 87;
            Change(p,rotated,restore,n=>{
                object value=k.GetValue(n);
                if(value!=null && !(value is byte[])) throw new InvalidDataException();
                return (byte[])value;
            },(n,b)=>{
                if(b==null) k.DeleteValue(n,false); else k.SetValue(n,b,RegistryValueKind.Binary);
                k.Flush();
            });
        }
        return 0;
    }
}
