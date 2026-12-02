using System.Globalization;
using System.Diagnostics;

namespace Finesse.Compatibility;

/// <summary>
/// Frozen M182/M191 one-reboot ticket identity. This is pure and testable
/// without installing, rebooting or observing a GPU.
/// </summary>
public static class PostbootTicketContract
{
    public const string ResumeArgument = "--postboot";
    internal const string LegacyResumeArgument = "--m195-postboot";
    public const string StateFileName = "Finesse-Postboot-State.json";
    internal const string LegacyStateFileName = "M195-Postboot-State.json";
    public const string ExecutableName = "Finesse.exe";
    public static string TaskPrefix => $"Finesse-{FinesseRelease.Version}-Postboot-";
    internal const string LegacyTaskPrefix = "Finesse-M195-Postboot-";

    public static void RequireValid(LifecycleSequence.PendingPostboot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!Guid.TryParseExact(state.TransactionId, "N", out Guid id) ||
            !string.Equals(id.ToString("N"), state.TransactionId,
                StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(state.InstanceId) ||
            HandheldProfiles.Resolve(state.ExactHardwareId) is null ||
            !string.Equals(state.ExpectedDriverVersion,
                FinesseRelease.Source.DriverVersion,
                StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(state.OriginalDriverVersion) ||
            !IsSha(state.ExpectedInstallerSha256) ||
            !string.Equals(state.ExpectedInstallerSha256,
                FinesseRelease.Source.InstallerSha256,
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
    /// Require the fixed name used only inside the protected postboot staging
    /// directory, so state and task paths have one canonical representation.
    /// </summary>
    public static void RequireFinesseHostPath(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        if (!string.Equals(Path.GetFileName(executable), ExecutableName,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_POSTBOOT_NOT_ACTUAL_FINESSE_EXE");
    }

    /// <summary>
    /// Verify the currently running product image without depending on its
    /// download filename. Its exact process path is hashed and copied into the
    /// protected staging directory as Finesse.exe before postboot registration.
    /// </summary>
    public static void RequireFinesseHostImage(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        if (!string.Equals(Path.GetExtension(executable), ".exe",
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_POSTBOOT_NOT_ACTUAL_FINESSE_EXE");
        FileVersionInfo identity;
        try { identity = FileVersionInfo.GetVersionInfo(executable); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new InvalidDataException("FINESSE_POSTBOOT_HOST_IDENTITY_UNAVAILABLE", error);
        }
        if (!string.Equals(identity.ProductName, "Finesse", StringComparison.OrdinalIgnoreCase))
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
        // with small clock/runtime jitter ignored (M182 threshold: >30 s).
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
