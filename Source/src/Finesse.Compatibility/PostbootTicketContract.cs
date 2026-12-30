using System.Globalization;

namespace Finesse.Compatibility;

/// <summary>
/// Frozen one-reboot ticket identity. This is pure and testable
/// without installing, rebooting or observing a GPU.
/// </summary>
public static class PostbootTicketContract
{
    public const string ResumeArgument = "--postboot";
    internal static readonly string LegacyResumeArgument = "--"+LegacyFormat.Postboot.ToLowerInvariant()+"-postboot";
    public const string StateFileName = "Finesse-Postboot-State.json";
    internal static readonly string LegacyStateFileName = LegacyFormat.ReportPrefix+"Postboot-State.json";
    public const string ExecutableName = "Finesse.exe";
    public const string TaskPrefix = "Finesse-26.11.1-Postboot-";
    internal static readonly string LegacyTaskPrefix = "Finesse-"+LegacyFormat.ReportPrefix+"Postboot-";

    public static void RequireValid(LifecycleSequence.PendingPostboot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!Guid.TryParseExact(state.TransactionId, "N", out Guid id) ||
            !string.Equals(id.ToString("N"), state.TransactionId,
                StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(state.InstanceId) ||
            HandheldProfiles.Resolve(state.ExactHardwareId) is null ||
            !string.Equals(state.ExpectedDriverVersion,
                OfficialAmd26111SourceContract.VerifiedRelease26111.DriverVersion,
                StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(state.OriginalDriverVersion) ||
            !IsSha(state.ExpectedInstallerSha256) ||
            !string.Equals(state.ExpectedInstallerSha256,
                OfficialAmd26111SourceContract.VerifiedRelease26111.InstallerSha256,
                StringComparison.Ordinal) ||
            !IsSha(state.ExpectedMainCatalogSha256) ||
            !IsBootUtc(state.RegisteredBootIdentity))
            throw new InvalidDataException("FINESSE_POSTBOOT_TICKET_IDENTITY_INVALID");
        _ = WindowsBindIdentity.RequirePublishedOemInf(state.ExpectedPublishedInf);
        _ = WindowsBindIdentity.RequireOriginalInf(state.OriginalPublishedInf);
        if (state.VerifiedBackupDirectory is not null)
            _ = WindowsBindIdentity.RequirePublishedOemInf(state.OriginalPublishedInf);
    }

    /// <summary>
    /// Registering a .NET SDK/dotnet.exe host would stage a binary that cannot
    /// dispatch the postboot argument after the real reboot. Require the
    /// exact single-file product host before creating a scheduled task.
    /// </summary>
    public static void RequireFinesseHostPath(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        if (!string.Equals(Path.GetFileName(executable), ExecutableName,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_POSTBOOT_NOT_ACTUAL_FINESSE_EXE");
    }

    public static bool IsNewBoot(string before, string after)
    {
        if (!DateTimeOffset.TryParseExact(before, "O",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var original) ||
            !DateTimeOffset.TryParseExact(after, "O",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var current))
            return false;
        // The observed Windows boot-time estimate is monotonic over a reboot,
        // with small clock/runtime jitter ignored (threshold: >30 s).
        return (current - original) > TimeSpan.FromSeconds(30);
    }

    public static string TaskName(string transactionId)
    {
        if (!Guid.TryParseExact(transactionId, "N", out var id) ||
            !string.Equals(id.ToString("N"), transactionId, StringComparison.Ordinal))
            throw new InvalidDataException("FINESSE_POSTBOOT_TASK_TRANSACTION_INVALID");
        return TaskPrefix + transactionId;
    }

    internal static bool MatchesTaskName(string name, string transactionId, bool legacy)
    {
        string current = TaskName(transactionId); // validates canonical transaction ID
        return string.Equals(name, legacy ? LegacyTaskPrefix + transactionId : current,
            StringComparison.Ordinal);
    }

    public static string CurrentBootUtc()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows boot identity is required.");
        return (DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(
            Environment.TickCount64)).ToString("O", CultureInfo.InvariantCulture);
    }

    public static bool IsSha(string? hash) =>
        hash is { Length: 64 } && hash.All(Uri.IsHexDigit);

    private static bool IsBootUtc(string value) =>
        DateTimeOffset.TryParseExact(value, "O",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
