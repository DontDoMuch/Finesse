using System.Security.Cryptography;
using System.Security.Principal;

namespace Finesse.Compatibility;

/// <summary>Publish user-accessible copies only from the limited user context.
/// These copies are never an authority for automatic recovery.</summary>
internal static class FinesseUserRetention
{
    internal static async Task PublishAsync(string? session, string transactionId,
        CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var identity = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException("FINESSE_RETENTION_REQUIRES_LIMITED_TOKEN");
        if (session is null || !Guid.TryParseExact(transactionId, "N", out _))
            throw new InvalidDataException("FINESSE_RETENTION_INVALID_TRANSACTION");
        string root = Path.GetFullPath(session);
        if (!string.Equals(Path.GetDirectoryName(root), FinessePaths.SessionsRoot(),
            StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_RETENTION_INVALID_SESSION");
        var contract = OfficialAmd26111SourceContract.VerifiedRelease26111;
        var errors = new List<string>();
        try
        {
            string source = Path.Combine(root, "OfficialAmdDownload", contract.InstallerFileName);
            string destination = Path.Combine(FinessePaths.AmdCacheRoot(), contract.InstallerFileName);
            await CopyVerifiedAsync(source, destination, contract.InstallerSha256, token,
                replaceInvalidCache: true, maximumBytes: contract.ExactInstallerBytes,
                exactBytes: contract.ExactInstallerBytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add("AMD cache: " + ex.Message);
        }
        foreach (var pin in PinnedToolBootstrap.FrozenDownloadPins)
        {
            try
            {
                string source = Path.Combine(root, "Tools", pin.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                string destination = Path.Combine(FinessePaths.ToolCacheRoot(), pin.Sha256, pin.Name);
                await CopyVerifiedAsync(source, destination, pin.Sha256, token,
                    replaceInvalidCache: true, maximumBytes: pin.Bytes ?? 100_000_000L,
                    exactBytes: pin.Bytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add("Tool cache " + pin.Name + ": " + ex.Message);
            }
        }
        try
        {
            string backup = Path.Combine(root, "OriginalDriverBackup");
            if (Directory.Exists(backup))
            {
                string manifest = Path.Combine(backup, "SHA256SUMS.txt");
                string dest = Path.Combine(FinessePaths.BackupsRoot(), transactionId);
                string stage = dest + ".partial-" + Guid.NewGuid().ToString("N");
                var lines = await File.ReadAllLinesAsync(manifest, token);
                if (lines.Length is < 1 or > 2000)
                    throw new InvalidDataException("FINESSE_BACKUP_MANIFEST_COUNT");
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in lines)
                {
                    if (line.Length < 67 || line.Substring(64, 2) != "  ")
                        throw new InvalidDataException("FINESSE_BACKUP_MANIFEST_FORMAT");
                    string relative = line[66..];
                    Amd26111SourceInventory.ValidateRelative(relative);
                    if (!seen.Add(relative) || !line[..64].All(Uri.IsHexDigit))
                        throw new InvalidDataException("FINESSE_BACKUP_MANIFEST_ENTRY");
                }
                if (!Directory.Exists(dest))
                {
                    try
                    {
                        Directory.CreateDirectory(stage);
                        foreach (string line in lines)
                        {
                            string relative = line[66..].Replace('/', Path.DirectorySeparatorChar);
                            await CopyVerifiedAsync(
                                Path.Combine(backup, "ExportedDriver", relative),
                                Path.Combine(stage, "ExportedDriver", relative),
                                line[..64], token);
                        }
                        await File.WriteAllLinesAsync(Path.Combine(stage, "SHA256SUMS.txt"), lines, token);
                        Directory.Move(stage, dest);
                    }
                    finally
                    {
                        if (Directory.Exists(stage)) Directory.Delete(stage, true);
                    }
                }
                // Verify against the protected source manifest, never against
                // an independently supplied manifest in the user's cache.
                // Existing unrelated files are not enumerated or deleted.
                string retainedManifest = Path.Combine(dest, "SHA256SUMS.txt");
                RejectReparseAncestors(retainedManifest);
                if (!(await File.ReadAllLinesAsync(retainedManifest, token)).SequenceEqual(lines))
                    throw new InvalidDataException("FINESSE_RETAINED_BACKUP_MANIFEST_MISMATCH");
                foreach (string line in lines)
                {
                    string file = Path.Combine(dest, "ExportedDriver",
                        line[66..].Replace('/', Path.DirectorySeparatorChar));
                    RejectReparseAncestors(file);
                    using var retained = File.OpenRead(file);
                    if (!Convert.ToHexString(await SHA256.HashDataAsync(retained, token))
                        .Equals(line[..64], StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("FINESSE_RETAINED_BACKUP_HASH_MISMATCH");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add("Driver backup: " + ex.Message);
        }
        Directory.CreateDirectory(FinessePaths.ReportsRoot());
        string report = Path.Combine(FinessePaths.ReportsRoot(),
            "Finesse-Retention-" + transactionId + "-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(report, System.Text.Json.JsonSerializer.Serialize(new {
            TransactionId = transactionId, RecordedUtc = DateTimeOffset.UtcNow,
            Warnings = errors, ProtectedOriginalsRetained = true
        }), token);
    }

    // The only production callers permitting replacement are the five pinned
    // cache inputs above. Backup copies retain the default no-overwrite policy.
    internal static async Task CopyVerifiedAsync(string source, string destination,
        string expected, CancellationToken token, bool replaceInvalidCache = false,
        long maximumBytes = long.MaxValue, long? exactBytes = null)
    {
        RejectReparseAncestors(source);
        RejectReparseAncestors(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        RejectReparseAncestors(destination);
        bool existed = File.Exists(destination);
        if (existed)
        {
            using var existing = File.OpenRead(destination);
            if (existing.Length <= maximumBytes &&
                (exactBytes is null || existing.Length == exactBytes) &&
                Convert.ToHexString(await SHA256.HashDataAsync(existing, token))
                    .Equals(expected, StringComparison.OrdinalIgnoreCase))
                return;
            if (!replaceInvalidCache)
                throw new IOException("FINESSE_RETENTION_EXISTING_BACKUP_MISMATCH");
        }
        string part = destination + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var input = File.OpenRead(source))
            {
                if (input.Length > maximumBytes ||
                    (exactBytes is long size && input.Length != size))
                    throw new InvalidDataException("FINESSE_RETENTION_SOURCE_LENGTH_MISMATCH");
                await using var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                byte[] buffer = new byte[1024 * 1024];
                long copied = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, token)) != 0)
                {
                    copied = checked(copied + read);
                    if (copied > maximumBytes)
                        throw new InvalidDataException("FINESSE_RETENTION_SOURCE_LENGTH_MISMATCH");
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                }
                if (exactBytes is long exact && copied != exact)
                    throw new InvalidDataException("FINESSE_RETENTION_SOURCE_LENGTH_MISMATCH");
            }
            using (var check = File.OpenRead(part))
                if (!Convert.ToHexString(await SHA256.HashDataAsync(check, token))
                    .Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("FINESSE_RETENTION_COPY_HASH_MISMATCH");
            token.ThrowIfCancellationRequested();
            RejectReparseAncestors(destination);
            RejectReparseAncestors(part);
            // Only replace a previously observed invalid cache. If a valid
            // cache appeared during copying, retain it rather than rewrite it.
            if (replaceInvalidCache && File.Exists(destination))
            {
                using var current = File.OpenRead(destination);
                if (current.Length <= maximumBytes &&
                    (exactBytes is null || current.Length == exactBytes) &&
                    Convert.ToHexString(await SHA256.HashDataAsync(current, token))
                        .Equals(expected, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            token.ThrowIfCancellationRequested();
            File.Move(part, destination, overwrite: replaceInvalidCache && existed);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }
    private static void RejectReparseAncestors(string path)
    {
        string? current = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FINESSE_RETENTION_REPARSE_PATH");
            current = Path.GetDirectoryName(current);
        }
    }

}
