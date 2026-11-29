using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace Finesse.Compatibility;

/// <summary>Remove only reproducible extraction data from a completed session.
/// Keep the backup, downloaded inputs, reports and staged validation executable.</summary>
internal static class FinesseRuntimeCleanup
{
    private static readonly string[] DisposableDirectories =
        ["OriginalAmdExtraction", "SoftwareExtraction"];

    internal sealed record Result(string[] Removed, string[] Warnings);

    [SupportedOSPlatform("windows")]
    internal static Result RemoveDisposableExtractions(string? session,
        M195PostbootEvidenceExporter.ExportResult exported)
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
            using var manifest = JsonDocument.Parse((zip.GetEntry("M195-Export-Manifest.json")
                ?? throw new InvalidDataException("FINESSE_CLEANUP_EXPORT_MANIFEST_MISSING")).Open());
            if (manifest.RootElement.GetProperty("TransactionId").GetString() != exported.TransactionId ||
                manifest.RootElement.GetProperty("OmittedFiles").GetArrayLength() != 0 ||
                !manifest.RootElement.GetProperty("PrebootSourceAvailable").GetBoolean())
                return new([], ["Export incomplete; extraction evidence retained"]);
        }
        // Ancestor ACLs must prevent unprivileged replacement of the session
        // or its containers. Within the session prohibit all untrusted writes.
        string? ancestor = root;
        while (ancestor is not null)
        {
            RequireProtectedAcl(new DirectoryInfo(ancestor), ancestor == root);
            ancestor = Path.GetDirectoryName(ancestor);
        }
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
        return new(removed.ToArray(), warnings.ToArray());
    }

    private static readonly HashSet<string> TrustedOwners = new(StringComparer.Ordinal)
    {
        "S-1-5-18", // SYSTEM
        "S-1-5-32-544", // Builtin Administrators
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464" // TrustedInstaller
    };

    [SupportedOSPlatform("windows")]
    private static void RequireProtectedAcl(FileSystemInfo info, bool entireObject)
    {
        FileSystemSecurity security = info is DirectoryInfo directory
            ? directory.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
            : ((FileInfo)info).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        var descriptor = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
        if (descriptor.Owner is null || !TrustedOwners.Contains(descriptor.Owner.Value) ||
            descriptor.DiscretionaryAcl is null)
            throw new UnauthorizedAccessException("FINESSE_CLEANUP_UNTRUSTED_OWNER_OR_DACL");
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
