using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

// This MSI ships beside ccc2_install.exe. Both releases report EXE version
// 1.0.0.1, so the EXE version alone cannot identify a successful upgrade.
internal static class InstallManager
{
    internal const int Index = 2;
    internal const int Count = 3;
    internal const string Name = "AMD Install Manager";
    internal const string FileName = "amdinstallmanager.msi";
    internal const string Family = "{2677C222-0864-4490-8498-655C1E433707}";
    internal const string Product = "{3859E3AD-CAA3-407D-A61F-3693899182C9}";
    internal const string PreviousProduct = "{386F8A1E-3539-429F-B13C-806AE16493ED}";
    internal const string Version = "26.20.26343.1142";
    internal const string PreviousVersion = "26.20.26320.1318";
    internal const string Digest = "9B108B01B478E2CEB21ABA472E60C703D40DF76A0B645EAED633ED01E3E0FF08";
    internal const string PreviousDigest = "AD42723D2EB539ACB3797F5BE8235547B7C0C344C5D2878B3B7A95C79EAD2A32";
    internal const string RegistryPath = @"SOFTWARE\AMD\AMDInstallManager";
    internal const string Executable = "AMDInstallManager.exe";
    internal const string Library = "ADDL_Common.dll";
    internal const string ExeHash = "FF1F1B237D51553C463C0B494EDA300044E4C587582BF482CB73799AE9214679";
    internal const string LibHash = "2833908B41DE6FAFD107B2B74848F52E83399636E6C59EE27F97115C43A6612E";
    internal const string PreviousExeHash = "940D5673CD37381E39846A8290C6B78EC2E5ABD6EB5BBEEB7530320BD4B1C791";
    internal const string PreviousLibHash = "9247222027B15464788D094F889140874FFA1A9451027D3D6EBAF887F7AD081D";

    internal static bool Matches(string expected, string version, string exe, string library)
    {
        return version == expected && (expected == Version ? exe == ExeHash && library == LibHash :
            expected == PreviousVersion && exe == PreviousExeHash && library == PreviousLibHash);
    }

    private static string RuntimeHash(string name)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            @"AMD\AMDInstallManager", name);
        return File.Exists(path) ? DriverBackup.Hash(path) : null;
    }

    // Only permit a known same-release repair or AMD's own forward upgrade.
    // Never treat an inaccessible, unrelated, newer or duplicate record as absent.
    internal static char Decide(string target, string registered, string version, string exe, string library)
    {
        if (target != Version && target != PreviousVersion) throw new ArgumentException("target");
        if (version != null && version != target && !(target == Version && version == PreviousVersion))
            throw new MsiReadException(Name + " (" + version + ")");
        if (registered == target) return Matches(target, version, exe, library) ? 'C' : 'R';
        if (registered == PreviousVersion && target == Version &&
            (version == null || version == registered)) return 'U';
        if (registered == null && version == null && exe == null && library == null) return 'M';
        throw new MsiReadException(Name + " (" + (registered ?? version ?? "?") + ")");
    }

    internal static char Inspect(string target)
    {
        try
        {
            var related = AdrenalinPreview.RelatedProducts(Index).ToArray();
            var now = DeviceProbe.InspectMsi(Product, Version);
            var old = DeviceProbe.InspectMsi(PreviousProduct, PreviousVersion);
            AdrenalinPreview.RequireConsistentRegistration(now, Product, related);
            AdrenalinPreview.RequireConsistentRegistration(old, PreviousProduct, related);
            if (related.Length > 1 || now.State == MsiState.Different || old.State == MsiState.Different ||
                (related.Length == 1 && now.State != MsiState.Current && old.State != MsiState.Current))
                throw new MsiReadException(Name + " (" + String.Join(", ", related) + ")");
            string installed = now.State == MsiState.Current ? Version : old.State == MsiState.Current ? PreviousVersion : null;
            using (var key = Registry.LocalMachine.OpenSubKey(RegistryPath))
                return Decide(target, installed, key == null ? null : key.GetValue("version") as string,
                    RuntimeHash(Executable), RuntimeHash(Library));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
        {
            throw new MsiReadException(Name + " " + e.Message);
        }
    }

    internal static string RelativePath(string driver)
    {
        if (driver == DeviceRules.Target) return Path.Combine("B026907", FileName);
        if (driver == DeviceProbe.PreviousDriver) return Path.Combine("B026806", FileName);
        throw new InvalidDataException(Name);
    }

    internal static void Prepare(string source, string destination, string expected)
    {
        DriverBackup.RequireOrdinaryPath(source);
        using (var stream = File.OpenRead(source))
        {
            if (DriverBackup.Hash(source) != expected || AmdExtraction.WindowsSignatureStatus(source) != 0)
                throw new InvalidDataException(Name + " MSI");
            AdrenalinPreview.PrepareEmbeddedMsi(stream, destination, 0, checked((int)stream.Length), expected);
        }
    }
}
