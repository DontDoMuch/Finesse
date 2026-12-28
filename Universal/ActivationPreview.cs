using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;
using System.Windows.Forms;

internal sealed class ActivationPreview
{
    internal string Profile, PublishedInf, StoreInf, CatalogHash, Instance, BeforeInf, BeforeVersion, StageReport;

    internal static ActivationPreview Find(DeviceSnapshot device, bool verifyPrevious = false)
    {
        if (!device.WindowsSupported || device.Matches != 1 || device.ProblemCode != 0 ||
            (device.Backup == BackupStatus.BasicDisplay && !device.CanUseBasicDisplay)) return null;
        // A native package may have been installed directly by AMD. Only reuse the
        // active OEM INF when both copies and the signed stock catalog are pinned.
        if (DeviceProfile.IsNative(device.Profile) && DeviceRules.DriverMatches(device.Driver))
        {
            string published = device.PublishedInf;
            if (!System.Text.RegularExpressions.Regex.IsMatch(published ?? "", @"\Aoem[0-9]+\.inf\z",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)) return null;
            var stock = AmdExtraction.Inventory();
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", published);
            if (!File.Exists(path) || DriverBackup.Hash(path) != stock["u0206916.inf"]) return null;
            string inf = DriverBackup.ResolveDriverStoreInf(published);
            if (DriverBackup.Hash(inf) != stock["u0206916.inf"]) return null;
            string catalog = Path.Combine(Path.GetDirectoryName(inf), "u0206916.cat");
            DriverBackup.RequireOrdinaryPath(catalog);
            CatalogPreflight.RequireOfficial(catalog, stock["u0206916.cat"]);
            return new ActivationPreview { Profile = device.Profile, PublishedInf = published, StoreInf = inf,
                CatalogHash = stock["u0206916.cat"], Instance = device.InstanceId, BeforeInf = published,
                BeforeVersion = device.Driver, StageReport = "" };
        }
        string root = Path.Combine(DriverBackup.FinesseRoot(), "Preparation");
        if (!Directory.Exists(root)) return null;
        DriverBackup.RequireOrdinaryPath(root);
        string expectedInf = AmdCandidate.ExpectedFiles(device.Profile)["u0206916.inf"];
        string windowsInf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        bool allowSwitch = CanActivate(device);
        var hashes = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        ActivationPreview previous = null;
        foreach (string folder in Directory.GetDirectories(root, "Stage-*").OrderByDescending(Directory.GetLastWriteTimeUtc))
        {
            string report = Path.Combine(folder, "StageResult.xml");
            if (!File.Exists(report)) continue;
            DriverBackup.RequireOrdinaryPath(report);
            XElement evidence = ReadHistory(report);
            if (evidence == null) continue;
            if (evidence.Name != "DriverStage" || (string)evidence.Attribute("profile") != device.Profile ||
                (int?)evidence.Element("ExitCode") != 0 || (bool?)evidence.Element("ActiveDriverUnchanged") != true)
                continue;
            string hash = (string)evidence.Attribute("catalogSha256");
            foreach (string path in Directory.EnumerateFiles(windowsInf, "oem*.inf"))
            {
                string published = Path.GetFileName(path);
                bool current = String.Equals(published, device.PublishedInf, StringComparison.OrdinalIgnoreCase);
                if (!current && !allowSwitch) continue;
                string infHash;
                if (!hashes.TryGetValue(path, out infHash)) hashes[path] = infHash = DriverBackup.Hash(path);
                bool previousActive = verifyPrevious && device.NeedsProfileUpdate && current &&
                    AmdCandidate.IsPreviousProfile(device.Profile, infHash);
                if (infHash != expectedInf && !previousActive) continue;
                string inf = DriverBackup.ResolveDriverStoreInf(published);
                string catalog = Path.Combine(Path.GetDirectoryName(inf), "u0206916.cat");
                DriverBackup.RequireOrdinaryPath(catalog);
                if (!File.Exists(catalog) || DriverBackup.Hash(inf) != infHash || DriverBackup.Hash(catalog) != hash)
                    continue;
                if (DeviceProfile.IsNative(device.Profile))
                    CatalogPreflight.RequireOfficial(catalog, AmdExtraction.Inventory()["u0206916.cat"]);
#if FINESSE_RELEASE
                else try { ProductionCatalog.Require(catalog, device.Profile); }
                catch (InvalidDataException) { continue; }
#endif
                var plan = new ActivationPreview { Profile = device.Profile, PublishedInf = published, StoreInf = inf, CatalogHash = hash,
                    Instance = device.InstanceId, BeforeInf = device.PublishedInf, BeforeVersion = device.Driver, StageReport = report };
                if (!previousActive) return plan;
                previous = plan;
            }
        }
        return previous;
    }

