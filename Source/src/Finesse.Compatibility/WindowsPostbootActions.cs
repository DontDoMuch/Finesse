using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Finesse.Compatibility;

/// <summary>
/// M191/M182 first-observation-before-recovery port. This is internal and
/// not called by any GUI or startup route until the completed EXE has a
/// verified postboot resume dispatch. No automatic reboot here.
/// </summary>
internal sealed class WindowsPostbootActions : LifecycleSequence.IPostbootActions
{
    private readonly WindowsPostbootRegistration.DurableState _state;
    private readonly string _reports;
    private string? _firstFile;
    private LifecycleSequence.PostbootObservation? _first;
    private WindowsGpuInventory.ExactGpu? _observed;
    private string? _inventoryError;

    internal WindowsPostbootActions(
        WindowsPostbootRegistration.DurableState state,
        string reports)
    {
        ArgumentNullException.ThrowIfNull(state);
        PostbootTicketContract.RequireValid(state.Pending);
        if (!state.TaskReadbackVerified)
            throw new InvalidDataException("FINESSE_STEP12_UNREGISTERED_POSTBOOT_STATE");
        _state = state;
        _reports = Path.GetFullPath(reports);
    }

    internal static async Task<LifecycleSequence.PostbootOutcome> ResumeAsync(
        string executingFinesseExe, CancellationToken token = default,
        IProgress<PostbootEvidenceExporter.ExportResult>? reportProgress = null,
        Action<WindowsPostbootRegistration.DurableState>? verifiedInstallation = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException("FINESSE_POSTBOOT_ADMIN_REQUIRED");
        // The staged SHA-verified executable and exact SID/state are checked
        // BEFORE any Windows PnP or software-state observation.
        var state = await WindowsPostbootRegistration.ReadStagedStateAsync(
            executingFinesseExe, token);
        var folder = Path.GetDirectoryName(Path.GetFullPath(
            executingFinesseExe)) ??
            throw new InvalidDataException("FINESSE_STEP12_STAGED_DIRECTORY_MISSING");
        string reports = Path.Combine(folder, "Reports");
        Directory.CreateDirectory(reports);
        // Do not allow simultaneous elevated resume processes to observe or
        // recover the same transaction. Retain the lock file; the OS releases
        // its exclusive handle even if the process terminates unexpectedly.
        using var transactionLock = new FileStream(
            Path.Combine(folder, "Finesse-Validation.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(Path.Combine(reports, "Finesse-Postboot-Outcome.json")) || File.Exists(Path.Combine(reports, "M195-Postboot-Outcome.json")))
        {
            // A previous run completed and persisted its outcome. If the
            // scheduler did not remove the one-shot task, a later logon may
            // retry TASK CLEANUP ONLY. Never repeat GPU recovery or rewrite
            // the immutable first observation.
            var cleanupOnly = new WindowsPostbootActions(state, reports);
            try { await cleanupOnly.UnregisterTaskAsync(CancellationToken.None); }
            catch (Exception cleanupError)
            {
                try
                {
                    await WindowsPostbootRegistration.WriteNewAsync(
                        Path.Combine(reports, "Finesse-Postboot-ReplayCleanup-" +
                            Guid.NewGuid().ToString("N") + ".json"), new {
                            Schema = "Finesse.PostbootReplayCleanup.v1",
                            TaskName = state.TaskName,
                            Warning = cleanupError.ToString(),
                            AnyDriverRecoveryAttempted = false
                        }, CancellationToken.None);
                }
                catch { /* do not hide completed-outcome status */ }
            }
            throw new InvalidOperationException("FINESSE_STEP12_ALREADY_COMPLETED_NO_REPEAT_RECOVERY");
        }
        // A same-boot invocation must not consume the first observation.
        if (!PostbootTicketContract.IsNewBoot(state.Pending.RegisteredBootIdentity,
                PostbootTicketContract.CurrentBootUtc()))
            throw new InvalidOperationException("FINESSE_POSTBOOT_REBOOT_NOT_OBSERVED");
        // An interrupted validation may already have called native recovery.
        // Preserve all evidence and do not automatically replay that mutation.
        if (Directory.EnumerateFiles(reports, "Finesse-FirstPostboot-*.json").Any() || Directory.EnumerateFiles(reports, "M195-FirstPostboot-*.json").Any() || File.Exists(Path.Combine(reports, "M195-Postboot-Recovery.json")) ||
            File.Exists(Path.Combine(reports, "Finesse-Postboot-Recovery.json")))
            throw new InvalidOperationException("FINESSE_POSTBOOT_INTERRUPTED_REVIEW_REQUIRED");
        var native = new WindowsPostbootActions(state, reports);
        LifecycleSequence.PostbootOutcome outcome;
        try
        {
            outcome = await LifecycleSequence.RunPostbootAsync(
                state.Pending, native, token: token);
            await WindowsPostbootRegistration.WriteNewAsync(
                Path.Combine(reports, "Finesse-Postboot-Outcome.json"), new {
                    Schema = "Finesse.PostbootOutcome.v1",
                    RecordedUtc = DateTimeOffset.UtcNow, Outcome = outcome,
                    FirstEvidenceFile = native._firstFile,
                    RecoveryAttempted = outcome.Recovery is not null,
                    NoAdditionalRebootRequested = true
                }, CancellationToken.None);
        }
        catch (Exception error)
        {
            try
            {
                await WindowsPostbootRegistration.WriteNewAsync(
                    Path.Combine(reports, "Finesse-Postboot-Failure-" +
                        Guid.NewGuid().ToString("N") + ".json"), new {
                        Schema = "Finesse.PostbootError.v1",
                        RecordedUtc = DateTimeOffset.UtcNow,
                        Failure = error.ToString(),
                        FirstEvidenceFile = native._firstFile,
                        FirstObservation = native._first,
                        NoAdditionalRebootRequested = true
                    }, CancellationToken.None);
            }
            catch { /* preserve original failure */ }
            // Once a real reboot and the immutable first snapshot exist,
            // failure must not leave the elevated postboot task running at
            // every future logon. A same-boot launch keeps the task because
            // no valid postboot transaction has occurred yet.
            if (native._first is not null && native._firstFile is not null &&
                PostbootTicketContract.IsNewBoot(
                    state.Pending.RegisteredBootIdentity, native._first.BootIdentity))
            {
                try { await native.UnregisterTaskAsync(CancellationToken.None); }
                catch (Exception cleanupError)
                {
                    try
                    {
                        await WindowsPostbootRegistration.WriteNewAsync(
                            Path.Combine(reports, "Finesse-Postboot-FailedCleanupWarning.json"), new {
                                Schema = "Finesse.PostbootFailedCleanupWarning.v1",
                                TaskName = state.TaskName,
                                Failure = cleanupError.ToString()
                            }, CancellationToken.None);
                    }
                    catch { /* retain the original transaction failure */ }
                }
            }
            // Export the first-failure evidence for troubleshooting, but do
            // not let a download failure hide the original postboot failure.
            if (native._firstFile is not null && File.Exists(native._firstFile))
            {
                try
                {
                    var failedExport = await PostbootEvidenceExporter.ExportAsync(
                        reports, state.Pending.TransactionId,
                        token: CancellationToken.None,
                        prebootSessionDirectory: state.SourceSessionWorkspace);
                    reportProgress?.Report(failedExport);
                }
                catch { /* original failure and first snapshot remain immutable */ }
            }
            throw;
        }
        // The one-shot task is removed AFTER the original first observation,
        // postboot result and any recovery evidence have been durably written.
        // Cleanup never edits the signed driver or requests a reboot.
        try { await native.UnregisterTaskAsync(CancellationToken.None); }
        catch (Exception error)
        {
            await WindowsPostbootRegistration.WriteNewAsync(
                Path.Combine(reports, "Finesse-Postboot-CleanupWarning.json"), new {
                    Schema = "Finesse.PostbootCleanupWarning.v1",
                    Warning = error.ToString(), TaskName = state.TaskName
                }, CancellationToken.None);
        }
        // Deliver a SHA-256-checkable ZIP in Downloads/Finesse/Reports. The
        // result remains authoritative even if a user's Downloads folder is
        // redirected, protected or unavailable; report export is diagnostic.
        try
        {
            PostbootEvidenceExporter.ExportResult exported =
                await PostbootEvidenceExporter.ExportAsync(
                    reports, state.Pending.TransactionId,
                    token: CancellationToken.None,
                    prebootSessionDirectory: state.SourceSessionWorkspace);
            reportProgress?.Report(exported);
            await WindowsPostbootRegistration.WriteNewAsync(
                Path.Combine(reports, "Finesse-ReportExport.json"), new {
                    Schema = "Finesse.PostbootReportExport.v1",
                    exported.ZipFile, exported.ZipSha256,
                    exported.FilesIncluded, exported.PrebootFilesIncluded,
                    exported.OmittedFiles, exported.PrebootSourceAvailable,
                    exported.PrebootSourceRequested, exported.IsPartial,
                    exported.Sha256Sidecar
                }, CancellationToken.None);
            try
            {
                var inventory = outcome.TargetDriverConfirmed
                    ? FinesseRuntimeCleanup.RemoveDisposableExtractions(
                        state.SourceSessionWorkspace, exported)
                    : new FinesseRuntimeCleanup.Result([], ["Target not confirmed; all extraction data retained"]);
                await WindowsPostbootRegistration.WriteNewAsync(
                    Path.Combine(reports, "Finesse-CleanupInventory.json"), new {
                        state.Pending.TransactionId, inventory.Removed,
                        inventory.Warnings, DeletionPerformed = inventory.Removed.Length > 0,
                        RecoveryBackupMetadataPreserved = true,
                        RedundantBackupFilesRemovedOnlyAfterFullHashVerification = true,
                        StagedExecutableRetained = true
                    }, CancellationToken.None);
            }
            catch (Exception cleanupError)
            {
                try
                {
                    await WindowsPostbootRegistration.WriteNewAsync(
                        Path.Combine(reports, "Finesse-CleanupInventoryWarning.json"), new {
                            Warning = cleanupError.Message, DeletionCompleted = false
                        }, CancellationToken.None);
                }
                catch { /* diagnostic only */ }
            }
        }
        catch (Exception reportError)
        {
            try
            {
                await WindowsPostbootRegistration.WriteNewAsync(
                    Path.Combine(reports, "Finesse-ReportExportWarning.json"), new {
                        Schema = "Finesse.PostbootReportExportWarning.v1",
                        Failure = reportError.GetType().Name + ": " + reportError.Message,
                        GpuVerificationNotChanged = true
                    }, CancellationToken.None);
            }
            catch { /* diagnostic issue cannot change Code0 outcome */ }
        }
        if (outcome.TargetDriverConfirmed)
            verifiedInstallation?.Invoke(state);
        return outcome;
    }

    public async Task<LifecycleSequence.PostbootObservation>
        CaptureFirstObservationAsync(
            LifecycleSequence.PendingPostboot pending, CancellationToken token)
    {
        if (pending != _state.Pending || _first is not null)
            throw new InvalidDataException("FINESSE_STEP12_FIRST_CAPTURE_WRONG_TRANSACTION");
        token.ThrowIfCancellationRequested();
        string boot = PostbootTicketContract.CurrentBootUtc();
        IReadOnlyList<WindowsGpuInventory.ObservedDisplay> inventory = [];
        try
        {
            inventory = await WindowsGpuInventory.EnumerateAsync(token);
            _observed = WindowsGpuInventory.RequireUniqueExactGpu(inventory);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _inventoryError = error.GetType().Name + ": " + error.Message;
        }
        bool software = WindowsAmdSettingsMsiIdentity.ExactTargetInstalled() &&
            File.Exists(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                AmdSettings26111.NativeFrontendRelative.Replace('/',
                    Path.DirectorySeparatorChar)));
        var first = new LifecycleSequence.PostbootObservation(
            _observed?.Display.InstanceId ?? "",
            _observed?.Display.PublishedInf ?? "",
            _observed?.Display.Version ?? "",
            checked((int)(_observed?.Display.ProblemCode ?? 0xFFFFFFFFu)),
            software, boot);
        string evidence = Path.Combine(_reports, "Finesse-FirstPostboot-" +
            Guid.NewGuid().ToString("N") + ".json");
        // The first snapshot is immutable. Do not rewrite the same file after
        // rollback; keep separate recovery and outcome receipts.
        await WindowsPostbootRegistration.WriteNewAsync(evidence, new {
            Schema = "Finesse.FirstPostbootSnapshot.v1",
            TimestampUtc = DateTimeOffset.UtcNow,
            TransactionId = pending.TransactionId,
            OriginalBootUtc = pending.RegisteredBootIdentity,
            FirstObservedBootUtc = boot,
            ActuallyRebooted = PostbootTicketContract.IsNewBoot(
                pending.RegisteredBootIdentity, boot),
            FirstGpu = first,
            FirstService = _observed?.Display.Service,
            FirstDeviceNodeStatus = _observed?.Display.DevNodeStatus,
            FirstHardwareIds = _observed?.Display.HardwareIds,
            InventoryError = _inventoryError,
            ExpectedProfile = pending.ExactHardwareId,
            ExpectedDriverInf = pending.ExpectedPublishedInf,
            ExpectedDriverVersion = pending.ExpectedDriverVersion,
            OriginalInf = pending.OriginalPublishedInf,
            OriginalVersion = pending.OriginalDriverVersion,
            RecoveryAttempted = false,
            RestartRequested = false,
            GpuEnumerationCount = inventory.Count
        }, CancellationToken.None);
        _firstFile = evidence;
        _first = first;
        return first;
    }

    public async Task<LifecycleSequence.RecoveryResult> RecoverBaselineAsync(
        LifecycleSequence.PendingPostboot pending,
        LifecycleSequence.PostbootObservation first, CancellationToken token)
    {
        if (pending != _state.Pending || _first is null || first != _first ||
            _firstFile is null || !File.Exists(_firstFile) ||
            !PostbootTicketContract.IsNewBoot(
                pending.RegisteredBootIdentity, first.BootIdentity))
            throw new InvalidDataException("FINESSE_STEP12_NO_IMMUTABLE_FIRST_REBOOT_SNAPSHOT");
        token.ThrowIfCancellationRequested();
        string status = "RECOVERY_NOT_STARTED";
        bool restored = false;
        string? restoredInf = null;
        int? problemCode = null;
        object? nativeReceipt = null;
        try
        {
            var current = WindowsGpuInventory.RequireUniqueExactGpu(
                await WindowsGpuInventory.EnumerateAsync(token));
            if (current.Profile != HandheldProfiles.Resolve(pending.ExactHardwareId) ||
                !string.Equals(current.Display.InstanceId, pending.InstanceId,
                    StringComparison.OrdinalIgnoreCase))
            {
                status = "RECOVERY_PHYSICAL_GPU_CHANGED_NO_BIND";
            }
            else if (current.Display.ProblemCode == 0 &&
                     string.Equals(current.Display.PublishedInf,
                         pending.OriginalPublishedInf,
                         StringComparison.OrdinalIgnoreCase) &&
                     current.Display.Version == pending.OriginalDriverVersion)
            {
                status = "BASELINE_ALREADY_HEALTHY_CODE0";
                restored = true;
                restoredInf = current.Display.PublishedInf;
                problemCode = 0;
            }
            else
            {
                string? hardwareId = WindowsGpuInventory.SelectRecoveryHardwareId(current);
                if (hardwareId is null)
                {
                    status = "RECOVERY_BIND_HARDWARE_ID_NOT_PRESENT";
                }
                else
                {
                    var recovery = await WindowsNativeBind
                        .RestoreAfterPostbootFailureAsync(pending, hardwareId, current);
                    nativeReceipt = recovery;
                    status = recovery.Status;
                    restored = recovery.ConfirmedCode0;
                    restoredInf = recovery.ObservedInf;
                    problemCode = recovery.ObservedProblemCode is null
                        ? null : checked((int)recovery.ObservedProblemCode.Value);
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            status = "RECOVERY_EXCEPTION_UNVERIFIED:" +
                error.GetType().Name + ": " + error.Message;
        }
        await WindowsPostbootRegistration.WriteNewAsync(
            Path.Combine(_reports, "Finesse-Postboot-Recovery.json"), new {
                Schema = "Finesse.PostbootRecovery.v1",
                Status = status, FirstEvidenceFile = _firstFile,
                FirstGpu = first, RecoveryNativeResult = nativeReceipt,
                OriginalInf = pending.OriginalPublishedInf,
                OriginalDriverVersion = pending.OriginalDriverVersion,
                RestoredAndCode0 = restored, ObservedInf = restoredInf,
                ObservedProblemCode = problemCode,
                ExtraRestartRequested = false,
                TimestampUtc = DateTimeOffset.UtcNow
            }, CancellationToken.None);
        return new(restored, restoredInf, problemCode);
    }

    private Task UnregisterTaskAsync(CancellationToken token) =>
        WindowsPostbootRegistration.UnregisterVerifiedTaskAsync(_state, token);

}
