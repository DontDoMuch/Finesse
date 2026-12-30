using System;
using System.Globalization;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

internal static class Tests
{
    [STAThread]
    private static int Main(string[] args)
    {
        RecoveryChecks.Run();
        Equal(true,InstallSession.Allowed(0,InstallSession.Step.UpdateExisting,2));
        Equal(false,InstallSession.Allowed(0,InstallSession.Step.UpdateExisting,3));
        Equal(false,InstallSession.Allowed(InstallSession.Step.Stage,InstallSession.Step.UpdateExisting,2));
        Equal(false,InstallSession.Allowed(InstallSession.Step.UpdateExisting,InstallSession.Step.Software,2));
        foreach (var model in DeviceProfile.Supported)
        {
            var id = model.HardwareId + @"\x";
            var d = new DeviceSnapshot { WindowsSupported=true, Matches=1, Profile=model.Name,
                InstanceId=id, PublishedInf="oem3.inf", Driver=DeviceRules.Target, ProblemCode=0, AdrenalinVerified=true };
            Func<bool> canUpdate=()=>AdrenalinPreview.CanUpdate(d,d.PublishedInf,d.InstanceId);
            Equal(true,canUpdate());
            Equal(true,GoRecording.Eligible(d));
            Equal(true,GoRecording.OffersRate(d));
            foreach (string preset in new[] {"Low","Medium","High","Custom"})
            {
                var fpsPrefs = new System.Collections.Generic.Dictionary<string,object>();
                Func<string,object> read = k => fpsPrefs.ContainsKey(k) ? fpsPrefs[k] : null;
                Action<string,object> write = (k,v) => { if(v==null) fpsPrefs.Remove(k); else fpsPrefs[k]=v; };
                Func<string> active = () => read("UserProfileApuFile") as string ?? preset;
                GoRecording.ApplyRate(0,active,read,write);
                Equal(0,fpsPrefs.Count);
                GoRecording.ApplyRate(30,active,read,write);
                Equal(30,read(GoRecording.RateKey(preset)));
                fpsPrefs.Clear();
                foreach (int rate in new[] {120,144})
                {
                    for (int failure=1; failure<=9; failure++)
                    {
                        int count=0;
                        bool failed=false;
                        try {
                            GoRecording.ApplyRate(rate,active,read,(k,v) => {
                                write(k,v);
                                if (failure <= 8 && ++count == failure) throw new System.IO.IOException();
                            },true,() => { throw new System.IO.IOException(); });
                        } catch (System.IO.IOException) { failed=true; }
                        Equal(true,failed);
                        Equal(0,fpsPrefs.Count);
                    }
                }
                fpsPrefs["FinesseOverride120"]=1;
                fpsPrefs["OverrideEncodeFps"]=120;
                foreach (int rate in new[] {144,120,144})
                {
                    GoRecording.ApplyRate(rate,active,read,write,true);
                    Equal(false,fpsPrefs.ContainsKey("FinesseOverride120"));
                    Equal(rate,read("OverrideEncodeFps"));
                    Equal(rate,read("FinesseOverrideFps"));
                    Equal(60,read("FileCustomFrameRate"));
                    Equal("Custom",active());
                    Equal("AV1",read("FileEncoderType"));
                    Equal(15000,read("FileCustomBitrate"));
                    Equal("InGame",read("FileCustomResolution"));
                    Equal(0,read("UsePrivatePrimaryForDWM"));
                    GoRecording.ApplyRate(rate,active,read,(k,v)=>{throw new Exception("repeat write");},true);
                }
                GoRecording.ApplyRate(60,active,read,write);
                Equal(false,fpsPrefs.ContainsKey("OverrideEncodeFps"));
                Equal(false,fpsPrefs.ContainsKey("FinesseOverrideFps"));
                fpsPrefs["OverrideEncodeFps"]=120;
                foreach(int rate in new[] {30,60,120,144})
                {
                    bool blocked=false;
                    try { GoRecording.ApplyRate(rate,active,read,write,true); }
                    catch(System.IO.IOException) { blocked=true; }
                    Equal(true,blocked);
                    Equal(120,read("OverrideEncodeFps"));
                }
            }
            d.AdrenalinVerified=false; Equal(true,GoRecording.OffersRate(d)); Equal(false,GoRecording.Eligible(d)); d.AdrenalinVerified=true;
            d.Matches=2; Equal(false,GoRecording.OffersRate(d)); d.Matches=1;
            d.Driver="old"; Equal(false,GoRecording.OffersRate(d)); d.Driver=DeviceRules.Target;
            d.Profile="wrong"; Equal(false,GoRecording.OffersRate(d)); d.Profile=model.Name;
            Console.WriteLine("PASS recording rate options "+model.Name);
            Equal(false,AdrenalinPreview.CanUpdate(d,"oem4.inf",id));
            d.MsiIssue="unverified"; Equal(false,canUpdate()); Equal(false,GoRecording.Eligible(d)); d.MsiIssue=null;
            d.Matches=2; Equal(false,canUpdate()); Equal(false,GoRecording.Eligible(d)); d.Matches=1;
            d.Profile="wrong"; Equal(false,canUpdate()); Equal(false,GoRecording.Eligible(d)); d.Profile=model.Name;
            d.InstanceId=id.Replace("&REV_","&REV_FF"); Equal(false,canUpdate()); Equal(false,GoRecording.Eligible(d));
            d.InstanceId=null; Equal(false,canUpdate()); Equal(false,GoRecording.Eligible(d));
            Console.WriteLine("PASS SDK, audio and recording eligibility "+model.Name);
        }
        Console.WriteLine("PASS update isolation and hardware scope");
        // Match the application renderer and fail the run instead of prompting to continue.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Control.CheckForIllegalCrossThreadCalls = true;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
#if FINESSE_INTERNAL
        if (args.Length == 1 && args[0] == "--check-upgrade-media")
        {
            FinesseRuntime.Initialize(typeof(Tests).Assembly.Location);
            string destination = FinesseRuntime.WorkspacePath(System.IO.Path.Combine(DriverBackup.FinesseRoot(),
                "Scratch", "UpgradeMedia-" + Guid.NewGuid().ToString("N")));
            try
            {
                AdrenalinRollback.PrepareUpgradeMedia(Console.WriteLine, destination);
                Console.WriteLine("Verified all three AMD 26.11.2 recovery installers from the original outer package.");
                return 0;
            }
            finally
            {
                if (System.IO.Directory.Exists(destination))
                {
                    foreach (string file in System.IO.Directory.EnumerateFiles(destination)) System.IO.File.Delete(file);
                    System.IO.Directory.Delete(destination);
                }
            }
        }
#endif
#if FINESSE_LOCAL
        if (args.Length == 1 && args[0] == "--hosted-membership") { CatalogRegistrationTests.HostedMembership(); return 0; }
        if (args.Length == 1 && args[0] == "--trust-tests") { LocalTrustTests.Run(); return 0; }
        if (args.Length == 0) { LocalTrustTests.Run(); CatalogRegistrationTests.Run(); }
#endif
        FinesseRuntime.Initialize(typeof(Tests).Assembly.Location);
#if FINESSE_INTERNAL
        // Transport test only. Never dispatch real driver operations from this test session.
        if (args.Length == 3 && args[0] == "--verify-pending-upgrade")
        {
            var current = DeviceProbe.Read();
            var active = ActivationPreview.Find(current);
            if (active == null || !active.IsActive(current) || active.CatalogHash != args[1] ||
                active.RestartPending() || !current.ComponentsReady || !current.AdrenalinVerified ||
                AdrenalinPreview.RestartPending() || AdrenalinRollback.PendingProfiles() != args[2]) return 13;
            AdrenalinRollback.VerifyPendingWithoutWritingProfiles(args[2]);
            Console.WriteLine("Verified all four live profiles without rewriting them. Recovery completed.");
            return 0;
        }
        if (args.Length == 2 && args[0] == "--verify-backup-pair")
        {
            var pairedRoot = System.IO.Path.Combine(DriverBackup.FinesseRoot(), "Backups");
            var backup = BackupReceipt.List(pairedRoot, args[1]).Single(x => x.DriverVersion == DeviceProbe.PreviousDriver);
            backup.VerifyRestorePackage();
            var software = AdrenalinRollback.Open(backup);
            if (software == null || software.ProfileCount != 4) return 13;
            Console.WriteLine("Verified previous driver, paired software and four profiles.");
            return 0;
        }
        if (args.Length == 1 && args[0] == "--check-previous-components")
        {
            var previous = DeviceProbe.Read();
            if (previous.Driver != DeviceProbe.PreviousDriver || previous.ProblemCode != 0 ||
                !previous.PreviousAdrenalinVerified || previous.Matches != 1 ||
                previous.Backup != BackupStatus.Eligible || previous.InvalidComponents.Length != 0) return 13;
            Console.WriteLine("Display: {0} {1}, AMD Settings and DVR verified", previous.Driver, previous.PublishedInf);
            foreach (var child in DeviceProbe.GraphicsChildren(previous.InstanceId))
                Console.WriteLine("{0} {1} {2} healthy={3}", child.Name, child.Inf, child.Version, child.Healthy);
            return previous.ComponentsReady ? 0 : 2;
        }
        if (args.Length == 4 && args[0] == "--check-profile-samples")
        {
            string original = System.IO.File.ReadAllText(args[1]);
            string changed = System.IO.File.ReadAllText(args[2]);
            string restored = System.IO.File.ReadAllText(args[3]);
            Console.WriteLine("Known first-launch changes: {0}. Restored match: {1}.",
                AdrenalinRollback.KnownGameDrift(original, changed), AdrenalinRollback.SameGameDatabase(original, restored));
            return AdrenalinRollback.KnownGameDrift(original, changed) &&
                AdrenalinRollback.SameGameDatabase(original, restored) ? 0 : 13;
        }
        if (args.Length == 3 && args[0] == "--install-session")
        {
            int expectedStep = 1;
            return InstallSession.Serve(args[1], args[2], (step, fields) =>
            {
                if ((int)step != expectedStep++ || fields.Any(s => s != @"Test data\설치 26.12.1")) return 13;
                return step == InstallSession.Step.Software ? 3010 : 0;
            });
        }
        if (args.Length == 1 && args[0] == "--test-install-session")
        {
            using (var session = new InstallSession())
            {
                int[] counts = { 2, 4, 6, 3, 2 };
                for (int i = 0; i < counts.Length; i++)
                {
                    var step = (InstallSession.Step)(i + 1);
                    int code = session.Run(step, Enumerable.Repeat(@"Test data\설치 26.12.1", counts[i]).ToArray());
                    Console.WriteLine("Simulation: {0}, result {1}", step, code);
                    if (code != (i == 4 ? 3010 : 0)) return 13;
                }
            }
            Console.WriteLine("All five simulated steps completed in one elevated process.");
            return 0;
        }
#endif
#if FINESSE_RELEASE
        if (args.Length == 1 && args[0] == "--verify-production-catalogs")
        {
            foreach (var profile in DeviceProfile.Supported.Where(p => !DeviceProfile.IsNative(p.Name)))
            {
                var folder = FinesseRuntime.WorkspacePath(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N")));
                System.IO.Directory.CreateDirectory(folder);
                try { ProductionCatalog.Extract(folder, profile.Name); }
                finally
                {
                    System.IO.File.Delete(System.IO.Path.Combine(folder, "u0206916.cat"));
                    System.IO.Directory.Delete(folder);
                }
            }
            return 0;
        }
#endif
        if (args.Length == 1 && args[0] == "--check-desktop-workspace")
        {
            Equal(DriverBackup.FinesseRoot(), FinesseRuntime.ResolveInteractiveWorkspace());
            Console.WriteLine("The Windows desktop account resolves to the launch workspace.");
            return 0;
        }
#if FINESSE_INTERNAL
        if (args.Length == 2 && args[0] == "--capture-current-software" ||
            args.Length == 3 && args[0] == "--import-legacy-software")
        {
            var device = DeviceProbe.Read();
            var backup = BackupReceipt.List(System.IO.Path.Combine(DriverBackup.FinesseRoot(), "Backups"), device.InstanceId)
                .First(item => System.IO.Path.GetFileName(item.Folder) == args[1]);
            if (args.Length == 2 && !DriverRestore.CheckBackup(backup, device))
                throw new Exception("The selected backup does not match the active driver.");
            var software = AdrenalinRollback.Capture(backup, args.Length == 3 ? args[2] : null);
            if (software == null) throw new Exception("The selected backup has no matching installed AMD Software.");
            Console.WriteLine("{0}. Saved profiles: {1}.", software.Description, software.ProfileCount);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--check-restore-candidate")
        {
            var device = DeviceProbe.Read();
            var backup = BackupReceipt.List(System.IO.Path.Combine(DriverBackup.FinesseRoot(), "Backups"), device.InstanceId)
                .First(item => item.PublishedInf == args[1]);
            DriverRestore.CheckBackup(backup, null);
            Console.WriteLine("Verified compatible restore candidate directly from the backup files: " + backup);
            return 0;
        }
        if (args.Length == 3 && args[0] == "--export-backup")
            return DriverBackup.RunWorker(args[1], args[2]);
        if (args.Length == 1 && args[0] == "--backup-current")
        {
            var before = DeviceProbe.Read();
            string folder = DriverBackup.Export(before, verifying => Console.WriteLine(verifying ? "Verifying backup" : "Exporting driver"));
            var saved = BackupReceipt.List(System.IO.Path.GetDirectoryName(folder), before.InstanceId)
                .Single(entry => entry.Folder == folder && entry.DriverVersion == before.Driver && entry.PublishedInf == before.PublishedInf);
            saved.Verify();
            Console.WriteLine("Verified {0} {1} in {2}", before.Driver, before.PublishedInf, folder);
            return 0;
        }
        if (args.Length == 2 && (args[0] == "--check-install" || args[0] == "--verify-after-reboot"))
        {
            var device = DeviceProbe.Read();
            var plan = ActivationPreview.Find(device);
            if (plan == null || !plan.IsActive(device) || plan.CatalogHash != args[1] || plan.RestartPending() ||
                !device.ComponentsReady || !device.AdrenalinVerified || AdrenalinPreview.RestartPending() ||
                AdrenalinRollback.UpgradeNeedsResume() || AdrenalinRollback.PendingProfiles() != null ||
                DeviceRules.Needed(device) != InstallNeed.None)
            {
                Console.Error.WriteLine("Incomplete installation, pending restart or unexpected catalog.");
                return 13;
            }
            string frontend = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"AMD\CNext\CNext\RadeonSoftware.exe");
            AmdExtraction.VerifyAmdSignature(frontend);
            var evidence = new System.Xml.Linq.XElement("FinesseVerification",
                new System.Xml.Linq.XAttribute("boot", ActivationPreview.BootTime()),
                new System.Xml.Linq.XAttribute("catalog", plan.CatalogHash),
                new System.Xml.Linq.XAttribute("driver", device.Driver),
                new System.Xml.Linq.XAttribute("inf", device.PublishedInf),
                new System.Xml.Linq.XAttribute("problem", device.ProblemCode),
                new System.Xml.Linq.XAttribute("settings", DeviceProbe.MsiVersion(DeviceProbe.Products[0])),
                new System.Xml.Linq.XAttribute("dvr", DeviceProbe.MsiVersion(DeviceProbe.Products[1])));
            var bound = DeviceProbe.GraphicsChildren(device.InstanceId).ToArray();
            if (bound.Length != 4 || bound.Any(c => c.Generic || !c.Healthy || c.Version != DeviceRules.Target)) return 13;
            foreach (var c in bound)
                evidence.Add(new System.Xml.Linq.XElement(c.Name, c.Inf));
            if (args[0] == "--verify-after-reboot")
            {
                bool software;
                string report = plan.VerifyRestart(device, out software);
                if (report == null) { Console.Error.WriteLine("No new boot since activation."); return 3; }
                evidence.Add(new System.Xml.Linq.XElement("ActivationReceipt", report));
            }
            string target = FinesseRuntime.WorkspacePath(System.IO.Path.Combine(DriverBackup.FinesseRoot(), "Reports",
                (args[0] == "--verify-after-reboot" ? "Postboot-" : "Installed-") + Guid.NewGuid().ToString("N") + ".xml"));
            evidence.Save(target);
            Console.WriteLine(evidence);
            Console.WriteLine(target);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--check-software-backups")
        {
            var backups = BackupReceipt.List(System.IO.Path.Combine(DriverBackup.FinesseRoot(), "Backups"), args[1]);
            foreach (string driver in new[] { DeviceProbe.PreviousDriver, DeviceRules.Target })
            {
                var backup = backups.Single(b => b.DriverVersion == driver);
                if (AdrenalinRollback.Open(backup) == null) return 13;
                Console.WriteLine("Verified software backup for " + driver);
            }
            return 0;
        }
        if (args.Length == 1 && args[0] == "--audit-msi")
        {
            CheckMsiDetection();
            var probe = new DeviceSnapshot { Driver = DeviceRules.Target, ProblemCode = 0, NeedsProfileUpdate = true };
            var checks = DeviceProbe.Products.Select((p,i) => DeviceProbe.InspectMsi(p,DeviceProbe.Versions[i])).ToArray();
            DeviceProbe.CheckSoftware(probe, checks[0], checks[1]);
            try { Console.WriteLine("Install Manager action: " + InstallManager.Inspect(InstallManager.Version)); }
            catch (MsiReadException e) { probe.MsiIssue = e.Message; Console.WriteLine(e.Message); }
            for (int i = 0; i < checks.Length; i++)
                Console.WriteLine("{0} {1} {2}", AdrenalinPreview.ComponentNames[i], checks[i].State, checks[i].Detail);
            Console.WriteLine("MSI access check: {0}", probe.MsiIssue == null ? "readable" : DeviceRules.Needed(probe).ToString());
            return probe.MsiIssue == null ? 0 : 5;
        }
        if (args.Length == 1 && args[0] == "--check-installed-adrenalin")
        {
            var device = DeviceProbe.Read();
            Console.WriteLine("Expected Adrenalin and DVR versions installed: " + device.AdrenalinVerified);
            Console.WriteLine("Install selection: " + DeviceRules.Needed(device));
            return device.AdrenalinVerified ? 0 : 1;
        }
        if (args.Length == 3 && args[0] == "--test-software-extraction")
        {
            AdrenalinPreview.Prepare(args[1], args[2], Console.WriteLine);
            return 0;
        }
        if (args.Length == 1 && args[0] == "--review-activation")
        {
            var device = DeviceProbe.Read();
            var plan = ActivationPreview.Find(device, verifyPrevious: true);
            if (plan == null) return 3;
            Console.WriteLine("{0}: {1}; active and healthy: {2}; SHA-256: {3}",
                device.Profile, plan.PublishedInf, plan.IsActive(device), plan.CatalogHash);
            return 0;
        }
        if (args.Length == 1 && args[0] == "--prepare-fresh-stage")
        {
            long next = 0;
            Console.WriteLine("Getting and verifying the AMD package");
            string original;
            using (var package = AmdPackage.Acquire((phase, bytes, total) =>
            {
                if (bytes == 0) Console.WriteLine(phase);
                if (phase == AmdTransferPhase.Downloading && bytes >= next)
                {
                    Console.WriteLine("Downloaded {0} / {1} bytes", bytes, total);
                    next = bytes + 100000000;
                }
            }))
            {
                Console.WriteLine("Extracting and verifying original AMD files");
                original = AmdExtraction.Extract(package, (phase, done, total) =>
                {
                    if (done == 0 || done == total) Console.WriteLine("{0}: {1}/{2}", phase, done, total);
                });
            }
            string profile = DeviceProbe.Read().Profile;
            Console.WriteLine("Preparing " + profile);
            string candidate = AmdCandidate.Prepare(original, profile, (done, total) => { });
            Console.WriteLine("Generating catalog");
            string catalog = DriverCatalog.Generate(candidate, profile, (phase, done, total) =>
            {
                if (done == 0 || done == total) Console.WriteLine("{0}: {1}/{2}", phase, done, total);
            });
            string signed = CatalogSigning.SignIsolatedCopy(catalog, () => Console.WriteLine("Checking the test signature"));
            var paths = new System.Xml.Linq.XElement("Inputs",
                new System.Xml.Linq.XAttribute("original", original), new System.Xml.Linq.XAttribute("candidate", candidate),
                new System.Xml.Linq.XAttribute("signedCatalog", signed));
            paths.Save(System.IO.Path.Combine(DriverBackup.FinesseRoot(), "InternalFreshStage", "Inputs.xml"));
            Console.WriteLine(paths);
            return 0;
        }
        if (args.Length == 4 && args[0] == "--stage-driver-preview")
            return StagingPreview.Run(args[1], args[2], args[3]);
#endif
        if (args.Length == 1 && args[0] == "--audit-installed-catalog")
        {
            var audit = InstalledCatalogAudit.Check(DeviceProbe.Read(), (done, total) => { });
            Console.WriteLine("{0}: AMD registered {1}/14; active registered {2}/14; active Authenticode 0x{3:X8}; bridge matches: {4}; separate bridge package: {5}\n{6}",
                audit.PublishedInf, audit.OriginalMembers, audit.ActiveMembers, audit.ActiveCatalogPolicy,
                audit.BridgeCatalogMatches, audit.BridgeCatalogInSeparatePackage, audit.Report);
            return 0;
        }
        if (args.Length == 3 && args[0] == "--check-catalogs")
        {
            string signed = CatalogSigning.SignIsolatedCopy(System.IO.Path.Combine(args[2], "u0206916.cat"), () => { });
            var check = CatalogPreflight.Check(args[1], args[2], signed, AmdCandidate.Profiles[0], (done, total) => { });
            Console.WriteLine("Original: {0}/14; preview: {1}/14; original driver policy: 0x{2:X8}; local Authenticode: 0x{3:X8}; local driver policy: 0x{4:X8}\n{5}",
                check.OriginalMembers, check.PreparedMembers, check.OriginalDriverPolicy, check.LocalAuthenticodePolicy, check.LocalDriverPolicy, check.Report);
            Equal(14, check.OriginalMembers);
            Equal(14, check.PreparedMembers);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--sign-catalog-preview")
        {
            Console.WriteLine(CatalogSigning.SignIsolatedCopy(args[1], () => Console.WriteLine("Checking signature and Windows trust")));
            return 0;
        }
        if (args.Length == 3 && args[0] == "--generate-catalog")
        {
            Console.WriteLine(DriverCatalog.Generate(args[1], args[2], (phase, done, total) =>
            {
                if (done == 0 || done == total) Console.WriteLine("{0}: {1}/{2}", phase, done, total);
            }));
            return 0;
        }
        if (args.Length == 1 && args[0] == "--verify-native-z2")
        {
            // Use only a fixture copied into the isolated rebuild tree.
            var nativeRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", ".."));
            if (System.IO.Path.GetFileName(nativeRoot) != "Finesse" ||
                !System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(nativeRoot)).StartsWith("Rebuild-")) return 2;
            typeof(FinesseRuntime).GetProperty("WorkspaceRoot", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, nativeRoot, null);
            var source = System.IO.Path.Combine(nativeRoot, "Stock");
            var candidate = AmdCandidate.Prepare(source, DeviceProfile.NativeZ2, (done,total) => {});
            var cat = System.IO.Path.Combine(candidate, "u0206916.cat");
            var check = CatalogPreflight.Check(source, candidate, cat, DeviceProfile.NativeZ2, (done,total) => {});
            Equal(true, check.CatalogChecksPassed);
            Equal(true, check.CandidatePolicyPassed);
            Equal(14, check.OriginalMembers);
            Equal(14, check.PreparedMembers);
            Console.WriteLine("PASS native Z2, 195 stock files, Microsoft catalog, 14/14 graphics members. " + check.Report);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--verify-profile-recipes")
        {
            foreach (string profile in DeviceProfile.Supported.Select(p => p.Name))
                Console.WriteLine("{0}: {1}", profile, AmdCandidate.VerifyRecipe(args[1], profile));
            return 0;
        }
        if (args.Length == 3 && args[0] == "--prepare-candidate")
        {
            Console.WriteLine(AmdCandidate.Prepare(args[1], args[2], (done, total) =>
            {
                if (done == 0 || done == total) Console.WriteLine("{0}/{1} candidate files", done, total);
            }));
            return 0;
        }
        if (args.Length == 2 && args[0] == "--extract-original")
        {
            using (var package = AmdPackage.OpenVerified(args[1], (phase, count) =>
            {
                if (count == 0) Console.WriteLine(phase);
            }))
            {
                string result = AmdExtraction.Extract(package, (phase, done, total) =>
                {
                    if (done == 0 || done == total || phase == AmdExtractionPhase.Extracting)
                        Console.WriteLine("{0}: {1}/{2}", phase, done, total);
                });
                Console.WriteLine(result);
            }
            return 0;
        }
        Equal(true, ReleaseVersion.Notes(false).EndsWith("26-12-1.html"));
        Equal(true, ReleaseVersion.Notes(true).EndsWith("26-11-2.html"));
        Equal(true, AmdExtraction.Inventory().ContainsKey("B026907/amdvkffx64.dll"));
        Equal(196, AmdExtraction.Inventory().Count);
        string root = DriverBackup.FinesseRoot();
        string apps = System.IO.Path.Combine(root, "Applications");
        string downloads = System.IO.Path.GetDirectoryName(root);
        Equal(true, FinesseRuntime.IsDownload(System.IO.Path.Combine(downloads, "BYOF-Finesse", "Finesse-26.12.1-Universal.exe"), root));
        Equal(true, FinesseRuntime.IsDownload(System.IO.Path.Combine(downloads, "Release", "Tester", "Finesse.exe"), root));
        Equal(true, FinesseRuntime.IsDownload(System.IO.Path.Combine(root, "Finesse.exe"), root));
        Equal(false, FinesseRuntime.IsDownload(System.IO.Path.Combine(root, "Backups", "Finesse.exe"), root));
        Equal(false, FinesseRuntime.IsDownload(System.IO.Path.Combine(apps, "hash", "Finesse.exe"), root));
        Equal(false, FinesseRuntime.IsDownload(System.IO.Path.Combine(downloads + "-old", "Finesse.exe"), root));
        Equal(false, FinesseRuntime.IsDownload(System.IO.Path.Combine(downloads, "Release", "..", "..", "Finesse.exe"), root));
        Equal(true, FinesseRuntime.IsDownload(System.IO.Path.Combine(downloads, "Finesse (1).exe"), root));
        Equal(false, FinesseRuntime.IsDownload(System.IO.Path.Combine(downloads, "Finesse.zip"), root));
        Equal(false, FinesseRuntime.IsDownload(System.IO.Path.Combine(apps, "Finesse.exe"), root));
        Equal(false, FinesseRuntime.IsDownload(System.IO.Path.Combine(downloads, "..", "Finesse.exe"), root));
        Equal(true, FinesseRuntime.IsUnder(apps, typeof(Tests).Assembly.Location));
        Equal(false, FinesseRuntime.IsUnder(apps, System.IO.Path.Combine(apps + "-old", "Finesse.exe")));
        Equal(false, FinesseRuntime.IsUnder(apps, System.IO.Path.Combine(apps, "..", "Finesse.exe")));
        Equal(false, FinesseRuntime.IsUnder(apps, "Finesse.exe"));
        string otherRoot = System.IO.Path.Combine(System.IO.Path.GetPathRoot(root), "Users", "OtherFinesseUser", "Downloads", "Finesse");
        string renamed = System.IO.Path.Combine(apps, "Internal", "Finesse (1).exe");
        Equal(root, FinesseRuntime.SelectWorkspace(renamed, root, () => { throw new Exception("Unexpected desktop lookup."); }));
        Equal(root, FinesseRuntime.SelectWorkspace(renamed, otherRoot, () => root));
        Equal(otherRoot, FinesseRuntime.SelectWorkspace(renamed, otherRoot, null));
        Equal(true, FinesseRuntime.IsUnder(apps, renamed));
        Equal(System.IO.Path.Combine(root, "Scratch"), Environment.GetEnvironmentVariable("TEMP"));
        Equal(Environment.GetEnvironmentVariable("TEMP"), Environment.GetEnvironmentVariable("TMP"));
        Equal(true, DeviceProbe.SoftwareMatches("10, 01, 02, 2112", true, true));
        Equal(false, DeviceProbe.SoftwareMatches("10.01.02.2112", true, false));
        Equal(false, DeviceProbe.SoftwareMatches("10.01.02.2112", false, true));
        Equal(false, DeviceProbe.SoftwareMatches(null, true, true));
        Equal(false, DeviceProbe.SoftwareMatches("10.01.02.2000", true, true));
        var sampleDevice = new DeviceSnapshot { Driver = DeviceRules.Target, ProblemCode = 0 };
        Equal(InstallNeed.Software, DeviceRules.Needed(sampleDevice));
        sampleDevice.AdrenalinVerified = true;
        Equal(InstallNeed.None, DeviceRules.Needed(sampleDevice));
        sampleDevice.NeedsProfileUpdate = true;
        Equal(InstallNeed.Driver, DeviceRules.Needed(sampleDevice));
        sampleDevice.NeedsProfileUpdate = false;
        sampleDevice.ProblemCode = 43;
        Equal(InstallNeed.Driver, DeviceRules.Needed(sampleDevice));
        sampleDevice.Driver = "32.0.32029.2010";
        sampleDevice.ProblemCode = 0;
        Equal(InstallNeed.Driver, DeviceRules.Needed(sampleDevice));
        sampleDevice.AdrenalinVerified = false;
        Equal(InstallNeed.Both, DeviceRules.Needed(sampleDevice));
#if FINESSE_INTERNAL
        CheckMsiDetection();
        CheckInternalInstallRules();
        CheckUpgradeReports();
        CheckActivationOrder();
        var children = new[] { "AMDOCL", "AMDOGL", "AMDVLK", "AMDWIN" }.Select(name =>
            new DeviceProbe.GraphicsChild { Name = name, Healthy = true, Inf = "oem44.inf", Version = DeviceRules.Target }).ToArray();
        Equal(0, DeviceProbe.InvalidComponents(children, c => true).Length);
        Equal("AMDWIN", DeviceProbe.InvalidComponents(children.Take(3), c => true).Single());
        Equal("AMDOCL", DeviceProbe.InvalidComponents(children.Concat(children.Take(1)), c => true).Single());
        Equal("AMDOGL", DeviceProbe.InvalidComponents(children, c => c.Name != "AMDOGL").Single());
        Equal(4, DeviceProbe.InvalidComponents(children, c => true, DeviceProbe.PreviousDriver).Length);
        Equal(41, DeviceProbe.ComponentInventory(DeviceProbe.PreviousDriver).Count);
        Equal("amdwin/amdwin-u0206168.inf", DeviceProbe.ComponentFile("AMDWIN", DeviceProbe.PreviousDriver));
        Equal("amdwin/amdwin-u0206916.inf", DeviceProbe.ComponentFile("AMDWIN", DeviceRules.Target));
        children[0].Healthy = false;
        children[1].Version = "0";
        children[2].Inf = "c_swcomponent.inf";
        Equal(2, DeviceProbe.InvalidComponents(children, c => true).Length);
        Equal(false, ActivationPreview.DifferentBoot(null, "boot"));
        Equal(false, ActivationPreview.DifferentBoot("boot", "boot"));
        Equal(true, ActivationPreview.DifferentBoot("old", "new"));
        Equal("AMDOCL", DeviceProbe.ComponentName(@"SWD\DRIVERENUM\amdocl&5&test"));
        Equal(null, DeviceProbe.ComponentName(@"SWD\DRIVERENUM\AMDOCL_OTHER&5&test"));
        Equal(null, DeviceProbe.ComponentName(@"PCI\DRIVERENUM\AMDOCL&5&test"));
        Equal(true, new DeviceProbe.GraphicsChild { Inf = "C_SWCOMPONENT.INF" }.Generic);
        Equal(false, new DeviceProbe.GraphicsChild { Inf = "oem44.inf" }.Generic);
        CheckRestoreStaging();
        CheckRestoreProgress();
        CheckSoftwareRollback();
        CheckRollbackProfiles();
#endif
        var catalogActivity = new System.Collections.Generic.List<string>();
        using (var sample = new System.IO.StringReader("Processing directory (C:\\work) file (demo.sys)\nParsing INF: C:\\work\\demo.inf\nTesting driver package...\nCatalog generation complete."))
            DriverCatalog.ReadInf2CatOutput(sample, (phase, file) => catalogActivity.Add(phase + ":" + file)).GetAwaiter().GetResult();
        Equal("ReadingFile:demo.sys,ReadingInf:demo.inf,TestingPackage:,WritingCatalog:", String.Join(",", catalogActivity));
        var extractionPercent = new System.Collections.Generic.List<int>();
        using (var sample = new System.IO.StringReader("Archive has 22% notes\r   0%\b\b  12%\r  8%\r  55% package\r100%"))
            AmdExtraction.ReadExtractorOutput(sample, extractionPercent.Add).GetAwaiter().GetResult();
        Equal("0,12,55,100", String.Join(",", extractionPercent));
        Equal(false, PortableDependencies.ApprovedToolUri(new Uri("https://release-assets.githubusercontent.com.example.net/github-production-release-asset-123")));
        Equal(true, PortableDependencies.ApprovedToolUri(new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/466446150/4f51ebfc-9976-48d8-ac7f-505ef5061407")));
        Equal(false, PortableDependencies.ApprovedToolUri(new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/123/file")));
        if (args.Length == 1 && args[0] == "--amd-head")
        {
            using (var response = AmdPackage.OpenResponse("HEAD"))
            {
                Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
                Equal(AmdPackage.Bytes, response.ContentLength);
                Console.WriteLine("AMD HTTPS headers verified: {0} bytes.", response.ContentLength);
            }
            return 0;
        }
        if (args.Length == 3 && args[0] == "--verify-export")
        {
            DriverBackup.VerifyExport(args[1], args[2]);
            Console.WriteLine("Existing export verified.");
            return 0;
        }
        var go1 = DeviceRules.Profile("PCI\\VEN_1002&DEV_15BF&SUBSYS_381217AA&REV_04\\x");
        var goS = DeviceRules.Profile("PCI\\VEN_1002&DEV_15BF&SUBSYS_380C17AA&REV_04\\x");
        var go2 = DeviceRules.Profile("PCI\\VEN_1002&DEV_150E&SUBSYS_381C17AA&REV_C5\\x");
        Equal("Legion Go 1", go1.Name);
#if FINESSE_LOCAL
        Equal(false, LocalRelease.VerifyPublisher(typeof(Tests).Assembly.Location));
        foreach (var selected in DeviceProfile.Supported.Where(p => !DeviceProfile.IsNative(p.Name))) {
        string localFolder = System.IO.Path.Combine(DriverBackup.FinesseRoot(), Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(localFolder);
        try
        {
            string template = LocalRelease.Extract(localFolder, selected.Name);
            Equal(LocalRelease.HashFor(selected.Name), DriverBackup.Hash(template));
            var local = new InstallSession.Sequence();
            Equal(true, local.Accept(InstallSession.Step.Stage, new[] { "original", "candidate", template, LocalRelease.HashFor(selected.Name) }));
            var signedDigest = new string('A',64);
            local.BindSignedCatalog(signedDigest);
            Equal(false, local.Accept(InstallSession.Step.Activate, new[] { "id", "inf", LocalRelease.HashFor(selected.Name), "gpu", "old", "version" }));
            Equal(true, local.Accept(InstallSession.Step.Activate, new[] { "id", "inf", signedDigest, "gpu", "old", "version" }));
        }
        finally
        {
            System.IO.File.Delete(System.IO.Path.Combine(localFolder, "u0206916.cat"));
            System.IO.Directory.Delete(localFolder); }
        }
#endif
#if FINESSE_RELEASE
        string fixtureInf = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".inf");
        try
        {
            System.IO.File.WriteAllText(fixtureInf, "CatalogFile=" + System.IO.Path.GetFileNameWithoutExtension(fixtureInf) + ".cat");
            bool refused = false;
            try { ProductionCatalog.RequireRestorePublisher(fixtureInf); }
            catch (System.IO.InvalidDataException ex) { refused = ex.Message == Strings.Get("backupPublisher"); }
            Equal(true, refused);
            Equal(true, System.IO.File.Exists(fixtureInf));
        }
        finally { System.IO.File.Delete(fixtureInf); }
#endif
        Equal("AMD Radeon(TM) 780M", go1.GraphicsName);
#if FINESSE_GO1_ONLY
        Equal(1, DeviceProfile.Supported.Length);
        Equal("Go1", go1.Suffix);
        Equal(null, goS);
        Equal(null, go2);
#else
        Equal("Legion Go S (Z1 Extreme)", goS.Name);
        Equal("Legion Go 2 (Z2 Extreme)", go2.Name);
        const string z2Id = @"PCI\VEN_1002&DEV_1900&SUBSYS_380317AA&REV_B9\4&8490451&0&0041";
        var z2 = DeviceRules.Profile(z2Id);
        Equal(4, DeviceProfile.Supported.Length);
        Equal(DeviceProfile.NativeZ2, z2.Name);
        Equal("AMD Radeon 780M Graphics", z2.GraphicsName);
        Equal(z2, DeviceRules.Profile(z2Id.ToLowerInvariant()));
        Equal(null, DeviceRules.Profile(z2Id.Replace("REV_B9", "REV_C7")));
        Equal(null, DeviceRules.Profile(z2Id.Replace("3803", "381C")));
        Equal(null, DeviceRules.Profile(z2Id.Replace("1002", "1003")));
        Equal(false, AmdCandidate.Profiles.Contains(z2.Name));
        var nativeFiles = AmdCandidate.ExpectedFiles(z2.Name);
        var stockZ2 = AmdExtraction.Inventory();
        Equal(195, nativeFiles.Count);
        Equal(true, nativeFiles.All(entry => entry.Value == stockZ2[entry.Key]));
        var nativeSequence = new InstallSession.Sequence();
        string nativeDigest = stockZ2["u0206916.cat"];
        Equal(true, nativeSequence.Accept(InstallSession.Step.Stage, new[] { "stock", "candidate", "catalog", nativeDigest }));
        Equal(false, nativeSequence.Accept(InstallSession.Step.Activate, new[] { "id", "inf", new string('F',64), "gpu", "old", "version" }));
        Equal(true, nativeSequence.Accept(InstallSession.Step.Activate, new[] { "id", "inf", nativeDigest, "gpu", "old", "version" }));
        Console.WriteLine("PASS Finesse.NativeZ2.v1");
        Equal(go1.GraphicsName, goS.GraphicsName);
        Equal("AMD Radeon(TM) 890M Graphics", go2.GraphicsName);
        Equal(DeviceProfile.Supported[0].Device, DeviceProfile.Supported[1].Device);
        Equal(DeviceProfile.Supported[0].Revision, DeviceProfile.Supported[1].Revision);
        Equal(DeviceProfile.Supported[0].Family, DeviceProfile.Supported[1].Family);
        Equal(false, DeviceProfile.Supported[0].HardwareId == DeviceProfile.Supported[1].HardwareId);
#endif
        var prefs = AdapterPreferences.Defaults();
        Equal(12, prefs.Count);
        Equal("true", prefs["ShowRSOverlay"]);
        Equal("true", prefs["SystemTray"]);
        Equal("true", prefs["AllowWebContent"]);
        Equal("hide", prefs["LogoUrl"]);
        Equal(0, prefs["HotkeysDisabled"]);
        Equal("Alt,R", prefs["ToggleRsHotkey"]);
        Equal(1, prefs["DrvFrameGenEnabled"]);
        Equal("1", prefs[@"UMD\DXVA\ColorVibrance_ENABLE_DEF"]);
        Equal(false, prefs.ContainsKey(@"UMD\DrvFrameGenEnabled"));
        Equal(true,InstallSession.Allowed(0,InstallSession.Step.Modes,2));
        Equal(false,InstallSession.Allowed(InstallSession.Step.Stage,InstallSession.Step.Modes,2));
        Equal(false,InstallSession.Allowed(0,InstallSession.Step.ResetModes,3));
        foreach(var model in DeviceProfile.Supported)
        {
            string portrait="08-00-12-80-00-00-00-00-10-00-16-00-00-00-00-00";
            string landscape="12-80-08-00-00-00-00-00-16-00-10-00-00-00-00-00";
            if(model.Suffix=="Go1"){portrait+="-12-00-19-20-00-00-00-00";landscape+="-19-20-12-00-00-00-00-00";}
            Equal(portrait,BitConverter.ToString(HandheldModes.Encode(model,true)));
            Equal(landscape,BitConverter.ToString(HandheldModes.Encode(model,false)));
            var rateLabel=HandheldModes.RateLabel(model,new[]{new[]{1280,800,120},new[]{1280,800,60},new[]{1280,800,120},new[]{1600,900,90},new[]{1920,1200,1},new[]{2560,1600,144}});
            Equal(true,rateLabel.Contains("1280 x 800   60 / 120"+Environment.NewLine));
            Equal(true,rateLabel.Contains("1600 x 1000   Unavailable"));
            Equal(true,rateLabel.Contains("1920 x 1200   Unavailable"));
            Equal(model.Suffix=="Go1",rateLabel.Contains("2560 x 1600   144"));
            Equal(model.Suffix=="Go1"?2560:1920,HandheldModes.Widths(model).Last());
            var values=new System.Collections.Generic.Dictionary<string,byte[]>();
            Func<string,byte[]> getMode=k=>values.ContainsKey(k)?values[k]:null;
            Action<string,byte[]> setMode=(k,v)=>{if(v==null)values.Remove(k);else values[k]=v;};
            if(!DeviceProfile.IsNative(model.Name))
                values[HandheldModes.Table]=AmdProfilePolicies.ForProfile(Array.IndexOf(AmdCandidate.Profiles,model.Name))
                   .Single(x=>x.Contains(",DALNonStandardModesBCD5,")).Split(',').Skip(4).Select(x=>Convert.ToByte(x,16)).ToArray();
            var originalMode=getMode(HandheldModes.Table);
            HandheldModes.Update(model,HandheldModes.Operation.Apply,true,getMode,setMode);
            Equal(portrait,BitConverter.ToString(getMode(HandheldModes.Table)));
            HandheldModes.Update(model,HandheldModes.Operation.Apply,true,getMode,(k,v)=>{throw new Exception("Repeated mode write");});
            HandheldModes.Update(model,HandheldModes.Operation.Reset,false,getMode,setMode);
            Equal(true,Object.Equals(originalMode,null)?getMode(HandheldModes.Table)==null:originalMode.SequenceEqual(getMode(HandheldModes.Table)));
            Equal(true,getMode(HandheldModes.Backup)==null);
            bool failedMode=false;
            try{HandheldModes.Update(model,HandheldModes.Operation.Apply,false,getMode,(k,v)=>{if(k==HandheldModes.Table)throw new System.IO.IOException();setMode(k,v);});}
            catch(System.IO.IOException){failedMode=true;}
            Equal(true,failedMode);
            Equal(true,getMode(HandheldModes.Backup)==null);
            values[HandheldModes.Table]=new byte[]{99};
            bool customRejected=false;
            try{HandheldModes.Update(model,HandheldModes.Operation.Apply,true,getMode,setMode);}catch(System.IO.IOException){customRejected=true;}
            Equal(true,customRejected);
            Equal(1,values.Count);
            foreach (bool vertical in new[] { true, false })
            {
                values.Clear();
                setMode(HandheldModes.Table,originalMode);
                Func<HandheldModes.Operation,string> runMode = op => HandheldModes.Update(model,op,vertical,getMode,setMode);
                Equal("NotSelected",runMode(HandheldModes.Operation.Resume));
                Equal("Applied",runMode(HandheldModes.Operation.Apply));
                var savedMode=getMode(HandheldModes.Backup);
                var choice=getMode(HandheldModes.Selection);
                setMode(HandheldModes.Selection,null);
                Equal("Remembered",runMode(HandheldModes.Operation.Remember));
                Equal(true,choice.SequenceEqual(getMode(HandheldModes.Selection)));
                // Upgrade overwrites the table. Rollback can also recreate the adapter key.
                foreach (bool recreated in new[] {false,true})
                {
                    Equal("Remembered",runMode(HandheldModes.Operation.Remember));
                    setMode(HandheldModes.Table,originalMode);
                    if(recreated) setMode(HandheldModes.Backup,null);
                    Equal("Pending",runMode(HandheldModes.Operation.Inspect));
                    Equal("Applied",HandheldModes.Update(model,HandheldModes.Operation.Resume,!vertical,getMode,setMode));
                    Equal(true,HandheldModes.Encode(model,vertical).SequenceEqual(getMode(HandheldModes.Table)));
                    Equal(true,savedMode.SequenceEqual(getMode(HandheldModes.Backup)));
                    Equal("Current",runMode(HandheldModes.Operation.Resume));
                }
                setMode(HandheldModes.Table,new byte[]{99});
                Equal("Custom",runMode(HandheldModes.Operation.Resume));
                Equal("Custom",runMode(HandheldModes.Operation.Remember));
                Equal("63",BitConverter.ToString(getMode(HandheldModes.Table)));
                setMode(HandheldModes.Table,originalMode);
                setMode(HandheldModes.Selection,new byte[]{2,0});
                bool invalid=false;
                try { runMode(HandheldModes.Operation.Resume); } catch(System.IO.InvalidDataException) { invalid=true; }
                Equal(true,invalid);
                setMode(HandheldModes.Selection,choice);
                Equal("Restored",runMode(HandheldModes.Operation.Reset));
                Equal(true,getMode(HandheldModes.Selection)==null && getMode(HandheldModes.Backup)==null);
                Equal("NotSelected",runMode(HandheldModes.Operation.Resume));
                setMode(HandheldModes.Backup,savedMode);
                Equal("NotSelected",runMode(HandheldModes.Operation.Remember));
                setMode(HandheldModes.Backup,null);
                bool denied=false;
                try { HandheldModes.Update(model,HandheldModes.Operation.Apply,vertical,getMode,(k,v)=>{
                    if(k==HandheldModes.Selection) throw new UnauthorizedAccessException();
                    setMode(k,v);
                }); } catch(UnauthorizedAccessException) { denied=true; }
                Equal(true,denied);
                Equal(true,getMode(HandheldModes.Backup)==null && getMode(HandheldModes.Selection)==null);
                Equal(true,originalMode==null?getMode(HandheldModes.Table)==null:originalMode.SequenceEqual(getMode(HandheldModes.Table)));
            }
            Equal(true,InstallSession.Allowed(0,InstallSession.Step.ResumeModes,2));
            Equal(false,InstallSession.Allowed(InstallSession.Step.Stage,InstallSession.Step.ResumeModes,2));
            Console.WriteLine("PASS display persistence "+model.Name);
            Console.WriteLine("PASS display modes "+model.Name);
        }
        Equal(false, InstallSession.Allowed(0, (InstallSession.Step)10, 2));
        Equal(true, typeof(PreviewForm).GetMethod("ConfirmRecordingRate", BindingFlags.NonPublic | BindingFlags.Instance) == null);
        Equal(true, typeof(PreviewForm).GetMethod("RecordingDefaultsAsync", BindingFlags.NonPublic | BindingFlags.Instance) == null);
        foreach (int status in new[] {0,-101,-102,-103}) Equal(true,PreviewForm.SetupResult(status));
        foreach (int status in new[] {-104,13,1618,3010,GoMetrics.Failed}) Equal(false,PreviewForm.SetupResult(status));
        var dvr = new System.Collections.Generic.Dictionary<string,object>();
        Func<string,object> readDvr = k => dvr.ContainsKey(k) ? dvr[k] : null;
        Action<string,object> writeDvr = (k,v) => { if (v == null) dvr.Remove(k); else dvr[k] = v; };
        bool dvrRejected = false;
        try { GoRecording.ApplyDefaults(readDvr, writeDvr, () => 87); }
        catch (System.IO.IOException) { dvrRejected = true; }
        Equal(true, dvrRejected);
        Equal(0, dvr.Count);
        GoRecording.ApplyDefaults(readDvr, writeDvr, () => 0);
        Equal(4, dvr.Count);
        Equal("InGame",readDvr("FileCustomResolution"));
        Equal("AV1", readDvr("FileEncoderType"));
        Equal("InGame", readDvr("FileLowApuResolution"));
        Equal(0, readDvr("UsePrivatePrimaryForDWM"));
        dvr["OverrideEncodeFps"] = 144;
        dvr["FileCustomFrameRate"] = 60;
        dvr["FileCustomResolution"] = "1440";
        dvr["DesktopRecordingEnabled"] = 1;
        dvr["FileEncoderType"] = "AVC";
        dvr["FileLowApuResolution"] = "720";
        GoRecording.ApplyDefaults(readDvr, (k,v) => { throw new Exception("Existing preference changed"); }, () => 0);
        Equal(144,readDvr("OverrideEncodeFps"));
        Equal("1440",readDvr("FileCustomResolution"));
        Equal(1,readDvr("DesktopRecordingEnabled"));
        dvr.Remove("OverrideEncodeFps");
        dvr.Remove("FileCustomFrameRate");
        Console.WriteLine("PASS automatic recording defaults without selector");
        GoRecording.ApplyRate(0, null, null, null);
        foreach (var name in new[] { "Low", "Medium", "High", "Custom" })
        {
            string k = name == "Custom" ? "FileCustomFrameRate" : "File"+name+"ApuFrameRate";
            foreach (int fps in new[] {30,60}) {
                GoRecording.ApplyRate(fps, () => name, readDvr, writeDvr);
                Equal(fps, readDvr(k));
                GoRecording.ApplyRate(fps, () => name, readDvr, (x,y) => { throw new Exception("repeat write"); });
            }
            dvr.Remove(k);
        }
        foreach (int bad in new[] {-1,90,120,144}) {
            bool rejectedRate = false;
            try { GoRecording.ApplyRate(bad, () => "Low", readDvr, writeDvr); }
            catch (ArgumentOutOfRangeException) { rejectedRate = true; }
            Equal(true,rejectedRate);
        }
        foreach (var prior in new object[] { null, 30 }) {
            writeDvr("FileCustomFrameRate",prior);
            int reads = 0;
            bool switched = false;
            try { GoRecording.ApplyRate(60, () => ++reads == 1 ? "Custom" : "High", readDvr, writeDvr); }
            catch (System.IO.IOException) { switched = true; }
            Equal(true,switched);
            Equal(prior,readDvr("FileCustomFrameRate"));
        }
        Equal("AVC",readDvr("FileEncoderType"));
        Equal("720",readDvr("FileLowApuResolution"));
        dvr["FileCustomResolution"]="2160";
        dvr["UsePrivatePrimaryForDWM"]=1;
        bool failedWide = false;
        try { GoRecording.ApplyRate(60, () => "Custom", readDvr, (k,v) => {
            if(k=="FileCustomFrameRate") throw new System.IO.IOException("test");
            writeDvr(k,v);
        },true); } catch (System.IO.IOException) { failedWide=true; }
        Equal(true,failedWide);
        Equal("2160",readDvr("FileCustomResolution"));
        Equal(1,readDvr("UsePrivatePrimaryForDWM"));
        Console.WriteLine("PASS Finesse.RecordingRate");
        Console.WriteLine("PASS Finesse.GoRecording.v1");
        Equal(true, InstallSession.Allowed(0, InstallSession.Step.Preferences, 2));
        Equal(false, InstallSession.Allowed(InstallSession.Step.Stage, InstallSession.Step.Preferences, 2));
        var simulated = new System.Collections.Generic.Dictionary<string,object> { {"ShowRSOverlay","false"} };
        Func<string,object> readPref = k => simulated.ContainsKey(k) ? simulated[k] : null;
        Action<string,object> putPref = (k,v) => { if (v == null) simulated.Remove(k); else simulated[k] = v; };
        try { AdapterPreferences.Update(readPref, putPref, () => { throw new System.IO.IOException(); }); }
        catch (System.IO.IOException) { }
        Equal(1, simulated.Count);
        Equal("false", simulated["ShowRSOverlay"]);
        AdapterPreferences.Update(readPref, putPref, () => {});
        Equal(true, prefs.All(item => Object.Equals(item.Value, simulated[item.Key])));
        AdapterPreferences.Update(readPref, (k,v) => { throw new Exception("repeated write"); }, () => {});
        Console.WriteLine("PASS Finesse.AdapterPreferences.v1");
        for (int i = 0; i < AmdCandidate.Profiles.Length; i++)
        {
            var policy = AmdProfilePolicies.ForProfile(i);
            foreach (string expected in new[] { "dvr_ui_component_na,%REG_SZ%,false",
                "cpumetrics_ui_component_NA,%REG_SZ%,false", "AdvancedMetrics_NA,%REG_SZ%,false",
                "InitDelay,%REG_DWORD%,0x0000000A", "ShowRSOverlay,%REG_SZ%,true" })
                Equal(1, policy.Count(row => row == "HKR,," + expected));
            Equal(1, policy.Count(row => row.StartsWith("HKR,,InitDelay,", StringComparison.OrdinalIgnoreCase)));
            foreach (var row in AmdProfilePolicies.Software)
            {
                string prefix = row.Substring(0, row.IndexOf('%'));
                Equal(1, policy.Count(v => v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
                Equal(true, policy.Contains(row));
            }
            var profileName = AmdCandidate.Profiles[i];
            Equal(true, AmdCandidate.IsPreviousProfile(profileName, new[] {
                "A9568126CD667B2621FF65474C0F8C0457FE34D01D7428D20849C82C8B04CDAD",
                "8A1B5C7C964E3ECBBEF969F88E8C92029700D2F4162E6CB4ACE7DB93775365AB",
                "928A56A21A1ECCBEEDFDF0848675DFBA7584C6033D484BC287B5924A295B9720" }[i]));
            Equal(false, AmdCandidate.IsPreviousProfile(profileName, AmdCandidate.ExpectedFiles(profileName)["u0206916.inf"]));
            Equal(true, AmdCandidate.IsPreviousProfile(profileName, new[] {
                "B07D5032DEDD90D1ACCDCC6791836061A0A66F0CF33BDBF98988863D05EEB7DD",
                "5F0E693B719625188B92DBFF1EC77240F49C0D006ACC083FA9E7D1D57CD50459",
                "9E93B397ABFC27FE13F03042D25B4C1B5A1C6FFAA1C3FE9B405B5D2D2E45AF6F" }[i]));
        }
        Equal(null, DeviceRules.Profile("PCI\\VEN_1002&DEV_150E&SUBSYS_381C17AA&REV_C4\\x"));
        Equal(null, DeviceRules.Profile("PCI\\VEN_1002&DEV_15BF&SUBSYS_00000000&REV_04\\x"));
        Equal(false, DeviceRules.WindowsSupported(1, 19045));
        Equal(true, DeviceRules.WindowsSupported(1, 22000));
        Equal(false, DeviceRules.WindowsSupported(3, 26100));
        Equal(true, DeviceRules.DriverMatches("32.0.32031.5009"));
        Equal(false, DeviceRules.DriverMatches("32.0.32029.2011"));
        Equal(true, AmdPackage.ApprovedDownload(new Uri("https://download.amd.com/drivers/" + AmdPackage.FileName)));
        Equal(false, AmdPackage.ApprovedDownload(new Uri("https://download.amd.com.example.net/drivers/" + AmdPackage.FileName)));
        Equal(false, AmdPackage.ApprovedDownload(new Uri("http://drivers.amd.com/drivers/" + AmdPackage.FileName)));
        Equal(false, AmdPackage.ApprovedDownload(new Uri("https://drivers.amd.com/drivers/" + AmdPackage.FileName + "?redirect=1")));
        using (var sample = new System.IO.MemoryStream(new byte[] { 97, 98, 99 }))
        {
            long progress = 0;
            AmdPackage.VerifyStream(sample, 3, "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", value => progress = value);
            Equal(3L, progress);
            sample.Position = 0;
            bool rejected = false;
            try { AmdPackage.VerifyStream(sample, 3, AmdPackage.Sha256, value => { }); }
            catch (System.IO.InvalidDataException) { rejected = true; }
            Equal(true, rejected);
        }
        var us = CultureInfo.GetCultureInfo("en-US");
        Equal("100 MB / 1.79 GB", PreviewForm.FormatTransfer(100000000, AmdPackage.Bytes, us));
        Equal("3:48", PreviewForm.FormatEta(100, 200, 228, us));
        Equal(null, PreviewForm.FormatEta(10, 100, 0.5, us));
        Equal("0:00", PreviewForm.FormatEta(100, 100, 3, us));
        Equal(BackupStatus.Eligible, DeviceRules.Backup(0, "amdwddmg", "oem8.inf"));
        Equal(BackupStatus.BasicDisplay, DeviceRules.Backup(0, "BasicDisplay", "basicdisplay.inf"));
        Equal(BackupStatus.Unhealthy, DeviceRules.Backup(43, "amdwddmg", "oem8.inf"));
        Equal(BackupStatus.Unverified, DeviceRules.Backup(null, "amdwddmg", "oem8.inf"));
        Equal(BackupStatus.Unverified, DeviceRules.Backup(0, "amdwddmg", null));
        Equal("es", Strings.Language("es-MX"));
        Equal("en", Strings.Language("ja-JP"));
        // Keep the same outer message loop as Finesse. Standalone DoEvents calls
        // can uninstall the UI synchronization context between async steps.
        using (var loop = new ApplicationContext())
        {
            EventHandler start = null;
            start = (sender, argsIgnored) => {
                Application.Idle -= start;
                try { CheckLanguages(); }
                finally { loop.ExitThread(); }
            };
            Application.Idle += start;
            Application.Run(loop);
        }
        return CheckLive(args);
    }

    private static void CheckLanguages()
    {
        var rows = (string[][])typeof(Strings).GetField("Messages", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        foreach (var group in rows.GroupBy(row => row[0]))
            if (group.Count() != 1) throw new Exception("Duplicate message key: " + group.Key);
        Console.WriteLine("PASS unique message keys");
        foreach (string culture in new[] { "en-US", "ko-KR", "ru-RU", "fr-FR", "de-DE", "it-IT", "es-MX" })
        {
            Console.WriteLine("Checking preview layout and workflow for " + culture);
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(culture);
            System.Threading.Thread.CurrentThread.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture;
            Equal(8, Strings.Get("steps").Split('|').Length);
            Equal(true, Strings.Get("choice").Length > 0);
            Equal(true, Strings.Get("backupPublisher").Length > 0);
            Equal(true, String.Format(Strings.Get("code"), 43).Contains("43"));
            Equal(true, String.Format(Strings.Get("componentsExplain"), "OpenCL").Contains("OpenCL"));
            Equal(true, String.Format(Strings.Get("componentsActive"), "Vulkan").Contains("Vulkan"));
            var activationText = String.Format(Strings.Get("activateDetails"), "26.11.2", "old.inf", "26.12.1", "new.inf");
            foreach (var detail in new[] { "26.11.2", "old.inf", "26.12.1", "new.inf" })
                Equal(true, activationText.Contains(detail));
            foreach (var key in new[] { "checkMedia", "checkCurrent", "driverPresent", "continueSetup", "olderProfile", "driverChange", "appsPresent", "repairNeeded", "repairReason", "mediaFailed", "currentFailed", "prepareRecovery", "downloadRecovery", "prepareFiles", "recoveryFailed", "blockedBy", "installedVersion", "reviewReplacement", "conflictHelp", "verifyRecovery", "waitMsi", "registrationChanged", "reviewAgain", "softwareFailed", "msiBusy", "msiFatal", "softwareStopped", "checkStage", "activeAlready", "stageHint", "activeOK", "afterBootOK", "applyUpdate", "offerSoftware", "activationCancel", "activationFail", "receiptError", "noMedia", "savedApps", "alreadyMatches", "restoreWarning", "restoreAppsWarning", "driverOnlyBackup", "checkHealth", "restoreWorking", "restoreWait", "restartRestore", "resumeRestore", "savingRecovery", "restoreChecking", "verifyVersion", "restoreOK", "restoreFailed", "restoreCancelled", "restoreStopped", "restoreApps", "windowFailed", "restoredApps", "windowOK", "windowCheck", "partialRestore", "settingsPartial", "gameSkipped", "recoveryPath" })
            {
                var message = Strings.Get(key);
                Equal(true, !String.IsNullOrWhiteSpace(message));
                Equal(true, String.Format(message, "26.12.1", 4).Length > 0);
            }
            Equal(true, String.Format(Strings.Get("driverChange"), "old.inf", "new.inf").Contains("new.inf"));
            Equal(true, String.Format(Strings.Get("restoreAppsWarning"), "AMD Settings", 4).Contains("4"));
            Equal(true, Strings.Get("downloadRecovery").Contains("26.11.2"));
            CheckActionLayout();
        }
    }

    private static int CheckLive(string[] args)
    {
        if (Array.IndexOf(args, "--live") >= 0)
        {
            var live = DeviceProbe.Read();
            Console.WriteLine("Windows supported: {0}; candidates: {1}; device: {2}; driver: {3}; code: {4}; Adrenalin verified: {5}; frontend version: {6}; backup eligibility: {7}; published INF: {8}",
                live.WindowsSupported, live.Matches, live.Profile, live.Driver, live.ProblemCode,
                live.AdrenalinVerified, live.AdrenalinFileVersion, live.Backup, live.PublishedInf);
            var backups = BackupReceipt.List(System.IO.Path.Combine(DriverBackup.FinesseRoot(), "Backups"), live.InstanceId);
            if (backups.Length > 0)
            {
                backups[0].Verify();
                CheckBackupSelector(backups);
                Console.WriteLine("Live restore selector verified: {0}", backups[0]);
            }
#if FINESSE_INTERNAL
            for (int component = 0; component < DeviceProbe.Products.Length; component++)
                Console.WriteLine("{0}: {1}, exact match: {2}", AdrenalinPreview.ComponentNames[component],
                    DeviceProbe.MsiVersion(DeviceProbe.Products[component]), DeviceProbe.HasComponent(component));
            Console.WriteLine("Adrenalin restart pending: {0}; Settings resume needed: {1}; install selection: {2}",
                AdrenalinPreview.RestartPending(), AdrenalinRollback.UpgradeNeedsResume(), DeviceRules.Needed(live));
            Console.WriteLine("26.11.2 recovery installers verified: " + AdrenalinRollback.UpgradeMediaAvailable());
            var staged = ActivationPreview.Find(live);
            if (live.Matches == 1)
                foreach (var child in DeviceProbe.GraphicsChildren(live.InstanceId))
                    Console.WriteLine("{0} active INF: {1}, version: {2}, healthy: {3}", child.Name, child.Inf, child.Version, child.Healthy);
            if (staged != null)
            {
                DriverRestore.SelectStagedDriver(live.InstanceId, DeviceRules.Target, staged.StoreInf);
                Console.WriteLine("Verified exact staged activation candidate: {0}", staged.PublishedInf);
                Console.WriteLine("Unused Finesse packages eligible for cleanup: {0}",
                    String.Join(",", DriverStoreCleanup.Inspect(live, staged).Select(item => item.Approval)));
            }
#endif
        }
        Console.WriteLine("Preview checks passed.");
        return 0;
    }

    private static void CheckBackupSelector(BackupReceipt[] backups)
    {
        using (var form = new PreviewForm(refreshOnShow: false) { Opacity = 0, ShowInTaskbar = false })
        {
            form.SetBounds(-10000, -10000, 900, 680);
            form.Show();
            var field = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(PreviewForm).GetMethod("SetChoice", field).Invoke(form, new object[] { true });
            typeof(PreviewForm).GetMethod("DisplayBackups", field).Invoke(form, new object[] { backups });
            var list = (ComboBox)typeof(PreviewForm).GetField("backupList", field).GetValue(form);
            var description = (Label)typeof(PreviewForm).GetField("choiceDescription", field).GetValue(form);
            Equal(true, list.Visible);
            Equal(true, list.Width > 100 && list.Height >= list.Font.Height);
            Equal(backups.Length, list.Items.Count);
            Equal(backups[0], list.SelectedItem);
            Equal(true, description.Text.Contains(backups[0].ToString()));
            var installSteps = (Label[])typeof(PreviewForm).GetField("steps", field).GetValue(form);
            var recoverySteps = (Label[])typeof(PreviewForm).GetField("restoreSteps", field).GetValue(form);
            Equal(0, installSteps.Count(step => step.Parent != null && step.Visible));
#if FINESSE_INTERNAL
            Equal(4, recoverySteps.Count(step => step.Visible));
#else
            Equal(2, recoverySteps.Count(step => step.Visible));
#endif
            var check = (Button)typeof(PreviewForm).GetField("checkBackup", field).GetValue(form);
            Equal(true, check.Visible && check.Enabled);
            typeof(PreviewForm).GetMethod("SetChoice", field).Invoke(form, new object[] { false });
            Equal(false, list.Visible);
            Equal(0, recoverySteps.Count(step => step.Visible));
        }
    }

#if FINESSE_INTERNAL
    private static void CheckRestoreStaging()
    {
        Equal("oem17.inf", DriverRestore.EnsureStaged(() => "oem17.inf", () => { throw new Exception("Unexpected staging."); }));
        string published = null;
        Equal("oem81.inf", DriverRestore.EnsureStaged(() => published, () =>
        {
            published = "oem81.inf";
            return 0;
        }));
        bool rejected = false;
        try { DriverRestore.EnsureStaged(() => null, () => 0); }
        catch (System.IO.InvalidDataException) { rejected = true; }
        Equal(true, rejected);

        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Finesse-RestoreFixture-" + Guid.NewGuid().ToString("N"));
        string folder = System.IO.Path.Combine(root, "Backup");
        string inf = System.IO.Path.Combine(folder, "display.inf");
        string catalog = System.IO.Path.Combine(folder, "display.cat");
        string receipt = System.IO.Path.Combine(folder, BackupReceipt.ReceiptName);
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            System.IO.File.WriteAllText(inf, "[Version]\r\nCatalogFile=display.cat\r\n");
#if FINESSE_LOCAL
            System.IO.File.WriteAllBytes(catalog, CatalogSigning.SignContent(LocalRelease.Template("Legion Go 1"), () => {}));
#else
            System.IO.File.WriteAllText(catalog, "Catalog fixture");
#endif
            BackupReceipt.Save(folder, new DeviceSnapshot { InstanceId = "restore-fixture", PublishedInf = "oem17.inf",
                Driver = DeviceRules.Target }, new System.Collections.Generic.Dictionary<string, string> {
                    { "display.inf", DriverBackup.Hash(inf) }, { "display.cat", DriverBackup.Hash(catalog) }
                });
            var reviewed = BackupReceipt.List(root, "restore-fixture").Single();
            Equal(inf, reviewed.VerifyRestorePackage());
            System.IO.File.AppendAllText(receipt, Environment.NewLine);
            rejected = false;
            try { reviewed.VerifyRestorePackage(); }
            catch (System.IO.InvalidDataException) { rejected = true; }
            Equal(true, rejected);
        }
        finally
        {
            foreach (string file in new[] { inf, catalog, receipt, receipt + ".partial" }) System.IO.File.Delete(file);
            System.IO.Directory.Delete(folder);
            System.IO.Directory.Delete(root);
        }
    }

    private static void CheckRestoreProgress()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Finesse-Progress-" + Guid.NewGuid().ToString("N"));
        try
        {
            Equal(null, RestoreProgress.Read(path));
            RestoreProgress.Write(path, "Verifying the backup");
            Equal("Verifying the backup", RestoreProgress.Read(path));
            RestoreProgress.Write(path, "Installing AMD DVR");
            Equal("Installing AMD DVR", RestoreProgress.Read(path));
        }
        finally
        {
            System.IO.File.Delete(path);
            System.IO.File.Delete(path + ".partial");
        }

        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var create = typeof(PreviewForm).GetMethod("ActionButton", flags);
        using (var actions = new FlowLayoutPanel { Width = 1100, WrapContents = false })
        {
            var buttons = new[] { Strings.Get("restoreAll"), Strings.Get("restoreChosen"), "Back to summary" }
                .Select(text => (Button)create.Invoke(null, new object[] { text, false })).ToArray();
            actions.Controls.AddRange(buttons);
            typeof(PreviewForm).GetMethod("FitActions", flags).Invoke(null, new object[] { actions, buttons });
            actions.PerformLayout();
            Equal(buttons[0].Top, buttons[1].Top);
            Equal(buttons[0].Top, buttons[2].Top);
            Equal(buttons[0].Margin, buttons[2].Margin);
        }
    }

    private static void CheckRollbackProfiles()
    {
        var backup = new System.Xml.Linq.XElement("AdrenalinBackup");
        foreach (var name in new[] { "cmdb.blb", "gallery.blb", "GExDb.blb", "gmdb.blb" })
            backup.Add(new System.Xml.Linq.XElement("Profile", new System.Xml.Linq.XAttribute("name", name),
                new System.Xml.Linq.XAttribute("sha256", new string('A', 64))));
        var live = new System.Xml.Linq.XElement(backup);
        Equal(false, AdrenalinRollback.OfferCurrentProfiles(backup, live));
        live.Elements().Last().SetAttributeValue("sha256", new string('B', 64));
        Equal(true, AdrenalinRollback.OfferCurrentProfiles(backup, live));
        Equal(false, AdrenalinRollback.SameGameDatabase(@" ""has_upscaling_profile"": ""TRUE""", @" ""has_upscaling_profile"": ""FALSE"""));
        Equal(false, AdrenalinRollback.SameGameDatabase(@" ""userprofiletype"": 4", @" ""userprofiletype"": -1"));
        live.Elements().First().Remove();
        Equal(false, AdrenalinRollback.OfferCurrentProfiles(backup, live));
        live.Add(new System.Xml.Linq.XElement(live.Elements().Last()));
        Equal(false, AdrenalinRollback.OfferCurrentProfiles(backup, live));
        Console.WriteLine("PASS Finesse.RollbackProfiles.v1");
    }

    private static void CheckSoftwareRollback()
    {
        Equal(true, InstallSession.Allowed(0, InstallSession.Step.Stage, 4));
        Equal(true, InstallSession.Allowed(0, InstallSession.Step.Activate, 6));
        Equal(true, InstallSession.Allowed(InstallSession.Step.Activate, InstallSession.Step.Software, 3));
        Equal(false, InstallSession.Allowed(InstallSession.Step.Stage, InstallSession.Step.Software, 2));
        Equal(false, InstallSession.Allowed(InstallSession.Step.Stage, InstallSession.Step.Stage, 4));
        Equal(false, InstallSession.Allowed(InstallSession.Step.Components, InstallSession.Step.Activate, 6));
        Equal(false, InstallSession.Allowed(0, (InstallSession.Step)99, 2));
        Equal(false, InstallSession.Allowed(0, InstallSession.Step.Software, 4));
        var sequence = new InstallSession.Sequence();
        var cached = new InstallSession.Sequence();
        Equal(true, cached.Accept(InstallSession.Step.Backup, new[] { "oem43.inf", "folder" }));
        Equal(false, cached.Accept(InstallSession.Step.Components, new[] { "inf", "hash", "child" }));
        Equal(false, cached.Accept(InstallSession.Step.Activate, new[] { "id", "inf", "hash", "gpu", "other", "version" }));
        Equal(true, cached.Accept(InstallSession.Step.Activate, new[] { "id", "inf", "hash", "gpu", "OEM43.INF", "version" }));
        Equal(false, cached.Accept(InstallSession.Step.Activate, new[] { "id", "inf", "hash", "gpu", "oem43.inf", "version" }));
        Equal(true, cached.Accept(InstallSession.Step.Components, new[] { "inf", "hash", "child" }));
        Equal(true, cached.Accept(InstallSession.Step.Software, new[] { "inf", "gpu", "recovery" }));
        Equal(true, sequence.Accept(InstallSession.Step.Backup, new[] { "old", "folder" }));
        Equal(false, sequence.Accept(InstallSession.Step.Software, new[] { "inf", "gpu" }));
        Equal(true, sequence.Accept(InstallSession.Step.Stage, new[] { "source", "driver", "file", "hash" }));
        Equal(false, sequence.Accept(InstallSession.Step.Activate, new[] { "id", "inf", "other", "gpu", "old", "version" }));
        Equal(true, sequence.Accept(InstallSession.Step.Activate, new[] { "id", "inf", "hash", "gpu", "old", "version" }));
        Equal(false, sequence.Accept(InstallSession.Step.Components, new[] { "inf", "other", "child" }));
        Equal(true, sequence.Accept(InstallSession.Step.Components, new[] { "inf", "hash", "child" }));
        Equal(false, sequence.Accept(InstallSession.Step.Software, new[] { "inf", "other" }));
        Equal(false, sequence.Accept(InstallSession.Step.Software, new[] { "other", "gpu" }));
        Equal(true, sequence.Accept(InstallSession.Step.Software, new[] { "inf", "gpu" }));
        Equal(false, sequence.Accept(InstallSession.Step.Software, new[] { "inf", "gpu" }));
        const string db = "{\r\n  \"lst_dtc_tsmp_high\": 55,\r\n  \"lst_dtc_tsmp_low\": -77,\r\n  \"userprofiletype\": 5\r\n}";
        const string firstGame = "        {\n            \"exe_path\": \"a.exe\",\n            \"title\": \"A\"\n        }";
        string otherGame = firstGame.Replace("a.exe","b.exe").Replace("\"A\"","\"B\"");
        string thirdGame = firstGame.Replace("a.exe","c.exe").Replace("\"A\"","\"C\"");
        Func<string[],string> database = rows => "{\n    \"games\": [\n" + String.Join(",\n", rows) + "\n    ]\n}";
        string fullSet = database(new[] {firstGame,otherGame,thirdGame});
        string keptSet = database(new[] {firstGame,thirdGame});
        string reviewed = "B" + Environment.NewLine + "b.exe";
        Equal(reviewed, AdrenalinRollback.SingleOmission(fullSet, keptSet, path => path == "b.exe"));
        Equal(reviewed, AdrenalinRollback.SingleOmission(fullSet.Replace("\n","\r\n"), keptSet.Replace("\n","\r\n"), path => true));
        Equal(true, AdrenalinRollback.SingleOmission(fullSet, database(new[] {otherGame,thirdGame}), path => true) != null);
        Equal(true, AdrenalinRollback.SingleOmission(fullSet, database(new[] {firstGame,otherGame}), path => true) != null);
        foreach (string invalid in new[] { fullSet, "{}", "{", keptSet.Replace("\"A\"","\"X\""),
            database(new[] {thirdGame,firstGame}), database(new[] {thirdGame}), database(new string[0]) })
            Equal(true, AdrenalinRollback.SingleOmission(fullSet, invalid, path => true) == null);
        Equal(true, AdrenalinRollback.SingleOmission(fullSet, keptSet, path => false) == null);
        Equal(true, AdrenalinRollback.SingleOmission(fullSet.Replace("b.exe","a.exe"), keptSet, path => true) == null);
        Equal(false, AdrenalinRollback.MissingLocalGame(@"\\server\share\missing.exe"));
        Equal(false, AdrenalinRollback.MissingLocalGame(System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe")));
        Equal(false, AdrenalinRollback.MissingLocalGame(System.IO.Path.Combine(Environment.SystemDirectory, @"..\missing.exe")));
        Equal(true, AdrenalinRollback.SameGameDatabase(db, db.Replace("55", "66").Replace("-77", "88")));
        Equal(false, AdrenalinRollback.SameGameDatabase(db, db.Replace("type\": 5", "type\": 2")));
        Equal(false, AdrenalinRollback.SameGameDatabase(db, db.Replace("high", "low")));
        string weekly = db.Replace("lst_dtc_tsmp_high", "week_played_mins");
        Equal(true, AdrenalinRollback.SameGameDatabase(weekly, weekly.Replace("55", "0")));
        Equal(false, AdrenalinRollback.SameGameDatabase(weekly, weekly.Replace("55", "0").Replace("type\": 5", "type\": 2")));
        Equal(false, AdrenalinRollback.SameGameDatabase(weekly, db));
        Equal(false, AdrenalinRollback.SameGameDatabase(weekly, weekly.Replace("55", "false")));
        string withVrs = db.Insert(3, "            \"UniversalVRSMode\": -1,\r\n");
        Equal(db, AdrenalinRollback.UpgradeComparisonSource(withVrs, db));
        Equal(withVrs, AdrenalinRollback.UpgradeComparisonSource(withVrs, withVrs));
        Equal(false, AdrenalinRollback.SameGameDatabase(withVrs, db));
        foreach (string mode in new[] { "0", "1", "-2" })
            Equal(false, AdrenalinRollback.SameGameDatabase(
                AdrenalinRollback.UpgradeComparisonSource(withVrs.Replace("-1", mode), db), db));
        Equal(false, AdrenalinRollback.SameGameDatabase(AdrenalinRollback.UpgradeComparisonSource(withVrs, db),
            db.Replace("type\": 5", "type\": 2")));
        string changed = db.Replace("type\": 5", "type\": 2");
        Equal(true, AdrenalinRollback.KnownGameDrift(db, changed.Replace("-77", "33")));
        Equal(false, AdrenalinRollback.KnownGameDrift(changed, db));
        Equal(false, AdrenalinRollback.KnownGameDrift(db, changed.Replace("high", "low")));
        Equal(false, AdrenalinRollback.KnownGameDrift(db, changed + " "));
        Equal(false, AdrenalinRollback.KnownGameDrift(db, db.Replace("55", "45")));
        const string flags = "{\n \"has_upscaling_profile\": \"FALSE\",\n \"has_framegen_profile\": \"FALSE\"\n}";
        Equal(true, AdrenalinRollback.KnownGameDrift(flags, flags.Replace("FALSE", "TRUE")));
        Equal(false, AdrenalinRollback.KnownGameDrift(flags.Replace("FALSE", "TRUE"), flags));
        int launches = 0, retries = 0;
        AdrenalinRollback.RequireUpgradeWindow(true);
        bool windowWarning = false;
        try {
            AdrenalinRollback.RequireUpgradeWindow(AdrenalinRollback.CheckLaunch(
                () => false, () => { throw new Exception("Unexpected comparison"); },
                () => { throw new Exception("Unexpected prompt"); },
                () => { throw new Exception("Unexpected write"); }));
        } catch (AdrenalinRollback.DashboardTimeoutException ex) {
            windowWarning = ex.Message.Contains(Strings.Get("windowFailed")) &&
                ex.Message.Contains(Strings.Get("windowCheck")) && !ex.Message.Contains(Strings.Get("profileChanged"));
        }
        Equal(true, windowWarning);
        Equal(true, AdrenalinRollback.CheckLaunch(() => ++launches > 0, () => launches == 2, () => true, () => retries++));
        Equal(2, launches);
        Equal(1, retries);
        foreach (bool consent in new[] { false, true })
        {
            retries = 0;
            bool failed = false;
            try { AdrenalinRollback.CheckLaunch(() => true, () => false, () => consent, () => retries++); }
            catch (System.IO.InvalidDataException) { failed = true; }
            Equal(true, failed);
            Equal(consent ? 1 : 0, retries);
        }
        Equal(-1, AdrenalinRollback.Replacement(0, new string[0], value => null));
        Equal(0, AdrenalinRollback.Replacement(0, new[] { DeviceProbe.Products[0] }, value => DeviceProbe.Versions[0]));
        Equal(1, AdrenalinRollback.Replacement(1, new[] { AdrenalinPreview.PreviousDvr }, value => "26.20.26320.1325"));
        bool blocked = false;
        try { AdrenalinRollback.Replacement(0, new[] { DeviceProbe.Products[0] }, value => "2030.1.1.1"); }
        catch (InvalidOperationException) { blocked = true; }
        Equal(true, blocked);
    }

    private static void CheckActivationOrder()
    {
        var plan = new ActivationPreview { Instance = "fixture", PublishedInf = "oem10.inf", CatalogHash = "hash" };
        var device = new DeviceSnapshot { InvalidComponents = new[] { "AMDWIN" } };
        Func<string, int, System.Xml.Linq.XElement> make = (utc, code) => new System.Xml.Linq.XElement("FinesseActivation",
            new System.Xml.Linq.XAttribute("instance", "fixture"),
            new System.Xml.Linq.XAttribute("expectedInf", "OEM10.INF"),
            new System.Xml.Linq.XAttribute("expectedVersion", DeviceRules.Target),
            new System.Xml.Linq.XAttribute("catalogSha256", "hash"),
            new System.Xml.Linq.XAttribute("submittedUtc", utc),
            new System.Xml.Linq.XElement("BootBeforeActivation", "boot-1"),
            new System.Xml.Linq.XElement("BindingConfirmed", true),
            new System.Xml.Linq.XElement("ExitCode", code));
        var old = make("2026-12-21T11:00:00.0000000+00:00", 0);
        old.SetElementValue("ReviewSoftwareAfterRestart", true);
        var newest = make("2026-12-21T11:01:00.0000000+00:00", 3010);
        var other = make("2026-12-21T11:02:00.0000000+00:00", 0);
        other.SetAttributeValue("catalogSha256", "other");
        var files = Enumerable.Range(0,4).Select(i => System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            Guid.NewGuid().ToString("N") + ".xml")).ToArray();
        try
        {
            ActivationPreview.SaveReceipt(newest, files[1]);
            ActivationPreview.SaveReceipt(old, files[0]);
            ActivationPreview.SaveReceipt(other, files[2]);
            ActivationPreview.SaveReceipt(make("bad-date", 0), files[3]);
            System.IO.File.SetLastWriteTimeUtc(files[1], DateTime.UtcNow.AddDays(-1));
            foreach (var order in new[] { files, files.Reverse().ToArray() })
            {
                System.Xml.Linq.XElement selected;
                Equal(files[1], plan.LatestMatching(order, out selected));
                Equal(false, ActivationPreview.RequestedSoftware(selected));
                Equal(true, ActivationPreview.RestartPending(selected, "boot-1"));
                Equal(false, ActivationPreview.RestartPending(selected, "boot-2"));
                Equal(false, ActivationPreview.SuggestComponentRestart(selected, device, "boot-1"));
            }
            Equal(true, ActivationPreview.SuggestComponentRestart(old, device, "boot-1"));
            Equal(false, ActivationPreview.SuggestComponentRestart(old, device, "boot-2"));
            device.InvalidComponents = new string[0];
            Equal(false, ActivationPreview.SuggestComponentRestart(old, device, "boot-1"));
        }
        finally { foreach (string file in files) System.IO.File.Delete(file); }
        Console.WriteLine("PASS Finesse.ActivationOrder.v1");
    }

    private static void CheckUpgradeReports()
    {
        var target = new DeviceSnapshot { Driver = DeviceRules.Target };
        var inventory = DeviceProbe.ComponentInventory(target.Driver);
        string[] names = { "AMDOCL", "AMDOGL", "AMDVLK", "AMDWIN" };
        // Old package references are independent of the production lookup.
        string[][] hashes = {
            new[] { "9AECFFD8DDDEA99013317BF7BBFDE34D878989E39534C2EEAB23F9E9EC259B00",
                "698C316C33816CE419AA1AE4739FE53E8D47C264369FE5F805CDAE6ECF63F619",
                "EAD541CFA0330DC1528016D64BE1FDD256F2F78C29E88F36CD4512CD0AA9265A",
                "9B3D030C2C57B639C9C6675EBFA9589F9C065120B732AF80C19DC84E1EE4B768" },
            new[] { "3E54D77B5C7FACF1D6F8F8F182F3F17D0007C62F5E968DC7955FB51188C937A2",
                "23D943A0CE5ECDA294DDF4E0807C573909A9E878EE36854953270E45128E4438",
                "2139ABCDB085E1195BD4FDA47130A46E42D49C34F537704375A69AE03DD24125",
                "5C1515C43AEA51EEE13F22B27162D7AFFAFBC244613B0771B751CF072441F282" }
        };
        for (int i = 0; i < 2; i++)
        {
            var rows = names.Select(n => new DeviceProbe.GraphicsChild { Name = n, Healthy = true,
                Inf = "oem10.inf", Version = i == 0 ? "32.0.32015.7029" : "32.0.32015.16001" }).ToArray();
            Func<DeviceProbe.GraphicsChild, string> lookup = c => c.Version == target.Driver
                ? inventory[DeviceProbe.ComponentFile(c.Name, target.Driver)] : hashes[i][Array.IndexOf(names, c.Name)];
            DeviceProbe.ClassifyComponents(target, rows, lookup);
            Equal(0, target.InvalidComponents.Length);
            Equal(4, target.RepairComponents.Length);
            Equal(false, DeviceProbe.LegacySource(rows[0], DeviceProbe.PreviousDriver, lookup));
            rows[1].Version = target.Driver;
            DeviceProbe.ClassifyComponents(target, rows, lookup);
            Equal("AMDOCL,AMDVLK,AMDWIN", String.Join(",", target.RepairComponents));
            DeviceProbe.ClassifyComponents(target, rows, c => c.Version == target.Driver ? lookup(c) : "bad");
            Equal("AMDOCL,AMDVLK,AMDWIN", String.Join(",", target.InvalidComponents.OrderBy(n => n)));
            Equal(0, target.RepairComponents.Length);
            rows[0].Healthy = false;
            rows[2].Version = "32.0.0.1";
            DeviceProbe.ClassifyComponents(target, rows, lookup);
            Equal(2, target.InvalidComponents.Length);
            DeviceProbe.ClassifyComponents(target, rows.Take(2).Concat(rows.Take(1)).ToArray(), lookup);
            Equal(true, target.ComponentDetails.Contains("AMDOCL (x2)"));
            Equal(true, target.ComponentDetails.Contains("AMDWIN (x0)"));
            foreach (var row in rows) { row.Version = target.Driver; row.Healthy = true; }
            DeviceProbe.ClassifyComponents(target, rows, lookup);
            Equal(true, target.ComponentsReady);
        }
        Func<DeviceSnapshot> ready = () => new DeviceSnapshot { Driver = DeviceRules.Target, Matches = 1,
            Service = "amd", ProblemCode = 0, PublishedInf = "oem10.inf", InstanceId = "test" };
        var pending = ready();
        pending.InvalidComponents = new[] { "AMDWIN" };
        int waits = 0;
        Equal(true, DeviceProbe.SettleComponents(pending, ready, ms => waits++).ComponentsReady);
        Equal(1, waits);
        waits = 0;
        Equal(false, DeviceProbe.SettleComponents(pending, () => pending, ms => waits++).ComponentsReady);
        Equal(4, waits);
        bool changed = false;
        try { DeviceProbe.SettleComponents(pending, () => new DeviceSnapshot(), ms => {}); }
        catch (System.IO.IOException) { changed = true; }
        Equal(true, changed);
        const string old = "26.20.26288.1800";
        const string sample = "{11111111-2222-3333-4444-555555555555}";
        var fields = new System.Collections.Generic.Dictionary<string,string> {
            { "InstalledProductName", "AMD DVR" }, { "Publisher", "Advanced Micro Devices, Inc." },
            { "Language", "1033" }, { "AssignmentType", "1" }, { "PackageName", "amddvr64.msi" }
        };
        Func<string,string,string> read = (id,key) => fields[key];
        Func<string,string,bool> installed = (id,v) => true;
        Equal(true, AdrenalinPreview.CanUpgradeLegacyDvr(1, 1, sample, old, installed, read));
        foreach (string key in fields.Keys.ToArray())
            Equal(false, AdrenalinPreview.CanUpgradeLegacyDvr(1, 1, sample, old, installed,
                (id,k) => k == key ? null : fields[k]));
        Equal(false, AdrenalinPreview.CanUpgradeLegacyDvr(0, 1, sample, old, installed, read));
        Equal(false, AdrenalinPreview.CanUpgradeLegacyDvr(1, 2, sample, old, installed, read));
        Equal(false, AdrenalinPreview.CanUpgradeLegacyDvr(1, 1, sample, old, (id,v) => false, read));
        Equal(false, AdrenalinPreview.CanUpgradeLegacyDvr(1, 1, sample, "26.20.26288.1801", installed, read));
        Equal(false, AdrenalinPreview.CanUpgradeLegacyDvr(1, 1, DeviceProbe.Products[1], old, installed, read));
        Console.WriteLine("PASS Finesse.LegacyUpgrade.v1");
        var repairDevice = new DeviceSnapshot { WindowsSupported = true, Matches = 1, ProblemCode = 0,
            Service = "amdwddmg", InstanceId = "gpu", PublishedInf = "oem51.inf", Driver = DeviceProbe.PreviousDriver };
        Equal("26.11.2", AdrenalinRollback.RepairVersion(repairDevice));
        repairDevice.Driver = DeviceRules.Target;
        Equal("26.12.1", AdrenalinRollback.RepairVersion(repairDevice));
        repairDevice.InvalidComponents = new[] { "AMDWIN" };
        Equal(null, AdrenalinRollback.RepairVersion(repairDevice));
        repairDevice.Driver = "32.0.0.1";
        repairDevice.InvalidComponents = new string[0];
        Equal(null, AdrenalinRollback.RepairVersion(repairDevice));
        var absent = MsiCheck.Classify(-1, 1605, "", "1.0");
        var present = MsiCheck.Classify(5, 0, "1.0", "1.0");
        Equal('M', AdrenalinRollback.RepairAction(0, absent, "target", new string[0], () => false, x => false));
        Equal('L', AdrenalinRollback.RepairAction(1, absent, "target", new[] { "old" }, () => false, x => true));
        Equal('C', AdrenalinRollback.RepairAction(0, present, "target", new[] { "target" }, () => true, x => false));
        Equal('R', AdrenalinRollback.RepairAction(0, present, "target", new[] { "target" }, () => false, x => false));
        foreach (var ids in new[] { new[] { "other" }, new[] { "other", "unknown" }, new[] { "target" } })
        {
            bool blocked = false;
            try { AdrenalinRollback.RepairAction(1, absent, "target", ids, () => true, x => false); }
            catch (InvalidOperationException) { blocked = true; }
            Equal(true, blocked);
        }
        string state = "MLC", calls = "";
        Equal(0, AdrenalinRollback.RepairSteps(state, () => state, (i,a) => {
            calls += i.ToString() + a; state = i == 0 ? "CLC" : "CCC"; return 0; }));
        Equal("0M1L", calls);
        // Healthy packages still run both settings in the existing repair session.
        foreach (var model in DeviceProfile.Supported)
        {
            var integratedSettingsFixture = new DeviceSnapshot { InstanceId=model.HardwareId+@"\test",Profile=model.Name,
                Driver=DeviceRules.Target,Matches=1,WindowsSupported=true };
            Equal(true,AdrenalinRollback.IncludesSettings(integratedSettingsFixture));
            integratedSettingsFixture.Driver=DeviceProbe.PreviousDriver;
            Equal(false,AdrenalinRollback.IncludesSettings(integratedSettingsFixture));
            foreach (var planCode in new[] { "CCC", "MCC" })
            {
                string live=planCode;
                int repairCalls=0;
                int resultCode=AdrenalinRollback.RepairSteps(planCode,()=>live,(index,action)=>{
                    repairCalls++; live="CCC"; return 0;
                });
                Equal(planCode=="CCC"?0:1,repairCalls);
                string flow="";
                Equal(0,AdrenalinRollback.CompleteRepair(resultCode,true,
                    ()=>{flow+="audit";return true;},()=>{flow+="display";return true;},
                    ()=>{flow+="record";return true;},new System.Xml.Linq.XElement("Test")));
                Equal("auditdisplayrecord",flow);
            }
            Console.WriteLine("PASS integrated Fix Adrenalin "+model.Name);
        }
        Func<bool> forbidden=()=>{throw new Exception("Unexpected settings operation");};
        var proof = new System.Xml.Linq.XElement("Test");
        foreach(int error in new[]{3010,1603,1618})
            Equal(error,AdrenalinRollback.CompleteRepair(error,true,forbidden,forbidden,forbidden,proof));
        Equal(0,AdrenalinRollback.CompleteRepair(0,false,forbidden,forbidden,forbidden,proof));
        Equal(false,proof.HasElements);
        Equal(AdrenalinRollback.AuditStopped,AdrenalinRollback.CompleteRepair(0,true,()=>false,forbidden,forbidden,proof));
        Equal(1,proof.Elements().Count());
        Equal(AdrenalinRollback.DisplaySkipped,AdrenalinRollback.CompleteRepair(0,true,()=>true,forbidden,()=>true,proof));
        Equal(AdrenalinRollback.RecordingSkipped,AdrenalinRollback.CompleteRepair(0,true,()=>true,()=>true,()=>false,proof));
        Equal(AdrenalinRollback.BothSkipped,AdrenalinRollback.CompleteRepair(0,true,()=>true,()=>false,()=>false,proof));
        Equal(0, AdrenalinRollback.RepairSteps("CCC", () => "CCC", (i,a) => { throw new Exception(); }));
        Equal(3010, AdrenalinRollback.RepairSteps("MLC", () => "MLC", (i,a) => i == 0 ? 3010 : 1));
        Equal(1603, AdrenalinRollback.RepairSteps("MLC", () => "MLC", (i,a) => 1603));
        Equal(AdrenalinPreview.ComponentConflict, AdrenalinRollback.RepairSteps("MLC", () => "MMC", (i,a) => 0));
        Equal(13, AdrenalinRollback.RepairSteps("CLC", () => "CLC", (i,a) => 0));
        Equal(true, InstallSession.Allowed(0, InstallSession.Step.Repair, 4));
        Equal(false, InstallSession.Allowed(InstallSession.Step.Stage, InstallSession.Step.Repair, 4));
        Equal(false, InstallSession.Allowed(InstallSession.Step.Repair, InstallSession.Step.Software, 2));
        bool denied = false;
        try { AdrenalinRollback.RepairAction(1, MsiCheck.Classify(-1,5,"","1.0"), "target",
            new string[0], () => true, x => false); }
        catch (MsiReadException) { denied = true; }
        Equal(true, denied);
        state = "CLC";
        Equal(0, AdrenalinRollback.RepairSteps(state, () => state, (i,a) => {
            Equal(1, i); Equal('L', a); state = "CCC"; return 0; }));
        Console.WriteLine("PASS Finesse.AdrenalinRepair.v1");
    }

    private static void CheckInstallManager()
    {
        const string v = InstallManager.Version, old = InstallManager.PreviousVersion;
        Equal(3, AdrenalinPreview.Files.Length);
        Equal(3, DeviceProbe.Products.Length);
        Equal(3, DeviceProbe.Versions.Length);
        Equal(InstallManager.Digest, AdrenalinPreview.Hashes[2]);
        Equal(InstallManager.Digest, AmdExtraction.Inventory()["B026907/amdinstallmanager.msi"]);
        Equal('C', InstallManager.Decide(v, v, v, InstallManager.ExeHash, InstallManager.LibHash));
        Equal('C', InstallManager.Decide(old, old, old, InstallManager.PreviousExeHash, InstallManager.PreviousLibHash));
        Equal('M', InstallManager.Decide(v, null, null, null, null));
        Equal('R', InstallManager.Decide(v, v, v, InstallManager.PreviousExeHash, InstallManager.LibHash));
        Equal('R', InstallManager.Decide(v, v, v, InstallManager.ExeHash, null));
        Equal('U', InstallManager.Decide(v, old, old, InstallManager.PreviousExeHash, InstallManager.PreviousLibHash));
        bool unknown = false;
        try { InstallManager.Decide(v, v, "99.0", null, null); }
        catch (MsiReadException) { unknown = true; }
        Equal(true, unknown);
        foreach (string unexpected in new[] { v, "99.0", null })
        {
            bool stopped = false;
            try { InstallManager.Decide(old, unexpected, v, InstallManager.ExeHash, InstallManager.LibHash); }
            catch (MsiReadException) { stopped = true; }
            Equal(true, stopped);
        }
        Equal(0, AdrenalinRollback.Replacement(2, new[] { InstallManager.Product }, id => v));
        Equal(1, AdrenalinRollback.Replacement(2, new[] { InstallManager.PreviousProduct }, id => old));
        foreach (char action in "UMR")
        {
            string plan = "CC" + action;
            Equal(0, AdrenalinRollback.RepairSteps(plan, () => plan, (i,a) => {
                Equal(2,i); Equal(action,a); plan = "CCC"; return 0; }));
        }
        foreach (int code in new[] { 3010, 1603, 1618 })
            Equal(code, AdrenalinPreview.InstallComponents(i => i != 2, i => {
                Equal(2,i); return code; }, new System.Xml.Linq.XElement("Manager")));
        Equal(13, AdrenalinPreview.InstallComponents(i => i != 2, i => 0, new System.Xml.Linq.XElement("Manager")));
        string order = "";
        bool[] done = new bool[3];
        Equal(0, AdrenalinPreview.InstallComponents(i => done[i], i => {
            order += i; done[i] = true; return 0; }, new System.Xml.Linq.XElement("Manager")));
        Equal("012", order);
        Console.WriteLine("PASS Finesse.InstallManager.v1");
    }

    private static void CheckMsiDetection()
    {
        var device = new DeviceSnapshot { Driver = DeviceRules.Target, ProblemCode = 0,
            AdrenalinFileVersion = "10,01,02,2112" };
        var current = DeviceProbe.Versions.Select(v => MsiCheck.Classify(5, 0, v, v)).ToArray();
        for (int i = 0; i < 2; i++)
        {
            string expected = DeviceProbe.Versions[i];
            string old = i == 0 ? "2026.1116.1328.2112" : "26.20.26320.1325";
            var checks = (MsiCheck[])current.Clone();
            foreach (var check in new[] { MsiCheck.Classify(-1, 1605, "", expected),
                MsiCheck.Classify(-1, 5, "", expected), MsiCheck.Classify(5, 0, old, expected), current[i] })
            {
                checks[i] = check;
                DeviceProbe.CheckSoftware(device, checks[0], checks[1]);
                device.NeedsProfileUpdate = false;
                Equal(check.State == MsiState.Unverified ? InstallNeed.Unverified :
                    check.State == MsiState.Current ? InstallNeed.None : InstallNeed.Software, DeviceRules.Needed(device));
                Equal(InstallNeed.None, DeviceRules.Needed(device, false));
                device.NeedsProfileUpdate = true;
                Equal(check.State == MsiState.Unverified ? InstallNeed.Unverified :
                    check.State == MsiState.Current ? InstallNeed.Driver : InstallNeed.Both, DeviceRules.Needed(device));
                Equal(InstallNeed.Driver, DeviceRules.Needed(device, false));
            }
            Equal(MsiState.Missing, MsiCheck.Classify(-1, 1605, "", expected).State);
            Equal(MsiState.Different, MsiCheck.Classify(5, 0, old, expected).State);
            Equal(MsiState.Current, current[i].State);
            var missing = MsiCheck.Classify(-1, 1605, "", expected);
            var different = MsiCheck.Classify(5, 0, old, expected);
            var known = new[] { DeviceProbe.Products[i] };
            AdrenalinPreview.RequireConsistentRegistration(missing, known[0], new string[0]);
            AdrenalinPreview.RequireConsistentRegistration(different, known[0], known);
            Equal(false, AdrenalinPreview.CheckComponent(i, known[0], old).KnownSettings);
            foreach (var conflicting in new[] { missing, different })
            {
                bool blocked = false;
                try { AdrenalinPreview.RequireConsistentRegistration(conflicting, known[0],
                    conflicting == missing ? known : new string[0]); }
                catch (MsiReadException) { blocked = true; }
                Equal(true, blocked);
            }
            foreach (var unreadable in new[] { MsiCheck.Classify(-1, 5, "", expected),
                MsiCheck.Classify(5, 5, "", expected), MsiCheck.Classify(5, 1605, "", expected),
                MsiCheck.Classify(5, 0, "", expected), MsiCheck.Classify(5, 0, "invalid", expected),
                MsiCheck.Classify(5, 234, "", expected), MsiCheck.Classify(1, 0, expected, expected),
                MsiCheck.Classify(2, 0, expected, expected), MsiCheck.Classify(-1, 0, expected, expected) })
            {
                Equal(MsiState.Unverified, unreadable.State);
                int launched = 0;
                bool stopped = false;
                try
                {
                    AdrenalinPreview.InstallComponents(n => n == i ? unreadable.RequireReadable("fixture") : false,
                        n => { launched++; return 0; }, new System.Xml.Linq.XElement("fixture"));
                }
                catch (MsiReadException) { stopped = true; }
                Equal(true, stopped);
                Equal(0, launched);
            }
        }
        device.AdrenalinFileVersion = null;
        DeviceProbe.CheckSoftware(device, current[0], current[1]);
        Equal(false, device.AdrenalinVerified);
        CheckInstallManager();
        Console.WriteLine("PASS Finesse.MsiDetection.v1");
    }

    private static void CheckInternalInstallRules()
    {
        const string previousSettings = "{E3BB2460-DEAA-497C-AE8F-C32498867CB7}";
        var conflict = AdrenalinPreview.CheckComponent(0, previousSettings, "2026.1116.1328.2112");
        Equal("AMD Settings", conflict.Component);
        Equal(true, conflict.KnownSettings);
        Equal(false, AdrenalinPreview.CheckComponent(0, previousSettings, "2026.1201.1.2112").KnownSettings);
        Equal(false, AdrenalinPreview.CheckComponent(0, previousSettings, null).KnownSettings);
        Equal(false, AdrenalinPreview.CheckComponent(0, "{5926714E-3CA7-41A4-9714-BEACA4022381}", "2026.1116.1328.2112").KnownSettings);
        var unknownDvr = AdrenalinPreview.CheckComponent(1, DeviceProbe.Products[1], "26.20.26321.1");
        Equal(conflict, AdrenalinPreview.PreferredConflict(new[] { conflict, null }));
        Equal(unknownDvr, AdrenalinPreview.PreferredConflict(new[] { conflict, unknownDvr }));
        var recoveryUrl = new Uri("https://drivers.amd.com/drivers/" + AmdPackage.RecoveryFileName);
        Equal(true, AmdPackage.ApprovedDownload(recoveryUrl, recovery: true));
        Equal(false, AmdPackage.ApprovedDownload(recoveryUrl));
        Equal(null, AdrenalinPreview.CheckComponent(0, DeviceProbe.Products[0], DeviceProbe.Versions[0]));
        Equal(null, AdrenalinPreview.CheckComponent(1, DeviceProbe.Products[1], DeviceProbe.Versions[1]));
        Equal("AMD DVR", AdrenalinPreview.CheckComponent(1, DeviceProbe.Products[1], "26.20.26321.1").Component);
        Equal(null, AdrenalinPreview.CheckComponent(1, "{25CDAD6A-C18B-4BA7-9380-1FCD366B8497}", "26.20.26320.1325"));

        var installed = new[] { false, false, true };
        var calls = new System.Collections.Generic.List<int>();
        var softwareReceipt = new System.Xml.Linq.XElement("AdrenalinInstallation");
        var mixed = new[] { false, true, true };
        Equal(0, AdrenalinPreview.InstallComponents(i => mixed[i], i =>
        {
            Equal(0, i);
            mixed[i] = true;
            return 0;
        }, new System.Xml.Linq.XElement("AdrenalinInstallation")));
        Equal(1618, AdrenalinPreview.InstallComponents(i => false, i =>
        {
            Equal(0, i);
            return 1618;
        }, softwareReceipt));
        Equal(3010, AdrenalinPreview.InstallComponents(i => false, i =>
        {
            Equal(0, i);
            return 3010;
        }, softwareReceipt));
        Equal(13, AdrenalinPreview.InstallComponents(i => false, i =>
        {
            Equal(0, i);
            return 0;
        }, softwareReceipt));
        Equal(AdrenalinPreview.SettingsRestart, AdrenalinPreview.InstallComponents(i => installed[i], i =>
        {
            Equal(0, i);
            return AdrenalinPreview.SettingsRestart;
        }, softwareReceipt));
        Equal(1603, AdrenalinPreview.InstallComponents(i => installed[i], i =>
        {
            calls.Add(i);
            if (i == 1) return 1603;
            installed[i] = true;
            return 0;
        }, softwareReceipt));
        Equal("0,1", String.Join(",", calls));
        calls.Clear();
        Equal(3010, AdrenalinPreview.InstallComponents(i => installed[i], i =>
        {
            calls.Add(i);
            installed[i] = true;
            return 3010;
        }, softwareReceipt));
        Equal("1", String.Join(",", calls));
        Equal(DeviceProbe.Products[0], (string)softwareReceipt.Element("AlreadyInstalled").Attribute("product"));
        Equal(0, AdrenalinPreview.InstallComponents(i => installed[i], i => { throw new Exception("Unexpected MSI launch."); }, softwareReceipt));

        var receipt = new System.Xml.Linq.XElement("FinesseActivation",
            new System.Xml.Linq.XElement("BootBeforeActivation", "first boot"),
            new System.Xml.Linq.XElement("ExitCode", 3010));
        Equal(true, ActivationPreview.RestartPending(receipt, "first boot"));
        string record = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            System.IO.File.WriteAllText(record, "<FinesseActivation>");
            Equal(null, ActivationPreview.ReadHistory(record));
            ActivationPreview.SaveReceipt(receipt, record);
            Equal(true, ActivationPreview.RestartPending(ActivationPreview.ReadHistory(record), "first boot"));
        }
        finally { System.IO.File.Delete(record); }
        Equal(false, ActivationPreview.RestartPending(receipt, "next boot"));
        receipt.SetElementValue("ExitCode", 0);
        Equal(false, ActivationPreview.RestartPending(receipt, "first boot"));
        var active = new DeviceSnapshot { WindowsSupported = true, Matches = 1, InstanceId = "fixture",
            ProblemCode = 0, Driver = DeviceRules.Target, PublishedInf = "OEM44.INF" };
        var plan = new ActivationPreview { Instance = "fixture", PublishedInf = "oem44.inf" };
        Equal(true, plan.IsActive(active));
        active.PublishedInf = "oem45.inf";
        Equal(false, plan.IsActive(active));
        Equal(false, ActivationPreview.CanActivate(active));
        active.NeedsProfileUpdate = true;
        Equal(true, ActivationPreview.CanActivate(active));
        active.ProblemCode = 43;
        Equal(false, ActivationPreview.CanActivate(active));
        receipt.SetElementValue("ReviewSoftwareAfterRestart", true);
        Equal(true, ActivationPreview.RequestedSoftware(receipt));
    }
#endif

    private static void CheckActionLayout()
    {
        using (var font = new Font("Segoe UI", 22))
        using (var form = new PreviewForm(refreshOnShow: false) { Opacity = 0, ShowInTaskbar = false, Size = new Size(900, 680) })
        {
            form.SetBounds(-10000, -10000, 900, 680);
            form.Show();
            Equal(true, System.Threading.SynchronizationContext.Current is WindowsFormsSynchronizationContext);
            var field = BindingFlags.Instance | BindingFlags.NonPublic;
            var actions = (Control)typeof(PreviewForm).GetField("actions", field).GetValue(form);
            var backupSelector = (ComboBox)typeof(PreviewForm).GetField("backupList", field).GetValue(form);
            Equal(false, backupSelector.Visible);
            foreach (string name in new[] { "install", "verify", "openDiscord", "withAdrenalin", "driverOnly", "cancelChoice", "continueWithoutBackup", "backToSummary", "approveBackup", "declineBackup", "retryBackup" })
                ((Button)typeof(PreviewForm).GetField(name, field).GetValue(form)).Font = font;
#if FINESSE_INTERNAL
            ((Button)typeof(PreviewForm).GetField("backupCurrent", field).GetValue(form)).Font = font;
            CheckButtons(actions, "install", "verify", "restoreDriver", "backupCurrentSetup", "openDiscord");
            var backupButton = (Button)typeof(PreviewForm).GetField("backupCurrent", field).GetValue(form);
            backupButton.Enabled = true;
            typeof(PreviewForm).GetField("snapshot", field).SetValue(form,
                new DeviceSnapshot { ProblemCode = 0, PublishedInf = "oem44.inf", Service = "amdwddmg" });
            backupButton.PerformClick();
            Equal(Strings.Get("backupCurrentSetup"),
                ((Label)typeof(PreviewForm).GetField("checklistHeading", field).GetValue(form)).Text);
            typeof(PreviewForm).GetMethod("SetChoice", field).Invoke(form, new object[] { false });
#else
            CheckButtons(actions, "install", "verify", "restoreDriver", "openDiscord");
#endif
            var setChoice = typeof(PreviewForm).GetMethod("SetChoice", field);
            var protection=typeof(PreviewForm).GetMethod("ProtectAsync",field);
            var savedDevice=new DeviceSnapshot { ProblemCode=0, PublishedInf="oem44.inf", Service="amdwddmg", InstanceId="test" };
            foreach(bool cancelProtection in new[]{true,false})
            {
                var pendingReview=(System.Threading.Tasks.Task<bool>)protection.Invoke(form,
                    new object[]{savedDevice,InstallSession.Step.Repair});
                CheckButtons(actions,"backupApprove","backupDecline","cancel");
                Equal(false,pendingReview.IsCompleted);
                ((Button)typeof(PreviewForm).GetField("declineBackup",field).GetValue(form)).PerformClick();
                Equal(false,pendingReview.IsCompleted);
                CheckButtons(actions,"backupContinue","cancel");
                ((Button)typeof(PreviewForm).GetField(cancelProtection?"cancelChoice":"continueWithoutBackup",field).GetValue(form)).PerformClick();
                PumpUntil(()=>pendingReview.IsCompleted);
                Equal(!cancelProtection,pendingReview.GetAwaiter().GetResult());
                setChoice.Invoke(form,new object[]{false});
            }
            setChoice.Invoke(form, new object[] { true });
#if FINESSE_INTERNAL
            CheckButtons(actions, "with", "only", "fixAdrenalin", "cancel");
#else
            CheckButtons(actions, "with", "only", "cancel");
#endif
            typeof(PreviewForm).GetField("snapshot", field).SetValue(form, new DeviceSnapshot { ProblemCode = 43 });
            typeof(PreviewForm).GetMethod("ReviewBackup", field).Invoke(form, null);
            CheckButtons(actions, "backupContinue", "cancel");
            var explanation = (Label)typeof(PreviewForm).GetField("choiceDescription", field).GetValue(form);
            Equal(true, explanation.Text.Contains("43"));
            typeof(PreviewForm).GetMethod("ShowWithoutBackup", field).Invoke(form, null);
            CheckButtons(actions, "dependenciesApprove", "cancel");
            Equal(true, explanation.Text.Contains(Strings.Get("backupAccepted")));
            setChoice.Invoke(form, new object[] { true });
            typeof(PreviewForm).GetField("snapshot", field).SetValue(form,
                new DeviceSnapshot { ProblemCode = 0, PublishedInf = "oem8.inf", Service = "amdwddmg" });
            typeof(PreviewForm).GetMethod("ReviewBackup", field).Invoke(form, null);
            CheckButtons(actions, "backupApprove", "backupDecline", "cancel");
            Equal(true, explanation.Text.Contains("oem8.inf"));
            var decline = (Button)typeof(PreviewForm).GetField("declineBackup", field).GetValue(form);
            decline.PerformClick();
            CheckButtons(actions, "backupContinue", "cancel");
            Equal(true, explanation.Text.Contains(Strings.Get("backupDeclined")));
            setChoice.Invoke(form, new object[] { true });
            typeof(PreviewForm).GetMethod("ReviewBackup", field).Invoke(form, null);
            var approve = (Button)typeof(PreviewForm).GetField("approveBackup", field).GetValue(form);
            var exporter = typeof(PreviewForm).GetField("exportBackup", field);
            exporter.SetValue(form, new Func<DeviceSnapshot, Action<bool>, System.Threading.Tasks.Task<string>>((expected, update) =>
                { throw new UnauthorizedAccessException(@"Downloads\Finesse\Backups"); }));
            approve.PerformClick();
            CheckButtons(actions, "backupRetry", "backupDecline", "cancel");
            Equal(true, explanation.Text.Contains(@"Downloads\Finesse\Backups"));
            exporter.SetValue(form, new Func<DeviceSnapshot, Action<bool>, System.Threading.Tasks.Task<string>>((expected, update) =>
                { throw new System.IO.IOException("unused destination", new System.ComponentModel.Win32Exception(1223)); }));
            ((Button)typeof(PreviewForm).GetField("retryBackup", field).GetValue(form)).PerformClick();
            Equal(Strings.Get("backupCancelled"), ((Label)typeof(PreviewForm).GetField("choiceHeading", field).GetValue(form)).Text);
            Equal(Strings.Get("backupApproval"), explanation.Text);
            CheckButtons(actions, "backupRetry", "backupDecline", "cancel");
            var pending = new System.Threading.Tasks.TaskCompletionSource<string>();
            Action<bool> showPhase = null;
            exporter.SetValue(form, new Func<DeviceSnapshot, Action<bool>, System.Threading.Tasks.Task<string>>((expected, update) =>
                { showPhase = update; return pending.Task; }));
            ((Button)typeof(PreviewForm).GetField("retryBackup", field).GetValue(form)).PerformClick();
            var progress = (ProgressBar)typeof(PreviewForm).GetField("backupProgress", field).GetValue(form);
            var heading = (Label)typeof(PreviewForm).GetField("choiceHeading", field).GetValue(form);
            Equal(true, progress.Visible);
            Equal(ProgressBarStyle.Marquee, progress.Style);
            Equal(Strings.Get("backupExporting"), heading.Text);
            showPhase(true);
            Application.DoEvents();
            Equal(Strings.Get("backupVerifying"), heading.Text);
            pending.SetResult(@"Downloads\Finesse\Backups\oem8.inf-example");
            PumpUntil(() => heading.Text == Strings.Get("backupSaved"));
            Equal(false, progress.Visible);
            Equal(@"Downloads\Finesse\Backups\oem8.inf-example", explanation.Text);
            CheckButtons(actions);
            PumpUntil(() => heading.Text == Strings.Get("catalogConsentTitle"), timeoutMs: 5000);
            CheckButtons(actions, "dependenciesApprove", "cancel");
            Equal(false, explanation.Text.Contains(@"Downloads\Finesse\Backups\oem8.inf-example"));
            var package = new System.Threading.Tasks.TaskCompletionSource<VerifiedAmdPackage>();
            Action<AmdTransferPhase, long, long> updatePackage = null;
            typeof(PreviewForm).GetField("acquirePackage", field).SetValue(form,
                new Func<Action<AmdTransferPhase, long, long>, System.Threading.Tasks.Task<VerifiedAmdPackage>>(update =>
                    { updatePackage = update; return package.Task; }));
            var bar = (PackageProgressBar)typeof(PreviewForm).GetField("packageProgress", field).GetValue(form);
            Equal(Strings.Get("catalogConsentTitle"), heading.Text);
            Equal(true, explanation.Text.Contains(Strings.Get("packagePurpose")));
            Equal(true, explanation.Text.Contains(@"Downloads\Finesse\Dependencies"));
            var status = (ScrollableControl)explanation.Parent;
            Size smallSize = form.Size;
            form.Size = new Size(1280, 750);
            form.PerformLayout();
            status.PerformLayout();
            Application.DoEvents();
            if (status.VerticalScroll.Visible)
                throw new Exception(String.Format("Consent scroll at {0}: form {1}, status {2}, text {3}, heading {4}, display {5}", CultureInfo.CurrentUICulture, form.Size, status.ClientSize, explanation.Size, heading.Size, status.DisplayRectangle));
#if FINESSE_LOCAL
            var previousTitle = heading.Text;
            var previousText = explanation.Text;
            heading.Text = Strings.Get("restoreDriver");
            explanation.Text = String.Format(Strings.Get("restoreWarning"), "AMD 26.11.2 · oem43.inf · 2026-12-20 18:41:28 UTC")
                + Environment.NewLine + Environment.NewLine
                + String.Format(Strings.Get("restoreAppsWarning"), "AMD Settings 2026.1116.1328.2112 / AMD DVR 26.20.26320.1325", 4);
            foreach (var screen in new[] { new Size(1280,750), new Size(1050,740), new Size(900,680) })
            {
                form.Size = screen;
                form.PerformLayout();
                status.PerformLayout();
                Application.DoEvents();
                if (status.HorizontalScroll.Visible || explanation.Width > status.ClientSize.Width)
                    throw new Exception("Restore warning clipped horizontally " + screen + CultureInfo.CurrentUICulture.Name);
                if (status.VerticalScroll.Visible && !status.AutoScroll)
                    throw new Exception("Restore warning inaccessible " + screen);
                if (status.VerticalScroll.Visible) Console.WriteLine("Restore warning scrolls vertically " + screen + CultureInfo.CurrentUICulture.Name);
            }
            heading.Text = previousTitle;
            explanation.Text = previousText;
#endif
            form.Size = smallSize;
            Equal(true, updatePackage == null);
            CheckButtons(actions, "dependenciesApprove", "cancel");
            ((Button)typeof(PreviewForm).GetField("approveDependencies", field).GetValue(form)).PerformClick();
            Equal(true, bar.Visible);
            Equal(0, bar.Percent);
            Equal("", explanation.Text);
            var transfer = (Label)typeof(PreviewForm).GetField("packageTransfer", field).GetValue(form);
            Equal(true, transfer.Visible);
            const long announcedBytes = 2000000000;
            updatePackage(AmdTransferPhase.Downloading, announcedBytes / 2, announcedBytes);
            PumpUntil(() => bar.Percent == 50);
            string displayedBytes = transfer.Text;
            if (!displayedBytes.Replace(',', '.').Contains("1.00 GB / 2.00 GB"))
                throw new Exception("Unexpected displayed bytes: [" + displayedBytes + "]");
            Equal(50, bar.Percent);
            using (var image = new Bitmap(bar.Width, bar.Height))
            {
                bar.DrawToBitmap(image, bar.ClientRectangle);
                Equal(PackageProgressBar.Fill.ToArgb(), image.GetPixel(bar.Width / 4, 4).ToArgb());
                Equal(PackageProgressBar.Track.ToArgb(), image.GetPixel(bar.Width * 3 / 4, 4).ToArgb());
            }
            updatePackage(AmdTransferPhase.Hashing, (AmdPackage.Bytes + 4) / 5, AmdPackage.Bytes);
            PumpUntil(() => bar.Percent == 20);
            Equal(Strings.Get("packageHashing"), heading.Text);
            Equal(20, bar.Percent);
            Equal(false, transfer.Visible);
            updatePackage(AmdTransferPhase.CheckingSignature, 0, AmdPackage.Bytes);
            PumpUntil(() => bar.Indeterminate && heading.Text == Strings.Get("signatureWaiting"));
            Equal(Strings.Get("progress"), bar.AccessibleName);
            var extraction = new System.Threading.Tasks.TaskCompletionSource<string>();
            Action<AmdExtractionPhase, int, int> updateExtraction = null;
            typeof(PreviewForm).GetField("extractPackage", field).SetValue(form,
                new Func<VerifiedAmdPackage, Action<AmdExtractionPhase, int, int>, System.Threading.Tasks.Task<string>>((verified, update) =>
                {
                    Equal(AmdPackage.FileName, verified.Path);
                    updateExtraction = update;
                    return extraction.Task;
                }));
            package.SetResult(new VerifiedAmdPackage(AmdPackage.FileName, new System.IO.MemoryStream()));
            PumpUntil(() => updateExtraction != null);
            CheckButtons(actions);
            Equal(true, bar.Visible && bar.Indeterminate);
            updateExtraction(AmdExtractionPhase.Extracting, 0, 0);
            PumpUntil(() => heading.Text == Strings.Get("extractOriginal"));
            Equal(true, bar.Visible && bar.Indeterminate);
            updateExtraction(AmdExtractionPhase.Extracting, 37, 100);
            PumpUntil(() => bar.Visible && !bar.Indeterminate && bar.Percent == 37);
            Equal(0.37.ToString("P0", CultureInfo.CurrentUICulture), bar.AccessibleName);
            updateExtraction(AmdExtractionPhase.VerifyingFiles, 100, 195);
            PumpUntil(() => bar.Visible && bar.Percent == 51 && transfer.Text == "100 / 195");
            Equal(false, bar.Indeterminate);
            typeof(PreviewForm).GetField("snapshot", field).SetValue(form,
                new DeviceSnapshot { Profile = "Legion Go 1", Driver = DeviceRules.Target });
            var candidate = new System.Threading.Tasks.TaskCompletionSource<string>();
            Action<int, int> updateCandidate = null;
            typeof(PreviewForm).GetField("prepareCandidate", field).SetValue(form,
                new Func<string, string, Action<int, int>, System.Threading.Tasks.Task<string>>((path, profile, update) =>
                {
                    Equal("Verified original files", path);
                    Equal("Legion Go 1", profile);
                    updateCandidate = update;
                    return candidate.Task;
                }));
            extraction.SetResult("Verified original files");
            PumpUntil(() => updateCandidate != null);
            updateCandidate(97, 194);
            PumpUntil(() => bar.Visible && bar.Percent == 50 && transfer.Text == "97 / 194");
#if FINESSE_RELEASE || FINESSE_LOCAL
            var signed = new System.Threading.Tasks.TaskCompletionSource<string>();
            typeof(PreviewForm).GetField("extractProductionCatalog", field).SetValue(form,
                new Func<string, string, System.Threading.Tasks.Task<string>>((path, profile) =>
                {
                    Equal("Unsigned candidate folder", path);
                    Equal("Legion Go 1", profile);
                    return signed.Task;
                }));
            candidate.SetResult("Unsigned candidate folder");
#else
            var catalog = new System.Threading.Tasks.TaskCompletionSource<string>();
            Action<CatalogPhase, int, int> updateCatalog = null;
            Action<Inf2CatActivity, string> updateCatalogDetails = null;
            typeof(PreviewForm).GetField("generateCatalog", field).SetValue(form,
                new Func<string, string, Action<CatalogPhase, int, int>, Action<Inf2CatActivity, string>, System.Threading.Tasks.Task<string>>((path, profile, update, details) =>
                {
                    Equal("Unsigned candidate folder", path);
                    Equal("Legion Go 1", profile);
                    updateCatalog = update;
                    updateCatalogDetails = details;
                    return catalog.Task;
                }));
            candidate.SetResult("Unsigned candidate folder");
            PumpUntil(() => updateCatalog != null);
            updateCatalog(CatalogPhase.Generating, 0, 0);
            PumpUntil(() => heading.Text == Strings.Get("catalogGenerate") && bar.Visible && bar.Indeterminate);
            updateCatalogDetails(Inf2CatActivity.ReadingInf, "u0206916.inf");
            PumpUntil(() => explanation.Text.Contains(Strings.Get("catalogParsing")) && explanation.Text.Contains("u0206916.inf"));
            updateCatalog(CatalogPhase.CheckingOutput, 97, 194);
            PumpUntil(() => bar.Percent == 50 && transfer.Text == "97 / 194" && !bar.Indeterminate);
            var signed = new System.Threading.Tasks.TaskCompletionSource<string>();
            Action updateSigning = null;
            typeof(PreviewForm).GetField("signCatalog", field).SetValue(form,
                new Func<string, Action, System.Threading.Tasks.Task<string>>((path, checking) =>
                {
                    Equal("Generated driver catalog", path);
                    updateSigning = checking;
                    return signed.Task;
                }));
            catalog.SetResult("Generated driver catalog");
            PumpUntil(() => updateSigning != null);
            updateSigning();
            PumpUntil(() => heading.Text == Strings.Get("catalogSignChecking"));
#endif
            var preflight = new System.Threading.Tasks.TaskCompletionSource<CatalogPreflight>();
            Action<int, int> updatePreflight = null;
            typeof(PreviewForm).GetField("checkCatalogs", field).SetValue(form,
                new Func<string, string, string, string, Action<int, int>, System.Threading.Tasks.Task<CatalogPreflight>>((original, working, output, profile, progressCallback) =>
                {
                    Equal("Verified original files", original);
                    Equal("Unsigned candidate folder", working);
                    Equal("Preview signed catalog", output);
                    updatePreflight = progressCallback;
                    return preflight.Task;
                }));
            signed.SetResult("Preview signed catalog");
            PumpUntil(() => updatePreflight != null);
            updatePreflight(7, 14);
            PumpUntil(() => bar.Percent == 50 && transfer.Text == "7 / 14" && !bar.Indeterminate);
            preflight.SetResult(new CatalogPreflight { OriginalMembers = 14, PreparedMembers = 14,
                LocalAuthenticodePolicy = unchecked((int)0x800B0109), LocalDriverPolicy = unchecked((int)0x800B0109), Report = "Catalog preflight report" });
            PumpUntil(() => !bar.Visible);
#if FINESSE_INTERNAL
            Equal(Strings.Get("catalogPolicyBlocked"), heading.Text);
            Equal(true, explanation.Text.Contains("0x800B0109"));
            Equal(true, explanation.Text.Contains(String.Format(Strings.Get("catalogPreviewDriverPolicy"), unchecked((int)0x800B0109))));
            CheckButtons(actions, "catalogAuditAction", "back");
            typeof(PreviewForm).GetField("auditCatalogs", field).SetValue(form,
                new Func<DeviceSnapshot, Action<int, int>, System.Threading.Tasks.Task<InstalledCatalogAudit>>((device, update) =>
                    System.Threading.Tasks.Task.FromResult(new InstalledCatalogAudit {
                        OriginalMembers = 14, ActiveMembers = 14, PublishedInf = "oem8.inf",
                        BridgeCatalogMatches = true, BridgeCatalogInSeparatePackage = true, Report = "Report"
                    })));
            ((Button)typeof(PreviewForm).GetField("auditInstalledCatalogs", field).GetValue(form)).PerformClick();
            Equal(Strings.Get("catalogAuditDone"), heading.Text);
            Equal(true, explanation.Text.Contains(Strings.Get("catalogBridgeSeparate")));
#else
            Equal(Strings.Get("driverPreviewComplete"), heading.Text);
            Equal(false, explanation.Text.Contains("0x800B0109"));
            Equal(Strings.Get("driverPreparationPreview"), explanation.Text);
            CheckButtons(actions, "back");
#endif
            setChoice.Invoke(form, new object[] { false });
#if FINESSE_INTERNAL
            CheckButtons(actions, "install", "verify", "restoreDriver", "backupCurrentSetup", "openDiscord");
#else
            CheckButtons(actions, "install", "verify", "restoreDriver", "openDiscord");
#endif
#if FINESSE_INTERNAL
            setChoice.Invoke(form, new object[] { true });
            typeof(PreviewForm).GetField("stageDriver", field).SetValue(form, true);
            var basic = new DeviceSnapshot { WindowsSupported = true, Matches = 1,
                InstanceId = DeviceProfile.Supported[0].HardwareId + @"\fixture", Profile = DeviceProfile.Supported[0].Name,
                ProblemCode = 0, Driver = "10.0.26100.1", PublishedInf = "display.inf", Service = "BasicDisplay" };
            typeof(PreviewForm).GetField("snapshot", field).SetValue(form, basic);
            Equal(InstallNeed.Both, DeviceRules.Needed(basic));
            Equal(true, ActivationPreview.CanActivate(basic));
            Equal(true, DriverRestore.IsExpectedDevice(basic, basic.PublishedInf, basic.Driver, basic.InstanceId));
            Equal(false, DriverRestore.IsExpectedDevice(basic, basic.PublishedInf, basic.Driver, "different"));
            typeof(PreviewForm).GetMethod("ReviewBackup", field).Invoke(form, null);
            Equal(true, explanation.Text.Contains(Strings.Get("backupBasic")));
            Equal(true, explanation.Text.Contains(Strings.Get("installApproval")));
            CheckButtons(actions, "backupContinue", "cancel");
            basic.ProblemCode = 43;
            Equal(false, DriverRestore.IsExpectedDevice(basic, basic.PublishedInf, basic.Driver, basic.InstanceId));
            Equal(false, ActivationPreview.CanActivate(basic));
            typeof(PreviewForm).GetMethod("ReviewBackup", field).Invoke(form, null);
            Equal(Strings.Get("oemBaselineRequired"), explanation.Text);
            CheckButtons(actions, "back");
            basic.ProblemCode = 0;
            basic.PublishedInf = "oem12.inf";
            Equal(false, ActivationPreview.CanActivate(basic));
            var matching = new DeviceSnapshot { WindowsSupported = true, Matches = 1, InstanceId = "fixture",
                ProblemCode = 0, Driver = DeviceRules.Target, AdrenalinVerified = true };
            var state = new PreviewForm.InstallReview { Device = matching };
            typeof(PreviewForm).GetField("readInstallReview", field).SetValue(form,
                new Func<bool, System.Threading.Tasks.Task<PreviewForm.InstallReview>>(
                    include => System.Threading.Tasks.Task.FromResult(state)));
            typeof(PreviewForm).GetMethod("SetChoice", field).Invoke(form, new object[] { true });
            var review = (System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync", field)
                .Invoke(form, new object[] { matching, true });
            PumpUntil(() => review.IsCompleted);
            review.GetAwaiter().GetResult();
            var reviewHeading = (Label)typeof(PreviewForm).GetField("choiceHeading", field).GetValue(form);
            Equal(Strings.Get("softwareAlready"), reviewHeading.Text);
            CheckButtons(actions, "catalogAuditAction", "back");
            foreach(var supported in DeviceProfile.Supported)
            {
                matching.InstanceId=supported.HardwareId+@"\x";
                matching.Profile=supported.Name;
                foreach(bool present in new[]{false,true})
                {
                    typeof(PreviewForm).GetField("extrasReady",field).SetValue(form,new Func<DeviceSnapshot,bool>(d0=>present));
                    review=(System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync",field)
                        .Invoke(form,new object[]{matching,true});
                    PumpUntil(()=>review.IsCompleted);
                    review.GetAwaiter().GetResult();
                    if (present) CheckButtons(actions, "catalogAuditAction", "back");
                    else CheckButtons(actions, "continueSetup", "catalogAuditAction", "back");
                }
                if (!DeviceProfile.IsNative(supported.Name))
                {
                    matching.NeedsProfileUpdate = true;
                    review = (System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync", field)
                        .Invoke(form, new object[] { matching, true });
                    PumpUntil(() => review.IsCompleted);
                    review.GetAwaiter().GetResult();
                    Equal(Strings.Get("olderProfile"), explanation.Text);
                    CheckButtons(actions, "continueSetup", "back");
                    matching.NeedsProfileUpdate = false;
                }
            }
            matching.InstanceId="fixture";
            matching.Profile=null;
            typeof(PreviewForm).GetField("extrasReady",field).SetValue(form,new Func<DeviceSnapshot,bool>(d0=>GoMetrics.Current(d0) && GoRecording.CapabilityPresent(d0)));
            matching.MsiIssue = "AMD DVR MSI (-1, 5)";
            matching.AdrenalinVerified = false;
            matching.NeedsProfileUpdate = true;
            review = (System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync", field)
                .Invoke(form, new object[] { matching, true });
            PumpUntil(() => review.IsCompleted);
            review.GetAwaiter().GetResult();
            Equal(Strings.Get("msiUnknown"), reviewHeading.Text);
            Equal(true, explanation.Text.Contains(matching.MsiIssue));
            CheckButtons(actions, "back");
            matching.NeedsProfileUpdate = false;
            matching.MsiIssue = null;
            matching.AdrenalinVerified = true;
            state.ProfileRecovery = "fixture";
            review = (System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync", field)
                .Invoke(form, new object[] { matching, true });
            PumpUntil(() => review.IsCompleted);
            review.GetAwaiter().GetResult();
            Equal(Strings.Get("restoreProfiles"), reviewHeading.Text);
            Equal(Strings.Get("resumeProfiles"), explanation.Text);
            CheckButtons(actions, "restoreProfiles", "reviewMissing", "back");
            foreach (bool upgrade in new[] { true, false })
            {
                typeof(PreviewForm).GetMethod("ShowDashboardTimeout", field).Invoke(form, new object[] { upgrade });
                Equal(Strings.Get("windowFailed"), reviewHeading.Text);
                Equal(upgrade ? String.Format(Strings.Get("dashboardResume"), Strings.Get("verify"), Strings.Get("restoreProfiles"))
                    : Strings.Get("dashboardRestored"), explanation.Text);
                CheckButtons(actions, "restartTen", "back");
            }
            state.ProfileRecovery = null;
            review = (System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync", field)
                .Invoke(form, new object[] { matching, false });
            PumpUntil(() => review.IsCompleted);
            review.GetAwaiter().GetResult();
            Equal(Strings.Get("driverPresent"), reviewHeading.Text);
            CheckButtons(actions, "catalogAuditAction", "back");
            matching.InvalidComponents = new[] { "AMDWIN" };
            foreach (bool sameBoot in new[] { true, false })
            {
                state.SuggestRestart = sameBoot;
                review = (System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync", field)
                    .Invoke(form, new object[] { matching, true });
                PumpUntil(() => review.IsCompleted);
                review.GetAwaiter().GetResult();
                Equal(Strings.Get("componentsFailed"), reviewHeading.Text);
                if (sameBoot) CheckButtons(actions, "restartTen", "back");
                else CheckButtons(actions, "back");
            }
            matching.InvalidComponents = new string[0];
            state.RestartSoftware = true;
            review = (System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync", field)
                .Invoke(form, new object[] { matching, true });
            PumpUntil(() => review.IsCompleted);
            review.GetAwaiter().GetResult();
            Equal(Strings.Get("restartAppTitle"), reviewHeading.Text);
            CheckButtons(actions, "restartTen", "back");
            Equal(10, PreviewForm.RestartSeconds(0));
            Equal(1, PreviewForm.RestartSeconds(9999));
            Equal(0, PreviewForm.RestartSeconds(10000));
            int restarts = 0;
            typeof(PreviewForm).GetField("requestRestart", field).SetValue(form,
                new Func<System.Threading.Tasks.Task>(() => System.Threading.Tasks.Task.FromResult(++restarts)));
            ((Button)actions.Controls[0]).PerformClick();
            Equal(String.Format(Strings.Get("restartCounting"), 10), reviewHeading.Text);
            CheckButtons(actions, "cancel");
            ((Button)actions.Controls[0]).PerformClick();
            PumpUntil(() => actions.Controls.Count == 2);
            Equal(0, restarts);
            if (CultureInfo.CurrentUICulture.Name == "en-US")
            {
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                ((Button)actions.Controls[0]).PerformClick();
                PumpUntil(() => restarts == 1, timeoutMs: 15000);
                Equal(true, elapsed.ElapsedMilliseconds >= 10000);
            }
            state.RestartDriver = true;
            foreach (bool software in new[] { true, false })
            {
                review = (System.Threading.Tasks.Task)typeof(PreviewForm).GetMethod("ReviewAdrenalinAsync", field)
                    .Invoke(form, new object[] { matching, software });
                PumpUntil(() => review.IsCompleted);
                review.GetAwaiter().GetResult();
                Equal(Strings.Get("restartDriverTitle"), reviewHeading.Text);
                CheckButtons(actions, "restartTen", "back");
            }
            typeof(PreviewForm).GetMethod("ShowAdrenalinConflict", field).Invoke(form, new object[] {
                AdrenalinPreview.CheckComponent(0, "{E3BB2460-DEAA-497C-AE8F-C32498867CB7}", "2026.1116.1328.2112")
            });
            Equal(String.Format(Strings.Get("blockedBy"), "AMD Settings"), reviewHeading.Text);
            CheckButtons(actions, "back");
            typeof(PreviewForm).GetMethod("SetChoice", field).Invoke(form, new object[] { false });
#endif
        }
    }

    private static void PumpUntil(Func<bool> condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0, int timeoutMs = 2000)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && elapsed.ElapsedMilliseconds < timeoutMs)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(5);
        }
        Equal(true, condition(), line);
    }

    private static void CheckButtons(Control actions, params string[] keys)
    {
        actions.PerformLayout();
        var buttons = actions.Controls.OfType<Button>().Where(button => button.Visible)
            .OrderBy(button => button.Top).ToArray();
        if (keys.Length != buttons.Length)
            throw new Exception("Expected buttons " + String.Join(", ", keys) + ". Visible buttons: " +
                String.Join(", ", buttons.Select(button => button.Text)) +
                " Total controls " + actions.Controls.Count + ", visible " + actions.Visible +
                ", caller " + new System.Diagnostics.StackTrace().GetFrame(1).GetILOffset());
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            Equal(false, button.UseCompatibleTextRendering);
            using (var surface = new Bitmap(button.Width, button.Height))
                button.DrawToBitmap(surface, new Rectangle(Point.Empty, button.Size));
            Equal(Strings.Get(keys[i]), button.Text);
            Equal(buttons[0].Size, button.Size);
            Equal(ContentAlignment.MiddleCenter, button.TextAlign);
            Size text = TextRenderer.MeasureText(button.Text, button.Font);
            if (button.Width < text.Width + 16 || button.Height < text.Height + 8)
                throw new Exception(String.Format("{0}: button {1} is too small for label {2}.", button.Text, button.Size, text));
        }
    }

    private static void Equal(object expected, object actual, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!Object.Equals(expected, actual))
            throw new Exception(String.Format("Expected {0}, received {1} at test line {2}", expected, actual, line));
    }
}
