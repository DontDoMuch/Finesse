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
        var contract = OfficialAmd26111SourceContract.VerifiedFrozenM194;
        var errors = new List<string>();
        try
        {
            string source = Path.Combine(root, "OfficialAmdDownload", contract.InstallerFileName);
            string destination = Path.Combine(FinessePaths.AmdCacheRoot(), contract.InstallerFileName);
            await CopyVerifiedAsync(source, destination, contract.InstallerSha256, token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add("AMD cache: " + ex.Message);
        }
        foreach (var pin in M195PinnedToolBootstrap.FrozenDownloadPins)
        {
            try
            {
                string source = Path.Combine(root, "Tools", pin.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                string destination = Path.Combine(FinessePaths.ToolCacheRoot(), pin.Sha256, pin.Name);
                await CopyVerifiedAsync(source, destination, pin.Sha256, token);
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

    private static async Task CopyVerifiedAsync(string source, string destination,
        string expected, CancellationToken token)
    {
        RejectReparseAncestors(source);
        RejectReparseAncestors(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        RejectReparseAncestors(destination);
        if (File.Exists(destination))
        {
            using var existing = File.OpenRead(destination);
            if (Convert.ToHexString(await SHA256.HashDataAsync(existing, token)) == expected)
                return;
        }
        string part = destination + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var input = File.OpenRead(source))
            await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(output, token);
            using (var check = File.OpenRead(part))
                if (Convert.ToHexString(await SHA256.HashDataAsync(check, token)) != expected)
                    throw new InvalidDataException("FINESSE_RETENTION_COPY_HASH_MISMATCH");
            File.Move(part, destination, overwrite: false);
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
