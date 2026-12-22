using System;
using System.IO;
using System.Reflection;
using System.Linq;
class Probe {
 const BindingFlags S=BindingFlags.NonPublic|BindingFlags.Static;
 static void Check(bool ok,string label){if(!ok) throw new Exception(label);}
 static int Main(string[] args){try{
 var a=Assembly.Load(File.ReadAllBytes(args[0]));
 var start=a.GetType("FinesseRuntime").GetMethod("IsDownload",S);
 string root=@"C:\Users\Example\Downloads\Finesse";
 Func<string,bool> accepts=p=>(bool)start.Invoke(null,new object[]{p,root});
 Check(accepts(@"C:\Users\Example\Downloads\BYOF-Finesse\Finesse-26.12.1-Universal.exe"),"reported launch path");
 Check(accepts(root+@"\Finesse-26.12.1-Universal.exe"),"Finesse root");
 Check(accepts(@"C:\Users\Example\Downloads\Extracted\Tester\Finesse.exe"),"nested tester");
 Check(!accepts(root+@"\Applications\hash\Finesse.exe")&&!accepts(root+@"\Backups\Finesse.exe")&&!accepts(@"C:\Users\Example\Downloads-old\Finesse.exe"),"restricted folders");
 Console.WriteLine("PASS launch rules including original failing path");
 var registration=a.GetType("OriginalCatalog");
 Check(registration!=null && registration.GetMethod("VerifyOrRegister",S)!=null &&
       registration.GetMethod("Repair",S)!=null && (string)registration.GetField("Contract",S).GetRawConstantValue()=="Finesse.DualCatalog.v1","missing dual catalog implementation");
 Check(a.GetType("CatalogRegistrationTests")==null,"test fixture in production binary");
 var lookup=a.GetType("DeviceRules").GetMethod("Profile",S);
 var t=a.GetType("LocalRelease");
 var require=a.GetType("CatalogPreflight").GetMethod("RequireModifiedMembers",S);
 var models=new[]{"Legion Go 1","Legion Go S (Z1 Extreme)","Legion Go 2 (Z2 Extreme)"};
 var ids=new[]{"15BF&SUBSYS_381217AA&REV_04","15BF&SUBSYS_380C17AA&REV_04","150E&SUBSYS_381C17AA&REV_C5"};
 if(args.Length>2)Check((bool)t.GetMethod("VerifyPublisher",S).Invoke(null,new object[]{args[0]}),"Publisher");
 const string nativeId=@"PCI\VEN_1002&DEV_1900&SUBSYS_380317AA&REV_B9\test";
 var native=lookup.Invoke(null,new object[]{nativeId});
 Check(native!=null && (string)native.GetType().GetField("Name",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(native)=="Legion Go 2 (Z2)","Z2 identity");
 Check(lookup.Invoke(null,new object[]{nativeId.Replace("REV_B9","REV_C7")})==null,"Z2 revision");
 Console.WriteLine("PASS Legion Go 2 (Z2) exact ID, rejected C7");
 for(int i=0;i<3;i++){
 string id=@"PCI\VEN_1002&DEV_"+ids[i]+@"\test";
 var p=lookup.Invoke(null,new object[]{id});
 Check(p!=null && (string)p.GetType().GetField("Name",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(p)==models[i],"identity");
 Check(lookup.Invoke(null,new object[]{id.Substring(0,id.Length-7)+@"FF\test"})==null,"wrong revision");
 var raw=(byte[])t.GetMethod("Template",S).Invoke(null,new object[]{models[i]});
 string path=Path.Combine(args[1],i+".cat");
 File.WriteAllBytes(path,raw);
 try{require.Invoke(null,new object[]{path,"Legion Go 2 (Z2)"});throw new Exception("Z2 accepted template");}
 catch(TargetInvocationException e){if(!(e.InnerException is InvalidDataException))throw;}
 for(int j=0;j<3;j++){
 bool ok=true;
 try{require.Invoke(null,new object[]{path,models[j]});}catch(TargetInvocationException e){if(!(e.InnerException is InvalidDataException))throw;ok=false;}
 Check(ok==(i==j),"catalog mismatch "+i+"/"+j);}
 Console.WriteLine("PASS "+models[i]+" exact ID, rejected wrong revision, catalog accepted only for target");
 }
 return 0;}catch(Exception e){Console.WriteLine(e.GetBaseException());return 1;}}
}
