using System.Runtime.InteropServices;

namespace Finesse.Compatibility;

/// <summary>Resolve the Windows Downloads known folder, including user redirection.</summary>
public static class FinessePaths
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    private static readonly Lazy<string> DownloadsDirectory = new(ResolveDownloadsRoot);
    public static string DownloadsRoot() => DownloadsDirectory.Value;

    private static string ResolveDownloadsRoot()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows Downloads known folder is required.");
        Guid id = DownloadsId;
        IntPtr value = IntPtr.Zero;
        try
        {
            int hr = SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out value);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            string path = Marshal.PtrToStringUni(value) ??
                throw new IOException("FINESSE_DOWNLOADS_PATH_UNAVAILABLE");
            if (!Path.IsPathFullyQualified(path))
                throw new IOException("FINESSE_DOWNLOADS_PATH_NOT_ABSOLUTE");
            return Path.GetFullPath(path);
        }
        finally
        {
            if (value != IntPtr.Zero) Marshal.FreeCoTaskMem(value);
        }
    }

    public static string UserRoot() => Path.Combine(DownloadsRoot(), "Finesse");
    public static string ReportsRoot() => Path.Combine(UserRoot(), "Reports");
    public static string AmdCacheRoot() => Path.Combine(UserRoot(), "Cache", "AMD", FinesseRelease.Version);
    public static string ToolCacheRoot() => Path.Combine(UserRoot(), "Cache", "Tools");
    public static string BackupsRoot() => Path.Combine(UserRoot(), "Backups");

    // The dedicated Finesse folder is the only product storage location.
    // Runtime is protected independently from the user-writable cache.
    public static string RuntimeRoot() => Path.Combine(UserRoot(), "Runtime");

    public static string SessionsRoot() => Path.Combine(RuntimeRoot(), "Sessions");

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(ref Guid folderId, uint flags,
        IntPtr token, out IntPtr path);
}
