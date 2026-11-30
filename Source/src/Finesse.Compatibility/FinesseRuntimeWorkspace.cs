using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Finesse.Compatibility;

/// <summary>Creates only Finesse-owned runtime directories with an explicit
/// administrator/SYSTEM write boundary and limited-user read/execute access.</summary>
[SupportedOSPlatform("windows")]
internal static class FinesseRuntimeWorkspace
{
    internal static void CreateFreshSession(string path)
    {
        string root = Path.GetFullPath(path);
        string parent = FinessePaths.SessionsRoot();
        string name = Path.GetFileName(root);
        if (!string.Equals(Path.GetDirectoryName(root), parent, StringComparison.OrdinalIgnoreCase) ||
            !name.StartsWith("Finesse-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[8..], "N", out _))
            throw new InvalidDataException("FINESSE_RUNTIME_SESSION_PATH_INVALID");
        EnsureOwnedChain(parent);
        CreateProtected(root, fresh: true);
    }

    internal static void VerifySession(string path)
    {
        string root = Path.GetFullPath(path);
        if (!string.Equals(Path.GetDirectoryName(root), FinessePaths.SessionsRoot(),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_RUNTIME_SESSION_PATH_INVALID");
        VerifyOwnedChain(root);
    }

    internal static void CreateFreshPostboot(string path)
    {
        string root = Path.GetFullPath(path);
        string? parent = Path.GetDirectoryName(root);
        if (parent is null ||
            !Guid.TryParseExact(Path.GetFileName(root), "N", out _) ||
            !PostbootTicketContract.IsSha(Path.GetFileName(parent)) ||
            !string.Equals(Path.GetDirectoryName(parent), Path.Combine(FinessePaths.RuntimeRoot(), "Postboot"),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_RUNTIME_POSTBOOT_PATH_INVALID");
        EnsureOwnedChain(parent);
        CreateProtected(root, fresh: true);
    }

    private static void EnsureOwnedChain(string path)
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string full = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(programFiles, full);
        if (!relative.StartsWith("Finesse" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_RUNTIME_OUTSIDE_PROGRAM_FILES");
        VerifyExternalAncestors(programFiles);
        string current = programFiles;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar))
        {
            if (part is "." or ".." or "") throw new InvalidDataException("FINESSE_RUNTIME_PATH_ESCAPE");
            current = Path.Combine(current, part);
            CreateProtected(current, fresh: false);
        }
    }

    private static void VerifyOwnedChain(string path)
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string relative = Path.GetRelativePath(programFiles, path);
        if (!relative.StartsWith("Finesse" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_RUNTIME_OUTSIDE_PROGRAM_FILES");
        VerifyExternalAncestors(programFiles);
        string current = programFiles;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar))
        {
            if (part is "." or ".." or "") throw new InvalidDataException("FINESSE_RUNTIME_PATH_ESCAPE");
            current = Path.Combine(current, part);
            VerifyDirectory(current, true);
        }
    }

    private static void VerifyExternalAncestors(string path)
    {
        // Do not change any system directory ACL or ownership.
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
            VerifyDirectory(current, false);
    }

    private static void VerifyDirectory(string path, bool entireObject)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("FINESSE_RUNTIME_DIRECTORY_INVALID: " + path);
        FinesseRuntimeCleanup.RequireProtectedAcl(info, entireObject);
    }

    private static void CreateProtected(string path, bool fresh)
    {
        if (Directory.Exists(path) || File.Exists(path))
        {
            if (fresh) throw new IOException("FINESSE_RUNTIME_DIRECTORY_ALREADY_EXISTS");
            VerifyDirectory(path, true);
            return;
        }
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        acl.SetOwner(administrators);
        foreach (var sid in new[] { administrators,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null) })
        {
            FileSystemRights rights = sid.IsWellKnown(WellKnownSidType.BuiltinUsersSid)
                ? FileSystemRights.ReadAndExecute : FileSystemRights.FullControl;
            acl.AddAccessRule(new FileSystemAccessRule(sid, rights,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        }
        new DirectoryInfo(path).Create(acl);
        VerifyDirectory(path, true);
    }
}