    internal static bool CanActivate(DeviceSnapshot device)
    {
        return device.WindowsSupported && device.Matches == 1 && device.ProblemCode == 0 &&
            (device.Backup != BackupStatus.BasicDisplay || device.CanUseBasicDisplay) &&
            (!DeviceRules.DriverMatches(device.Driver) || device.NeedsProfileUpdate);
    }

    internal bool IsActive(DeviceSnapshot device)
    {
        return MatchesDevice(device) && String.Equals(device.PublishedInf, PublishedInf, StringComparison.OrdinalIgnoreCase) &&
            DeviceRules.DriverMatches(device.Driver) && device.ProblemCode == 0;
    }

    private bool MatchesDevice(DeviceSnapshot device)
    {
        return device.WindowsSupported && device.Matches == 1 && device.InstanceId == Instance;
    }

    internal bool Activate(InstallSession session, bool includeSoftware = false)
    {
        string attempt = Guid.NewGuid().ToString("N");
        string report = ReceiptPath(attempt);
        int code = session.Run(InstallSession.Step.Activate,
            attempt, PublishedInf, CatalogHash, Instance, BeforeInf, BeforeVersion);
        if (code != 0)
        {
            string detail = File.Exists(report) ? (string)Read(report).Element("Error") : null;
            throw new IOException(detail ?? "The Finesse activation worker exited with code " + code + ".");
        }
        if (!File.Exists(report)) throw new IOException("The activation receipt could not be found.");
        // Use this attempt's result directly. A delayed PnP read must never hide a 3010.
        DriverBackup.RequireOrdinaryPath(report);
        XElement receipt = Read(report);
        if (!MatchesReceipt(receipt)) throw new IOException("Unexpected driver activation receipt.");
        if (includeSoftware)
        {
            receipt.SetElementValue("ReviewSoftwareAfterRestart", true);
            SaveReceipt(receipt, report);
        }
        return (string)receipt.Element("ExitCode") == "3010";
    }

    internal static bool RequestedSoftware(XElement receipt)
    {
        return receipt != null && (bool?)receipt.Element("ReviewSoftwareAfterRestart") == true;
    }

    internal static bool RestartPending(XElement receipt, string currentBoot)
    {
        return receipt != null && (int?)receipt.Element("ExitCode") == 3010 &&
            (string)receipt.Element("BootBeforeActivation") == currentBoot;
    }

    // A successful switch can precede Windows finishing its child devices. Offer
    // a restart only on that boot, without turning a suggestion into a worker lock.
    internal static bool SuggestComponentRestart(XElement receipt, DeviceSnapshot device, string boot)
    {
        return receipt != null && !String.IsNullOrWhiteSpace(boot) &&
            (string)receipt.Element("BootBeforeActivation") == boot &&
            (string)receipt.Element("ExitCode") == "0" &&
            (string)receipt.Element("BindingConfirmed") == "true" &&
            receipt.Element("Error") == null && device.InvalidComponents.Length != 0;
    }

    internal bool SuggestComponentRestart(DeviceSnapshot device)
    {
        if (!IsActive(device) || device.InvalidComponents.Length == 0) return false;
        XElement receipt;
        LatestActivation(out receipt);
        return SuggestComponentRestart(receipt, device, BootTime());
    }

    internal bool RestartPending()
    {
        if (DeviceProbe.ComponentRestartPending()) return true;
        XElement receipt;
        LatestActivation(out receipt);
        return receipt != null && RestartPending(receipt, BootTime());
    }

