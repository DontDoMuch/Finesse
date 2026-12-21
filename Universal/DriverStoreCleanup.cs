using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography.Pkcs;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal static class DriverStoreCleanup
{
    internal sealed class Candidate
    {
        internal string PublishedInf, CatalogHash;
        internal string Approval { get { return PublishedInf + "=" + CatalogHash; } }
    }

    internal static Candidate[] Inspect(DeviceSnapshot active, ActivationPreview plan)
    {
        if (plan == null || !plan.IsActive(active) || plan.RestartPending())
            return new Candidate[0];

        string installedCatalog = Catalog(plan.StoreInf);
        if (DriverBackup.Hash(installedCatalog) != plan.CatalogHash || !FinesseCatalog(installedCatalog, false))
            return new Candidate[0];

        var archived = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var verifiedBackups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var backups = BackupReceipt.List(Path.Combine(DriverBackup.FinesseRoot(), "Backups"), active.InstanceId);
        foreach (var backup in backups.Where(item => item.DriverVersion == "32.0.32015.16001"))
        {
            if (verifiedBackups.Contains(backup.PublishedInf)) continue;
            try
            {
                string source = backup.VerifyRestorePackage();
                string catalog = Catalog(source);
                if (!FinesseCatalog(catalog, true) || AdrenalinRollback.Open(backup) == null) continue;
                DriverRestore.SelectStagedDriver(backup.InstanceId, backup.DriverVersion, source);
                archived[DriverBackup.Hash(source)] = DriverBackup.Hash(catalog);
                verifiedBackups.Add(backup.PublishedInf);
            }
            catch (IOException) { }
            catch (InvalidDataException) { }
            catch (Win32Exception) { }
        }

        var candidates = new List<Candidate>();
        string expectedInf = AmdCandidate.ExpectedFiles(active.Profile)["u0206168.inf"];
        string windowsInf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        foreach (string path in Directory.EnumerateFiles(windowsInf, "oem*.inf"))
        {
            string published = Path.GetFileName(path);
            if (!Regex.IsMatch(published, @"\Aoem[0-9]+\.inf\z", RegexOptions.IgnoreCase) ||
                String.Equals(published, active.PublishedInf, StringComparison.OrdinalIgnoreCase)) continue;
            string hash = DriverBackup.Hash(path);
            bool duplicate = hash == expectedInf || AmdCandidate.IsPreviousProfile(active.Profile, hash);
            if (!duplicate && !archived.ContainsKey(hash)) continue;
            try
            {
                string storeInf = DriverBackup.ResolveDriverStoreInf(published);
                if (DriverBackup.Hash(storeInf) != hash) continue;
                string catalog = Catalog(storeInf);
                string catalogHash = DriverBackup.Hash(catalog);
                if (duplicate ? !FinesseCatalog(catalog, false) : archived[hash] != catalogHash)
                    continue;
                candidates.Add(new Candidate { PublishedInf = published, CatalogHash = catalogHash });
            }
            catch (IOException) { }
            catch (Win32Exception) { }
        }
        return candidates.OrderBy(item => item.PublishedInf, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string Catalog(string inf)
    {
        string path = Path.Combine(Path.GetDirectoryName(inf), DriverBackup.CatalogName(inf));
        DriverBackup.RequireOrdinaryPath(path);
        return path;
    }

    private static bool FinesseCatalog(string path, bool allowLegacy)
    {
        if (!File.Exists(path) || AmdExtraction.WindowsSignatureStatus(path) != 0) return false;
        try
        {
            var cms = new SignedCms();
            cms.Decode(File.ReadAllBytes(path));
            if (cms.SignerInfos.Count != 1) return false;
            var signer = cms.SignerInfos[0].Certificate;
            return signer != null && (signer.Subject == "CN=BYOF Finesse Catalog Preview" ||
                (allowLegacy && Regex.IsMatch(signer.Subject, @"\ACN=Finesse-Local-Live-[a-fA-F0-9]{32}\z")));
        }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
    }

    internal static int RunWorker(string attempt, string keep, string catalogHash, string approved)
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        Guid id;
        if (!Guid.TryParseExact(attempt, "N", out id)) return 87;
        var active = DeviceProbe.Read();
        var plan = ActivationPreview.Find(active, verifyPrevious: true);
        if (plan == null || plan.PublishedInf != keep || plan.CatalogHash != catalogHash) return 13;
        var packages = Inspect(active, plan);
        if (packages.Length == 0 || String.Join(",", packages.Select(item => item.Approval)) != approved) return 13;

        string report = Report(attempt);
        Directory.CreateDirectory(Path.GetDirectoryName(report));
        var result = new XElement("FinesseDriverStoreCleanup", new XAttribute("kept", keep),
            new XAttribute("catalogSha256", catalogHash));
        bool complete = true;
        try
        {
            foreach (var package in packages)
            {
                if (!plan.IsActive(DeviceProbe.Read()))
                    throw new InvalidOperationException("The active driver changed before Driver Store cleanup.");
                string inf = DriverBackup.ResolveDriverStoreInf(package.PublishedInf);
                if (DriverBackup.Hash(Catalog(inf)) != package.CatalogHash)
                    throw new InvalidOperationException("The selected Driver Store package changed before cleanup.");
                using (var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"),
                    "/delete-driver " + package.PublishedInf) {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                }))
                {
                    if (process == null) throw new IOException("Windows PnPUtil did not start.");
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    process.WaitForExit();
                    bool removed = !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                        "INF", package.PublishedInf));
                    result.Add(new XElement("Package", new XAttribute("publishedInf", package.PublishedInf),
                        new XAttribute("removed", removed), new XElement("ExitCode", process.ExitCode),
                        new XElement("Output", stdout.Result), new XElement("Errors", stderr.Result)));
                    complete &= removed && process.ExitCode == 0;
                }
                result.Save(report);
            }
            bool activeVerified = plan.IsActive(DeviceProbe.Read());
            result.Add(new XElement("ActiveDriverVerified", activeVerified));
            return complete && activeVerified ? 0 : 13;
        }
        catch (Exception ex)
        {
            result.Add(new XElement("Error", ex.Message));
            return 13;
        }
        finally { result.Save(report); }
    }

    internal static string Report(string attempt)
    {
        return FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports",
            "Finesse-DriverStoreCleanup-" + attempt + ".xml"));
    }
}
