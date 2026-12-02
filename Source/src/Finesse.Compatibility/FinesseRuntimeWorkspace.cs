using System.Runtime.Versioning;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Security.AccessControl;
using System.Security.Cryptography;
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

    internal static string PreserveVerifiedUpdateHost(string source, string expectedSha256)
    {
        if (!PostbootTicketContract.IsSha(expectedSha256))
            throw new InvalidDataException("Invalid update host fingerprint.");
        string root = Path.Combine(FinessePaths.RuntimeRoot(), "DailyUpdate", expectedSha256);
        EnsureOwnedChain(root);
        string exe = Path.Combine(root, "Finesse.exe");
        if (!File.Exists(exe))
        {
            string temporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".partial");
            try
            {
                File.Copy(source, temporary, overwrite: false);
                VerifyFingerprint(temporary, expectedSha256);
                try { File.Move(temporary, exe); }
                catch (IOException) when (File.Exists(exe)) { }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        var file = new FileInfo(exe);
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The daily update executable is redirected.");
        FinesseRuntimeCleanup.RequireProtectedAcl(file, true);
        VerifyFingerprint(exe, expectedSha256);
        return exe;

        static void VerifyFingerprint(string path, string expected)
        {
            using var stream = File.OpenRead(path);
            if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(expected,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The daily update executable failed verification.");
        }
    }

    internal static IDisposable AcquireUserRootLease(bool create)
    {
        // The containing user-owned directories can be renamed even if their
        // children have protected ACLs. Hold non-delete-sharing, no-follow
        // handles from the volume root to Finesse for the active operation.
        // Never rewrite the ACL of Downloads or of the user profile.
        string downloads = FinessePaths.DownloadsRoot();
        string root = Path.GetPathRoot(downloads) ??
            throw new IOException("FINESSE_RUNTIME_VOLUME_UNAVAILABLE");
        if (new DriveInfo(root).DriveType == DriveType.Network || root.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException("FINESSE_RUNTIME_LOCAL_VOLUME_REQUIRED");
        var handles = new List<SafeFileHandle>();
        try
        {
            string current = root;
            handles.Add(OpenDirectory(current));
            string relative = Path.GetRelativePath(root, downloads);
            if (relative != ".")
                foreach (string part in relative.Split(Path.DirectorySeparatorChar))
                {
                    if (part is "." or ".." or "") throw new InvalidDataException("FINESSE_RUNTIME_PATH_ESCAPE");
                    current = Path.Combine(current, part);
                    handles.Add(OpenDirectory(current));
                }
            string userRoot = FinessePaths.UserRoot();
            if (create && !Directory.Exists(userRoot)) Directory.CreateDirectory(userRoot);
            handles.Add(OpenDirectory(userRoot));
            string runtime = FinessePaths.RuntimeRoot();
            if (create) CreateProtected(runtime, fresh: false);
            handles.Add(OpenDirectory(runtime));
            VerifyDirectory(runtime, true);
            return new DirectoryLease(handles);
        }
        catch
        {
            foreach (var handle in handles) handle.Dispose();
            throw;
        }
    }

    private sealed class DirectoryLease(List<SafeFileHandle> handles) : IDisposable
    {
        public void Dispose()
        {
            for (int i = handles.Count - 1; i >= 0; i--) handles[i].Dispose();
            handles.Clear();
        }
    }

    private static SafeFileHandle OpenDirectory(string path)
    {
        // FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES, share read/write (not DELETE), OPEN_EXISTING.
        // FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT.
        var handle = CreateFileW(path, 0x81, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException("FINESSE_RUNTIME_DIRECTORY_LEASE_FAILED: " + path,
                new System.ComponentModel.Win32Exception(error));
        }
        if (!GetFileInformationByHandleEx(handle, 9, out var info, 8) ||
            (info.Attributes & 0x10) == 0 || (info.Attributes & 0x400) != 0)
        {
            handle.Dispose();
            throw new IOException("FINESSE_RUNTIME_DIRECTORY_OR_REPARSE_INVALID: " + path);
        }
        return handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTagInfo { internal uint Attributes; internal uint ReparseTag; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass,
        out AttributeTagInfo info, uint size);

    private static IEnumerable<string> OwnedChain(string path)
    {
        string userRoot = FinessePaths.UserRoot();
        string relative = Path.GetRelativePath(userRoot, Path.GetFullPath(path));
        if (relative != "Runtime" &&
            !relative.StartsWith("Runtime" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_RUNTIME_OUTSIDE_DEDICATED_ROOT");
        string current = userRoot;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar))
        {
            if (part is "." or ".." or "") throw new InvalidDataException("FINESSE_RUNTIME_PATH_ESCAPE");
            current = Path.Combine(current, part);
            yield return current;
        }
    }

    private static void EnsureOwnedChain(string path)
    {
        foreach (string current in OwnedChain(path)) CreateProtected(current, fresh: false);
    }

    private static void VerifyOwnedChain(string path)
    {
        foreach (string current in OwnedChain(path)) VerifyDirectory(current, true);
    }

    internal static void VerifyPostbootFiles(string executable, string stateFile)
    {
        string directory = Path.GetDirectoryName(executable) ??
            throw new InvalidDataException("FINESSE_RUNTIME_POSTBOOT_PATH_INVALID");
        string? parent = Path.GetDirectoryName(directory);
        if (parent is null || !Guid.TryParseExact(Path.GetFileName(directory), "N", out _) ||
            !PostbootTicketContract.IsSha(Path.GetFileName(parent)) ||
            !string.Equals(Path.GetDirectoryName(parent), Path.Combine(FinessePaths.RuntimeRoot(), "Postboot"),
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(stateFile), directory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FINESSE_RUNTIME_POSTBOOT_PATH_INVALID");
        VerifyOwnedChain(directory);
        foreach (string path in new[] { executable, stateFile })
        {
            var file = new FileInfo(path);
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("FINESSE_RUNTIME_POSTBOOT_FILE_INVALID");
            FinesseRuntimeCleanup.RequireProtectedAcl(file, true);
        }
    }

    private static void VerifyDirectory(string path, bool entireObject)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("FINESSE_RUNTIME_DIRECTORY_INVALID: " + path);
        FinesseRuntimeCleanup.RequireProtectedAcl(info, entireObject, allowRestrictedOwner: false);
        // Reject unsafe inheritable grants as well as active write grants.
        var acl = new RawSecurityDescriptor(info.GetAccessControl(
            AccessControlSections.Access).GetSecurityDescriptorBinaryForm(), 0);
        const int unsafeWrite = unchecked((int)0x500D0156);
        bool inheritedOwnerRights = false;
        foreach (GenericAce entry in acl.DiscretionaryAcl!)
        {
            if (entry is not QualifiedAce ace || ace.AceQualifier != AceQualifier.AccessAllowed) continue;
            if (ace.SecurityIdentifier.Value == "S-1-3-4" &&
                (ace.AccessMask & 0x00020000) != 0 &&
                (ace.AceFlags & (AceFlags.ContainerInherit | AceFlags.ObjectInherit | AceFlags.InheritOnly)) ==
                    (AceFlags.ContainerInherit | AceFlags.ObjectInherit)) inheritedOwnerRights = true;
            if ((ace.AccessMask & unsafeWrite) == 0) continue;
            string sid = ace.SecurityIdentifier.Value;
            if (sid != "S-1-5-18" && sid != "S-1-5-32-544" &&
                sid != "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464")
                throw new UnauthorizedAccessException("FINESSE_RUNTIME_INHERITABLE_WRITE_ACCESS");
        }
        if (!inheritedOwnerRights)
            throw new UnauthorizedAccessException("FINESSE_RUNTIME_OWNER_RIGHTS_INHERITANCE_MISSING");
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
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new UnauthorizedAccessException("FINESSE_RUNTIME_USER_SID_UNAVAILABLE");
        foreach (var sid in new[] { administrators, system })
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        // An inherited OWNER RIGHTS ACE removes the implicit WRITE_DAC
        // privilege of an owner that may be the unelevated user's SID.
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-3-4"),
            FileSystemRights.ReadPermissions,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).Create(acl);
        VerifyDirectory(path, true);
    }
}
