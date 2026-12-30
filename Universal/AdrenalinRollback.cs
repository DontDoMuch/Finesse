using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

internal sealed partial class AdrenalinRollback
{
    private sealed class Release
    {
        internal string Driver, Name, Source;
        internal string[] Products, Versions, Hashes;
    }

    private static readonly Release[] Releases = {
        new Release {
            Driver = DeviceRules.Target, Name = "26.12.1", Source = "Adrenalin-26.12.1",
            Products = DeviceProbe.Products, Versions = DeviceProbe.Versions, Hashes = AdrenalinPreview.Hashes
        },
        new Release {
            Driver = "32.0.32029.2010", Name = "26.11.2", Source = "Recovery-26.11.2",
            Products = new[] { AdrenalinPreview.PreviousSettings, AdrenalinPreview.PreviousDvr, InstallManager.PreviousProduct },
            Versions = new[] { "2026.1116.1328.2112", "26.20.26320.1325", InstallManager.PreviousVersion },
            Hashes = new[] { "56349B7C4BEB862A11A75255A90FE0E177DC9430D00549A0334547B6057A879E",
                "16D7E770DF78C7B3DC0B24EAFE1BD113BD6F00F15A335A7A53784FEE58CE4413", InstallManager.PreviousDigest }
        }
    };

    private static readonly string[] ProfileFiles = { "cmdb.blb", "gallery.blb", "GExDb.blb", "gmdb.blb" };
    private const string Manifest = "SoftwareBackup.xml";
    private readonly Release release;
    private readonly Release manager;
    private Release Component(int index) { return index == InstallManager.Index ? manager : release; }
    internal bool Mixed { get { return release.Driver != (string)profiles.Attribute("driver") || manager != release; } }
    private readonly string folder;
    private readonly XElement profiles;
    internal string ReceiptHash { get; private set; }
    internal string Description { get { return release.Name + " / AMD Settings " + release.Versions[0] + ", AMD DVR " + release.Versions[1] + ", AMD Install Manager " + manager.Versions[2]; } }
    internal int ProfileCount { get { return profiles.Elements("Profile").Count(); } }

    private AdrenalinRollback(Release release, string folder, XElement profiles, string digest, Release manager = null)
    {
        this.release = release;
        this.manager = manager ?? release;
        this.folder = folder;
        this.profiles = profiles;
        ReceiptHash = digest;
    }

    private static string SoftwareFolder(BackupReceipt backup)
    {
        return Path.Combine(DriverBackup.FinesseRoot(), "Backups", "Software", backup.ReceiptHash);
    }

