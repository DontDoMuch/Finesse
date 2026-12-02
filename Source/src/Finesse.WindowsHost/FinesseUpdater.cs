using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Finesse.Compatibility;

namespace Finesse.WindowsHost;

internal sealed class FinesseUpdater : IDisposable
{
    private const string RepositoryUrl = "https://github.com/DontDoMuch/Finesse/releases/download/";
    private const int MaxExeBytes = 256 * 1024 * 1024;
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false });

    internal FinesseUpdater() =>
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("BYOF-Finesse-Updater/1");

    internal sealed record VerifiedUpdate(Version Version, string Tag, string Hash);

    internal async Task<VerifiedUpdate?> CheckAsync(Version runningVersion, CancellationToken token)
    {
        using var release = await ReadJsonAsync(
            new Uri("https://api.github.com/repos/DontDoMuch/Finesse/releases/latest"), token);
        var listing = release.RootElement;
        if (listing.GetProperty("draft").GetBoolean() ||
            listing.GetProperty("prerelease").GetBoolean())
            return null;
        string? tag = listing.GetProperty("tag_name").GetString();
        string? versionText = tag?.TrimStart('v');
        var version = ReleaseUpdateProof.ParseVersion(versionText);
        if (version is null || version <= runningVersion || (tag != versionText && tag != "v" + versionText))
            return null;

        var assets = listing.GetProperty("assets");
        bool HasAsset(string name) => assets.EnumerateArray()
            .Count(asset => asset.GetProperty("name").GetString() == name) == 1;
        if (!HasAsset("Finesse-Verification.json") || !HasAsset("BYOF-Finesse.cer") || !HasAsset("Finesse.exe"))
            throw new CryptographicException("A newer Finesse release is missing its verification assets.");
        Uri Asset(string name) => new(RepositoryUrl + tag + "/" + name);

        using var receipt = await ReadJsonAsync(Asset("Finesse-Verification.json"), token);
        var metadata = receipt.RootElement;
        if (!metadata.TryGetProperty("UpdateSignature", out var signed))
            throw new CryptographicException("The Finesse update receipt is missing its publisher signature.");
        string? hash = metadata.GetProperty("SignedExecutableSha256").GetString();
        if (metadata.GetProperty("Schema").GetString() != "Finesse.ReleaseVerification.v1" ||
            metadata.GetProperty("Version").GetString() != versionText ||
            !ReleaseUpdateProof.IsSha256(hash))
            throw new CryptographicException("The Finesse update receipt did not match the release.");

        byte[] certificate = await ReadBytesAsync(Asset("BYOF-Finesse.cer"), 16_384, token);
        if (!ReleaseUpdateProof.Verify(versionText!, hash!, signed.GetBytesFromBase64(),
                certificate, ReleaseUpdateProof.PublisherCertificateSha256))
            throw new CryptographicException("The Finesse update publisher signature did not verify.");

        return new VerifiedUpdate(version, tag!, hash!);
    }

    internal async Task<bool> DownloadAndOpenAsync(VerifiedUpdate update,
        Action<string> report, CancellationToken token)
    {
        string versionText = update.Version.ToString(3);
        string hash = update.Hash;
        Uri executableAsset = new(RepositoryUrl + update.Tag + "/Finesse.exe");
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
            throw new IOException("The Finesse update folder is unavailable.");
        string root = Path.Combine(local, "BYOF Finesse", "Updates", versionText, hash.ToUpperInvariant());
        RejectReparseAncestors(root);
        Directory.CreateDirectory(root);
        RejectReparseAncestors(root);
        string executable = Path.Combine(root, "Finesse.exe");
        if (!File.Exists(executable))
        {
            report($"Downloading Finesse {versionText}…");
            string partial = Path.Combine(root, Guid.NewGuid().ToString("N") + ".partial");
            try
            {
                await using (var output = new FileStream(partial, FileMode.CreateNew,
                    FileAccess.Write, FileShare.None, 65536, useAsync: true))
                    await CopyAsync(executableAsset, output, MaxExeBytes, token);
                await using (var input = File.OpenRead(partial))
                    await RequireHashAsync(input, hash, token);
                try { File.Move(partial, executable); }
                catch (IOException) when (File.Exists(executable)) { }
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }

        report($"Verifying Finesse {versionText}…");
        // Keep a read-only handle open until Windows starts the verified image.
        RejectReparseAncestors(executable);
        await using var pinnedFile = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
        await RequireHashAsync(pinnedFile, hash, token);
        var fileVersion = FileVersionInfo.GetVersionInfo(executable);
        if (new Version(fileVersion.FileMajorPart, fileVersion.FileMinorPart,
                fileVersion.FileBuildPart) != update.Version)
            throw new InvalidDataException("The signed executable version did not match the release.");
        token.ThrowIfCancellationRequested();
        using var child = Process.Start(new ProcessStartInfo(executable) {
            UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory
        });
        return child is not null;
    }

    private static void RejectReparseAncestors(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
            if ((Directory.Exists(current) || File.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Finesse will not launch an update through a redirected local path.");
    }

    private static async Task RequireHashAsync(FileStream file, string expected, CancellationToken token)
    {
        if (file.Length is <= 0 or > MaxExeBytes ||
            !string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(file, token)),
                expected, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("The downloaded Finesse executable failed SHA-256 verification.");
    }

    private async Task<JsonDocument> ReadJsonAsync(Uri uri, CancellationToken token)
    {
        byte[] bytes = await ReadBytesAsync(uri, 65_536, token);
        // Windows PowerShell may emit a UTF-8 BOM in release receipts.
        ReadOnlyMemory<byte> json = bytes;
        if (bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }))
            json = json[3..];
        return JsonDocument.Parse(json);
    }

    private async Task<byte[]> ReadBytesAsync(Uri uri, int limit, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        await CopyAsync(uri, buffer, limit, token);
        return buffer.ToArray();
    }

    private async Task CopyAsync(Uri uri, Stream output, int limit, CancellationToken token)
    {
        for (int redirects = 0; redirects < 5; redirects++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                uri.Host is not ("api.github.com" or "github.com" or "release-assets.githubusercontent.com" or
                    "objects.githubusercontent.com"))
                throw new InvalidDataException("Finesse update download left the approved GitHub hosts.");

            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Redirect or
                HttpStatusCode.RedirectMethod or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                uri = new Uri(uri, response.Headers.Location ??
                    throw new InvalidDataException("GitHub update redirect is missing its destination."));
                continue;
            }

            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > limit)
                throw new InvalidDataException("Finesse update response exceeds its size limit.");
            await using var input = await response.Content.ReadAsStreamAsync(token);
            byte[] buffer = new byte[65_536];
            int copied = 0;
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(), token)) != 0)
            {
                copied += read;
                if (copied > limit)
                    throw new InvalidDataException("Finesse update response exceeds its size limit.");
                await output.WriteAsync(buffer.AsMemory(0, read), token);
            }
            return;
        }
        throw new InvalidDataException("Too many GitHub update redirects.");
    }

    internal static bool IsUpdateError(Exception error) =>
        error is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or
            CryptographicException or JsonException or System.ComponentModel.Win32Exception or
            OperationCanceledException or ArgumentException or FormatException or
            KeyNotFoundException or InvalidOperationException;

    public void Dispose() => _http.Dispose();
}
