namespace Finesse.Compatibility;

/// <summary>
/// Single-file Finesse.exe startup hook to be called BEFORE starting the GUI.
/// This is internal source integration only: none of the current public tool
/// entrypoints invoke it. The future product host must explicitly call
/// TryHandleAsync(args) at process startup.
/// </summary>
internal static class PostbootDispatch
{
    internal static bool IsExactResumeCommand(IReadOnlyList<string>? args) =>
        args is { Count: 1 } &&
        (string.Equals(args[0], PostbootTicketContract.ResumeArgument,
            StringComparison.Ordinal) ||
         string.Equals(args[0], PostbootTicketContract.LegacyResumeArgument,
            StringComparison.Ordinal));

    /// <returns>
    /// Null for normal GUI startup, otherwise a concrete postboot process exit
    /// code. Returning null must NEVER start an installation automatically.
    /// </returns>
    internal static async Task<int?> TryHandleAsync(
        IReadOnlyList<string> args, CancellationToken token = default,
        IProgress<PostbootEvidenceExporter.ExportResult>? reportProgress = null,
        Action<WindowsPostbootRegistration.DurableState>? verifiedInstallation = null)
    {
        if (!IsExactResumeCommand(args))
            return null;
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Postboot resume requires Windows.");
        string host = Environment.ProcessPath ??
            throw new InvalidDataException("FINESSE_POSTBOOT_RUNNING_EXE_UNAVAILABLE");
        PostbootTicketContract.RequireFinesseHostPath(host);

        var outcome = await WindowsPostbootActions.ResumeAsync(host, token, reportProgress, verifiedInstallation);
        // Only the exact target driver Code0 + verified AMD Software may be
        // represented by zero. A recovered baseline is NOT target success.
        return outcome.Status switch
        {
            LifecycleSequence.PostbootState.TargetConfirmedCode0 => 0,
            LifecycleSequence.PostbootState.TargetFailedRecovered => 20,
            LifecycleSequence.PostbootState.TargetFailedRecoveryUnverified => 21,
            _ => throw new InvalidDataException("FINESSE_POSTBOOT_UNKNOWN_FINAL_OUTCOME")
        };
    }
}
