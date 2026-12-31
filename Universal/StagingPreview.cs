using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Collections.Generic;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;

internal static class StagingPreview
{
    internal static int Run(string original, string candidate, string signedCatalog, string approvedHash = null, Action<string> bindCatalog = null)
    {
        const string catalogName = "u0206916.cat";
        const string infName = "u0206916.inf";
        string root = Path.GetFullPath(DriverBackup.FinesseRoot());
        string prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        original = Path.GetFullPath(original);
        candidate = Path.GetFullPath(candidate);
        signedCatalog = Path.GetFullPath(signedCatalog);
        foreach (string input in new[] { original, candidate, signedCatalog })
        {
            if (!input.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose staging inputs under Downloads\\Finesse.");
            DriverBackup.RequireOrdinaryPath(input);
        }

        DeviceSnapshot before = DeviceProbe.Read();
        if (!ActivationPreview.CanActivate(before))
            throw new InvalidOperationException(Strings.Get("oemBaselineRequired"));
        var expected = AmdCandidate.ExpectedFiles(before.Profile);
        string signedHash = DriverBackup.Hash(signedCatalog);
        if (approvedHash != null && signedHash != approvedHash)
            throw new InvalidDataException("The signed catalog changed before staging.");
        if (approvedHash == null)
        {
        Console.WriteLine("Stage the candidate on " + before.Profile + "?");
        Console.WriteLine("Windows will attempt to add this package to its Driver Store. Finesse will save the result under Downloads\\Finesse.");
        Console.WriteLine("The command adds the package only. It does not request a driver switch or restart.");
        Console.WriteLine("Catalog SHA-256: " + signedHash);
        Console.Write("Type STAGE to approve: ");
        if (Console.ReadLine() != "STAGE") return 2;
        }

        using (var identity = WindowsIdentity.GetCurrent())
        {
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                throw new InvalidOperationException("Driver staging requires administrator approval.");
        }

        string attempt = Path.Combine(root, "Preparation", "Stage-" + Guid.NewGuid().ToString("N"));
        string driver = Path.Combine(attempt, "Driver");
        DriverBackup.RequireOrdinaryPath(driver);
        Directory.CreateDirectory(driver);
        foreach (var entry in expected)
        {
            string source = Path.Combine(candidate, entry.Key);
            string target = Path.Combine(driver, entry.Key);
            DriverBackup.RequireOrdinaryPath(source);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(source, target);
        }
        string catalog = Path.Combine(attempt, catalogName);
#if FINESSE_LOCAL
        bool native = DeviceProfile.IsNative(before.Profile);
        byte[] localBytes = null;
        bool reused = false;
        if (native)
        {
            if (approvedHash != AmdExtraction.Inventory()[catalogName])
                throw new InvalidDataException("FINESSE_NATIVE_CATALOG_MISMATCH");
            File.Copy(signedCatalog, catalog);
            CatalogPreflight.RequireOfficial(catalog, approvedHash);
        }
        else
        {
            // Never place a caller-supplied certificate into the machine stores.
            if (bindCatalog == null || approvedHash != LocalRelease.HashFor(before.Profile))
                throw new InvalidDataException("The device catalog template could not be confirmed.");
            localBytes = LocalCatalog.Reusable(Path.Combine(root, "Preparation"), before.Profile);
            reused = localBytes != null;
            if (!reused) localBytes = CatalogSigning.SignContent(LocalRelease.Template(before.Profile), () => { });
            signedHash = LocalRelease.Digest(localBytes);
            using (var output = File.Open(catalog, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(localBytes, 0, localBytes.Length);
            CatalogPreflight.RequireModifiedMembers(catalog, before.Profile);
            bindCatalog(signedHash);
        }
#else
        File.Copy(signedCatalog, catalog);
#endif
        if (DriverBackup.Hash(catalog) != signedHash)
            throw new InvalidDataException("The Finesse catalog changed after consent.");
        File.Copy(catalog, Path.Combine(driver, catalogName));
        var check = CatalogPreflight.Check(original, driver, catalog, before.Profile, (done, total) => { });
        if (!check.CatalogChecksPassed || (DeviceProfile.IsNative(before.Profile) && !check.CandidatePolicyPassed))
            throw new InvalidDataException("Catalog membership verification failed. " + check.Report);

        string report = Path.Combine(attempt, "StageResult.xml");
        string inf = Path.Combine(driver, infName);
        var evidence = new XElement("DriverStage",
            new XAttribute("profile", before.Profile), new XAttribute("catalogSha256", signedHash),
            new XAttribute("preflightReport", check.Report), new XElement("ActiveInfBefore", before.PublishedInf));
        Console.WriteLine("Staging via Windows PnPUtil. Evidence: " + report);
        ActivationPreview.SaveReceipt(evidence, report);
#if FINESSE_RELEASE
        if (approvedHash == null || !check.CandidatePolicyPassed)
            throw new InvalidDataException("Windows driver policy rejected the package.");
        if (!DeviceProfile.IsNative(before.Profile))
        {
            ProductionCatalog.Require(catalog, before.Profile);
            ProductionCatalog.Require(Path.Combine(driver, catalogName), before.Profile);
        }
#else
#if !FINESSE_LOCAL
        var added = new List<StoreName>();
        bool accepted = false;
#endif
        X509Certificate2 signer = null;
#endif
#if FINESSE_LOCAL
        using (var trust = native ? null : new LocalTrust())
#endif
        try
        {
#if !FINESSE_RELEASE
            if (approvedHash != null && !DeviceProfile.IsNative(before.Profile))
            {
                var cms = new SignedCms();
#if FINESSE_LOCAL
                cms.Decode(localBytes);
                if (DriverBackup.Hash(catalog) != signedHash || DriverBackup.Hash(Path.Combine(driver, catalogName)) != signedHash)
                    throw new InvalidDataException("The local catalog changed during verification.");
#else
                cms.Decode(File.ReadAllBytes(catalog));
#endif
                cms.CheckSignature(true);
                if (cms.SignerInfos.Count != 1) throw new InvalidDataException("Unexpected catalog signer count.");
                signer = cms.SignerInfos[0].Certificate;
                if (signer == null || signer.HasPrivateKey || signer.Subject != "CN=BYOF Finesse Catalog Preview" ||
                    signer.Issuer != signer.Subject)
                    throw new InvalidDataException("The Finesse catalog signer did not match.");
                evidence.Add(new XElement("TestSigner", signer.Thumbprint));
#if FINESSE_LOCAL
                LocalRelease.RequireCurrent(signer, DateTime.UtcNow);
                if (reused)
                {
                    if (LocalCatalog.ReadTrusted(Path.Combine(driver, catalogName), signedHash, before.Profile) == null)
                        throw new InvalidDataException("Catalog trust changed before staging.");
                    evidence.Add(new XElement("ReusedCatalog", true));
                }
                else trust.Add(signer, signedHash, name => evidence.Add(new XElement("TrustAdded", name)));
#else
                foreach (StoreName name in new[] { StoreName.Root, StoreName.TrustedPublisher })
                    using (var store = new X509Store(name, StoreLocation.LocalMachine))
                    {
                        store.Open(OpenFlags.ReadWrite);
                        if (store.Certificates.Find(X509FindType.FindByThumbprint, signer.Thumbprint, false).Count != 0) continue;
                        store.Add(signer);
                        added.Add(name);
                        evidence.Add(new XElement("TrustAdded", name));
                    }
#endif
                ActivationPreview.SaveReceipt(evidence, report);
            }
#endif
        using (var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"),
            "/add-driver \"" + inf + "\"") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            }))
        {
            if (process == null) throw new IOException("Could not start Windows PnPUtil.");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
#if FINESSE_LOCAL
            if (!native && process.ExitCode == 0)
            {
                if (!reused) trust.Confirm();
                else if (!LocalTrust.Published(signedHash))
                    throw new IOException("Windows did not publish the reused catalog.");
            }
#elif !FINESSE_RELEASE
            accepted = process.ExitCode == 0;
#endif
            evidence.Add(new XElement("ExitCode", process.ExitCode), new XElement("Output", output.Result),
                new XElement("Errors", errors.Result));
            ActivationPreview.SaveReceipt(evidence, report);
            DeviceSnapshot after = DeviceProbe.Read();
            evidence.Add(new XElement("ActiveInfAfter", after.PublishedInf),
                new XElement("ActiveDriverUnchanged", before.PublishedInf == after.PublishedInf && before.Driver == after.Driver));
            ActivationPreview.SaveReceipt(evidence, report);
            Console.WriteLine(output.Result);
            if (!String.IsNullOrEmpty(errors.Result)) Console.Error.WriteLine(errors.Result);
            return process.ExitCode;
        }
        }
        catch (Exception ex)
        {
            evidence.Add(new XElement("Error", ex.Message));
            throw;
        }
        finally
        {
#if !FINESSE_RELEASE
#if !FINESSE_LOCAL
            if (!accepted)
                foreach (StoreName name in added)
                    try
                    {
                        using (var store = new X509Store(name, StoreLocation.LocalMachine))
                        {
                            store.Open(OpenFlags.ReadWrite);
                            store.Remove(signer);
                            evidence.Add(new XElement("TrustRemoved", name));
                        }
                    }
                    catch (Exception ex) { evidence.Add(new XElement("TrustCleanupError", name + ": " + ex.Message)); }
#endif
            if (signer != null) signer.Dispose();
#endif
            ActivationPreview.SaveReceipt(evidence, report);
        }
    }
}
