#if FINESSE_LOCAL
using System;
using System.IO;

internal static class CatalogRegistrationTests
{
    internal static void Run()
    {
        if (CatalogPreflight.GraphicsFiles.Length != 14 ||
            Array.IndexOf(CatalogPreflight.GraphicsFiles, "amdxx64.dll") < 0)
            throw new Exception("Unexpected graphics audit coverage");
        Scenario(14, 14, 0, 14, 14, false, 0);
        Scenario(0, 14, 0, 14, 14, false, 1);
        Scenario(13, 14, 0, 14, 14, false, 1);
        Scenario(0, 14, 0, 13, 14, true, 1);
        Scenario(0, 14, 0, 14, 13, true, 1);
        Scenario(14, 13, 0, 14, 14, true, 0);
        Scenario(0, 14, 1, 14, 14, true, 0);
        Scenario(0, 0, 0, 14, 14, true, 0);
        bool rejected = false;
        try { CatalogPreflight.RequireOfficial(typeof(CatalogRegistrationTests).Assembly.Location,
            AmdExtraction.Inventory()["u0206916.cat"]); }
        catch (InvalidDataException e) { rejected = e.Message == "FINESSE_ORIGINAL_CATALOG_HASH_MISMATCH"; }
        if (!rejected) throw new Exception("Rejected catalog pin required");
        Console.WriteLine("PASS " + OriginalCatalog.Contract);
    }

    static void Scenario(int original, int active, int policy, int afterOriginal, int afterActive, bool fails, int expectedWrites)
    {
        int writes = 0, reads = 0;
        bool failed = false;
        try
        {
            OriginalCatalog.Ensure(() => {
                reads++;
                return new InstalledCatalogAudit {
                    OriginalMembers = writes == 0 ? original : afterOriginal,
                    ActiveMembers = writes == 0 ? active : afterActive, ActiveCatalogPolicy = policy
                };
            }, () => { writes++; });
        }
        catch (InvalidDataException) { failed = true; }
        if (failed != fails || writes != expectedWrites || reads != expectedWrites + 1)
            throw new Exception("Catalog registration regression: " + original + "/" + active);
    }
}
#endif
