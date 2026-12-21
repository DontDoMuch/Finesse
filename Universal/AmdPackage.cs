using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;

internal enum AmdTransferPhase { Connecting, Downloading, Hashing, CheckingSignature }

internal sealed class VerifiedAmdPackage : IDisposable
{
    internal readonly string Path;
    private readonly Stream guard;
    private readonly string cachePath;
    private bool disposed;
    internal bool NeedsPublishing { get { return cachePath != null; } }

    internal VerifiedAmdPackage(string path, Stream guard, string cachePath = null)
    {
        Path = path;
        this.guard = guard;
        this.cachePath = cachePath;
    }

    internal void Publish()
    {
        if (cachePath == null) return;
        guard.Dispose();
        DriverBackup.RequireOrdinaryPath(cachePath);
        if (File.Exists(cachePath)) File.Replace(Path, cachePath, null);
        else File.Move(Path, cachePath);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        guard.Dispose();
        if (cachePath == null) return;
        try { File.Delete(Path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal static class AmdPackage
{
    internal const string FileName = "whql-amd-software-adrenalin-edition-" + ReleaseVersion.Current + "-win11-c.exe";
    internal const long Bytes = 1786344096;
    internal const string Sha256 = "876578EE3941104C10415A7691873FF8A597600ADAE3D020D765AE7B68001B29";
    internal const string RecoveryFileName = "whql-amd-software-adrenalin-edition-" + ReleaseVersion.Previous + "-win11-c.exe";
    private const long RecoveryBytes = 1759847960;
    private const string RecoverySha256 = "D110847BEAC0A0F7356104531EBAE119C0140AB16BBBF0BDF596FBC71A29E36B";

    internal static VerifiedAmdPackage Acquire(Action<AmdTransferPhase, long, long> progress, bool recovery = false)
    {
        string folder = Path.Combine(DriverBackup.FinesseRoot(), "Cache", "AMD", recovery ? ReleaseVersion.Previous : ReleaseVersion.Current);
        string destination = Path.Combine(folder, recovery ? RecoveryFileName : FileName);
        long bytes = recovery ? RecoveryBytes : Bytes;
        string partial = destination + "." + Guid.NewGuid().ToString("N") + ".partial.exe";
        bool keepPartial = false;
        try
        {
            DriverBackup.RequireOrdinaryPath(destination);
            if (File.Exists(destination))
            {
                try { return OpenVerified(destination, (phase, copied) => progress(phase, copied, bytes), recovery: recovery); }
                catch (InvalidDataException) { }
            }

            progress(AmdTransferPhase.Connecting, 0, 0);
            using (var response = OpenResponse("GET", recovery))
            {
                if (response.StatusCode != HttpStatusCode.OK ||
                    (response.ContentLength >= 0 && response.ContentLength != bytes))
                    throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_RESPONSE_MISMATCH");
                Directory.CreateDirectory(folder);
                DriverBackup.RequireOrdinaryPath(destination);
                using (var input = response.GetResponseStream())
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    long transferTotal = response.ContentLength >= 0 ? response.ContentLength : bytes;
                    progress(AmdTransferPhase.Downloading, 0, transferTotal);
                    Read(input, output, bytes, copied => progress(AmdTransferPhase.Downloading, copied, transferTotal));
                }
            }
            var verified = OpenVerified(partial, (phase, copied) => progress(phase, copied, bytes), destination, recovery);
            keepPartial = true;
            return verified;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is WebException)) throw;
            throw new IOException(destination + Environment.NewLine + ex.Message, ex);
        }
        finally
        {
            if (!keepPartial)
            {
                try { File.Delete(partial); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal static bool ApprovedDownload(Uri uri, bool recovery = false)
    {
        return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps &&
            uri.Port == 443 && uri.UserInfo.Length == 0 && uri.Query.Length == 0 &&
            uri.Fragment.Length == 0 &&
            (uri.Host == "drivers.amd.com" || uri.Host == "download.amd.com") &&
            uri.AbsolutePath.EndsWith("/" + (recovery ? RecoveryFileName : FileName), StringComparison.OrdinalIgnoreCase);
    }

    internal static HttpWebResponse OpenResponse(string method, bool recovery = false)
    {
        // The inbox .NET Framework compiler's legacy defaults can negotiate obsolete TLS.
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var initial = new Uri("https://drivers.amd.com/drivers/" + (recovery ? RecoveryFileName : FileName));
        var referers = new[] {
            ReleaseVersion.Notes(recovery),
            "https://www.amd.com/en/support/download/drivers.html"
        };
        foreach (string referer in referers)
        {
            Uri current = initial;
            var visited = new System.Collections.Generic.HashSet<Uri>();
            for (int hop = 0; hop < 6; hop++)
            {
                if (!ApprovedDownload(current, recovery) || !visited.Add(current))
                    throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_UNAPPROVED_URL_OR_LOOP");
                var request = (HttpWebRequest)WebRequest.Create(current);
                request.Method = method;
                request.AllowAutoRedirect = false;
                request.Referer = referer;
                request.Accept = "*/*";
                request.UserAgent = "Finesse/" + ReleaseVersion.Current + " (Windows 11)";
                request.Timeout = 30000;
                request.ReadWriteTimeout = 30000;

                var response = (HttpWebResponse)request.GetResponse();
                int status = (int)response.StatusCode;
                if (status != 301 && status != 302 && status != 303 && status != 307 && status != 308)
                    return response;
                using (response)
                {
                    Uri next;
                    string location = response.Headers[HttpResponseHeader.Location];
                    if (String.IsNullOrWhiteSpace(location) || !Uri.TryCreate(current, location, out next))
                        throw new InvalidDataException("FINESSE_AMD_REDIRECT_WITHOUT_LOCATION");
                    if (next.Scheme == Uri.UriSchemeHttps && next.Port == 443 &&
                        next.UserInfo.Length == 0 && next.Host == "www.amd.com" &&
                        next.AbsolutePath.EndsWith("/Download-Incomplete.html", StringComparison.OrdinalIgnoreCase))
                        break;
                    if (!ApprovedDownload(next, recovery))
                        throw new InvalidDataException("FINESSE_AMD_REDIRECT_LEFT_OFFICIAL_INSTALLER_ALLOWLIST");
                    current = next;
                }
                if (hop == 5) throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_TOO_MANY_REDIRECTS");
            }
        }
        throw new InvalidDataException("FINESSE_AMD_DOWNLOAD_INCOMPLETE");
    }

    internal static VerifiedAmdPackage OpenVerified(string path, Action<AmdTransferPhase, long> progress,
        string cachePath = null, bool recovery = false)
    {
        var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            progress(AmdTransferPhase.Hashing, 0);
            long bytes = recovery ? RecoveryBytes : Bytes;
            if (input.Length != bytes) throw new InvalidDataException("FINESSE_AMD_PACKAGE_SIZE_MISMATCH");
            VerifyStream(input, bytes, recovery ? RecoverySha256 : Sha256, copied => progress(AmdTransferPhase.Hashing, copied));
            progress(AmdTransferPhase.CheckingSignature, 0);
            AmdExtraction.VerifyAmdSignature(path);
            return new VerifiedAmdPackage(path, input, cachePath);
        }
        catch { input.Dispose(); throw; }
    }

    internal static void VerifyStream(Stream input, long length, string digest, Action<long> progress)
    {
        using (var sha = SHA256.Create())
        using (var sink = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write))
        {
            Read(input, sink, length, progress);
            sink.FlushFinalBlock();
            if (!String.Equals(BitConverter.ToString(sha.Hash).Replace("-", ""), digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("FINESSE_AMD_PACKAGE_SHA256_MISMATCH");
        }
    }

    private static void Read(Stream input, Stream output, long length, Action<long> progress)
    {
        byte[] buffer = new byte[1024 * 1024];
        long total = 0;
        var update = System.Diagnostics.Stopwatch.StartNew();
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            total += count;
            if (total > length) throw new InvalidDataException("FINESSE_AMD_PACKAGE_SIZE_MISMATCH");
            output.Write(buffer, 0, count);
            if (total == length || update.ElapsedMilliseconds >= 250)
            {
                progress(total);
                update.Restart();
            }
        }
        if (total != length) throw new InvalidDataException("FINESSE_AMD_PACKAGE_SIZE_MISMATCH");
    }
}
