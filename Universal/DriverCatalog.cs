using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography.Pkcs;
using System.Text;
using System.Threading.Tasks;

internal enum CatalogPhase { DownloadingTool, CheckingTool, CopyingInputs, Generating, CheckingOutput }
internal enum Inf2CatActivity { ReadingFile, ReadingInf, TestingPackage, WritingCatalog }

internal static class DriverCatalog
{
    private const int WdkBytes = 113683738;
    private const string WdkSha = "63C939FB5A79295BF40E941DB592681272219B04EDFF095FE2F3D123E5579A90";
    private const string WdkUrl = "https://api.nuget.org/v3-flatcontainer/microsoft.windows.wdk.x64/10.0.28000.2526/microsoft.windows.wdk.x64.10.0.28000.2526.nupkg";
    private const string MemberRoot = "c/bin/10.0.28000.0/x86/";
    private const string CatalogName = "u0206916.cat";
    private static readonly Tuple<string, int, string>[] Members = {
        Tuple.Create("Inf2Cat.exe", 34880, "82C302FC9069783674B51665CE80E769F8500DB7FC737A4B8A3773C521950B86"),
        Tuple.Create("Microsoft.UniversalStore.HardwareWorkflow.Cabinets.dll", 60480, "E967F7CBE45367A854A69FE7178CE374FAC570D2D1CFFFEA5525697890B8EB93"),
        Tuple.Create("Microsoft.UniversalStore.HardwareWorkflow.Catalogs.dll", 33344, "EB5C35941565E42FFCCB943969443E69A5A520D79D86E32E910B323BCDB41920"),
        Tuple.Create("Microsoft.UniversalStore.HardwareWorkflow.InfReader.dll", 60480, "9C14A7866F4E3EDFDA382E57A8E585462E69DE1F50DFFF6351D32934A6C1FF95"),
        Tuple.Create("Microsoft.UniversalStore.HardwareWorkflow.SubmissionBuilder.dll", 144960, "E8D61F87E041C5EF6E10408CABE344457A4607D75997965077810B5862C0B4B7"),
        Tuple.Create("WindowsProtectedFiles.xml", 180884, "B6DCF5D577C4EB96A63DBA8E8F952CC9A1B6E7C21C6C5784AEC82B261ABEC640")
    };

    internal static string Generate(string candidate, string profile, Action<CatalogPhase, int, int> report,
        Action<Inf2CatActivity, string> activity = null)
    {
        var expected = AmdCandidate.ExpectedFiles(profile);
        candidate = FinesseRuntime.WorkspacePath(candidate);
        if (Directory.GetFiles(candidate, "*", SearchOption.AllDirectories).Length != expected.Count)
            throw new InvalidDataException("FINESSE_CATALOG_CANDIDATE_FILE_COUNT_MISMATCH");
        string tool = GetTool(report);
        string work = Path.Combine(Path.GetDirectoryName(candidate), "CatalogWork");
        string target = Path.Combine(candidate, CatalogName);
        FinesseRuntime.WorkspacePath(work);
        FinesseRuntime.WorkspacePath(target);
        if (Directory.Exists(work) || File.Exists(target))
            throw new IOException("FINESSE_CATALOG_OUTPUT_ALREADY_EXISTS: " + work);
        Directory.CreateDirectory(work);
        report(CatalogPhase.CopyingInputs, 0, expected.Count);
        int done = 0;
        foreach (var entry in expected)
        {
            string name = entry.Key.Replace('/', '\\');
            string original = Path.Combine(candidate, name);
            string copy = Path.Combine(work, name);
            DriverBackup.RequireOrdinaryPath(original);
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            File.Copy(original, copy);
            if (DriverBackup.Hash(copy) != entry.Value)
                throw new InvalidDataException("FINESSE_CATALOG_FILE_CHANGED: " + entry.Key);
            report(CatalogPhase.CopyingInputs, ++done, expected.Count);
        }
        report(CatalogPhase.Generating, 0, 0);
        string logs = Path.GetDirectoryName(candidate);
        using (var process = Process.Start(new ProcessStartInfo(tool, "\"/driver:" + work + "\" /os:10_GE_X64 /verbose") {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(tool),
            RedirectStandardOutput = true, RedirectStandardError = true
        }))
        {
            if (process == null) throw new IOException("FINESSE_INF2CAT_NOT_STARTED");
            var stdout = ReadInf2CatOutput(process.StandardOutput, activity);
            var stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            string output = stdout.GetAwaiter().GetResult();
            string errors = stderr.GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(logs, "Inf2Cat-stdout.txt"), output);
            File.WriteAllText(Path.Combine(logs, "Inf2Cat-stderr.txt"), errors);
            if (process.ExitCode != 0)
            {
                string details = String.IsNullOrWhiteSpace(errors) ? output.Trim() : errors.Trim();
                if (details.Length > 850) details = details.Substring(details.Length - 850);
                throw new IOException("Inf2Cat exit code: " + process.ExitCode + Environment.NewLine + details + Environment.NewLine + logs);
            }
        }

