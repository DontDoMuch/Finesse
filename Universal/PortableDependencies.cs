using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

internal static class PortableDependencies
{
    private const string ToolUrl = "https://github.com/ip7z/7zip/releases/download/26.04/7zr.exe";
    private const int ToolBytes = 602624;

    internal static string GetExtractor(string root, Action fetching)
    {
        string folder = Path.Combine(root, "Dependencies", "7-Zip", "26.04");
        string path = Path.Combine(folder, "7zr.exe");
        DriverBackup.RequireOrdinaryPath(path);
        if (File.Exists(path))
        {
            VerifyExtractor(path);
            return path;
        }
        return DownloadExtractor(folder, path, fetching);
    }

    private static string DownloadExtractor(string folder, string path, Action fetching)
    {
        string partial = path + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            fetching();
            using (var response = OpenRelease())
            {
                if (response.StatusCode != HttpStatusCode.OK ||
                    (response.ContentLength >= 0 && response.ContentLength != ToolBytes))
                    throw new InvalidDataException("FINESSE_EXTRACTOR_DOWNLOAD_LENGTH_MISMATCH");
                Directory.CreateDirectory(folder);
                DriverBackup.RequireOrdinaryPath(path);
                using (var source = response.GetResponseStream())
                using (var destination = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[65536];
                    int length = 0;
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        length += read;
                        if (length > ToolBytes) throw new InvalidDataException("FINESSE_EXTRACTOR_DOWNLOAD_LENGTH_MISMATCH");
                        destination.Write(buffer, 0, read);
                    }
                }
            }
            VerifyExtractor(partial);
            File.Move(partial, path);
            return path;
        }
        catch (Exception ex)
        {
            throw new IOException(path + Environment.NewLine + ex.Message, ex);
        }
        finally
        {
            try { File.Delete(partial); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static void VerifyExtractor(string path)
    {
        if (new FileInfo(path).Length != ToolBytes || DriverBackup.Hash(path) != AmdExtraction.ToolSha)
            throw new InvalidDataException("FINESSE_PINNED_EXTRACTOR_MISMATCH: " + path);
    }

    internal static bool ApprovedToolUri(Uri uri)
    {
        return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps &&
            uri.Port == 443 && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
            (uri.AbsoluteUri == ToolUrl ||
                (uri.Host == "release-assets.githubusercontent.com" && uri.AbsolutePath.StartsWith("/github-production-release-asset/466446150/",
                    StringComparison.Ordinal)));
    }

    private static HttpWebResponse OpenRelease()
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var visited = new HashSet<Uri>();
        var current = new Uri(ToolUrl);
        for (int hop = 0; hop < 6; hop++)
        {
            if (!ApprovedToolUri(current) || !visited.Add(current))
                throw new InvalidDataException("FINESSE_EXTRACTOR_DOWNLOAD_UNAPPROVED_URL_OR_LOOP");
            var request = (HttpWebRequest)WebRequest.Create(current);
            request.AllowAutoRedirect = false;
            request.UserAgent = "Finesse/" + ReleaseVersion.Current + " (Windows 11)";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            var response = (HttpWebResponse)request.GetResponse();
            int status = (int)response.StatusCode;
            if (status != 301 && status != 302 && status != 303 && status != 307 && status != 308)
                return response;
            using (response)
            {
                string location = response.Headers[HttpResponseHeader.Location];
                Uri next;
                if (String.IsNullOrWhiteSpace(location) || !Uri.TryCreate(current, location, out next))
                    throw new InvalidDataException("FINESSE_EXTRACTOR_REDIRECT_WITHOUT_LOCATION");
                current = next;
            }
        }
        throw new InvalidDataException("FINESSE_EXTRACTOR_TOO_MANY_REDIRECTS");
    }
}
