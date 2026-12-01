using System.Net;
using System.Security.Cryptography;

namespace Finesse.Compatibility;

/// <summary>
/// Official AMD installer acquisition using release-specific pins,
/// HTTPS host/path allowlist, explicit redirects, source length, SHA-256 and
/// WinVerifyTrust. Does not run the installer or modify GPU/Windows trust.
/// </summary>
public static class OfficialAmd26111Downloader
{
    private static readonly HashSet<string> AllowedHosts =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "drivers.amd.com",
            "download.amd.com"
        };

    public static bool IsApprovedDownloadUri(Uri? uri) =>
        IsApprovedDownloadUri(uri, OfficialAmd26111SourceContract.VerifiedRelease26111);

    private static bool IsApprovedDownloadUri(Uri? uri, OfficialAmd26111SourceContract contract)
    {
        if (uri is null || !uri.IsAbsoluteUri)
            return false;
        string name = contract.InstallerFileName;
        return uri.Scheme == Uri.UriSchemeHttps &&
            uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo) &&
            string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) &&
            AllowedHosts.Contains(uri.DnsSafeHost) &&
            uri.AbsolutePath.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAmdIncompleteRedirect(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.DnsSafeHost.Equals("www.amd.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.EndsWith("/Download-Incomplete.html",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Downloads into a NEW isolated directory, atomically publishing it only
    /// after every integrity/Windows trust check. May throw if AMD changes the
    /// approved URL or denies referer access. No fallback to mirror hosts.
    /// </summary>
    public static Task<OfficialAmdInstallerVerifier.VerifiedSource>
        DownloadFreshAsync(string freshOutputDirectory,
            IProgress<(long Copied, long Total)>? progress = null,
            CancellationToken cancellationToken = default,
            IProgress<(string Phase, long Copied, long Total)>? acquisitionProgress = null) =>
        DownloadAsync(freshOutputDirectory, OfficialAmd26111SourceContract.VerifiedRelease26111,
            "26.11.1", progress, cancellationToken, acquisitionProgress);

    public static Task<OfficialAmdInstallerVerifier.VerifiedSource> Download26112FreshAsync(
        string freshOutputDirectory, IProgress<(long Copied, long Total)>? progress = null,
        CancellationToken cancellationToken = default,
        IProgress<(string Phase, long Copied, long Total)>? acquisitionProgress = null) =>
        DownloadAsync(freshOutputDirectory, OfficialAmd26111SourceContract.VerifiedRelease26112,
            "26.11.2", progress, cancellationToken, acquisitionProgress);

    private static async Task<OfficialAmdInstallerVerifier.VerifiedSource> DownloadAsync(
        string freshOutputDirectory, OfficialAmd26111SourceContract contract, string releaseVersion,
        IProgress<(long Copied, long Total)>? progress, CancellationToken cancellationToken,
        IProgress<(string Phase, long Copied, long Total)>? acquisitionProgress)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("AMD source trust checks require Windows.");
        ArgumentException.ThrowIfNullOrWhiteSpace(freshOutputDirectory);
        string destination = Path.GetFullPath(freshOutputDirectory);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("FINESSE_AMD_DOWNLOAD_OUTPUT_EXISTS");
        string parent = Path.GetDirectoryName(destination) ??
            throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_NO_PARENT");
        RejectReparseAncestors(parent);

        Uri[] approvedReferers =
        [
            new($"https://www.amd.com/en/resources/support-articles/release-notes/RN-RAD-WIN-{releaseVersion.Replace('.', '-')}.html"),
            new("https://www.amd.com/en/support/download/drivers.html")
        ];
        string temp = Path.Combine(parent,
            ".finesse-amd-download-" + Guid.NewGuid().ToString("N"));
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            CheckCertificateRevocationList = true
        };
        using var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"Finesse/{releaseVersion} (Windows 11; verified official AMD installer)");
        var initial = new Uri("https://drivers.amd.com/drivers/" + contract.InstallerFileName);
        try
        {
            acquisitionProgress?.Report(("Connecting to official AMD servers", 0, 0));
            Directory.CreateDirectory(temp);
            string localFile = Path.Combine(temp, contract.InstallerFileName);
            for (int attempt = 0; attempt < approvedReferers.Length; attempt++)
            {
                Uri current = initial;
                bool retryOtherReferer = false;
                var visited = new HashSet<string>(StringComparer.Ordinal);
                for (int redirect = 0; redirect < 6; redirect++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!IsApprovedDownloadUri(current, contract))
                        throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_URL_NOT_APPROVED");
                    if (!visited.Add(current.AbsoluteUri))
                        throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_REDIRECT_LOOP");

                    using var request = new HttpRequestMessage(HttpMethod.Get, current);
                    request.Headers.Referrer = approvedReferers[attempt];
                    request.Headers.Accept.ParseAdd("*/*");
                    using var response = await client.SendAsync(request,
                        HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    if (response.StatusCode is
                        HttpStatusCode.Moved or HttpStatusCode.Redirect or
                        HttpStatusCode.RedirectMethod or HttpStatusCode.TemporaryRedirect or
                        HttpStatusCode.PermanentRedirect)
                    {
                        Uri next = new(current, response.Headers.Location ??
                            throw new InvalidDataException("FINESSE_AMD_REDIRECT_WITHOUT_LOCATION"));
                        if (!IsApprovedDownloadUri(next, contract))
                        {
                            if (IsAmdIncompleteRedirect(next) &&
                                attempt + 1 < approvedReferers.Length)
                            {
                                retryOtherReferer = true;
                                break;
                            }
                            throw new InvalidDataException(
                                "FINESSE_AMD_REDIRECT_LEFT_OFFICIAL_INSTALLER_ALLOWLIST");
                        }
                        current = next;
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength is long length &&
                        length != contract.ExactInstallerBytes)
                        throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_CONTENT_LENGTH_MISMATCH");

                    using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    long copied = 0;
                    await using (var incoming = await response.Content.ReadAsStreamAsync(
                        cancellationToken))
                    await using (var output = new FileStream(localFile,
                        FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                    {
                        byte[] buffer = new byte[1024 * 1024];
                        int read;
                        while ((read = await incoming.ReadAsync(buffer.AsMemory(),
                            cancellationToken)) != 0)
                        {
                            copied = checked(copied + read);
                            if (copied > contract.ExactInstallerBytes)
                                throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_EXCEEDED_PINNED_BYTES");
                            hasher.AppendData(buffer, 0, read);
                            await output.WriteAsync(buffer.AsMemory(0, read),
                                cancellationToken);
                            progress?.Report((copied, contract.ExactInstallerBytes));
                            acquisitionProgress?.Report(("Downloading official AMD package", copied, contract.ExactInstallerBytes));
                        }
                        await output.FlushAsync(cancellationToken);
                    }
                    if (copied != contract.ExactInstallerBytes ||
                        Convert.ToHexString(hasher.GetHashAndReset()) !=
                            contract.InstallerSha256)
                        throw new InvalidDataException("FINESSE_AMD_DOWNLOADED_BYTES_FAILED_PIN");

                    // The validated source is the *same basename* expected by
                    // by the verifier, even before atomic directory publish.
                    _ = await OfficialAmdInstallerVerifier.VerifyAsync(
                        localFile, contract, cancellationToken, acquisitionProgress);
                    acquisitionProgress?.Report(("Finalizing protected AMD package", 0, 0));
                    Directory.Move(temp, destination);
                    try
                    {
                        return await OfficialAmdInstallerVerifier.VerifyAsync(
                            Path.Combine(destination, contract.InstallerFileName), contract,
                            cancellationToken, acquisitionProgress);
                    }
                    catch
                    {
                        // Destination was created entirely by this attempt.
                        // Never leave an unverified 'completed' download folder.
                        if (Directory.Exists(destination))
                            Directory.Delete(destination, recursive: true);
                        throw;
                    }
                }
                if (retryOtherReferer)
                    continue;
                throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_REDIRECT_LIMIT");
            }
            throw new InvalidDataException("FINESSE_AMD_OFFICIAL_REFERER_REJECTED");
        }
        finally
        {
            if (Directory.Exists(temp))
                Directory.Delete(temp, recursive: true);
        }
    }

    private static void RejectReparseAncestors(string path)
    {
        string? cursor = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(cursor))
        {
            if ((Directory.Exists(cursor) || File.Exists(cursor)) &&
                (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_REPARSE_PARENT");
            string? parent = Path.GetDirectoryName(cursor);
            if (string.Equals(cursor, parent, StringComparison.OrdinalIgnoreCase))
                break;
            cursor = parent;
        }
    }
}
