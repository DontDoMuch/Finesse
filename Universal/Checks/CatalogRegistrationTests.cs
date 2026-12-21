#if FINESSE_LOCAL
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;

internal static class CatalogRegistrationTests
{
    // Disposable hosted Windows runner only. Test real catalog membership without
    // installing a driver or trusting a test signer. Signature policy is tested separately.
    internal static void HostedMembership()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
            Environment.GetEnvironmentVariable("FINESSE_RUNNER") != "github-hosted")
            throw new InvalidOperationException("Disposable GitHub-hosted runner required");
        string root = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "FinesseMembership");
        string active = Path.Combine(root, "active.cat"), original = Path.Combine(root, "original.cat");
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var add = (Action<string>)Delegate.CreateDelegate(typeof(Action<string>),
            typeof(OriginalCatalog).GetMethod("Add", flags));
        var lookup = (Func<IntPtr, byte[], IDictionary<string,string>, HashSet<string>>)Delegate.CreateDelegate(
            typeof(Func<IntPtr, byte[], IDictionary<string,string>, HashSet<string>>),
            typeof(InstalledCatalogAudit).GetMethod("RegisteredDigests", flags));
        string first = DriverBackup.Hash(active), second = DriverBackup.Hash(original);
        if (first == second) throw new Exception("Distinct catalogs required");
        Func<InstalledCatalogAudit> read = () => {
            var audit = new InstalledCatalogAudit();
            var cache = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            IntPtr admin = CatalogPreflight.OpenCatalogAdmin();
            try
            {
                for (int i = 1; i <= 14; i++)
                using (var file = File.OpenRead(Path.Combine(root, "files", i + ".txt")))
                {
                    var set = lookup(admin, CatalogPreflight.CatalogHash(admin, file.SafeFileHandle), cache);
                    if (set.Contains(first)) audit.ActiveMembers++;
                    if (set.Contains(second)) audit.OriginalMembers++;
                }
            }
            finally { CatalogPreflight.CryptCATAdminReleaseContext(admin, 0); }
            Console.WriteLine("Membership original={0} active={1}", audit.OriginalMembers, audit.ActiveMembers);
            return audit;
        };
        var start = read();
        if (start.OriginalMembers != 0 || start.ActiveMembers != 0) throw new Exception("Expected clean fixture");
        add(active);
        var before = read();
        if (before.OriginalMembers != 0 || before.ActiveMembers != 14) throw new Exception("Expected active only");
        int writes = 0;
        Action register = () => { writes++; add(original); };
        OriginalCatalog.Ensure(read, register);
        OriginalCatalog.Ensure(read, register);
        if (writes != 1 || !read().Complete) throw new Exception("Registration or reuse failed");
        Console.WriteLine("PASS Finesse.WindowsMembership.v1");
    }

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
