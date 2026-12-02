using System.Text;
using System.Text.Json;

namespace Finesse.Compatibility;

/// <summary>
/// INTERNAL source-first Finesse adapter that stitches together the ACTUAL
/// Step1-7 receipt objects with independently ported native Steps 8, 10, 11.
/// It is deliberately not reachable through any published executable or GUI.
/// No public entrypoint, SDK end-user dependency or live hardware test is
/// implied by successful offline compilation.
/// </summary>
internal sealed class WindowsFullLifecycleActions :
    LifecycleSequence.IWindowsInstallationActions
{
    internal sealed record Settings(
        WindowsPreparationActions.Settings Preparation,
        string VerifiedSignToolExe,
        string VerifiedPortable7ZipReleaseExe,
        string FreshSoftwareWorkspace,
        string FreshSoftwareEvidenceRoot,
        string FreshPrebootRecoveryEvidenceRoot,
        string FreshScopedCleanupEvidenceRoot,
        bool InstallAdrenalin = true);

    public bool InstallAdrenalin => _settings.InstallAdrenalin;

    private readonly Settings _settings;
    private readonly WindowsPreparationActions _preparation;
    private LifecycleSequence.Device? _device;
    private LifecycleSequence.AssignedDriver? _original;
    private LifecycleSequence.Baseline? _baseline;
    private OfficialAmdInstallerVerifier.VerifiedSource? _amd;
    private Amd26111ArchiveExtraction.VerifiedExtraction? _extraction;
    private Amd26111TwoPhasePreparation.PreparationReceipt? _candidate;
    private Amd26111UnsignedCatalogGenerator.Result? _unsignedResult;
    private LifecycleSequence.GeneratedCatalog? _unsigned;
    private LifecycleSequence.BoundDriver? _bound;
    private WindowsStep10Native.Result? _software;
    private bool _prebootObserved;
    private WindowsScopedCleanup.Result? _scopedCleanup;

    internal WindowsFullLifecycleActions(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(settings.Preparation);
        foreach (string path in new[] {
            settings.VerifiedSignToolExe, settings.VerifiedPortable7ZipReleaseExe,
            settings.FreshSoftwareWorkspace, settings.FreshSoftwareEvidenceRoot,
            settings.FreshPrebootRecoveryEvidenceRoot,
            settings.FreshScopedCleanupEvidenceRoot
        })
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (string.IsNullOrWhiteSpace(settings.Preparation.FreshPostbootEvidenceRoot))
            throw new InvalidDataException("FINESSE_FULL_ADAPTER_POSTBOOT_EVIDENCE_ROOT_REQUIRED");
        if (OperatingSystem.IsWindows())
            foreach (string output in new[] { settings.FreshSoftwareWorkspace,
                settings.FreshSoftwareEvidenceRoot, settings.FreshPrebootRecoveryEvidenceRoot,
                settings.FreshScopedCleanupEvidenceRoot })
                FinessePaths.RequireOwnedPath(output);
        _settings = settings;
        _preparation = new WindowsPreparationActions(settings.Preparation);
    }

    public async Task<LifecycleSequence.Device> IdentifyExactDeviceAsync(
        CancellationToken token)
    {
        RequireNotStarted();
        _device = await _preparation.IdentifyExactDeviceAsync(token);
        return _device;
    }

    public async Task<LifecycleSequence.AssignedDriver> InspectAssignedDriverAsync(
        LifecycleSequence.Device device, CancellationToken token)
    {
        RequireSame(_device, device, "GPU_IDENTITY");
        if (_original is not null)
            throw new InvalidOperationException("FINESSE_FULL_ORIGINAL_ALREADY_INSPECTED");
        _original = await _preparation.InspectAssignedDriverAsync(device, token);
        return _original;
    }

    public async Task<LifecycleSequence.Baseline> ExportBaselineAsync(
        LifecycleSequence.Device device,
        LifecycleSequence.AssignedDriver assigned, CancellationToken token)
    {
        RequireSame(_device, device, "EXPORT_DEVICE");
        RequireSame(_original, assigned, "ORIGINAL_RECEIPT");
        if (_baseline is not null)
            throw new InvalidOperationException("FINESSE_FULL_BASELINE_ALREADY_EXPORTED");
        _baseline = await _preparation.ExportBaselineAsync(device, assigned, token);
        // Exact M194/M192 maintenance runs only AFTER the original driver is
        // preserved. No wildcard cleanups, /uninstall, /force, or live trust
        // removal. A maintenance warning is evidence, not an extra install gate.
        try
        {
            _scopedCleanup = await WindowsScopedCleanup.RunAsync(
                device, assigned, _baseline,
                _settings.FreshScopedCleanupEvidenceRoot, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            // Preserve the core installation path even if optional cleanup
            // cannot run (for example stale package is in use). Attempt to
            // record the genuine error without inventing successful cleanup.
            try
            {
                string folder = Path.GetFullPath(_settings.FreshScopedCleanupEvidenceRoot);
                Directory.CreateDirectory(folder);
                await WindowsPostbootRegistration.WriteNewAsync(
                    Path.Combine(folder, "Finesse-ScopedCleanup-Warning-" +
                        Guid.NewGuid().ToString("N") + ".json"), new {
                        Schema = "Finesse.CleanupWarning.v1",
                        Status = "INCOMPLETE_OPTIONAL_CLEANUP",
                        OriginalDriverUnchangedAssumed = false,
                        Error = error.GetType().Name + ": " + error.Message
                    }, CancellationToken.None);
            }
            catch { /* source-verified installation should not be blocked */ }
        }
        return _baseline;
    }

    public async Task<OfficialAmdInstallerVerifier.VerifiedSource>
        AcquireVerifiedAmdInstallerAsync(CancellationToken token)
    {
        if (_baseline is null || _amd is not null)
            throw new InvalidOperationException("FINESSE_FULL_ACQUIRE_OUT_OF_ORDER");
        _amd = await _preparation.AcquireVerifiedAmdInstallerAsync(token);
        return _amd;
    }

    public async Task<Amd26111ArchiveExtraction.VerifiedExtraction>
        ExtractOriginalAmdAsync(
            OfficialAmdInstallerVerifier.VerifiedSource source, CancellationToken token)
    {
        RequireSame(_amd, source, "AUTHENTICATED_AMD_SOURCE");
        if (_extraction is not null)
            throw new InvalidOperationException("FINESSE_FULL_EXTRACT_ALREADY_COMPLETE");
        _extraction = await _preparation.ExtractOriginalAmdAsync(source, token);
        return _extraction;
    }

    public async Task<Amd26111TwoPhasePreparation.PreparationReceipt>
        BuildUnsignedCandidateAsync(
            LifecycleSequence.Device device,
            OfficialAmdInstallerVerifier.VerifiedSource source,
            Amd26111ArchiveExtraction.VerifiedExtraction extracted,
            CancellationToken token)
    {
        RequireSame(_device, device, "PREPARE_DEVICE");
        RequireSame(_amd, source, "PREPARE_AUTHENTICATED_AMD");
        RequireSame(_extraction, extracted, "PREPARE_ORIGINAL_EXTRACT");
        if (_candidate is not null)
            throw new InvalidOperationException("FINESSE_FULL_CANDIDATE_ALREADY_PREPARED");
        _candidate = await _preparation.BuildUnsignedCandidateAsync(
            device, source, extracted, token);
        return _candidate;
    }

    public async Task<LifecycleSequence.GeneratedCatalog>
        GenerateUnsignedCatalogAsync(
            Amd26111TwoPhasePreparation.PreparationReceipt prepared,
            CancellationToken token)
    {
        RequireSame(_candidate, prepared, "GENERATE_CANDIDATE");
        if (_unsignedResult is not null)
            throw new InvalidOperationException("FINESSE_FULL_INF2CAT_ALREADY_GENERATED");

        // Preserve the REAL process exit, stdout/stderr logs and all source
        // hashes. Never fabricate an Inf2Cat.Result from its reduced DTO.
        _unsignedResult = await Amd26111UnsignedCatalogGenerator.GenerateAsync(
            prepared.UnsignedStage, prepared.Candidate,
            FinesseRelease.ParseDesktopManifest(_settings.Preparation.Original194ManifestText),
            FinesseRelease.CandidateManifestHash(prepared.Candidate.Profile), FinesseRelease.Source,
            _settings.Preparation.PinnedInf2CatExePath, token, null);
        _unsigned = new LifecycleSequence.GeneratedCatalog(
            _unsignedResult.UnsignedCatalogPath, _unsignedResult.Sha256,
            _unsignedResult.VerifiedDriverFiles,
            _unsignedResult.CatalogContainsSigners);
        return _unsigned;
    }

    public async Task<LifecycleSequence.BoundDriver>
        SignOnceStageBindAndVerifyDualTrustAsync(
            LifecycleSequence.Device device,
            Amd26111TwoPhasePreparation.PreparationReceipt prepared,
            LifecycleSequence.GeneratedCatalog generated,
            LifecycleSequence.Baseline baseline, CancellationToken token)
    {
        RequireSame(_device, device, "BIND_DEVICE");
        RequireSame(_candidate, prepared, "BIND_CANDIDATE");
        RequireSame(_baseline, baseline, "BIND_RECOVERY_BASELINE");
        RequireSame(_unsigned, generated, "INF2CAT_REAL_RECEIPT");
        if (_unsignedResult is null || _original is null || _bound is not null)
            throw new InvalidOperationException("FINESSE_FULL_BIND_OUT_OF_ORDER");
        var native = await WindowsStep8Native.ExecuteAsync(
            device, _original, baseline, prepared, _unsignedResult,
            _settings.Preparation.Original194ManifestText,
            _settings.VerifiedSignToolExe, token);
        _bound = native.Bound;
        return native.Bound;
    }

    public async Task<LifecycleSequence.PrebootObservation> ObservePrebootAsync(
        LifecycleSequence.Device device,
        LifecycleSequence.BoundDriver bound, CancellationToken token)
    {
        RequireSame(_device, device, "PREBOOT_DEVICE");
        RequireSame(_bound, bound, "PREBOOT_BOUND_DRIVER");
        var observed = await _preparation.ObservePrebootAsync(device, bound, token);
        _prebootObserved = observed.Classification != LifecycleSequence.PrebootState.Reject;
        return observed;
    }

    public async Task<LifecycleSequence.SoftwareResult>
        InstallVerifiedAmdSoftwareAsync(
            OfficialAmdInstallerVerifier.VerifiedSource source,
            LifecycleSequence.BoundDriver bound, CancellationToken token)
    {
        if (!InstallAdrenalin)
            throw new InvalidOperationException("FINESSE_SOFTWARE_NOT_SELECTED");
        RequireSame(_amd, source, "SOFTWARE_VERIFIED_AMD_SOURCE");
        RequireSame(_bound, bound, "SOFTWARE_BOUND_TARGET");
        if (_device is null || _extraction is null || _software is not null)
            throw new InvalidOperationException("FINESSE_FULL_SOFTWARE_OUT_OF_ORDER");
        _software = await WindowsStep10Native.ExecuteAsync(
            _device, bound, source, _extraction,
            _settings.Preparation.Pinned7zrExePath,
            _settings.VerifiedPortable7ZipReleaseExe,
            _settings.FreshSoftwareWorkspace,
            _settings.FreshSoftwareEvidenceRoot, token);
        return _software.Software;
    }

    public Task<string> ReadPreRebootBootIdentityAsync(CancellationToken token)
    {
        RequireSoftware();
        return _preparation.ReadPreRebootBootIdentityAsync(token);
    }

    public Task<LifecycleSequence.RegisteredPostboot> RegisterPostbootAsync(
        LifecycleSequence.PendingPostboot pending,
        LifecycleSequence.AssignedDriver original,
        LifecycleSequence.Baseline baseline, CancellationToken token)
    {
        RequireSoftware();
        RequireSame(_original, original, "REGISTER_ORIGINAL_DRIVER");
        RequireSame(_baseline, baseline, "REGISTER_BASELINE");
        if (pending.InstallAdrenalin != InstallAdrenalin ||
            _device is null || _bound is null || _amd is null ||
            !string.Equals(pending.InstanceId, _device.InstanceId,
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(pending.ExactHardwareId, _device.ExactHardwareId,
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(pending.ExpectedPublishedInf, _bound.PublishedInf,
                StringComparison.OrdinalIgnoreCase) ||
            pending.ExpectedDriverVersion != _bound.TargetDriverVersion ||
            pending.ExpectedMainCatalogSha256 != _bound.MainSignedCatalogSha256 ||
            pending.ExpectedInstallerSha256 != _amd.Sha256)
            throw new InvalidDataException("FINESSE_FULL_POSTBOOT_TICKET_NOT_ACTUAL_BOUND_DEVICE");
        PostbootTicketContract.RequireValid(pending);
        return _preparation.RegisterPostbootAsync(pending, original, baseline, token);
    }

    public Task RequestSingleRestartAsync(
        LifecycleSequence.RegisteredPostboot registration,
        CancellationToken token)
    {
        RequireSoftware();
        return _preparation.RequestSingleRestartAsync(registration, token);
    }

    public async Task<LifecycleSequence.RecoveryResult>
        RestoreBaselineAfterPrebootFailureAsync(
            LifecycleSequence.Device device,
            LifecycleSequence.AssignedDriver original,
            LifecycleSequence.Baseline baseline, CancellationToken token)
    {
        RequireSame(_device, device, "ROLLBACK_DEVICE");
        RequireSame(_original, original, "ROLLBACK_ORIGINAL_DRIVER");
        RequireSame(_baseline, baseline, "ROLLBACK_EXPORTED_BASELINE");
        if (_bound is null)
            throw new InvalidOperationException("FINESSE_FULL_ROLLBACK_BEFORE_BIND");

        // A failed or full evidence volume must not prevent an actual
        // verified-original rollback. Attempt immutable diagnostic receipts
        // before and after native recovery, but make recovery independent
        // of the ability to create a JSON file.
        string recoveryId = Guid.NewGuid().ToString("N");
        string root = Path.GetFullPath(_settings.FreshPrebootRecoveryEvidenceRoot);
        async Task RecordAsync(string phase, object data)
        {
            try
            {
                Directory.CreateDirectory(root);
                await WindowsPostbootRegistration.WriteNewAsync(
                    Path.Combine(root, "Finesse-Preboot-Recovery-" +
                        recoveryId + "-" + phase + ".json"),
                    data, CancellationToken.None);
            }
            catch { /* a logging error must not suppress driver recovery */ }
        }
        await RecordAsync("Started", new {
            Schema = "Finesse.PrebootRecoveryStarted.v1",
            OriginalInf = original.PublishedInf,
            OriginalVersion = original.Version,
            BoundInf = _bound.PublishedInf,
            BoundVersion = _bound.TargetDriverVersion,
            RecoveryRequested = true, ExtraRestartRequested = false
        });
        try
        {
            var recovery = await WindowsNativeBind.RestoreAfterPrebootFailureAsync(
                device, _bound, original, baseline, token);
            await RecordAsync("Result", new {
                Schema = "Finesse.PrebootRecoveryResult.v1",
                Native = recovery,
                ActualBaselineCode0Confirmed = recovery.ConfirmedCode0,
                ExtraRestartRequested = false
            });
            return new LifecycleSequence.RecoveryResult(
                recovery.ConfirmedCode0, recovery.ObservedInf,
                recovery.ObservedProblemCode is null ? null :
                    checked((int)recovery.ObservedProblemCode.Value));
        }
        catch (Exception error)
        {
            await RecordAsync("Error", new {
                Schema = "Finesse.PrebootRecoveryError.v1",
                Failure = error.GetType().Name + ": " + error.Message,
                RecoveryVerified = false, ExtraRestartRequested = false
            });
            throw;
        }
    }

    private void RequireNotStarted()
    {
        if (_device is not null)
            throw new InvalidOperationException("FINESSE_FULL_DEVICE_ALREADY_IDENTIFIED");
    }

    private void RequireSoftware()
    {
        if (!InstallAdrenalin)
        {
            if (_bound is null || !_prebootObserved)
                throw new InvalidOperationException("FINESSE_DRIVER_ONLY_NOT_VERIFIED_BEFORE_RESTART");
            return;
        }
        if (_software is null || !_software.Software.InstalledAndVerified ||
            !_software.Installed.InstalledAndVerified)
            throw new InvalidOperationException("FINESSE_FULL_SOFTWARE_NOT_VERIFIED_BEFORE_RESTART");
    }

    private static void RequireSame<T>(T? actual, T requested, string field)
        where T : class
    {
        if (actual is null || !ReferenceEquals(actual, requested))
            throw new InvalidDataException("FINESSE_FULL_RECEIPT_OBJECT_DRIFT_" + field);
    }
}