        string generated = Path.Combine(work, CatalogName);
        DriverBackup.RequireOrdinaryPath(generated);
        var cms = new SignedCms();
        cms.Decode(File.ReadAllBytes(generated));
        if (cms.SignerInfos.Count != 0)
            throw new InvalidDataException("FINESSE_CATALOG_UNEXPECTED_SIGNER");
        done = 0;
        report(CatalogPhase.CheckingOutput, 0, expected.Count);
        foreach (var entry in expected)
        {
            string name = entry.Key.Replace('/', '\\');
            string original = Path.Combine(candidate, name);
            string copy = Path.Combine(work, name);
            DriverBackup.RequireOrdinaryPath(original);
            DriverBackup.RequireOrdinaryPath(copy);
            if (DriverBackup.Hash(original) != entry.Value ||
                (!name.EndsWith(".cat", StringComparison.OrdinalIgnoreCase) && DriverBackup.Hash(copy) != entry.Value))
                throw new InvalidDataException("FINESSE_CATALOG_INPUT_CHANGED: " + entry.Key);
            report(CatalogPhase.CheckingOutput, ++done, expected.Count);
        }
        File.Copy(generated, target);
        if (DriverBackup.Hash(generated) != DriverBackup.Hash(target))
            throw new InvalidDataException("FINESSE_CATALOG_OUTPUT_COPY_MISMATCH");
        return target;
    }

    internal static async Task<string> ReadInf2CatOutput(TextReader reader, Action<Inf2CatActivity, string> activity)
    {
        var output = new StringBuilder();
        string line;
        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
        {
            output.AppendLine(line);
            if (activity != null) ReportActivity(line, activity);
        }
        return output.ToString();
    }

    private static void ReportActivity(string line, Action<Inf2CatActivity, string> activity)
    {
        const string parsing = "Parsing INF: ";
        const string processing = "Processing INF: ";
        const string file = ") file (";
        string filename = null;
        var phase = Inf2CatActivity.ReadingFile;
        if (line.StartsWith(parsing, StringComparison.Ordinal) || line.StartsWith(processing, StringComparison.Ordinal))
        {
            phase = Inf2CatActivity.ReadingInf;
            filename = line.Substring(line.IndexOf(':') + 1).Trim();
        }
        else if (line.StartsWith("Processing directory (", StringComparison.Ordinal) ||
            line.StartsWith("Processing cabinet (", StringComparison.Ordinal))
        {
            int start = line.LastIndexOf(file, StringComparison.Ordinal);
            if (start >= 0 && line.EndsWith(")", StringComparison.Ordinal))
                filename = line.Substring(start + file.Length, line.Length - start - file.Length - 1);
        }
        else if (line.StartsWith("Testing driver package", StringComparison.Ordinal))
            activity(Inf2CatActivity.TestingPackage, null);
        else if (line.IndexOf("Catalog generation complete", StringComparison.Ordinal) >= 0)
            activity(Inf2CatActivity.WritingCatalog, null);
        if (!String.IsNullOrEmpty(filename))
        {
            int separator = Math.Max(filename.LastIndexOf('\\'), filename.LastIndexOf('/'));
            activity(phase, filename.Substring(separator + 1));
        }
    }

    private static string GetTool(Action<CatalogPhase, int, int> report)
    {
        string parent = Path.Combine(DriverBackup.FinesseRoot(), "Dependencies", "Inf2Cat");
        string folder = Path.Combine(parent, "10.0.28000.2526");
        DriverBackup.RequireOrdinaryPath(folder);
        if (!Directory.Exists(folder))
        {
            string scratch = Path.Combine(parent, ".download-" + Guid.NewGuid().ToString("N"));
            string extracted = Path.Combine(scratch, "Tool");
            string archive = Path.Combine(scratch, "WDK.nupkg");
            try
            {
                Directory.CreateDirectory(extracted);
                report(CatalogPhase.DownloadingTool, 0, WdkBytes);
                Download(archive, report);
                report(CatalogPhase.CheckingTool, 0, 0);
                RequireFile(archive, WdkBytes, WdkSha);
                using (var stream = File.OpenRead(archive))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                    foreach (var member in Members)
                    {
                        var entry = zip.GetEntry(MemberRoot + member.Item1);
                        if (entry == null || entry.Length != member.Item2)
                            throw new InvalidDataException("FINESSE_WDK_MEMBER_MISSING_OR_WRONG_SIZE: " + member.Item1);
                        string file = Path.Combine(extracted, member.Item1);
                        using (var input = entry.Open())
                        using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            input.CopyTo(output);
                        RequireFile(file, member.Item2, member.Item3);
                    }
                Directory.Move(extracted, folder);
                File.Delete(archive);
                Directory.Delete(scratch);
            }
            catch (Exception ex) { throw new IOException(scratch + Environment.NewLine + ex.Message, ex); }
        }
        report(CatalogPhase.CheckingTool, 0, 0);
        foreach (var member in Members)
            RequireFile(Path.Combine(folder, member.Item1), member.Item2, member.Item3);
        return Path.Combine(folder, "Inf2Cat.exe");
    }

    private static void RequireFile(string path, int size, string hash)
    {
        DriverBackup.RequireOrdinaryPath(path);
        if (!File.Exists(path) || new FileInfo(path).Length != size || DriverBackup.Hash(path) != hash)
            throw new InvalidDataException("FINESSE_WDK_FILE_VERIFICATION_FAILED: " + path);
    }

    private static void Download(string archive, Action<CatalogPhase, int, int> report)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(WdkUrl);
        request.AllowAutoRedirect = false;
        request.Timeout = request.ReadWriteTimeout = 30000;
        using (var response = (HttpWebResponse)request.GetResponse())
        using (var input = response.GetResponseStream())
        using (var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            if (response.StatusCode != HttpStatusCode.OK ||
                (response.ContentLength >= 0 && response.ContentLength != WdkBytes))
                throw new InvalidDataException("FINESSE_WDK_DOWNLOAD_SIZE_MISMATCH");
            var buffer = new byte[1024 * 1024];
            int total = 0;
            int next = 0;
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                total += count;
                if (total > WdkBytes) throw new InvalidDataException("FINESSE_WDK_DOWNLOAD_SIZE_MISMATCH");
                output.Write(buffer, 0, count);
                if (total >= next || total == WdkBytes)
                {
                    report(CatalogPhase.DownloadingTool, total, WdkBytes);
                    next = total + 1024 * 1024;
                }
            }
            if (total != WdkBytes) throw new InvalidDataException("FINESSE_WDK_DOWNLOAD_SIZE_MISMATCH");
        }
    }
}
