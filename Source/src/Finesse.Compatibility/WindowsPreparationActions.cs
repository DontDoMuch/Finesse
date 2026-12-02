namespace Finesse.Compatibility;

/// <summary>
/// Concrete Windows implementation of Steps 1-7 and the independently
/// source-verified Step 11 registration/reboot adapter. Live Steps 8, 10 and
/// 12 remain disconnected pending whole-lifecycle source parity. A standalone
/// preparation call cannot bind/sign/install software or schedule a reboot.
/// </summary>
public sealed class WindowsPreparationActions :
    LifecycleSequence.IWindowsInstallationActions
{
    private readonly Settings _settings;
    private WindowsGpuInventory.ExactGpu? _observed;
    private WindowsPostbootRegistration.Registration? _registeredPostboot;

    public sealed record Settings(
        string FreshRecoveryRoot,
        string FreshOfficialDownloadRoot,
        string FreshOriginalExtractionRoot,
        string FreshUnsignedCandidateRoot,
        string Pinned7zrExePath,
        string PinnedInf2CatExePath,
        string Original194ManifestText,
        string AuthorizedProfilePolicyRows,
        string? LocalOfficialAmdInstaller = null,
        string? FreshPostbootEvidenceRoot = null,
        IProgress<(long Copied, long Total)>? DownloadProgress = null,
        bool UsePersistentAmdCache = false,
        IProgress<(string Phase, int Done, int Total)>? PreparationProgress = null,
        IProgress<(string Phase, long Copied, long Total)>? AcquisitionProgress = null);

    public sealed record PreparedUnsignedReceipt(
        LifecycleSequence.Device Device,
        LifecycleSequence.AssignedDriver Assigned,
        LifecycleSequence.Baseline Baseline,
        OfficialAmdInstallerVerifier.VerifiedSource VerifiedInstaller,
        Amd26111ArchiveExtraction.VerifiedExtraction Source,
        Amd26111TwoPhasePreparation.PreparationReceipt Candidate,
        LifecycleSequence.GeneratedCatalog UnsignedCatalog);

    public WindowsPreparationActions(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.FreshRecoveryRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.FreshOfficialDownloadRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.FreshOriginalExtractionRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.FreshUnsignedCandidateRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.Pinned7zrExePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.PinnedInf2CatExePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.AuthorizedProfilePolicyRows);
        if (OperatingSystem.IsWindows())
        {
            foreach (string output in new[] { settings.FreshRecoveryRoot,
                settings.FreshOfficialDownloadRoot, settings.FreshOriginalExtractionRoot,
                settings.FreshUnsignedCandidateRoot })
                FinessePaths.RequireOwnedPath(output);
            if (settings.FreshPostbootEvidenceRoot is not null)
                FinessePaths.RequireOwnedPath(settings.FreshPostbootEvidenceRoot);
        }
        _ = FinesseRelease.ParseDesktopManifest(settings.Original194ManifestText);
        _settings = settings;
    }

    /// <summary>
    /// Executes real Windows Steps 1-7 ONLY, including recovery export,
    /// verified original AMD source, profile candidate and unsigned catalog.
    /// The result is NOT signed and NOT installable. No pnputil /add-driver,
    /// SetupAPI bind, certificate import or restart is ever requested.
    /// </summary>
    public async Task<PreparedUnsignedReceipt> PrepareUnsignedAsync(
        Action<LifecycleSequence.Step, string>? progress = null,
        CancellationToken token = default)
    {
        void Update(LifecycleSequence.Step step, string text) => progress?.Invoke(step, text);

        Update(LifecycleSequence.Step.IdentifyDevice, "Checking your device");
        var device = await IdentifyExactDeviceAsync(token);
        Update(LifecycleSequence.Step.InspectDriver, "Inspecting the current driver");
        var active = await InspectAssignedDriverAsync(device, token);
        Update(LifecycleSequence.Step.BackupDriver, "Preserving the current graphics driver");
        var baseline = await ExportBaselineAsync(device, active, token);
        if (active.BackupEligible && !baseline.Verified)
            throw new InvalidDataException("FINESSE_ELIGIBLE_BACKUP_NOT_VERIFIED");

        Update(LifecycleSequence.Step.AcquireAmdDriver, "Verifying the AMD installer");
        var installer = await AcquireVerifiedAmdInstallerAsync(token);
        Update(LifecycleSequence.Step.ExtractAmdDriver, "Extracting original AMD files");
        var extracted = await ExtractOriginalAmdAsync(installer, token);
        Update(LifecycleSequence.Step.PrepareDeviceDriver, "Preparing the graphics driver");
        var prepared = await BuildUnsignedCandidateAsync(device, installer, extracted, token);
        Update(LifecycleSequence.Step.GenerateCatalog, "Generating an unsigned catalog");
        var unsignedCatalog = await GenerateUnsignedCatalogAsync(prepared, token);

        return new PreparedUnsignedReceipt(
            device, active, baseline, installer, extracted, prepared, unsignedCatalog);
    }

    public async Task<LifecycleSequence.Device> IdentifyExactDeviceAsync(
        CancellationToken token)
    {
        var displays = await WindowsGpuInventory.EnumerateAsync(token);
        WindowsGpuInventory.ExactGpu gpu =
            WindowsGpuInventory.RequireUniqueExactGpu(displays);
        _observed = gpu;
        return new LifecycleSequence.Device(
            gpu.Display.InstanceId, gpu.Profile.HardwareId, gpu.Profile);
    }

    public Task<LifecycleSequence.AssignedDriver> InspectAssignedDriverAsync(
        LifecycleSequence.Device device, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var gpu = RequireObservedGpu(device);
        if (string.IsNullOrWhiteSpace(gpu.Display.PublishedInf) ||
            string.IsNullOrWhiteSpace(gpu.Display.Version))
            throw new InvalidDataException("FINESSE_NATIVE_ASSIGNED_DRIVER_IDENTITY_MISSING");
        bool eligible = WindowsGpuInventory.EligibleForRecoveryExport(gpu.Display);
        return Task.FromResult(new LifecycleSequence.AssignedDriver(
            gpu.Display.PublishedInf, gpu.Display.Version,
            checked((int)gpu.Display.ProblemCode), eligible,
            eligible ? "Verified healthy OEM INF eligible for export"
                     : "Active driver is not eligible for healthy OEM export"));
    }

    public async Task<LifecycleSequence.Baseline> ExportBaselineAsync(
        LifecycleSequence.Device device,
        LifecycleSequence.AssignedDriver assigned, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(assigned);
        var gpu = RequireObservedGpu(device);
        if (!string.Equals(gpu.Display.PublishedInf, assigned.PublishedInf,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_RECOVERY_ASSIGNED_INF_CHANGED");
        if (!assigned.BackupEligible)
        {
            return new LifecycleSequence.Baseline(null, false, null);
        }
        WindowsRecoveryBaseline.VerifiedExport exported =
            await WindowsRecoveryBaseline.ExportAsync(
                gpu, _settings.FreshRecoveryRoot, token);
        if (exported.VerifiedFiles < 1 ||
            !string.Equals(exported.OriginalInf, assigned.PublishedInf,
                StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(exported.ManifestPath))
            throw new InvalidDataException("FINESSE_RECOVERY_EXPORT_RECEIPT_FAILED");
        return new LifecycleSequence.Baseline(
            exported.PackageDirectory, true, assigned.PublishedInf);
    }

    public Task<OfficialAmdInstallerVerifier.VerifiedSource>
        AcquireVerifiedAmdInstallerAsync(CancellationToken token)
    {
        if (_settings.UsePersistentAmdCache && string.IsNullOrWhiteSpace(_settings.LocalOfficialAmdInstaller))
            return FinesseAmdCache.AcquireAsync(_settings.FreshOfficialDownloadRoot,
                _settings.DownloadProgress, token, _settings.AcquisitionProgress);
        if (!string.IsNullOrWhiteSpace(_settings.LocalOfficialAmdInstaller))
            return FinesseRelease.VerifyAsync(
                _settings.LocalOfficialAmdInstaller, token, _settings.AcquisitionProgress);
        return FinesseRelease.DownloadAsync(
            _settings.FreshOfficialDownloadRoot,
            progress: _settings.DownloadProgress, token: token,
            acquisitionProgress: _settings.AcquisitionProgress);
    }

    public Task<Amd26111ArchiveExtraction.VerifiedExtraction> ExtractOriginalAmdAsync(
        OfficialAmdInstallerVerifier.VerifiedSource source, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Sha256 !=
            FinesseRelease.Source.InstallerSha256)
            throw new InvalidDataException("FINESSE_EXTRACT_RECEIPT_NOT_PINNED_AMD");
        return Amd26111ArchiveExtraction.ExtractAsync(
            source.FullPath, _settings.Pinned7zrExePath,
            _settings.FreshOriginalExtractionRoot,
            FinesseRelease.ParseDesktopManifest(_settings.Original194ManifestText),
            FinesseRelease.Source, FinesseRelease.Is26112 ? FinesseRelease.CatalogSha256 : null,
            token, _settings.PreparationProgress);
    }

    public Task<Amd26111TwoPhasePreparation.PreparationReceipt> BuildUnsignedCandidateAsync(
        LifecycleSequence.Device device,
        OfficialAmdInstallerVerifier.VerifiedSource source,
        Amd26111ArchiveExtraction.VerifiedExtraction extracted,
        CancellationToken token)
    {
        var gpu = RequireObservedGpu(device);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(extracted);
        if (source.Sha256 != FinesseRelease.Source.InstallerSha256 ||
            extracted.OriginalFilesVerified != 194 ||
            extracted.SourceManifestSha256 !=
                FinesseRelease.ManifestSha256)
            throw new InvalidDataException("FINESSE_PREPARE_SOURCE_RECEIPT_INVALID");
        return Amd26111TwoPhasePreparation.VerifyAndStageAsync(
            source.FullPath, extracted.DisplayRoot,
            _settings.Original194ManifestText, _settings.AuthorizedProfilePolicyRows,
            gpu.Profile, _settings.FreshUnsignedCandidateRoot, token, _settings.PreparationProgress);
    }

    public async Task<LifecycleSequence.GeneratedCatalog> GenerateUnsignedCatalogAsync(
        Amd26111TwoPhasePreparation.PreparationReceipt prepared, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        var result = await Amd26111UnsignedCatalogGenerator.GenerateAsync(
            prepared.UnsignedStage, prepared.Candidate,
            FinesseRelease.ParseDesktopManifest(_settings.Original194ManifestText),
            FinesseRelease.CandidateManifestHash(prepared.Candidate.Profile), FinesseRelease.Source,
            _settings.PinnedInf2CatExePath, token, _settings.PreparationProgress);
        return new LifecycleSequence.GeneratedCatalog(
            result.UnsignedCatalogPath, result.Sha256,
            result.VerifiedDriverFiles, result.CatalogContainsSigners);
    }

    private WindowsGpuInventory.ExactGpu RequireObservedGpu(
        LifecycleSequence.Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        WindowsGpuInventory.ExactGpu match = _observed ??
            throw new InvalidOperationException("FINESSE_NATIVE_DEVICE_HAS_NOT_BEEN_IDENTIFIED");
        if (!string.Equals(device.InstanceId, match.Display.InstanceId,
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(device.ExactHardwareId, match.Profile.HardwareId,
                StringComparison.OrdinalIgnoreCase) ||
            device.Profile != match.Profile)
            throw new InvalidDataException("FINESSE_NATIVE_DEVICE_PROFILE_CROSSOVER");
        return match;
    }

    // The user-facing release MUST NOT silently use fake sign/bind/MSI/reboot
    // implementations. These remain explicit until audited native M175/M179
    // and the full AMD Software / first postboot recovery code is ported.
    public Task<LifecycleSequence.BoundDriver> SignOnceStageBindAndVerifyDualTrustAsync(
        LifecycleSequence.Device device,
        Amd26111TwoPhasePreparation.PreparationReceipt prepared,
        LifecycleSequence.GeneratedCatalog generated,
        LifecycleSequence.Baseline baseline, CancellationToken token) =>
        throw new NotSupportedException("FINESSE_NATIVE_SIGN_BIND_DUAL_TRUST_NOT_YET_PORTED");

    public Task<LifecycleSequence.PrebootObservation> ObservePrebootAsync(
        LifecycleSequence.Device device, LifecycleSequence.BoundDriver bound,
        CancellationToken token) =>
        WindowsPrebootObservation.ObserveAsync(device, bound, token);

    public Task<LifecycleSequence.SoftwareResult> InstallVerifiedAmdSoftwareAsync(
        OfficialAmdInstallerVerifier.VerifiedSource source,
        LifecycleSequence.BoundDriver bound, CancellationToken token) =>
        throw new NotSupportedException("FINESSE_NATIVE_ADRENALIN_INSTALL_NOT_YET_PORTED");

    public async Task<LifecycleSequence.RegisteredPostboot> RegisterPostbootAsync(
        LifecycleSequence.PendingPostboot pending,
        LifecycleSequence.AssignedDriver original,
        LifecycleSequence.Baseline baseline, CancellationToken token)
    {
        if (_registeredPostboot is not null)
            throw new InvalidOperationException("FINESSE_STEP11_ALREADY_REGISTERED");
        if (string.IsNullOrWhiteSpace(_settings.FreshPostbootEvidenceRoot))
            throw new NotSupportedException("FINESSE_STEP11_FRESH_EVIDENCE_ROOT_NOT_CONFIGURED");
        WindowsPostbootRegistration.Registration result =
            await WindowsPostbootRegistration.RegisterAsync(
                pending, original, baseline,
                _settings.FreshPostbootEvidenceRoot, token);
        _registeredPostboot = result;
        return result.Result;
    }

    public Task<string> ReadPreRebootBootIdentityAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(PostbootTicketContract.CurrentBootUtc());
    }

    public Task RequestSingleRestartAsync(
        LifecycleSequence.RegisteredPostboot registration, CancellationToken token)
    {
        if (_registeredPostboot is null ||
            registration.TransactionId != _registeredPostboot.Result.TransactionId ||
            !registration.RegistrationVerified)
            throw new InvalidDataException("FINESSE_STEP11_RESTART_WITHOUT_VERIFIED_REGISTRATION");
        return WindowsPostbootRegistration.RequestSingleRestartAsync(
            _registeredPostboot, token);
    }

    public Task<LifecycleSequence.RecoveryResult> RestoreBaselineAfterPrebootFailureAsync(
        LifecycleSequence.Device device,
        LifecycleSequence.AssignedDriver original,
        LifecycleSequence.Baseline baseline, CancellationToken token) =>
        throw new NotSupportedException("FINESSE_NATIVE_PREBOOT_ROLLBACK_NOT_YET_PORTED");
}
