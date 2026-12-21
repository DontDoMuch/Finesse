using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

internal enum AmdExtractionPhase { GettingExtractor, CheckingExtractor, PreparingFolder, Extracting, VerifyingFiles }

internal static class AmdExtraction
{
    internal const string ToolSha = "256FECA8E274E5DA655E2A284FABAFD9F554365EB164862089DACD4E8276D282";
    private const string InventorySha = "09B2E1B8CC965E4694CA9D0DDFB422B6C9FC15D601B4EDA848BAAE4D6CB8A82C";
    private const string Catalog = "u0206168.cat";
    private const string CatalogSha = "1B53FA77D2C0CD1BE20D5A044F6A60895945AB3BC5447F612D7EC75ECFE8E954";
    private const string DisplayRoot = "Packages/Drivers/Display/WT6A_INF";

    internal static Dictionary<string, string> Inventory()
    {
        return ReadInventory("AMD26112Inventory", InventorySha, 194, true);
    }

    internal static Dictionary<string, string> ReadInventory(string resource, string digest, int count, bool display)
    {
        using (var stream = typeof(AmdExtraction).Assembly.GetManifestResourceStream(resource))
        using (var reader = new StreamReader(stream))
        {
            string text = reader.ReadToEnd().Replace("\r\n", "\n").TrimEnd('\n') + "\n";
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "") != digest)
                    throw new InvalidDataException("FINESSE_ORIGINAL_INVENTORY_SHA256_MISMATCH");
            var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in text.TrimEnd('\n').Split('\n'))
            {
                var match = Regex.Match(line, @"\A([A-F0-9]{64})  ([A-Za-z0-9_. /-]+)\z");
                if (!match.Success || match.Groups[2].Value.Split('/').Any(part => part.Length == 0 || part == "." || part == ".."))
                    throw new InvalidDataException("FINESSE_ORIGINAL_INVENTORY_ENTRY_INVALID");
                entries.Add(match.Groups[2].Value, match.Groups[1].Value);
            }
            if (entries.Count != count) throw new InvalidDataException("FINESSE_ORIGINAL_INVENTORY_COUNT_MISMATCH");
            if (display) entries.Add(Catalog, CatalogSha);
            return entries;
        }
    }

    internal static string Extract(VerifiedAmdPackage package, Action<AmdExtractionPhase, int, int> progress)
    {
        string root = DriverBackup.FinesseRoot();
        string session = Path.Combine(root, "Preparation", "Original-26.11.2-" + Guid.NewGuid().ToString("N"));
        var entries = Inventory();
        try
        {
            progress(AmdExtractionPhase.CheckingExtractor, 0, 0);
            FinesseRuntime.WorkspacePath(package.Path);
            DriverBackup.RequireOrdinaryPath(session);
            string tool = PortableDependencies.GetExtractor(root, () => progress(AmdExtractionPhase.GettingExtractor, 0, 0));
            using (var toolLock = File.Open(tool, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                progress(AmdExtractionPhase.CheckingExtractor, 0, 0);
                PortableDependencies.VerifyExtractor(tool);
                progress(AmdExtractionPhase.PreparingFolder, 0, 0);
                string output = Path.Combine(session, "Extracted");
                Directory.CreateDirectory(output);
                string list = Path.Combine(session, "SelectedOriginalAMD.txt");
                File.WriteAllLines(list, entries.Keys.Select(path => (DisplayRoot + "/" + path).Replace('/', '\\')),
                    new UTF8Encoding(false));
                progress(AmdExtractionPhase.Extracting, 0, 0);
                using (var process = Process.Start(new ProcessStartInfo(tool,
                    "x -y -bsp1 \"-o" + output + "\" \"-i@" + list + "\" \"" + package.Path + "\"") {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = session
                }))
                {
                    if (process == null) throw new IOException("FINESSE_EXTRACTOR_DID_NOT_START");
                    var stdout = ReadExtractorOutput(process.StandardOutput,
                        percent => progress(AmdExtractionPhase.Extracting, percent, 100));
                    var stderr = process.StandardError.ReadToEndAsync();
                    process.WaitForExit();
                    File.WriteAllText(Path.Combine(session, "7zr-stdout.txt"), stdout.GetAwaiter().GetResult());
                    File.WriteAllText(Path.Combine(session, "7zr-stderr.txt"), stderr.GetAwaiter().GetResult());
                    if (process.ExitCode != 0 && process.ExitCode != 1)
                        throw new IOException("7zr exit code: " + process.ExitCode);
                    progress(AmdExtractionPhase.Extracting, 100, 100);
                }
            }
            string display = Path.Combine(session, "Extracted", DisplayRoot.Replace('/', '\\'));
            int count = 0;
            progress(AmdExtractionPhase.VerifyingFiles, count, entries.Count);
            foreach (var entry in entries)
            {
                string path = Path.Combine(display, entry.Key.Replace('/', '\\'));
                DriverBackup.RequireOrdinaryPath(path);
                if (!File.Exists(path) || DriverBackup.Hash(path) != entry.Value)
                    throw new InvalidDataException("FINESSE_ORIGINAL_FILE_MISSING_OR_DIFFERENT: " + entry.Key);
                progress(AmdExtractionPhase.VerifyingFiles, ++count, entries.Count);
            }
            return display;
        }
        catch (Exception ex)
        {
            throw new IOException(session + Environment.NewLine + ex.Message, ex);
        }
    }

    internal static async Task<string> ReadExtractorOutput(TextReader reader, Action<int> progress)
    {
        var output = new StringBuilder();
        var prefix = new StringBuilder();
        var buffer = new char[1024];
        bool leading = true;
        int last = -1;
        int count;
        while ((count = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) != 0)
        {
            output.Append(buffer, 0, count);
            for (int i = 0; i < count; i++)
            {
                char value = buffer[i];
                if (value == '\r' || value == '\n' || value == '\b')
                {
                    prefix.Clear();
                    leading = true;
                }
                else if (leading)
                {
                    if (value == ' ' && prefix.Length == 0) continue;
                    if (value >= '0' && value <= '9' && prefix.Length < 3)
                    {
                        prefix.Append(value);
                        continue;
                    }
                    int percent;
                    if (value == '%' && Int32.TryParse(prefix.ToString(), out percent) &&
                        percent >= 0 && percent <= 100 && percent > last)
                    {
                        last = percent;
                        progress(percent);
                    }
                    leading = false;
                }
            }
        }
        return output.ToString();
    }

    internal static void VerifyAmdSignature(string path)
    {
        int result = WindowsSignatureStatus(path);
        if (result != 0) throw new IOException("FINESSE_AMD_SIGNATURE_NOT_TRUSTED: 0x" + result.ToString("X8"));
        using (var signer = X509Certificate.CreateFromSignedFile(path))
        using (var certificate = new X509Certificate2(signer))
            if (!String.Equals(certificate.GetNameInfo(X509NameType.SimpleName, false),
                "Advanced Micro Devices", StringComparison.OrdinalIgnoreCase))
                throw new IOException("FINESSE_AMD_SIGNATURE_PUBLISHER_MISMATCH");
    }

    internal static int WindowsSignatureStatus(string path, bool driverPolicy = false)
    {
        var file = new TrustFile { Size = (uint)Marshal.SizeOf(typeof(TrustFile)), Path = path };
        IntPtr pointer = Marshal.AllocHGlobal((int)file.Size);
        try
        {
            Marshal.StructureToPtr(file, pointer, false);
            var data = new TrustData { Size = (uint)Marshal.SizeOf(typeof(TrustData)),
                Ui = 2, Choice = 1, File = pointer, ProviderFlags = 0x10 };
            var policy = new Guid(driverPolicy ? "F750E6C3-38EE-11D1-85E5-00C04FC295EE" :
                "00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            return WinVerifyTrust(new IntPtr(-1), ref policy, ref data);
        }
        finally
        {
            Marshal.DestroyStructure(pointer, typeof(TrustFile));
            Marshal.FreeHGlobal(pointer);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TrustFile { public uint Size; public string Path; public IntPtr Handle, Subject; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public IntPtr PolicyData, SipData;
        public uint Ui, Revocation, Choice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr State, Url;
        public uint ProviderFlags, Context;
        public IntPtr SignatureSettings;
    }
}
