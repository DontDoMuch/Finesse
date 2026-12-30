using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Finesse.Compatibility;

/// <summary>
/// Read-only diagnostic collection of Finesse postboot JSON/log receipts.
/// Creates a new SHA-256-sidecar ZIP under the existing user's
/// Downloads/Finesse/Reports without altering any evidence source, GPU,
/// Windows trust, MSI installation, scheduled task, or reboot decision.
/// </summary>
internal static class PostbootEvidenceExporter
{
    internal sealed record ExportResult(
        string ZipFile, string ZipSha256, string Sha256Sidecar,
        int FilesIncluded, string TransactionId,
        int PrebootFilesIncluded = 0,
        int OmittedFiles = 0, bool PrebootSourceAvailable = false,
        bool PrebootSourceRequested = false)
    {
        internal bool IsPartial => OmittedFiles != 0 ||
            (PrebootSourceRequested && !PrebootSourceAvailable);
    }

    internal static async Task<ExportResult> ExportAsync(
        string sourceReportsDirectory, string transactionId,
        string? destinationRoot = null, CancellationToken token = default,
        string? prebootSessionDirectory = null)
    {
        if (!Guid.TryParseExact(transactionId, "N", out Guid guid) ||
            !string.Equals(guid.ToString("N"), transactionId,
                StringComparison.Ordinal))
            throw new InvalidDataException("FINESSE_EXPORT_INVALID_TRANSACTION_ID");
        string source = Path.GetFullPath(sourceReportsDirectory);
        RejectReparseAncestors(source);
        if (!Directory.Exists(source))
            throw new DirectoryNotFoundException(source);
        // Preserve the original root filenames for existing postboot reports.
        // Optional preboot receipts live in an admin-owned session workspace;
        // only explicitly named diagnostics are copied. NO .INF/.DAT/.CAT,
        // .DLL/.SYS/.EXE, private keys, driver-store exports or vendor files.
        var included = new List<(string Absolute, string Entry)>();
        bool firstFound = false;
        foreach (string path in Directory.GetFiles(source, "*",
            SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(path);
            if (!IsDiagnosticFile(name) ||
                !(name.StartsWith("Finesse-", StringComparison.Ordinal) || name.StartsWith(LegacyFormat.ReportPrefix, StringComparison.Ordinal)))
                continue;
            included.Add((path, name));
            firstFound |= IsFirstSnapshot(name) &&
                name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        }
        if (!firstFound)
            throw new InvalidDataException("FINESSE_EXPORT_NO_IMMUTABLE_FIRST_SNAPSHOT");

        int prebootIncluded = 0;
        bool prebootAvailable = false;
        if (!string.IsNullOrWhiteSpace(prebootSessionDirectory))
        {
            string preboot = Path.GetFullPath(prebootSessionDirectory);
            RejectReparseAncestors(preboot);
            if (Directory.Exists(preboot))
            {
                prebootAvailable = true;
                var pending = new Stack<string>();
                pending.Push(preboot);
                int scannedDirectories = 0;
                while (pending.Count > 0)
                {
                    token.ThrowIfCancellationRequested();
                    string current = pending.Pop();
                    if (++scannedDirectories > 2000)
                        throw new InvalidDataException("FINESSE_EXPORT_TOO_MANY_SESSION_DIRECTORIES");
                    foreach (string directory in Directory.EnumerateDirectories(current))
                    {
                        RejectReparseAncestors(directory);
                        pending.Push(directory);
                    }
                    foreach (string file in Directory.EnumerateFiles(current, "*",
                        SearchOption.TopDirectoryOnly))
                    {
                        string name = Path.GetFileName(file);
                        if (!IsDiagnosticFile(name) || !IsPrebootReceiptName(name))
                            continue;
                        string relative = Path.GetRelativePath(preboot, file).Replace('\\', '/');
                        if (relative.StartsWith("../", StringComparison.Ordinal) ||
                            relative.StartsWith("/", StringComparison.Ordinal) ||
                            relative.Split('/').Any(segment =>
                                segment is "." or ".." or ""))
                            throw new InvalidDataException("FINESSE_EXPORT_PREBOOT_PATH_ESCAPE");
                        included.Add((file, "Preboot/" + relative));
                        prebootIncluded++;
                    }
                }
            }
        }
        if (included.Count < 1 || included.Count > 500 ||
            included.Select(x => x.Entry).Distinct(
                StringComparer.OrdinalIgnoreCase).Count() != included.Count)
            throw new InvalidDataException("FINESSE_EXPORT_EVIDENCE_COUNT_OR_DUPLICATE");
        included.Sort((x, y) => StringComparer.OrdinalIgnoreCase.Compare(x.Entry, y.Entry));
        // Empty diagnostic streams are valid evidence (e.g. Inf2Cat stderr).
        // Preserve essential postboot receipts first, then bounded optional logs.
        var omitted = new List<object>();
        // Only create ZIP entries after a bounded source read succeeds.
        // Destination write failures remain fatal; never publish truncated entries.
        long totalBytes = 0;
        int actualIncluded = 0;
        bool snapshotIncluded = false;
        prebootIncluded = 0;
        string reports = Path.GetFullPath(destinationRoot ??
            FinessePaths.ReportsRoot());
        RejectReparseAncestors(reports);
        Directory.CreateDirectory(reports);
        string archiveBaseName = "Finesse-26.11.1-Postboot-" + transactionId;
        string finalZip = Path.Combine(reports, archiveBaseName + ".zip");
        string shaFile = Path.Combine(reports, archiveBaseName + ".zip.sha256");
        string temporary = Path.Combine(reports, "." + archiveBaseName +
            "-" + Guid.NewGuid().ToString("N") + ".tmp");
        string temporarySidecar = temporary + ".sha256";
        if (File.Exists(finalZip) || Directory.Exists(finalZip) ||
            File.Exists(shaFile) || Directory.Exists(shaFile))
            throw new IOException("FINESSE_EXPORT_TRANSACTION_ALREADY_PUBLISHED");
        try
        {
            var inventory = new List<object>();
            using (var stream = new FileStream(temporary, FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create,
                leaveOpen: false))
            {
                foreach (var item in included.OrderBy(x =>
                    !IsFirstSnapshot(x.Entry)).ThenBy(x =>
                    x.Entry.StartsWith("Preboot/", StringComparison.Ordinal)))
                {
                    token.ThrowIfCancellationRequested();
                    RejectReparseAncestors(item.Absolute);
                    bool essential = IsFirstSnapshot(item.Entry) &&
                        item.Entry.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
                    byte[] bytes;
                    try
                    {
                        using var input = new FileStream(item.Absolute, FileMode.Open,
                            FileAccess.Read, FileShare.Read);
                        long length = input.Length;
                        if (length > 30_000_000 || totalBytes + length > 120_000_000)
                        {
                            omitted.Add(new { File = item.Entry, Reason = "SIZE_LIMIT", Bytes = (long?)length });
                            continue;
                        }
                        bytes = new byte[checked((int)length)];
                        await input.ReadExactlyAsync(bytes, token);
                        if (input.ReadByte() != -1)
                        {
                            omitted.Add(new { File = item.Entry, Reason = "SOURCE_CHANGED", Bytes = (long?)length });
                            continue;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        omitted.Add(new { File = item.Entry, Reason = "UNAVAILABLE", Bytes = (long?)null });
                        continue;
                    }
                    if (essential && bytes.Length == 0)
                    {
                        omitted.Add(new { File = item.Entry, Reason = "EMPTY_FIRST_SNAPSHOT", Bytes = (long?)0 });
                        continue;
                    }
                    ZipArchiveEntry entry = archive.CreateEntry(item.Entry, CompressionLevel.Optimal);
                    await using (Stream output = entry.Open())
                        await output.WriteAsync(bytes, token);
                    inventory.Add(new { File = item.Entry, Bytes = bytes.LongLength,
                        Sha256 = Convert.ToHexString(SHA256.HashData(bytes)) });
                    totalBytes += bytes.LongLength;
                    actualIncluded++;
                    if (item.Entry.StartsWith("Preboot/", StringComparison.Ordinal)) prebootIncluded++;
                    if (essential) snapshotIncluded = true;
                }
                if (!snapshotIncluded)
                    throw new InvalidDataException("FINESSE_EXPORT_FIRST_SNAPSHOT_UNAVAILABLE");
                ZipArchiveEntry manifest = archive.CreateEntry(
                    "Finesse-Export-Manifest.json", CompressionLevel.Optimal);
                await using Stream outStream = manifest.Open();
                byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
                    Schema = "Finesse.PostbootEvidenceZip.v1",
                    TransactionId = transactionId,
                    CreatedUtc = DateTimeOffset.UtcNow,
                    SourceEvidencePreserved = true,
                    PrebootSourceAvailable = prebootAvailable,
                    PrebootSourceRequested = !string.IsNullOrWhiteSpace(prebootSessionDirectory),
                    PrebootFilesIncluded = prebootIncluded,
                    PostbootFilesIncluded = actualIncluded - prebootIncluded,
                    NoDriverOrSoftwareMutation = true,
                    VendorDriverBinariesIncluded = false,
                    OmittedFiles = omitted,
                    Files = inventory
                }, new JsonSerializerOptions { WriteIndented = true }));
                await outStream.WriteAsync(json, token);
            }
            string zipSha;
            using (FileStream zipBytes = File.OpenRead(temporary))
                zipSha = Convert.ToHexString(SHA256.HashData(zipBytes));
            // Prepare both files before publishing either. The two final
            // renames cannot be one atomic filesystem transaction.
            byte[] sidecar = Encoding.UTF8.GetBytes(
                zipSha + "  " + Path.GetFileName(finalZip) + "\n");
            await using (var output = new FileStream(temporarySidecar,
                FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await output.WriteAsync(sidecar, token);
                await output.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            PublishPreparedPair(temporary, temporarySidecar, finalZip, shaFile);
            return new ExportResult(finalZip, zipSha,
                shaFile, actualIncluded, transactionId, prebootIncluded,
                omitted.Count, prebootAvailable,
                !string.IsNullOrWhiteSpace(prebootSessionDirectory));
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
            if (File.Exists(temporarySidecar))
                File.Delete(temporarySidecar);
        }
    }

    // No overwrite of either destination. If the second rename fails,
    // remove only the sidecar created by this invocation, and only if its
    // bytes are still identical. A crash between moves may leave an orphan.
    internal static void PublishPreparedPair(string preparedZip,
        string preparedSidecar, string finalZip, string finalSidecar)
    {
        byte[] expected = File.ReadAllBytes(preparedSidecar);
        if (expected.Length > 4096)
            throw new InvalidDataException("FINESSE_EXPORT_SIDECAR_SIZE");
        File.Move(preparedSidecar, finalSidecar, overwrite: false);
        try
        {
            File.Move(preparedZip, finalZip, overwrite: false);
        }
        catch
        {
            try
            {
                // Publication directories are user-accessible. Never follow a
                // reparse point or remove a changed file during compensation.
                RejectReparseAncestors(finalSidecar);
                using (var current = new FileStream(finalSidecar, FileMode.Open,
                    FileAccess.Read, FileShare.Read))
                {
                    if (current.Length != expected.Length) throw new IOException();
                    byte[] actual = new byte[expected.Length];
                    current.ReadExactly(actual);
                    if (!actual.AsSpan().SequenceEqual(expected)) throw new IOException();
                }
                File.Delete(finalSidecar);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Preserve the original publication error and source evidence.
            }
            throw;
        }
    }

    private static bool IsDiagnosticFile(string name) =>
        name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);

    private static bool IsPrebootReceiptName(string name) =>
        name.StartsWith("Finesse-", StringComparison.Ordinal) ||
        name.StartsWith(LegacyFormat.ReportPrefix, StringComparison.Ordinal) ||
        name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("SelectedOriginalAMD.txt", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("7zr-stdout.txt", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("7zr-stderr.txt", StringComparison.OrdinalIgnoreCase);

    private static void RejectReparseAncestors(string path)
    {
        string? cursor = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(cursor))
        {
            if ((Directory.Exists(cursor) || File.Exists(cursor)) &&
                (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FINESSE_EXPORT_REPARSE_FILE_OR_DIRECTORY");
            string? parent = Path.GetDirectoryName(cursor);
            if (string.Equals(cursor, parent, StringComparison.OrdinalIgnoreCase))
                break;
            cursor = parent;
        }
    }
    private static bool IsFirstSnapshot(string name) =>
        name.StartsWith("Finesse-FirstPostboot-", StringComparison.Ordinal) ||
        name.StartsWith(LegacyFormat.FirstReport, StringComparison.Ordinal);

}
