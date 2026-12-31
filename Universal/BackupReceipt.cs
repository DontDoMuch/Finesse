using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

internal sealed class BackupReceipt
{
    internal const string ReceiptName = "Finesse-VerifiedBackup.xml";
    internal string Folder, PublishedInf, DriverVersion, InstanceId;
    internal string ReceiptHash { get; private set; }
    internal DateTimeOffset CreatedUtc;
    private readonly Dictionary<string, string> files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    internal static void Save(string folder, DeviceSnapshot snapshot, IDictionary<string, string> hashes)
    {
        var receipt = new XElement("FinesseDriverBackup", new XAttribute("schema", 1),
            new XAttribute("device", snapshot.InstanceId), new XAttribute("publishedInf", snapshot.PublishedInf),
            new XAttribute("driverVersion", snapshot.Driver), new XAttribute("createdUtc", DateTimeOffset.UtcNow.ToString("O")),
            hashes.Select(file => new XElement("File", new XAttribute("path", file.Key), new XAttribute("sha256", file.Value))));
        string pending = Path.Combine(folder, ReceiptName + ".partial");
        using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            receipt.Save(output);
            output.Flush(true);
        }
        File.Move(pending, Path.Combine(folder, ReceiptName));
    }

    internal static BackupReceipt[] List(string root, string instanceId)
    {
        if (String.IsNullOrEmpty(instanceId)) return new BackupReceipt[0];
        DriverBackup.RequireOrdinaryPath(root);
        if (!Directory.Exists(root)) return new BackupReceipt[0];
        var results = new List<BackupReceipt>();
        foreach (string folder in Directory.EnumerateDirectories(root))
        {
            try
            {
                DriverBackup.RequireOrdinaryPath(folder);
                string receiptPath = Path.Combine(folder, ReceiptName);
                if (!File.Exists(receiptPath)) continue;
                DriverBackup.RequireOrdinaryPath(receiptPath);
                using (var input = File.OpenRead(receiptPath))
                using (var sha = SHA256.Create())
                {
                    string digest = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                    input.Position = 0;
                    using (var reader = XmlReader.Create(input, new XmlReaderSettings {
                        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2000000 }))
                    {
                        XElement xml = XElement.Load(reader);
                        if (xml.Name != "FinesseDriverBackup" || (string)xml.Attribute("schema") != "1" ||
                            !String.Equals(instanceId, (string)xml.Attribute("device"), StringComparison.OrdinalIgnoreCase))
                            continue;
                        var entry = new BackupReceipt {
                            Folder = folder, ReceiptHash = digest, InstanceId = instanceId, PublishedInf = (string)xml.Attribute("publishedInf"),
                            DriverVersion = (string)xml.Attribute("driverVersion"),
                            CreatedUtc = DateTimeOffset.ParseExact((string)xml.Attribute("createdUtc") ?? "", "O",
                                CultureInfo.InvariantCulture)
                        };
                        if (String.IsNullOrWhiteSpace(entry.PublishedInf) || String.IsNullOrWhiteSpace(entry.DriverVersion))
                            continue;
                        foreach (var file in xml.Elements("File"))
                            entry.files.Add((string)file.Attribute("path") ?? "", (string)file.Attribute("sha256"));
                        if (entry.files.Count > 0) results.Add(entry);
                    }
                }
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                    ex is XmlException || ex is FormatException)) throw;
            }
        }
        return results.OrderByDescending(entry => entry.CreatedUtc).ToArray();
    }

    internal bool Records(string path, string digest)
    {
        string prefix = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(path);
        string expected;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            files.TryGetValue(full.Substring(prefix.Length), out expected) && expected == digest;
    }

    internal void Verify()
    {
        string root = Path.GetFullPath(Folder) + Path.DirectorySeparatorChar;
        foreach (var file in files)
        {
            if (String.IsNullOrWhiteSpace(file.Key) || Path.IsPathRooted(file.Key))
                throw new InvalidDataException("FINESSE_BACKUP_RECEIPT_PATH_INVALID");
            string path = Path.GetFullPath(Path.Combine(root, file.Key));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                path.Equals(Path.Combine(root, ReceiptName), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("FINESSE_BACKUP_RECEIPT_PATH_INVALID");
            DriverBackup.RequireOrdinaryPath(path);
            if (!File.Exists(path) || !String.Equals(DriverBackup.Hash(path), file.Value, StringComparison.Ordinal))
                throw new InvalidDataException("FINESSE_BACKUP_FILE_MISSING_OR_DIFFERENT: " + file.Key);
        }
    }

    internal string VerifyRestorePackage()
    {
        string receipt = Path.Combine(Folder, ReceiptName);
        DriverBackup.RequireOrdinaryPath(receipt);
        if (DriverBackup.Hash(receipt) != ReceiptHash)
            throw new InvalidDataException("The backup receipt changed. Select and verify the backup again.");
        Verify();
        string root = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var recorded = new HashSet<string>(files.Keys.Select(path => Path.GetFullPath(Path.Combine(root, path))),
            StringComparer.OrdinalIgnoreCase);
        var infs = recorded.Where(path => Path.GetExtension(path).Equals(".inf", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (infs.Length != 1)
            throw new InvalidDataException("Finesse could not identify a single INF in the selected backup.");
        string inf = infs[0];
        string catalog = Path.Combine(Path.GetDirectoryName(inf), DriverBackup.CatalogName(inf));
        if (!recorded.Contains(catalog))
            throw new InvalidDataException("The selected backup has no verified driver catalog.");
        RequireRecordedFiles(root, Path.Combine(root, ReceiptName), recorded);
#if FINESSE_LOCAL
        LocalRelease.CheckBackupDate(catalog);
#endif
        return inf;
    }

    private static void RequireRecordedFiles(string directory, string receipt, HashSet<string> recorded)
    {
        DriverBackup.RequireOrdinaryPath(directory);
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            DriverBackup.RequireOrdinaryPath(entry);
            if (Directory.Exists(entry)) RequireRecordedFiles(entry, receipt, recorded);
            else if (!String.Equals(entry, receipt, StringComparison.OrdinalIgnoreCase) && !recorded.Contains(entry))
                throw new InvalidDataException("The backup contains a file that is missing from its receipt: " + Path.GetFileName(entry));
        }
    }

    public override string ToString()
    {
        string version = DriverVersion == DeviceRules.Target ? "AMD 26.12.1" :
            DriverVersion == "32.0.32029.2010" ? "AMD 26.11.2" : DriverVersion;
        return version + " · " + PublishedInf + " · " + CreatedUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";
    }
}