    private static string ProfileFolder()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AMD", "CN");
    }

    private static string Source(Release release, int component)
    {
        string relative = release.Driver == DeviceRules.Target ? AdrenalinPreview.Files[component] : MsiName(component);
        string root = DriverBackup.FinesseRoot();
        string prepared = FinesseRuntime.WorkspacePath(Path.Combine(root, "Preparation", release.Source, relative));
        if (File.Exists(prepared) && DriverBackup.Hash(prepared) == release.Hashes[component]) return prepared;
        if (component == InstallManager.Index)
        {
            string preparation = FinesseRuntime.WorkspacePath(Path.Combine(root, "Preparation"));
            if (Directory.Exists(preparation))
                foreach (string dir in Directory.EnumerateDirectories(preparation, "Original-" + release.Name + "-*"))
                {
                    string cached = FinesseRuntime.WorkspacePath(Path.Combine(dir,
                        @"Extracted\Packages\Drivers\Display\WT6A_INF", InstallManager.RelativePath(release.Driver)));
                    if (File.Exists(cached) && DriverBackup.Hash(cached) == release.Hashes[component]) return cached;
                }
        }
        string archives = FinesseRuntime.WorkspacePath(Path.Combine(root, "Backups", "Software"));
        if (Directory.Exists(archives))
            foreach (string folder in Directory.EnumerateDirectories(archives))
            {
                string candidate = FinesseRuntime.WorkspacePath(Path.Combine(folder, MsiName(component)));
                if (File.Exists(candidate) && DriverBackup.Hash(candidate) == release.Hashes[component]) return candidate;
            }
        return prepared;
    }

    private static string MsiName(int component) { return Path.GetFileName(AdrenalinPreview.Files[component]); }

    internal static bool UpgradeMediaAvailable()
    {
        var prior = Releases[1];
        for (int i = 0; i < prior.Products.Length; i++)
        {
            string path = Source(prior, i);
            if (!File.Exists(path) || DriverBackup.Hash(path) != prior.Hashes[i] ||
                AmdExtraction.WindowsSignatureStatus(path) != 0) return false;
        }
        return true;
    }

    internal static void PrepareUpgradeMedia(Action<string> status, string destination = null)
    {
        string root = DriverBackup.FinesseRoot();
        string media = FinesseRuntime.WorkspacePath(destination ?? Path.Combine(root, "Preparation", Releases[1].Source));
        string session = FinesseRuntime.WorkspacePath(Path.Combine(media, Guid.NewGuid().ToString("N")));
        const string entry = @"Packages\Drivers\Display\WT6A_INF\B026806\ccc2_install.exe";
        string manager = FinesseRuntime.WorkspacePath(Path.Combine(session, InstallManager.FileName));
        string container = FinesseRuntime.WorkspacePath(Path.Combine(session, "ccc2_install.exe"));
        try
        {
            using (var package = AmdPackage.Acquire((phase, done, total) => status(
                phase == AmdTransferPhase.Downloading ? String.Format("Downloading AMD 26.11.2 from AMD ({0:N0}%)", 100.0 * done / total) :
                phase == AmdTransferPhase.Connecting ? "Connecting to AMD" : "Verifying the original AMD 26.11.2 package"),
                recovery: true))
            {
                string tool = PortableDependencies.GetExtractor(root, () => status("Getting the portable extractor"));
                using (File.OpenRead(tool))
                {
                    PortableDependencies.VerifyExtractor(tool);
                    Directory.CreateDirectory(session);
                    status("Extracting the AMD 26.11.2 recovery installers");
                    using (var extractor = Process.Start(new ProcessStartInfo(tool,
                        "e -y \"-o" + session + "\" \"" + package.Path + "\" \"" + entry + "\" \"" + Path.Combine(Path.GetDirectoryName(entry), InstallManager.FileName) + "\"") {
                        WorkingDirectory = session, UseShellExecute = false, CreateNoWindow = true
                    }))
                    {
                        if (extractor == null) throw new IOException("The portable extractor did not start.");
                        extractor.WaitForExit();
                        if (extractor.ExitCode > 1) throw new IOException("The portable extractor returned " + extractor.ExitCode + ".");
                    }
                }
                InstallManager.Prepare(manager, Path.Combine(media, InstallManager.FileName), InstallManager.PreviousDigest);
                using (var stream = File.OpenRead(container))
                {
                    if (DriverBackup.Hash(container) != "538F6E0DB034C596230527B41054BE051252F276E395838ADB72E088F7021818")
                        throw new InvalidDataException("The AMD 26.11.2 software container did not match.");
                    status("Verifying the saved AMD Settings, DVR and Install Manager installers");
                    AdrenalinPreview.PrepareEmbeddedMsi(stream, Path.Combine(media, MsiName(0)),
                        71596656, 155627520, Releases[1].Hashes[0]);
                    AdrenalinPreview.PrepareEmbeddedMsi(stream, Path.Combine(media, MsiName(1)),
                        24322900, 47271936, Releases[1].Hashes[1]);
                }
                package.Publish();
            }
        }
        finally
        {
            if (File.Exists(manager)) File.Delete(manager);
            if (File.Exists(container)) File.Delete(container);
            if (Directory.Exists(session)) Directory.Delete(session);
        }
    }

    private const string UpgradePrefix = "AdrenalinUpgrade-";

    private static string UpgradePendingPath()
    {
        return FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports", "AdrenalinUpgradePending.txt"));
    }

    private static string UpgradeFolder(string name)
    {
        Guid id;
        if (!name.StartsWith(UpgradePrefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name.Substring(UpgradePrefix.Length), "N", out id))
            throw new InvalidDataException("The AMD Settings recovery folder is invalid.");
        return FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports", name));
    }

    private static void RecordUpgrade(string recovery, string boot)
    {
        string path = UpgradePendingPath();
        string temp = FinesseRuntime.WorkspacePath(path + "." + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllLines(temp, new[] { boot, recovery });
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static string PendingUpgrade(out bool sameBoot)
    {
        sameBoot = false;
        string marker = UpgradePendingPath();
        if (!File.Exists(marker)) return null;
        string[] fields = File.ReadAllLines(marker);
        if (fields.Length != 2) throw new InvalidDataException("The AMD Settings restart record is invalid.");
        UpgradeFolder(fields[1]);
        sameBoot = fields[0] == ActivationPreview.BootTime();
        return fields[1];
    }

    internal static bool UpgradeRestartPending()
    {
        bool sameBoot;
        PendingUpgrade(out sameBoot);
        return sameBoot;
    }

    internal static bool UpgradeNeedsResume()
    {
        bool sameBoot;
        return PendingUpgrade(out sameBoot) != null && !sameBoot && !DeviceProbe.HasComponent(0);
    }

    internal static string CaptureUpgradeRecovery()
    {
        RequireClosed();
        bool sameBoot;
        string resume = PendingUpgrade(out sameBoot);
        if (sameBoot) throw new InvalidOperationException("Restart Windows before continuing the AMD Settings upgrade.");
        var prior = Releases[1];
        if (resume != null && !Installed(prior, 0)) return resume;
        if (!Installed(prior, 0)) throw new InvalidOperationException("The installed AMD Settings version changed. Review the upgrade again.");

        string folder = UpgradeFolder(UpgradePrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        for (int i = 0; i < prior.Products.Length; i++)
        {
            string source = Source(prior, i);
            VerifyMsi(source, prior, i);
            string copy = RecoveryMsi(folder, prior, i);
            File.Copy(source, copy);
            VerifyMsi(copy, prior, i);
        }
        var snapshot = new XElement("PreviousSoftware", new XAttribute("release", prior.Name));
        CaptureProfiles(ProfileFolder(), folder, snapshot);
        snapshot.Save(Path.Combine(folder, "PreviousSoftware.xml"));
        return Path.GetFileName(folder);
    }

    internal static int UpgradeSettings(string recovery, string target, string log, XElement result, bool replace)
    {
        string folder = UpgradeFolder(recovery);
        string previous = RecoveryMsi(folder, Releases[1], 0);
        using (File.OpenRead(previous))
        {
            VerifyMsi(previous, Releases[1], 0);
            if (!File.Exists(FinesseRuntime.WorkspacePath(Path.Combine(folder, "PreviousSoftware.xml")))) return 13;
            bool sameBoot;
            string pending = PendingUpgrade(out sameBoot);
            if (sameBoot) return AdrenalinPreview.SettingsRestart;
            if (replace)
            {
                RequireClosed();
                if (!Installed(Releases[1], 0)) return AdrenalinPreview.ComponentConflict;
                RecordUpgrade(recovery, "-");
                int removed = RunStep("/x " + AdrenalinPreview.PreviousSettings, 0, "remove", log, result);
                if (removed == 3010)
                {
                    RecordUpgrade(recovery, ActivationPreview.BootTime());
                    return AdrenalinPreview.SettingsRestart;
                }
                if (removed != 0) return removed;
            }
            else if (pending != recovery) return AdrenalinPreview.ComponentConflict;

            if (AdrenalinPreview.RelatedProducts(0).Any() || AdrenalinPreview.FindConflict() != null)
                return AdrenalinPreview.ComponentConflict;
            int installed = RunStep("/i \"" + target + "\"", 0, "install", log, result);
            if (installed == 3010)
            {
                RecordUpgrade(recovery, ActivationPreview.BootTime());
                return AdrenalinPreview.SettingsRestart;
            }
            if (installed == 0 && DeviceProbe.HasComponent(0))
            {
                // DVR and per-user profile verification still have to complete.
                return installed;
            }
            if (!AdrenalinPreview.RelatedProducts(0).Any())
            {
                int recovered = RunStep("/i \"" + previous + "\"", 0, "recover", log, result);
                if (recovered == 3010)
                {
                    RecordUpgrade(recovery, ActivationPreview.BootTime());
                    return AdrenalinPreview.SettingsRestart;
                }
                else if (recovered == 0 && Installed(Releases[1], 0)) File.Delete(UpgradePendingPath());
            }
            return installed != 0 ? installed : 13;
        }
    }

    private static bool Installed(Release release, int component)
    {
        if (!DeviceProbe.IsMsiInstalled(release.Products[component], release.Versions[component])) return false;
        return component != InstallManager.Index || InstallManager.Inspect(release.Versions[component]) == 'C';
    }

    internal static bool MatchesOlderDriver(string driver, string frontend)
    {
        var prior = Releases[1];
        return driver == prior.Driver && frontend != null &&
            frontend.Replace(',', '.').Replace(" ", "") == "10.01.02.2112" &&
            Installed(prior, 0) && Installed(prior, 1) && Installed(prior, InstallManager.Index);
    }

    // A driver-only switch leaves the installed applications unchanged.
    // Never infer their product IDs from the active display INF.
    private static int[] InstalledPackages()
    {
        return Enumerable.Range(0, InstallManager.Count).Select(i => {
            var item = Current(i);
            if (item == null) return -1;
            if (!Installed(item, i)) throw new MsiReadException(AdrenalinPreview.ComponentNames[i]);
            return Array.IndexOf(Releases, item);
        }).ToArray();
    }

    private static void RequirePackages(int[] ids)
    {
        // Settings and DVR must be a known pair. Manager has its own upgrade family.
        if (ids.Length != InstallManager.Count || ids.Any(i => i < 0 || i >= Releases.Length) || ids[0] != ids[1])
            throw new InvalidDataException(Strings.Get("incompleteBackup"));
    }

    internal static XElement SoftwareManifest(string driver, string receipt, int[] ids)
    {
        RequirePackages(ids);
        var manifest = new XElement("AdrenalinBackup", new XAttribute("driverReceipt", receipt),
            new XAttribute("driver", driver), new XAttribute("origin", "current"), new XAttribute("schema", "2"));
        for (int i = 0; i < ids.Length; i++)
        {
            var item = Releases[ids[i]];
            manifest.Add(new XElement("Package", new XAttribute("index", i),
                new XAttribute("product", item.Products[i]), new XAttribute("version", item.Versions[i]),
                new XAttribute("sha256", item.Hashes[i])));
        }
        return manifest;
    }

    internal static int[] ReadPackages(XElement manifest, string driver, string receipt)
    {
        int original = Array.FindIndex(Releases, r => r.Driver == driver);
        var invalid = new InvalidDataException("The AMD Software backup does not match the selected driver receipt or supported packages.");
        if (original < 0 || manifest.Name != "AdrenalinBackup" || String.IsNullOrEmpty(receipt) ||
            (string)manifest.Attribute("driverReceipt") != receipt || (string)manifest.Attribute("driver") != driver)
            throw invalid;
        var packages = manifest.Elements("Package").ToArray();
        string schema = (string)manifest.Attribute("schema");
        if (schema == null && packages.Length == 0) return Enumerable.Repeat(original, InstallManager.Count).ToArray();
        if (schema != "2" || packages.Length != InstallManager.Count ||
            manifest.Elements().Any(e => e.Name != "Package" && e.Name != "Profile")) throw invalid;
        var ids = new int[InstallManager.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            var p = packages[i];
            if ((string)p.Attribute("index") != i.ToString(System.Globalization.CultureInfo.InvariantCulture)) throw invalid;
            ids[i] = Array.FindIndex(Releases, r => (string)p.Attribute("product") == r.Products[i] &&
                (string)p.Attribute("version") == r.Versions[i] && (string)p.Attribute("sha256") == r.Hashes[i]);
        }
        RequirePackages(ids);
        return ids;
    }

    internal static AdrenalinRollback Capture(BackupReceipt backup, string historicalProfiles = null)
    {
        var existing = Open(backup);
        if (existing != null) return existing;
        var release = Releases.SingleOrDefault(item => item.Driver == backup.DriverVersion);
        if (release == null) return null;
        int[] ids = null;
        if (historicalProfiles == null)
        {
            ids = InstalledPackages();
            if (ids[0] < 0 && ids[1] < 0) return null;
            RequirePackages(ids);
        }
        if (historicalProfiles != null)
        {
            string expected = Path.Combine(DriverBackup.FinesseRoot(), "Preparation", "Recovery-26.11.2");
            if (release.Driver == DeviceRules.Target || !FinesseRuntime.IsUnder(expected, historicalProfiles))
                throw new InvalidDataException("Use the saved 26.11.2 profile snapshot from the recovery folder.");
            historicalProfiles = FinesseRuntime.WorkspacePath(historicalProfiles);
            if (!Directory.Exists(historicalProfiles)) throw new DirectoryNotFoundException(historicalProfiles);
        }
        backup.VerifyRestorePackage();
        string folder = FinesseRuntime.WorkspacePath(SoftwareFolder(backup));
        string pending = FinesseRuntime.WorkspacePath(folder + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pending);
        try
        {
            for (int i = 0; i < InstallManager.Count; i++)
            {
                var item = ids == null ? release : Releases[ids[i]];
                string source = i == InstallManager.Index && item == release ? ManagerFromBackup(backup) : Source(item, i);
                VerifyMsi(source, item, i);
                string copy = Path.Combine(pending, MsiName(i));
                File.Copy(source, copy);
                VerifyMsi(copy, item, i);
            }
            var manifest = ids != null ? SoftwareManifest(backup.DriverVersion, backup.ReceiptHash, ids) :
                new XElement("AdrenalinBackup", new XAttribute("driverReceipt", backup.ReceiptHash),
                new XAttribute("driver", release.Driver), new XAttribute("origin", "historical"));
            CaptureProfiles(historicalProfiles ?? ProfileFolder(), pending, manifest);
            if (ids != null && !ids.SequenceEqual(InstalledPackages()))
                throw new InvalidDataException(Strings.Get("reviewAgain"));
            ValidateProfiles(pending, manifest);
            manifest.Save(Path.Combine(pending, Manifest));
            Directory.Move(pending, folder);
        }
        finally
        {
            if (Directory.Exists(pending))
            {
                foreach (string file in Directory.EnumerateFiles(pending)) File.Delete(file);
                Directory.Delete(pending);
            }
        }
        return Open(backup);
    }

    // Older application backups have two MSIs. Their display backup already
    // contains the third. Use only its release-specific, verified MSI.
    private static string ManagerFromBackup(BackupReceipt backup)
    {
        return FinesseRuntime.WorkspacePath(Path.Combine(backup.Folder, InstallManager.RelativePath(backup.DriverVersion)));
    }

    private static string ArchivedMsi(string folder, BackupReceipt backup, int index, bool legacy)
    {
        string path = FinesseRuntime.WorkspacePath(Path.Combine(folder, MsiName(index)));
        return legacy && index == InstallManager.Index && !File.Exists(path) ? ManagerFromBackup(backup) : path;
    }

    internal static AdrenalinRollback Open(BackupReceipt backup)
    {
        string folder = FinesseRuntime.WorkspacePath(SoftwareFolder(backup));
        string path = FinesseRuntime.WorkspacePath(Path.Combine(folder, Manifest));
        if (!File.Exists(path)) return null;
        XElement manifest;
        string digest;
        using (var stream = File.OpenRead(path))
        {
            digest = DriverBackup.Hash(path);
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20000
            })) manifest = XElement.Load(reader);
        }
        var ids = ReadPackages(manifest, backup.DriverVersion, backup.ReceiptHash);
        for (int i = 0; i < InstallManager.Count; i++)
            VerifyMsi(ArchivedMsi(folder, backup, i, manifest.Attribute("schema") == null), Releases[ids[i]], i);
        ValidateProfiles(folder, manifest);
        return new AdrenalinRollback(Releases[ids[0]], folder, manifest, digest, Releases[ids[InstallManager.Index]]);
    }

    private static void ValidateProfiles(string folder, XElement manifest)
    {
        foreach (var profile in manifest.Elements("Profile"))
        {
            string name = (string)profile.Attribute("name");
            if (!ProfileFiles.Contains(name) || manifest.Elements("Profile").Count(item => (string)item.Attribute("name") == name) != 1)
                throw new InvalidDataException("The AMD Software backup contains an invalid profile entry.");
            string file = FinesseRuntime.WorkspacePath(Path.Combine(folder, name));
            if (DriverBackup.Hash(file) != (string)profile.Attribute("sha256"))
                throw new InvalidDataException("The backed-up profile changed: " + name);
        }
    }

    internal static string PendingProfiles()
    {
        bool restart;
        string recovery = PendingUpgrade(out restart);
        return recovery != null && !restart && DeviceProbe.HasComponent(0) && DeviceProbe.HasComponent(1) && DeviceProbe.HasComponent(InstallManager.Index)
            ? recovery : null;
    }

    private static AdrenalinRollback LoadUpgradeProfiles(string recovery)
    {
        if (recovery == null || PendingProfiles() != recovery)
            throw new InvalidDataException(Strings.Get("profileChanged"));
        string folder = UpgradeFolder(recovery);
        string path = FinesseRuntime.WorkspacePath(Path.Combine(folder, "PreviousSoftware.xml"));
        XElement snapshot;
        using (var stream = File.OpenRead(path))
        using (var reader = XmlReader.Create(stream, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20000
        })) snapshot = XElement.Load(reader);
        if (snapshot.Name != "PreviousSoftware" || (string)snapshot.Attribute("release") != Releases[1].Name ||
            snapshot.Elements().Any(e => e.Name != "Profile"))
            throw new InvalidDataException(Strings.Get("profileChanged"));
        ValidateProfiles(folder, snapshot);
        return new AdrenalinRollback(Releases[0], folder, snapshot, null);
    }

    // A reviewed omission is distinct from a successful full restore.
    // Compare the original text, never a reserialized or reordered database.
    internal static string SingleOmission(string saved, string current, Func<string,bool> missing)
    {
        if (String.IsNullOrEmpty(saved) || String.IsNullOrEmpty(current) ||
            saved.Length > 2097152 || current.Length > 2097152) return null;
        try
        {
            string expected = UpgradeComparisonSource(saved, current);
            var parser = new System.Web.Script.Serialization.JavaScriptSerializer { RecursionLimit = 32 };
            var before = parser.DeserializeObject(expected) as System.Collections.Generic.Dictionary<string,object>;
            var after = parser.DeserializeObject(current) as System.Collections.Generic.Dictionary<string,object>;
            if (before == null || after == null || !before.ContainsKey("games") || !after.ContainsKey("games")) return null;
            var games = before["games"] as object[];
            var live = after["games"] as object[];
            if (games == null || live == null || live.Length == 0 || games.Length != live.Length + 1) return null;
            var paths = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in games)
            {
                var g = item as System.Collections.Generic.Dictionary<string,object>;
                if (g == null || !g.ContainsKey("exe_path") || String.IsNullOrWhiteSpace(g["exe_path"] as string) ||
                    !paths.Add((string)g["exe_path"])) return null;
            }
            int omitted = -1, j = 0;
            for (int i = 0; i < games.Length; i++)
            {
                var g = (System.Collections.Generic.Dictionary<string,object>)games[i];
                var l = j < live.Length ? live[j] as System.Collections.Generic.Dictionary<string,object> : null;
                if (l != null && l.ContainsKey("exe_path") && (string)g["exe_path"] == l["exe_path"] as string) { j++; continue; }
                if (omitted >= 0) return null;
                omitted = i;
            }
            if (j != live.Length || omitted < 0) return null;
            var row = (System.Collections.Generic.Dictionary<string,object>)games[omitted];
            string path = (string)row["exe_path"];
            string title = row.ContainsKey("title") ? row["title"] as string : null;
            if (String.IsNullOrWhiteSpace(title) || title.Length > 96 || title.Any(c => Char.IsControl(c) ||
                Char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)) return null;
            string nl = expected.Contains("\r\n") ? "\r\n" : "\n";
            string header = nl + "    \"games\": [" + nl;
            int start = expected.IndexOf(header, StringComparison.Ordinal);
            if (start < 0 || start != expected.LastIndexOf(header, StringComparison.Ordinal)) return null;
            start += header.Length;
            int end = expected.IndexOf(nl + "    ]", start, StringComparison.Ordinal);
            if (end < 0) return null;
            string[] blocks = expected.Substring(start, end - start).Split(new[] { "," + nl + "        {" + nl }, StringSplitOptions.None);
            if (blocks.Length != games.Length) return null;
            for (int i = 1; i < blocks.Length; i++) blocks[i] = "        {" + nl + blocks[i];
            string reduced = expected.Substring(0,start) + String.Join("," + nl, blocks.Where((s,i) => i != omitted)) + expected.Substring(end);
            if (!SameGameDatabase(reduced, current) || !missing(path)) return null;
            return title + Environment.NewLine + path;
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    internal static bool MissingLocalGame(string path)
    {
        string root = Path.GetPathRoot(Environment.SystemDirectory);
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
            !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            path.Length >= 260 || path != Path.GetFullPath(path)) return false;
        string[] names = path.Substring(root.Length).Split('\\');
        if (names.Any(n => n.Length == 0 || n.TrimEnd(' ','.') != n || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return false;
        string p = root;
        foreach (string name in names)
        {
            p = Path.Combine(p,name);
            try { if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) return false; }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
        }
        return false;
    }

    internal static string ReviewOmission(string recovery)
    {
        var saved = LoadUpgradeProfiles(recovery);
        if (saved.ProfileCount != ProfileFiles.Length || !DeviceProbe.Read().AdrenalinVerified) return null;
        string destination = ProfileFolder();
        DriverBackup.RequireOrdinaryPath(destination);
        string review = null;
        foreach (var entry in saved.profiles.Elements("Profile"))
        {
            string name = (string)entry.Attribute("name");
            string target = Path.Combine(destination, name);
            DriverBackup.RequireOrdinaryPath(target);
            if (name != "gmdb.blb")
            {
                if (DriverBackup.Hash(target) != (string)entry.Attribute("sha256")) return null;
                continue;
            }
            string source = FinesseRuntime.WorkspacePath(Path.Combine(saved.folder, name));
            if (new FileInfo(source).Length > 2097152 || new FileInfo(target).Length > 2097152) return null;
            review = SingleOmission(File.ReadAllText(source), File.ReadAllText(target), MissingLocalGame);
        }
        return review;
    }

    internal static void KeepReviewedProfiles(string recovery, string approved)
    {
        if (String.IsNullOrEmpty(approved) || ReviewOmission(recovery) != approved || PendingProfiles() != recovery)
            throw new InvalidDataException(Strings.Get("profileChanged"));
        string archive = FinesseRuntime.WorkspacePath(Path.Combine(UpgradeFolder(recovery),
            "PartialRestore-" + Guid.NewGuid().ToString("N") + ".txt"));
        File.Move(UpgradePendingPath(), archive);
    }

    internal static void VerifyPendingWithoutWritingProfiles(string recovery)
    {
        var saved = LoadUpgradeProfiles(recovery);
        if (saved.ProfileCount != ProfileFiles.Length || !DeviceProbe.Read().AdrenalinVerified ||
            !saved.Stable(ProfileFolder()) || PendingProfiles() != recovery)
            throw new InvalidDataException(Strings.Get("profileChanged"));
        File.Delete(UpgradePendingPath());
    }

    // ApplyProfiles returns false only when the dashboard does not become responsive.
    // Keep the pending record for recovery. File comparison failures throw separately.
    internal sealed class DashboardTimeoutException : InvalidOperationException
    {
        internal DashboardTimeoutException() : base(Strings.Get("windowFailed") + ". " + Strings.Get("windowCheck")) {}
    }

    internal static void RequireUpgradeWindow(bool opened)
    {
        if (!opened) throw new DashboardTimeoutException();
    }

    internal static void FinishProfiles(string recovery, Action<string> report, Func<bool> confirmRetry)
    {
        var saved = LoadUpgradeProfiles(recovery);
        if (saved.ProfileCount > 0) RequireUpgradeWindow(saved.ApplyProfiles(report, confirmRetry,FeatureHealth.ResumeUser));
        else FeatureHealth.ResumeUser();
        if (PendingProfiles() != recovery) throw new InvalidDataException(Strings.Get("profileChanged"));
        File.Delete(UpgradePendingPath());
    }

    private static void VerifyMsi(string path, Release expected, int component)
    {
        FinesseRuntime.WorkspacePath(path);
        if (!File.Exists(path) || DriverBackup.Hash(path) != expected.Hashes[component] ||
            AmdExtraction.WindowsSignatureStatus(path) != 0)
            throw new InvalidDataException("A verified " + AdrenalinPreview.ComponentNames[component] +
                " installer for " + expected.Name + " is required. Expected at " + path);
    }

    private static void CaptureProfiles(string source, string destination, XElement manifest)
    {
        DriverBackup.RequireOrdinaryPath(source);
        foreach (string name in ProfileFiles)
        {
            string path = Path.Combine(source, name);
            if (!File.Exists(path)) continue;
            DriverBackup.RequireOrdinaryPath(path);
            string copy = Path.Combine(destination, name);
            using (var input = File.OpenRead(path))
            using (var output = File.Open(copy, FileMode.CreateNew)) input.CopyTo(output);
            manifest.Add(new XElement("Profile", new XAttribute("name", name),
                new XAttribute("sha256", DriverBackup.Hash(copy))));
        }
    }

    internal static int Replacement(int component, string[] products, Func<string, string> version)
    {
        if (products.Length == 0) return -1;
        if (products.Length == 1)
        {
            int index = Array.FindIndex(Releases, item => item.Products[component] == products[0] &&
                item.Versions[component] == version(products[0]));
            if (index >= 0) return index;
        }
        throw new InvalidOperationException("Finesse could not identify the installed " +
            AdrenalinPreview.ComponentNames[component] + " as a supported rollback version.");
    }

    private static Release Current(int component)
    {
        // Validate the shared Manager family before any rollback MSI changes.
        if (component == InstallManager.Index) InstallManager.Inspect(InstallManager.Version);
        var related = AdrenalinPreview.RelatedProducts(component).ToArray();
        foreach (var release in Releases)
        {
            string product = release.Products[component];
            AdrenalinPreview.RequireConsistentRegistration(
                DeviceProbe.InspectMsi(product, release.Versions[component]), product, related);
        }
        int index = Replacement(component, related, DeviceProbe.MsiVersion);
        return index < 0 ? null : Releases[index];
    }

    // Keep this attempt's snapshot in memory. Never select an unrelated recovery by timestamp.
    internal sealed class Recovery
    {
        internal string Folder;
        internal AdrenalinRollback CurrentProfiles;
    }

    internal static bool OfferCurrentProfiles(XElement saved, XElement current)
    {
        var entries = current.Elements("Profile").ToArray();
        if (entries.Length != ProfileFiles.Length) return false;
        bool different = false;
        foreach (string name in ProfileFiles)
        {
            var matches = entries.Where(p => (string)p.Attribute("name") == name).ToArray();
            if (matches.Length != 1 || String.IsNullOrEmpty((string)matches[0].Attribute("sha256"))) return false;
            if (!saved.Elements("Profile").Any(p => (string)p.Attribute("name") == name &&
                (string)p.Attribute("sha256") == (string)matches[0].Attribute("sha256"))) different = true;
        }
        return different;
    }

    internal Recovery PrepareRecovery()
    {
        var current = new[] { Current(0), Current(1), Current(InstallManager.Index) };
        string log = FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports",
            "SoftwareRollback-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(log);
        var snapshot = new XElement("PreviousSoftware");
        for (int i = 0; i < current.Length; i++)
        {
            var installed = current[i];
            if (installed == null) continue;
            snapshot.Add(new XElement("Installed", new XAttribute("product", installed.Products[i]),
                new XAttribute("version", installed.Versions[i])));
            if (installed == Component(i)) continue;
            string source = Source(installed, i);
            VerifyMsi(source, installed, i);
            string copy = RecoveryMsi(log, installed, i);
            File.Copy(source, copy);
            VerifyMsi(copy, installed, i);
        }
        CaptureProfiles(ProfileFolder(), log, snapshot);
        snapshot.Save(Path.Combine(log, "PreviousSoftware.xml"));
        ValidateProfiles(log, snapshot);
        return new Recovery {
            Folder = log,
            CurrentProfiles = OfferCurrentProfiles(profiles, snapshot)
                ? new AdrenalinRollback(release, log, snapshot, null) : null
        };
    }

    private static string RecoveryMsi(string log, Release release, int component)
    {
        return Path.Combine(log, release.Name + "-" + MsiName(component));
    }

    private static string PendingPath(BackupReceipt backup)
    {
        return FinesseRuntime.WorkspacePath(Path.Combine(SoftwareFolder(backup), "RestartPending.txt"));
    }

    internal static bool RestartPending(BackupReceipt backup)
    {
        string path = PendingPath(backup);
        return File.Exists(path) && File.ReadAllText(path) == ActivationPreview.BootTime();
    }

    internal static void RecordRestart(BackupReceipt backup)
    {
        File.WriteAllText(PendingPath(backup), ActivationPreview.BootTime());
    }

    internal const int SettingsUnverified = 60006;
    internal static int RunWorker(string driverReceipt, string softwareReceipt, string instance, string logName)
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        Guid id;
        const string prefix = "SoftwareRollback-";
        if (!logName.StartsWith(prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(logName.Substring(prefix.Length), "N", out id)) return 87;
        string log = FinesseRuntime.WorkspacePath(Path.Combine(DriverBackup.FinesseRoot(), "Reports", logName));
        var result = new XElement("SoftwareRollback");
        try
        {
            RestoreProgress.Write(Path.Combine(log, "Progress.txt"), Strings.Get("verifyInstallers"));
            var backup = BackupReceipt.List(Path.Combine(DriverBackup.FinesseRoot(), "Backups"), instance)
                .Single(item => item.ReceiptHash == driverReceipt);
            var target = Open(backup);
            if (target == null || target.ReceiptHash != softwareReceipt)
                throw new InvalidDataException("The software backup changed. Check the selected backup again.");
            if (RestartPending(backup)) return 3010;
            if (!DriverRestore.CheckBackup(backup, DeviceProbe.Read()))
                throw new InvalidOperationException("The exact driver from the backup must be active before software restore.");
            var reviewed = new[] { Current(0), Current(1), Current(InstallManager.Index) };
            // Check every replacement and recovery package before removing the first product.
            for (int i = 0; i < InstallManager.Count; i++)
                if (reviewed[i] != null && reviewed[i] != target.Component(i))
                    VerifyMsi(RecoveryMsi(log, reviewed[i], i), reviewed[i], i);
            for (int i = 0; i < InstallManager.Count; i++)
            {
                var current = Current(i);
                if (current != reviewed[i]) throw new MsiReadException(AdrenalinPreview.ComponentNames[i]);
                if (current == target.Component(i) && Installed(current, i)) continue;
                string archived = ArchivedMsi(target.folder, backup, i, target.profiles.Attribute("schema") == null);
                using (File.OpenRead(archived))
                {
                    VerifyMsi(archived, target.Component(i), i);
                    if (i == InstallManager.Index)
                    {
                        // The Manager MSI removes its predecessor in the upgrade transaction.
                        // A separate /x would trigger its standalone uninstall cleanup.
                        if (current != null && current != target.Component(i))
                            VerifyMsi(RecoveryMsi(log, current, i), current, i);
                        string reinstall = current == target.Component(i) ? " REINSTALL=ALL REINSTALLMODE=amus" : "";
                        int managerCode = RunStep("/i \"" + archived + "\"" + reinstall, i, "install", log, result);
                        if (managerCode == 3010) RecordRestart(backup);
                        if (managerCode != 0) return managerCode;
                        if (!Installed(target.Component(i), i)) return 13;
                        continue;
                    }
                    if (current != null)
                    {
                        VerifyMsi(RecoveryMsi(log, current, i), current, i);
                        int removed = RunStep("/x " + current.Products[i], i, "remove", log, result);
                        if (removed == 3010) RecordRestart(backup);
                        if (removed != 0) return removed;
                        if (Current(i) != null) return 13;
                    }
                    int installed = RunStep("/i \"" + archived + "\"", i, "install", log, result);
                    if (installed == 3010) RecordRestart(backup);
                    else if (installed != 0 && current != null && Current(i) == null)
                    {
                        string previous = RecoveryMsi(log, current, i);
                        using (File.OpenRead(previous))
                        {
                            VerifyMsi(previous, current, i);
                            int recovered = RunStep("/i \"" + previous + "\"", i, "recover", log, result);
                            if (recovered == 3010) RecordRestart(backup);
                        }
                    }
                    if (installed != 0) return installed;
                    if (!Installed(target.Component(i), i)) return 13;
                }
            }
            for (int i = 0; i < InstallManager.Count; i++)
                if (Current(i) != target.Component(i) || !Installed(target.Component(i), i)) return 13;
            result.Add(new XElement("RegistrationsVerified", true));
            bool settingsRestored = false;
            try
            {
                var active = DeviceProbe.Read();
                if (DriverRestore.CheckBackup(backup,active))
                    settingsRestored = SettingRecovery.RestoreMachine(backup,active);
            }
            catch (GoMetrics.RestartNeeded) { RecordRestart(backup); return 3010; }
            catch (Exception ex) { result.Add(new XElement("SettingsError",ex.GetType().Name)); }
            result.Add(new XElement("SettingsRestored",settingsRestored));
            RestoreProgress.Write(Path.Combine(log, "Progress.txt"), Strings.Get("appsPresent"));
            return settingsRestored ? 0 : SettingsUnverified;
        }
        catch (Exception ex)
        {
            result.Add(new XElement("Error", ex.Message));
            return 13;
        }
        finally
        {
            if (Directory.Exists(log))
                result.Save(FinesseRuntime.WorkspacePath(Path.Combine(log, "InstallResult.xml")));
        }
    }

    private static int RunStep(string args, int component, string step, string log, XElement result)
    {
        string key = step == "remove" ? "removeMsi" : step == "install" ? "installMsi" : "recoverMsi";
        RestoreProgress.Write(Path.Combine(log, "Progress.txt"),
            String.Format(Strings.Get(key), AdrenalinPreview.ComponentNames[component]));
        int code = AdrenalinPreview.RunMsi(args, component, Path.Combine(log, step + "-" + MsiName(component) + ".log"));
        result.Add(new XElement("Installer", new XAttribute("action", step),
            new XAttribute("component", AdrenalinPreview.ComponentNames[component]), new XAttribute("exitCode", code)));
        return code;
    }

    private static string Frontend()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"AMD\CNext\CNext\RadeonSoftware.exe");
    }

    internal static void RequireClosed()
    {
        int session;
        using (var current = Process.GetCurrentProcess()) session = current.SessionId;
        foreach (var process in Process.GetProcessesByName("RadeonSoftware"))
            using (process)
                if (process.SessionId == session && process.MainWindowHandle != IntPtr.Zero)
                    throw new InvalidOperationException("Close AMD Software before continuing.");
    }

    internal static bool SameGameDatabase(string expected, string current)
    {
        // Weekly playtime and the detection timestamps are telemetry, not game settings.
        var stamp = new System.Text.RegularExpressions.Regex(
            @"(?m)^([ \t]*""(?:lst_dtc_tsmp_(?:high|low)|week_played_mins)""[ \t]*:[ \t]*)-?[0-9]+(?=,?[ \t]*\r?$)");
        return stamp.Replace(expected, "$1") == stamp.Replace(current, "$1");
    }

    // Only the 26.11.1 -> 26.11.2 upgrade has been observed dropping this field.
    // Require complete removal of the exact -1 lines. Keep other modes and edits visible.
    internal static string UpgradeComparisonSource(string expected, string current)
    {
        const string key = "\"UniversalVRSMode\"";
        if (current.Contains(key) || !expected.Contains(key)) return expected;
        var stripped = System.Text.RegularExpressions.Regex.Replace(expected,
            @"(?m)^            ""UniversalVRSMode"": -1,\r?\n", "");
        return stripped.Contains(key) ? expected : stripped;
    }

    private string ComparisonSource(string expected, string current)
    {
        return release.Name == "26.11.2" && profiles.Name == "PreviousSoftware" &&
            (string)profiles.Attribute("release") == "26.11.1"
            ? UpgradeComparisonSource(expected, current) : expected;
    }

    internal static bool KnownGameDrift(string expected, string current)
    {
        var field = new System.Text.RegularExpressions.Regex(
            @"(?m)^([ \t]*""(has_upscaling_profile|has_framegen_profile|userprofiletype)""[ \t]*:[ \t]*)(""(?:FALSE|TRUE)""|-?[0-9]+)(?=,?[ \t]*\r?$)");
        var original = field.Matches(expected);
        int index = 0;
        bool changed = false;
        string normalized = field.Replace(current, m => {
            if (index >= original.Count) return m.Value;
            var before = original[index++];
            if (before.Groups[1].Value != m.Groups[1].Value) return m.Value;
            string pair = before.Groups[3].Value + ">" + m.Groups[3].Value;
            if (m.Groups[2].Value == "userprofiletype" ? pair == "5>2" || pair == "4>5" : pair == "\"FALSE\">\"TRUE\"")
            {
                changed = true;
                return before.Value;
            }
            return m.Value;
        });
        return changed && index == original.Count && SameGameDatabase(expected, normalized);
    }

    private bool VerifyRestoredProfiles(string destination, bool afterLaunch)
    {
        bool drift = false;
        foreach (var profile in profiles.Elements("Profile"))
        {
            string name = (string)profile.Attribute("name");
            string source = FinesseRuntime.WorkspacePath(Path.Combine(folder, name));
            string target = Path.Combine(destination, name);
            DriverBackup.RequireOrdinaryPath(target);
            string hash = (string)profile.Attribute("sha256");
            if (DriverBackup.Hash(target) == hash) continue;
            if (afterLaunch && name == "gmdb.blb" && DriverBackup.Hash(source) == hash)
            {
                string expected = File.ReadAllText(source), current = File.ReadAllText(target);
                expected = ComparisonSource(expected, current);
                if (SameGameDatabase(expected, current)) continue;
                if (KnownGameDrift(expected, current)) { drift = true; continue; }
            }
            throw new InvalidDataException(Strings.Get("profileChanged") + " " + name);
        }
        return !drift;
    }

    internal bool RestoreProfilesAndOpen(string approvedHash, AdrenalinRollback current, Action<string> report, Func<bool> confirmRetry)
    {
        string manifest = FinesseRuntime.WorkspacePath(Path.Combine(folder, Manifest));
        if (DriverBackup.Hash(manifest) != approvedHash || !Installed(release, 0) || !Installed(release, 1) || !Installed(manager, InstallManager.Index))
            throw new InvalidDataException("The restored AMD Software registrations could not be confirmed.");
        if (current == null) return ApplyProfiles(report, confirmRetry);
        if (current.release != release || !OfferCurrentProfiles(profiles, current.profiles))
            throw new InvalidDataException(Strings.Get("profileChanged"));
        ValidateProfiles(current.folder, current.profiles);
        return current.ApplyProfiles(report, confirmRetry);
    }

    private bool ApplyProfiles(Action<string> report, Func<bool> confirmRetry,Action beforeOpen=null)
    {
        RequireClosed();
        string destination = ProfileFolder();
        DriverBackup.RequireOrdinaryPath(destination);
        Directory.CreateDirectory(destination);
        WriteProfiles(destination, report, false);
        VerifyRestoredProfiles(destination, false);
        report(Strings.Get("checkingProfiles"));
        if(beforeOpen!=null)beforeOpen();
        return CheckLaunch(OpenVerifiedFrontend, () => ProfileCount == 0 || Stable(destination), confirmRetry, () => {
            RequireClosed();
            if (!VerifyRestoredProfiles(destination, true)) WriteProfiles(destination, report, true);
        });
    }

    internal static bool CheckLaunch(Func<bool> open, Func<bool> stable, Func<bool> confirm, Action retry)
    {
        if (!open()) return false;
        if (stable()) return true;
        if (!confirm()) throw new InvalidDataException(Strings.Get("profileChanged"));
        retry();
        if (!open()) return false;
        if (!stable()) throw new InvalidDataException(Strings.Get("profileChanged"));
        return true;
    }

    private bool Stable(string destination)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            Thread.Sleep(4000);
            if (!VerifyRestoredProfiles(destination, true)) return false;
        }
        return true;
    }

    private void WriteProfiles(string destination, Action<string> report, bool retry)
    {
        foreach (var profile in profiles.Elements("Profile"))
        {
            string name = (string)profile.Attribute("name");
            if (retry && name != "gmdb.blb") continue;
            report(String.Format(Strings.Get("restoreOne"), name));
            string source = FinesseRuntime.WorkspacePath(Path.Combine(folder, name));
            string target = Path.Combine(destination, name);
            string hash = (string)profile.Attribute("sha256");
            DriverBackup.RequireOrdinaryPath(target);
            string pending = target + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                File.Copy(source, pending);
                if (DriverBackup.Hash(pending) != hash) throw new InvalidDataException("The AMD profile changed: " + name);
                if (File.Exists(target))
                {
                    DriverBackup.RequireOrdinaryPath(target);
                    if (DriverBackup.Hash(target) == hash) continue;
                    if (retry)
                    {
                        string current = File.ReadAllText(target);
                        if (!KnownGameDrift(ComparisonSource(File.ReadAllText(pending), current), current))
                            throw new InvalidDataException(Strings.Get("profileChanged"));
                    }
                    string archive = FinesseRuntime.WorkspacePath(Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + name));
                    File.Replace(pending, target, archive);
                }
                else if (retry) throw new InvalidDataException(Strings.Get("profileChanged"));
                else File.Move(pending, target);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
    }

    internal static bool OpenVerifiedFrontend()
    {
        string path = Frontend();
        DriverBackup.RequireOrdinaryPath(path);
        if (!File.Exists(path) || AmdExtraction.WindowsSignatureStatus(path) != 0)
            throw new InvalidDataException("The AMD Software executable could not be verified.");
        using (var certificate = new System.Security.Cryptography.X509Certificates.X509Certificate2(
            System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path)))
            if (certificate.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false) !=
                "Advanced Micro Devices") throw new InvalidDataException("AMD Software has an unexpected publisher.");
        var launched = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        if (launched != null) launched.Dispose();
        int session;
        using (var current = Process.GetCurrentProcess()) session = current.SessionId;
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(20))
        {
            bool responsive = false;
            foreach (var process in Process.GetProcessesByName("RadeonSoftware"))
                using (process)
                    try
                    {
                        responsive |= process.SessionId == session && process.MainWindowHandle != IntPtr.Zero && process.Responding &&
                            String.Equals(process.MainModule.FileName, path, StringComparison.OrdinalIgnoreCase);
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
            if (responsive) return true;
            Thread.Sleep(250);
        }
        return false;
    }
}
