using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal static class AmdCandidate
{
    private const string Inf = "u0206168.inf";
    private const string Dat = "B026806/amdgcf.dat";
    private const string Catalog = "u0206168.cat";
    private const string Manufacturer = "[ATI.Mfg.NTamd64.10.0.1..19044]\r\n";
    private static readonly Encoding Latin1 = Encoding.GetEncoding(28591);
    private static readonly string[] Sections = { "", ".Services", ".HW", ".Software", ".Components", ".GeneralConfigData" };
    internal static readonly string[] Profiles = DeviceProfile.Supported.Select(item => item.Name).ToArray();
    private static readonly string[][] PreviousProfileHashes = {
        new[] { "B07D5032DEDD90D1ACCDCC6791836061A0A66F0CF33BDBF98988863D05EEB7DD",
            "ECC0B26F916DE9B8FCE97C0798BFF9D34CFEE68AFA0EE640964035494B7364B2",
            "CE7E5116B86258FC6FD9E2A948975600D09ADCD098FC5D0E7D4D291D32EAAA04" },
        new[] { "5F0E693B719625188B92DBFF1EC77240F49C0D006ACC083FA9E7D1D57CD50459",
            "5E4E9005664506BB70D5274BD41521A6894B76EDCC3C140625DDD3228B13B8C1",
            "F060F9E05A879CAA0861A8B943FE6A304BB4672252C33ECCD5652CDF2CE652C8" },
        new[] { "9E93B397ABFC27FE13F03042D25B4C1B5A1C6FFAA1C3FE9B405B5D2D2E45AF6F",
            "082FC2BB6A78C390ABD502A56E0DC27DD6364764D6E5D47CF5A2C1F9135570CC",
            "455D38A65009D8B705810FC9E50D577E1C9AD3E1933A373661F4327316352DE7" }
    };

    internal static bool IsPreviousProfile(string profile, string infHash)
    {
        int index = Array.IndexOf(Profiles, profile);
        return index >= 0 && Array.IndexOf(PreviousProfileHashes[index], infHash) >= 0;
    }

    private sealed class Recipe
    {
        internal string Suffix, HardwareId, Family, Section, GraphicsName, Before, After, DatHash, ManifestHash;
        internal string[] Policy;
        internal int Device, Revision;
    }

    private static Recipe Select(string profile)
    {
        int index = Array.IndexOf(Profiles, profile);
        if (index < 0) throw new InvalidDataException("FINESSE_CANDIDATE_UNSUPPORTED_PROFILE");
        var identity = DeviceProfile.Supported[index];
        return new Recipe {
            Suffix = identity.Suffix, Device = identity.Device, Revision = identity.Revision, Family = identity.Family,
            HardwareId = identity.HardwareId, Section = identity.Section, GraphicsName = identity.GraphicsName,
            Policy = AmdProfilePolicies.ForProfile(index),
            Before = new[] {
                "B01F078E303A067CAAAFA1156FF0DBA1C9816B1AD220ABBDBD81B868EB5D90B7",
                "34A7508DD5669CC65F1F7AE9FBBADB881174A0029D08B7EA0937E258AE696AD9",
                "F0D2DAD1F576B4F26E2D0DFD9733BCC2BD9FE452D49D09CCBFF82D95BA16F2AC"
            }[index],
            After = new[] {
                "E5BA549AD52D780674B2784C349B5C1DB6D7D777B558A7D7E150DBE3D000A358",
                "8D6BC14FFEB2A4DC8B80BB55144BE1EE6C4422A0F023233C971B6AD72F92B88B",
                "CB65B79C1ADDEB00BE366161F7DD2FC5296477C984E2E624C886AED0767AC915"
            }[index],
            DatHash = identity.Family == "Strix" ? "6260C544F7843A55B2F9A8BC2A65B080ACA73402BC3C6949D90CDE4DC1A73D37" :
                "216C16F28D44D16A182618F6C9D0C75428DDB0EA06D3026BF3DCD8EA2A043368",
            ManifestHash = new[] {
                "41E5FDD9A4AEF0765561479A9659047173FD2E680BAADAB1AC9AF75E1126DDE2",
                "86CC6C63EEB6660D8281CB0A93AAAD1ECC82A9FF19B4E9EEF7731886E5966E94",
                "6BF29A933B1CD9E4B1D670B842B1D82618D6735BA604FB3D51357649B88C4434"
            }[index]
        };
    }

    internal static string Prepare(string source, string profile, Action<int, int> report)
    {
        source = FinesseRuntime.WorkspacePath(source);
        var recipe = Select(profile);
        var inventory = AmdExtraction.Inventory();
        VerifyOriginalCatalog(source, inventory);
        var changes = Transform(source, recipe, inventory);
        string manifest = ExpectedManifest(recipe, inventory);
        string folder = Path.Combine(DriverBackup.FinesseRoot(), "Preparation",
            "Unsigned-" + recipe.Suffix + "-" + Guid.NewGuid().ToString("N"));
        string candidate = Path.Combine(folder, "Driver");
        DriverBackup.RequireOrdinaryPath(candidate);
        Directory.CreateDirectory(candidate);
        int done = 0;
        report(0, inventory.Count - 1);
        foreach (var entry in inventory.Where(item => item.Key != Catalog))
        {
            string destination = Path.Combine(candidate, entry.Key.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            byte[] modified;
            if (changes.TryGetValue(entry.Key, out modified)) File.WriteAllBytes(destination, modified);
            else
            {
                string original = Path.Combine(source, entry.Key.Replace('/', '\\'));
                DriverBackup.RequireOrdinaryPath(original);
                File.Copy(original, destination);
            }
            string expected = entry.Key == Inf ? recipe.After : entry.Key == Dat ? recipe.DatHash : entry.Value;
            if (DriverBackup.Hash(destination) != expected)
                throw new InvalidDataException("FINESSE_CANDIDATE_FILE_HASH_MISMATCH: " + entry.Key);
            report(++done, inventory.Count - 1);
        }
        File.WriteAllText(Path.Combine(folder, "UnsignedCandidate.sha256"), manifest, new UTF8Encoding(false));
        return candidate;
    }

    internal static string VerifyRecipe(string source, string profile)
    {
        var recipe = Select(profile);
        var inventory = AmdExtraction.Inventory();
        Transform(source, recipe, inventory);
        ExpectedManifest(recipe, inventory);
        return recipe.ManifestHash;
    }

    internal static Dictionary<string, string> ExpectedFiles(string profile)
    {
        var recipe = Select(profile);
        var files = AmdExtraction.Inventory();
        ExpectedManifest(recipe, files);
        files.Remove(Catalog);
        files[Inf] = recipe.After;
        files[Dat] = recipe.DatHash;
        return files;
    }

    private static Dictionary<string, byte[]> Transform(string source, Recipe recipe, IDictionary<string, string> inventory)
    {
        byte[] inf = ReadPinned(source, Inf, inventory[Inf]);
        byte[] dat = ReadPinned(source, Dat, inventory[Dat]);
        string original = Latin1.GetString(inf);
        if (Count(original, Manufacturer) != 1)
            throw new InvalidDataException("FINESSE_AMD_INF_MANUFACTURER_SECTION_MISMATCH");
        int insert = original.IndexOf(Manufacturer, StringComparison.Ordinal) + Manufacturer.Length;
        string mapping = String.Format("\"{0}\" = {1}, {2}\r\n", recipe.GraphicsName, recipe.Section, recipe.HardwareId);
        var rebuilt = new StringBuilder(original.Insert(insert, mapping));
        rebuilt.Append("\r\n; Finesse 26.11.2 device profile\r\n\r\n");
        string policyName = "LegionGo_Finesse_" + recipe.Suffix + "_Policy";
        foreach (string suffix in Sections)
        {
            string header = "[ati2mtag_" + recipe.Family + suffix + "]\r\n";
            if (Count(original, header) != 1)
                throw new InvalidDataException("FINESSE_AMD_INF_SECTION_MISMATCH: " + header);
            int start = original.IndexOf(header, StringComparison.Ordinal) + header.Length;
            var next = new Regex(@"^\[[^\]\r\n]+\]\r\n", RegexOptions.Multiline).Match(original, start);
            string body = original.Substring(start, (next.Success ? next.Index : original.Length) - start).TrimEnd('\r', '\n');
            rebuilt.Append('[').Append(recipe.Section).Append(suffix).Append("]\r\n");
            if (body.Length != 0) rebuilt.Append(body).Append("\r\n");
            if (suffix.Length == 0) rebuilt.Append("AddReg = ").Append(policyName).Append("\r\n");
            rebuilt.Append("\r\n");
        }
        rebuilt.Append('[').Append(policyName).Append("]\r\n");
        foreach (string row in recipe.Policy) rebuilt.Append(row).Append("\r\n");
        string prepared = rebuilt.ToString();
        if (Hash(Latin1.GetBytes(prepared)) != recipe.Before)
            throw new InvalidDataException("FINESSE_PROFILE_INF_HASH_MISMATCH");
        foreach (string dependency in new[] { "CopyINF = .\\amdcp\\amdcp.inf\r\n", "CopyINF=amduw23e.inf\r\n" })
        {
            if (Count(prepared, dependency) != 11)
                throw new InvalidDataException("FINESSE_COPYINF_COUNT_MISMATCH");
            prepared = prepared.Replace(dependency, "");
        }
        inf = Latin1.GetBytes(prepared);
        dat = AmdDat26112.Build(dat, recipe.Device, recipe.Revision);
        if (Hash(inf) != recipe.After || Hash(dat) != recipe.DatHash)
            throw new InvalidDataException("FINESSE_CANDIDATE_INF_OR_DAT_HASH_MISMATCH");
        return new Dictionary<string, byte[]> { { Inf, inf }, { Dat, dat } };
    }

    private static string ExpectedManifest(Recipe recipe, IDictionary<string, string> inventory)
    {
        string manifest = String.Concat(inventory.Where(entry => entry.Key != Catalog)
            .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => (entry.Key == Inf ? recipe.After : entry.Key == Dat ? recipe.DatHash : entry.Value)
                + "  " + entry.Key + "\n"));
        if (Hash(Encoding.UTF8.GetBytes(manifest)) != recipe.ManifestHash)
            throw new InvalidDataException("FINESSE_CANDIDATE_MANIFEST_MISMATCH");
        return manifest;
    }

    private static void VerifyOriginalCatalog(string source, IDictionary<string, string> inventory)
    {
        string path = Path.Combine(source, Catalog);
        DriverBackup.RequireOrdinaryPath(path);
        if (DriverBackup.Hash(path) != inventory[Catalog])
            throw new InvalidDataException("FINESSE_ORIGINAL_CATALOG_HASH_MISMATCH");
    }

    private static byte[] ReadPinned(string source, string relative, string expected)
    {
        string path = Path.Combine(source, relative.Replace('/', '\\'));
        DriverBackup.RequireOrdinaryPath(path);
        byte[] bytes = File.ReadAllBytes(path);
        if (Hash(bytes) != expected) throw new InvalidDataException("FINESSE_ORIGINAL_HASH_MISMATCH: " + relative);
        return bytes;
    }

    private static int Count(string text, string value)
    {
        return text.Split(new[] { value }, StringSplitOptions.None).Length - 1;
    }

    private static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }
}
