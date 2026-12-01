using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace Finesse.Compatibility;

/// <summary>Remove only reproducible extraction data from a completed session.
/// Keep backup metadata, reports and staged executable; remove authenticated redundant copies.</summary>
internal static class FinesseRuntimeCleanup
{
    private static readonly string[] DisposableDirectories =
        ["OriginalAmdExtraction", "SoftwareExtraction", "UnsignedCandidate"];

    internal sealed record Result(string[] Removed, string[] Warnings);

    [SupportedOSPlatform("windows")]
    internal static Result RemoveDisposableExtractions(string? session,
        PostbootEvidenceExporter.ExportResult exported)
    {
        if (session is null) return new([], ["Session unavailable"]);
        string root = Path.GetFullPath(session);
        string name = Path.GetFileName(root);
        if (!string.Equals(Path.GetDirectoryName(root), FinessePaths.SessionsRoot(),
                StringComparison.OrdinalIgnoreCase) ||
            !name.StartsWith("Finesse-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[8..], "N", out _))
            throw new InvalidDataException("FINESSE_CLEANUP_SESSION_IDENTITY_INVALID");
        RequireOrdinaryAncestors(root);
        // Read-only check of the exact archive produced by this invocation.
        // An omitted diagnostic may still be needed from an extraction.
        using (var stream = File.OpenRead(exported.ZipFile))
        {
            if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(
                    exported.ZipSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("FINESSE_CLEANUP_ARCHIVE_CHANGED");
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            using var manifest = JsonDocument.Parse((zip.GetEntry("Finesse-Export-Manifest.json")
                ?? throw new InvalidDataException("FINESSE_CLEANUP_EXPORT_MANIFEST_MISSING")).Open());
            if (manifest.RootElement.GetProperty("TransactionId").GetString() != exported.TransactionId ||
                manifest.RootElement.GetProperty("OmittedFiles").GetArrayLength() != 0 ||
                !manifest.RootElement.GetProperty("PrebootSourceAvailable").GetBoolean())
                return new([], ["Export incomplete; extraction evidence retained"]);
        }
        // The active host holds the Downloads ancestor lease. Only Runtime
        // and its Finesse-owned descendants require privileged ACLs.
        FinesseRuntimeWorkspace.VerifySession(root);
        var removed = new List<string>();
        var warnings = new List<string>();
        foreach (string relative in DisposableDirectories)
        {
            string directory = Path.Combine(root, relative);
            try
            {
                if (!Directory.Exists(directory)) continue;
                // Preflight the complete owned subtree. Never traverse a junction.
                RequireOrdinaryAncestors(directory);
                RequireProtectedAcl(new DirectoryInfo(directory), true);
                var pending = new Stack<string>();
                pending.Push(directory);
                while (pending.Count > 0)
                {
                    string current = pending.Pop();
                    foreach (string entry in Directory.EnumerateFileSystemEntries(current))
                    {
                        FileAttributes attributes = File.GetAttributes(entry);
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException("FINESSE_CLEANUP_REPARSE_ENTRY");
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            RequireProtectedAcl(new DirectoryInfo(entry), true);
                            pending.Push(entry);
                        }
                        else
                        {
                            RequireProtectedAcl(new FileInfo(entry), true);
                        }
                    }
                }
                Directory.Delete(directory, recursive: true);
                if (Directory.Exists(directory))
                    throw new IOException("FINESSE_CLEANUP_DIRECTORY_REMAINS");
                removed.Add(relative);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                warnings.Add(relative + ": " + error.Message);
            }
        }
        // Delete only exact pinned input files, not entire download or tool
        // directories. Retained cache bytes are never executed or modified here.
        var amd = OfficialAmd26111SourceContract.VerifiedRelease26111;
        TryRemoveRedundantInput(
            Path.Combine(root, "OfficialAmdDownload", amd.InstallerFileName),
            () => Path.Combine(FinessePaths.AmdCacheRoot(), amd.InstallerFileName),
            amd.ExactInstallerBytes, amd.InstallerSha256);
        foreach (var pin in PinnedToolBootstrap.FrozenDownloadPins)
        {
            TryRemoveRedundantInput(
                Path.Combine(root, "Tools", pin.RelativePath.Replace('/', Path.DirectorySeparatorChar)),
                () => Path.Combine(FinessePaths.ToolCacheRoot(), pin.Sha256, pin.Name),
                pin.Bytes, pin.Sha256);
        }
        // The extracted SDK/WDK members are reproducible from the pinned
        // packages. Leave the package directories alone, and never remove
        // the extracted tools if their corresponding packages failed retention.
        string extracted = Path.Combine(root, "Tools", "toolchain", "extracted-tools");
        try
        {
            if (Directory.Exists(extracted))
            {
                var packages = PinnedToolBootstrap.FrozenDownloadPins
                    .Where(pin => pin.Name.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (packages.Length != 2)
                    throw new InvalidDataException("FINESSE_CLEANUP_TOOL_PACKAGE_CONTRACT");
                // The exact source package must have been removed by the
                // authenticated duplicate-removal operation above, in this run.
                if (packages.All(pin => removed.Contains(Path.GetRelativePath(root,
                    Path.Combine(root, "Tools", pin.RelativePath.Replace('/', Path.DirectorySeparatorChar))),
                    StringComparer.OrdinalIgnoreCase)))
                {
                    RequireOrdinaryAncestors(extracted);
                    string? parent = Path.GetDirectoryName(extracted);
                    while (parent is not null && !string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
                    {
                        RequireProtectedAcl(new DirectoryInfo(parent), true);
                        parent = Path.GetDirectoryName(parent);
                    }
                    if (parent is null)
                        throw new InvalidDataException("FINESSE_CLEANUP_EXTRACTED_TOOLS_OUTSIDE_SESSION");
                    RequireProtectedAcl(new DirectoryInfo(extracted), true);
                    var pending = new Stack<string>();
                    pending.Push(extracted);
                    while (pending.Count > 0)
                    {
                        foreach (string entry in Directory.EnumerateFileSystemEntries(pending.Pop()))
                        {
                            FileAttributes attributes = File.GetAttributes(entry);
                            if ((attributes & FileAttributes.ReparsePoint) != 0)
                                throw new InvalidDataException("FINESSE_CLEANUP_TOOL_REPARSE_ENTRY");
                            if ((attributes & FileAttributes.Directory) != 0)
                            {
                                RequireProtectedAcl(new DirectoryInfo(entry), true);
                                pending.Push(entry);
                            }
                            else RequireProtectedAcl(new FileInfo(entry), true);
                        }
                    }
                    Directory.Delete(extracted, recursive: true);
                    if (Directory.Exists(extracted))
                        throw new IOException("FINESSE_CLEANUP_EXTRACTED_TOOLS_REMAIN");
                    removed.Add(Path.GetRelativePath(root, extracted));
                }
                else warnings.Add("Extracted tools: retained because package cleanup was not confirmed");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            warnings.Add("Extracted tools: " + error.Message);
        }
        // Prune only the exact directories used for pinned downloads and
        // extracted tools, deepest first. Never recursively delete a parent
        // container or inspect other sessions to discover empty directories.
        var emptyCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string toolsRoot = Path.Combine(root, "Tools");
        foreach (var pin in PinnedToolBootstrap.FrozenDownloadPins)
        {
            string? parent = Path.GetDirectoryName(Path.Combine(toolsRoot,
                pin.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
            while (parent is not null && !string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
            {
                emptyCandidates.Add(parent);
                parent = Path.GetDirectoryName(parent);
            }
        }
        emptyCandidates.Add(Path.Combine(root, "OfficialAmdDownload"));
        foreach (string directory in emptyCandidates.OrderByDescending(p => p.Length))
        {
            try
            {
                if (!Directory.Exists(directory)) continue;
                RequireOrdinaryAncestors(directory);
                string? parent = directory;
                while (parent is not null && !string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
                {
                    RequireProtectedAcl(new DirectoryInfo(parent), true);
                    parent = Path.GetDirectoryName(parent);
                }
                if (parent is null)
                    throw new InvalidDataException("FINESSE_CLEANUP_EMPTY_DIRECTORY_OUTSIDE_SESSION");
                // Non-recursive deletion is itself the final emptiness check.
                if (Directory.EnumerateFileSystemEntries(directory).Any()) continue;
                Directory.Delete(directory, recursive: false);
                removed.Add(Path.GetRelativePath(root, directory));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                warnings.Add(Path.GetRelativePath(root, directory) + ": " + error.Message);
            }
        }
        // The original export is irreplaceable. Only remove individual
        // redundant package files after the complete persistent backup has
        // been verified against the protected manifest. Keep all metadata.
        string backup = Path.Combine(root, "OriginalDriverBackup");
        string packageRoot = Path.Combine(backup, "ExportedDriver");
        if (Directory.Exists(packageRoot))
        {
            var held = new List<FileStream>();
            try
            {
                RequireOrdinaryAncestors(packageRoot);
                RequireProtectedAcl(new DirectoryInfo(backup), true);
                RequireProtectedAcl(new DirectoryInfo(packageRoot), true);
                string manifestPath = Path.Combine(backup, "SHA256SUMS.txt");
                RequireOrdinaryAncestors(manifestPath);
                RequireProtectedAcl(new FileInfo(manifestPath), true);
                string[] lines = File.ReadAllLines(manifestPath);
                if (lines.Length is < 1 or > 2000)
                    throw new InvalidDataException("FINESSE_CLEANUP_BACKUP_MANIFEST_COUNT");
                string retainedRoot = Path.Combine(FinessePaths.BackupsRoot(), exported.TransactionId);
                string retainedManifest = Path.Combine(retainedRoot, "SHA256SUMS.txt");
                RequireOrdinaryAncestors(retainedManifest);
                var manifestHandle = new FileStream(retainedManifest, FileMode.Open, FileAccess.Read, FileShare.Read);
                held.Add(manifestHandle);
                using (var reader = new StreamReader(manifestHandle, leaveOpen: true))
                {
                    var actual = new List<string>();
                    while (reader.ReadLine() is string line)
                    {
                        actual.Add(line);
                        if (actual.Count > lines.Length)
                            throw new InvalidDataException("FINESSE_CLEANUP_BACKUP_MANIFEST_CHANGED");
                    }
                    if (!actual.SequenceEqual(lines))
                        throw new InvalidDataException("FINESSE_CLEANUP_BACKUP_MANIFEST_CHANGED");
                }
                var originals = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in lines)
                {
                    if (line.Length < 67 || line.Substring(64, 2) != "  " || !line[..64].All(Uri.IsHexDigit))
                        throw new InvalidDataException("FINESSE_CLEANUP_BACKUP_MANIFEST_FORMAT");
                    string relative = line[66..];
                    Amd26111SourceInventory.ValidateRelative(relative);
                    if (!seen.Add(relative))
                        throw new InvalidDataException("FINESSE_CLEANUP_BACKUP_DUPLICATE");
                    string source = Path.Combine(packageRoot, relative.Replace('/', Path.DirectorySeparatorChar));
                    string retained = Path.Combine(retainedRoot, "ExportedDriver", relative.Replace('/', Path.DirectorySeparatorChar));
                    RequireOrdinaryAncestors(source);
                    RequireOrdinaryAncestors(retained);
                    string? parent = Path.GetDirectoryName(source);
                    while (parent is not null && !string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
                    {
                        RequireProtectedAcl(new DirectoryInfo(parent), true);
                        parent = Path.GetDirectoryName(parent);
                    }
                    if (parent is null) throw new InvalidDataException("FINESSE_CLEANUP_BACKUP_PATH_ESCAPE");
                    RequireProtectedAcl(new FileInfo(source), true);
                    var copy = new FileStream(retained, FileMode.Open, FileAccess.Read, FileShare.Read);
                    held.Add(copy);
                    using var original = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (copy.Length != original.Length ||
                        !Convert.ToHexString(SHA256.HashData(copy)).Equals(line[..64], StringComparison.OrdinalIgnoreCase) ||
                        !Convert.ToHexString(SHA256.HashData(original)).Equals(line[..64], StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("FINESSE_CLEANUP_BACKUP_HASH_MISMATCH");
                    originals.Add(source);
                }
                // All retained files are held open until removal finishes.
                // Never recursively remove the backup or its evidence.
                foreach (string original in originals)
                {
                    File.Delete(original);
                    removed.Add(Path.GetRelativePath(root, original));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or InvalidDataException or CryptographicException or System.Runtime.InteropServices.COMException)
            {
                warnings.Add("Protected backup duplicate cleanup: " + error.Message);
            }
            finally
            {
                foreach (var handle in held) handle.Dispose();
            }
        }
        return new(removed.ToArray(), warnings.ToArray());

        void TryRemoveRedundantInput(string source, Func<string> cachePath,
            long? expectedBytes, string expectedHash)
        {
            string relative = Path.GetRelativePath(root, source);
            try
            {
                if (!File.Exists(source)) return;
                RequireOrdinaryAncestors(source);
                string? current = Path.GetDirectoryName(source);
                while (current is not null && !string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
                {
                    RequireProtectedAcl(new DirectoryInfo(current), true);
                    current = Path.GetDirectoryName(current);
                }
                if (current is null)
                    throw new InvalidDataException("FINESSE_CLEANUP_INPUT_OUTSIDE_SESSION");
                RequireProtectedAcl(new FileInfo(source), true);
                string retained = cachePath();
                if (!File.Exists(retained))
                {
                    warnings.Add(relative + ": persistent cache missing; retained original");
                    return;
                }
                RequireOrdinaryAncestors(retained);
                // Hold a read handle denying writes and deletion of the retained
                // copy throughout source verification and removal.
                using var cache = new FileStream(retained, FileMode.Open, FileAccess.Read, FileShare.Read);
                long maximum = expectedBytes ?? 100_000_000L;
                if (cache.Length > maximum ||
                    (expectedBytes is long exact && cache.Length != exact) ||
                    !Convert.ToHexString(SHA256.HashData(cache)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("FINESSE_CLEANUP_RETAINED_INPUT_NOT_PINNED");
                using (var original = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (original.Length != cache.Length ||
                        !Convert.ToHexString(SHA256.HashData(original)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("FINESSE_CLEANUP_ORIGINAL_INPUT_NOT_PINNED");
                }
                File.Delete(source);
                if (File.Exists(source))
                    throw new IOException("FINESSE_CLEANUP_INPUT_REMAINS");
                removed.Add(relative);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or InvalidDataException or CryptographicException or System.Runtime.InteropServices.COMException)
            {
                warnings.Add(relative + ": " + error.Message);
            }
        }
    }

    private static readonly HashSet<string> TrustedOwners = new(StringComparer.Ordinal)
    {
        "S-1-5-18", // SYSTEM
        "S-1-5-32-544", // Builtin Administrators
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464" // TrustedInstaller
    };

    [SupportedOSPlatform("windows")]
    internal static void RequireProtectedAcl(FileSystemInfo info, bool entireObject,
        bool allowRestrictedOwner = true)
    {
        FileSystemSecurity security = info is DirectoryInfo directory
            ? directory.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
            : ((FileInfo)info).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        var descriptor = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
        if (descriptor.Owner is null || descriptor.DiscretionaryAcl is null)
            throw new UnauthorizedAccessException("FINESSE_CLEANUP_UNTRUSTED_OWNER_OR_DACL");
        if (!TrustedOwners.Contains(descriptor.Owner.Value))
        {
            // Only descendants of a verified protected root can use this
            // exception. OWNER RIGHTS overrides the implicit owner WRITE_DAC.
            bool restricted = allowRestrictedOwner && descriptor.DiscretionaryAcl.Cast<GenericAce>().Any(
                entry => entry is CommonAce ace &&
                (ace.AceFlags & AceFlags.InheritOnly) == 0 &&
                ace.AceQualifier == AceQualifier.AccessAllowed &&
                ace.SecurityIdentifier.Value == "S-1-3-4" &&
                (ace.AccessMask & 0x00020000) != 0);
            if (!restricted)
                throw new UnauthorizedAccessException("FINESSE_CLEANUP_UNTRUSTED_OWNER_OR_DACL");
        }
        // Generic write/all, DELETE, WRITE_DAC, WRITE_OWNER, DELETE_CHILD.
        // Ancestors may allow creating unrelated siblings; not replacing ours.
        const int replacementRights = unchecked((int)0x500D0040);
        const int contentWriteRights = 0x00000116; // write data, append, EA, attributes
        int dangerous = replacementRights | (entireObject ? contentWriteRights : 0);
        foreach (GenericAce entry in descriptor.DiscretionaryAcl)
        {
            if ((entry.AceFlags & AceFlags.InheritOnly) != 0) continue;
            if (entry is not QualifiedAce ace)
                throw new UnauthorizedAccessException("FINESSE_CLEANUP_UNRECOGNIZED_ACE");
            if (ace.AceQualifier == AceQualifier.AccessAllowed &&
                !TrustedOwners.Contains(ace.SecurityIdentifier.Value) &&
                (ace.AccessMask & dangerous) != 0)
                throw new UnauthorizedAccessException("FINESSE_CLEANUP_UNTRUSTED_WRITE_ACCESS");
        }
    }

    private static void RequireOrdinaryAncestors(string path)
    {
        string? current = Path.GetFullPath(path);
        while (current is not null)
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FINESSE_CLEANUP_REPARSE_ANCESTOR");
            current = Path.GetDirectoryName(current);
        }
    }
}