    internal static int RunWorker(string attempt, string publishedInf, string catalogHash,
        string instance, string beforeInf, string beforeVersion)
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        Guid parsed;
        if (!Guid.TryParseExact(attempt, "N", out parsed)) return 87;
        try
        {
            var device = DeviceProbe.Read();
            if (!CanActivate(device)) return 13;
            var plan = Find(device);
            if (plan == null || plan.PublishedInf != publishedInf || plan.CatalogHash != catalogHash ||
                plan.Instance != instance || plan.BeforeInf != beforeInf || plan.BeforeVersion != beforeVersion)
                return 13;
            plan.ActivateElevated(ReceiptPath(attempt));
            return 0;
        }
        catch (Exception ex) { Debug.WriteLine(ex); return 1; }
    }

    private static string ReceiptPath(string attempt)
    {
        return Path.Combine(DriverBackup.FinesseRoot(), "Reports", "Finesse-Activation-" + attempt + ".xml");
    }

    private void ActivateElevated(string path)
    {
        var current = DeviceProbe.Read();
        if (!MatchesDevice(current) || current.PublishedInf != BeforeInf || current.Driver != BeforeVersion ||
            current.ProblemCode != 0 || IsActive(current))
            throw new InvalidOperationException("The active driver changed. Review the staged package again.");
        string expectedInf = AmdCandidate.ExpectedFiles(current.Profile)["u0206916.inf"];
        string catalog = Path.Combine(Path.GetDirectoryName(StoreInf), "u0206916.cat");
        DriverBackup.RequireOrdinaryPath(catalog);
        if (DriverBackup.ResolveDriverStoreInf(PublishedInf) != StoreInf ||
            DriverBackup.Hash(StoreInf) != expectedInf || DriverBackup.Hash(catalog) != CatalogHash)
            throw new InvalidDataException("The staged package changed. Review it again.");
        DriverBackup.RequireOrdinaryPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var receipt = new XElement("FinesseActivation",
            new XAttribute("submittedUtc", DateTimeOffset.UtcNow.ToString("O")), new XAttribute("instance", Instance),
            new XAttribute("expectedInf", PublishedInf), new XAttribute("expectedVersion", DeviceRules.Target),
            new XAttribute("catalogSha256", CatalogHash), new XAttribute("stageReport", StageReport),
            new XElement("PreviousInf", BeforeInf), new XElement("PreviousVersion", BeforeVersion),
            new XElement("BootBeforeActivation", BootTime()));
        using (var receiptFile = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            receipt.Save(receiptFile);
        try
        {
#if FINESSE_LOCAL
            OriginalCatalog.VerifyOrRegister(this, receipt);
            SaveReceipt(receipt, path);
#endif
            bool keepModes = HandheldModes.Track(current, HandheldModes.Operation.Remember, receipt);
            bool restart = DriverRestore.SelectStagedDriver(Instance, DeviceRules.Target, StoreInf, () =>
            {
                var active = DeviceProbe.Read();
                return MatchesDevice(active) && active.PublishedInf == BeforeInf &&
                    active.Driver == BeforeVersion && active.ProblemCode == 0;
            });
            receipt.Add(new XElement("ExitCode", restart ? 3010 : 0));
            var after = DeviceProbe.Read();
            for (int retry = 0; retry < 8 && !IsActive(after); retry++)
            {
                Thread.Sleep(500);
                after = DeviceProbe.Read();
            }
            bool verified = IsActive(after);
            if (verified)
            {
                if (keepModes) HandheldModes.Track(after, HandheldModes.Operation.Resume, receipt);
                receipt.Add(new XElement("GraphicsComponents",
                    new XAttribute("repair", String.Join(",", after.RepairComponents)),
                    new XAttribute("unconfirmed", after.ComponentDetails ?? "")));
            }
            receipt.Add(new XElement("ActiveInfAfterCommand", after.PublishedInf),
                new XElement("ActiveVersionAfterCommand", after.Driver),
                new XElement("ProblemCodeAfterCommand", after.ProblemCode),
                new XElement("BindingConfirmed", verified));
            if (!verified && !restart)
                throw new IOException("Windows did not confirm the selected driver is active. See the activation report.");
        }
        catch (Exception ex)
        {
            receipt.Add(new XElement("Error", ex.Message));
            throw;
        }
        finally
        {
            receipt.SetAttributeValue("completedUtc", DateTimeOffset.UtcNow.ToString("O"));
            SaveReceipt(receipt, path);
        }
    }

    internal static bool DifferentBoot(string before, string now)
    {
        return !String.IsNullOrWhiteSpace(before) && !String.IsNullOrWhiteSpace(now) && before != now;
    }

    internal string VerifyRestart(DeviceSnapshot device, out bool requestedSoftware)
    {
        XElement receipt;
        string path = LatestActivation(out receipt);
        requestedSoftware = RequestedSoftware(receipt);
        if (path == null) return null;
        string boot = BootTime();
        if (!DifferentBoot((string)receipt.Element("BootBeforeActivation"), boot)) return null;
        receipt.SetElementValue("VerifiedBoot", boot);
        receipt.SetElementValue("LastVerificationUtc", DateTimeOffset.UtcNow.ToString("O"));
        receipt.SetElementValue("PostRestartBindingConfirmed", IsActive(device));
        receipt.SetElementValue("PostRestartComponentsConfirmed", device.ComponentsReady);
        receipt.SetElementValue("PostRestartUnconfirmed", device.ComponentDetails ?? "");
        receipt.SetElementValue("PostRestartRepair", String.Join(",", device.RepairComponents));
        receipt.SetElementValue("PostRestartAdrenalinConfirmed", device.AdrenalinVerified);
        SaveReceipt(receipt, path);
        return path;
    }

    internal static void SaveReceipt(XElement receipt, string path)
    {
        path = FinesseRuntime.WorkspacePath(path);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                receipt.Save(output);
                output.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static XElement ReadHistory(string path)
    {
        try { return Read(path); }
        catch (XmlException ex) { Debug.WriteLine(ex); return null; }
    }

    private bool MatchesReceipt(XElement receipt)
    {
        return receipt != null && receipt.Name == "FinesseActivation" &&
            (string)receipt.Attribute("instance") == Instance &&
            String.Equals((string)receipt.Attribute("expectedInf"), PublishedInf, StringComparison.OrdinalIgnoreCase) &&
            (string)receipt.Attribute("catalogSha256") == CatalogHash &&
            (string)receipt.Attribute("expectedVersion") == DeviceRules.Target &&
            receipt.Element("Error") == null &&
            ((string)receipt.Element("ExitCode") == "0" || (string)receipt.Element("ExitCode") == "3010");
    }

    private string LatestActivation(out XElement activation)
    {
        activation = null;
        string folder = Path.Combine(DriverBackup.FinesseRoot(), "Reports");
        if (!Directory.Exists(folder)) return null;
        DriverBackup.RequireOrdinaryPath(folder);
        return LatestMatching(Directory.GetFiles(folder, "Finesse-Activation-*.xml"), out activation);
    }

    // Verification rewrites the XML. File modification time is not activation order.
    internal string LatestMatching(System.Collections.Generic.IEnumerable<string> paths, out XElement activation)
    {
        activation = null;
        string selected = null;
        DateTimeOffset latest = DateTimeOffset.MinValue;
        foreach (string path in paths)
        {
            DriverBackup.RequireOrdinaryPath(path);
            XElement receipt = ReadHistory(path);
            if (!MatchesReceipt(receipt)) continue;
            DateTimeOffset submitted;
            if (!DateTimeOffset.TryParseExact((string)receipt.Attribute("submittedUtc"), "O",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out submitted))
                continue;
            if (selected != null && (submitted < latest ||
                (submitted == latest && String.CompareOrdinal(path, selected) <= 0))) continue;
            latest = submitted;
            selected = path;
            activation = receipt;
        }
        return selected;
    }

    internal static string BootTime()
    {
        using (var query = new System.Management.ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))
        using (var rows = query.Get())
            foreach (System.Management.ManagementObject row in rows)
                using (row) return (string)row["LastBootUpTime"];
        throw new IOException("Windows boot time is unavailable.");
    }

    private static XElement Read(string path)
    {
        using (var reader = XmlReader.Create(path, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2000000
        })) return XElement.Load(reader);
    }
}
