using System.Diagnostics;
using System.Formats.Asn1;
using System.Security.Cryptography;

namespace Finesse.Compatibility;

/// <summary>
/// Source-driven offline catalog generation adapted from frozen M149.
/// Requires the exact pinned Microsoft WDK Inf2Cat executable and the staged
/// verified Finesse 194-file candidate. Generates an UNSIGNED .cat only.
/// Never creates/imports certificates, signs files, stages drivers, binds a GPU,
/// installs software or schedules a restart.
/// </summary>
public static class Amd26111UnsignedCatalogGenerator
{
    public const string PinnedInf2CatSha256 =
        "82C302FC9069783674B51665CE80E769F8500DB7FC737A4B8A3773C521950B86";

    public sealed record Result(string UnsignedCatalogPath, string Sha256,
        int VerifiedDriverFiles, bool CatalogContainsSigners,
        string StdoutLog, string StderrLog, int ExitCode);

    public static Task<Result> GenerateAsync(
        AmdSourceFirstStager.UnsignedStageResult staged,
        Amd26111CandidateRecipe.VerifiedCandidate candidate,
        string original194ManifestText,
        string verifiedInf2CatExe,
        CancellationToken token = default,
        IProgress<(string Phase, int Done, int Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return GenerateAsync(staged, candidate,
            Amd26111SourceInventory.ParsePinned26111(original194ManifestText),
            Amd26111SourceInventory.PinnedCandidateManifestHash(candidate.Profile),
            OfficialAmd26111SourceContract.VerifiedRelease26111, verifiedInf2CatExe, token, progress);
    }

    internal static async Task<Result> GenerateAsync(
        AmdSourceFirstStager.UnsignedStageResult staged,
        Amd26111CandidateRecipe.VerifiedCandidate candidate,
        AmdVerifiedSourceInventory sourceProofs, string expected,
        OfficialAmd26111SourceContract contract, string verifiedInf2CatExe,
        CancellationToken token, IProgress<(string Phase, int Done, int Total)>? progress)
    {
        ArgumentNullException.ThrowIfNull(staged);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Inf2Cat requires Windows.");

        var original = staged.OriginalInventorySha256;
        if (original != sourceProofs.CanonicalSha256 ||
            staged.CandidateInventorySha256 != expected || staged.VerifiedFiles != contract.SelectedFileCount ||
            staged.SignedOrInstallable ||
            Amd26111SourceInventory.CandidateManifestSha256(sourceProofs, candidate, contract) != expected)
            throw new InvalidDataException("FINESSE_INF2CAT_UNVERIFIED_STAGE");

        string root = Path.GetFullPath(staged.PackageRoot);
        string originalCat = Path.GetFullPath(staged.PreservedOriginalCatalog);
        string tool = Path.GetFullPath(verifiedInf2CatExe);
        RejectReparseAncestors(root);
        RejectReparseAncestors(originalCat);
        RejectReparseAncestors(tool);
        if (!Directory.Exists(root) || !File.Exists(originalCat) ||
            !File.Exists(tool) || ShaFile(tool) != PinnedInf2CatSha256)
            throw new InvalidDataException("FINESSE_INF2CAT_MISSING_OR_UNPINNED");
        if (ShaFile(originalCat) != staged.OriginalCatalogSha256)
            throw new InvalidDataException("FINESSE_INF2CAT_ORIGINAL_AMD_CATALOG_CHANGED");

        string infPath = Path.Combine(root, contract.OriginalInfRelative);
        string datPath = Path.Combine(root, contract.OriginalDatRelative);
        if (!File.Exists(infPath) || !File.Exists(datPath) ||
            ShaFile(infPath) != candidate.InfSha256 ||
            ShaFile(datPath) != candidate.DatSha256 ||
            Convert.ToHexString(SHA256.HashData(candidate.InfBytes)) != candidate.InfSha256 ||
            Convert.ToHexString(SHA256.HashData(candidate.DatBytes)) != candidate.DatSha256)
            throw new InvalidDataException("FINESSE_INF2CAT_INF_DAT_CHANGED");
        string target = Path.Combine(root, contract.OriginalMainCatalogRelative);
        if (File.Exists(target))
            throw new InvalidDataException("FINESSE_INF2CAT_MAIN_CATALOG_ALREADY_EXISTS");

        // Manifest entry values for all 194 candidate files, including the
        // 192 unchanged originals. Do not trust a prepared folder only because
        // its two edited files match.
        var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        if (before.Length != contract.SelectedFileCount)
            throw new InvalidDataException("FINESSE_INF2CAT_FILE_COUNT_NOT_194");
        var beforeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        progress?.Report(("Hashing candidate files before catalog generation", 0, before.Length));
        foreach (string file in before)
        {
            token.ThrowIfCancellationRequested();
            RejectReparseAncestors(file);
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            Amd26111SourceInventory.ValidateRelative(relative);
            if (!beforeMap.TryAdd(relative, ShaFile(file)))
                throw new InvalidDataException("FINESSE_INF2CAT_CASE_COLLISION");
            progress?.Report(("Hashing candidate files before catalog generation", beforeMap.Count, before.Length));
        }
        // Match every filename and SHA to the separately pinned authentic AMD
        // original, allowing ONLY the two known candidate replacements.
        if (beforeMap.Count != sourceProofs.Entries.Count)
            throw new InvalidDataException("FINESSE_INF2CAT_UNEXPECTED_FILESET");
        foreach (AmdSourceFileProof file in sourceProofs.Entries)
        {
            string hash = file.Relative.Equals(contract.OriginalInfRelative,
                StringComparison.OrdinalIgnoreCase) ? candidate.InfSha256 :
                file.Relative.Equals(contract.OriginalDatRelative,
                StringComparison.OrdinalIgnoreCase) ? candidate.DatSha256 : file.Sha256;
            if (!beforeMap.TryGetValue(file.Relative, out string? actualHash) ||
                actualHash != hash)
                throw new InvalidDataException("FINESSE_INF2CAT_SOURCE_HASH_MISMATCH: " + file.Relative);
        }

        string evidenceDir = Path.GetDirectoryName(staged.EvidencePath) ??
            throw new InvalidDataException("FINESSE_INF2CAT_NO_EVIDENCE_FOLDER");
        Directory.CreateDirectory(evidenceDir);
        string stdout = Path.Combine(evidenceDir, "Finesse-Inf2Cat-stdout.txt");
        string stderr = Path.Combine(evidenceDir, "Finesse-Inf2Cat-stderr.txt");
        if (File.Exists(stdout) || File.Exists(stderr))
            throw new IOException("FINESSE_INF2CAT_LOGS_ALREADY_EXIST");
        string scratch = Path.Combine(evidenceDir, "CatalogWork-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
        int copied = 0;
        progress?.Report(("Verifying isolated catalog workspace copies", 0, beforeMap.Count));
        foreach (var entry in beforeMap)
        {
            token.ThrowIfCancellationRequested();
            string relative = entry.Key.Replace('/', Path.DirectorySeparatorChar);
            string dest = Path.Combine(scratch, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(Path.Combine(root, relative), dest);
            if (ShaFile(dest) != entry.Value)
                throw new InvalidDataException("FINESSE_CATALOG_WORK_COPY_HASH_MISMATCH: " + entry.Key);
            progress?.Report(("Verifying isolated catalog workspace copies", ++copied, beforeMap.Count));
        }
        var start = new ProcessStartInfo(tool)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(tool)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("/driver:" + scratch);
        start.ArgumentList.Add("/os:10_GE_X64");
        start.ArgumentList.Add("/verbose");

        progress?.Report(("Generating catalog with Microsoft Inf2Cat", 0, 0));
        using Process process = Process.Start(start) ??
            throw new IOException("FINESSE_INF2CAT_COULD_NOT_START");
        string stdoutText;
        string stderrText;
        try
        {
            Task<string> o = process.StandardOutput.ReadToEndAsync(token);
            Task<string> e = process.StandardError.ReadToEndAsync(token);
            await Task.WhenAll(o, e, process.WaitForExitAsync(token));
            stdoutText = o.Result;
            stderrText = e.Result;
        }
        catch
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync(CancellationToken.None);
            }
            throw;
        }
        await File.WriteAllTextAsync(stdout, stdoutText, token);
        await File.WriteAllTextAsync(stderr, stderrText, token);
        if (process.ExitCode != 0)
            throw new InvalidDataException("FINESSE_INF2CAT_FAILED_EXIT_" + process.ExitCode);
        string generated = Path.Combine(scratch, contract.OriginalMainCatalogRelative);
        if (!File.Exists(generated) || new FileInfo(generated).Length < 128)
            throw new InvalidDataException("FINESSE_INF2CAT_CATALOG_MISSING");

        // A generated catalog is SignedData with ZERO SignerInfos. This is
        // NOT the live Finesse-signed catalog and is not installable.
        int count = CountCmsSigners(generated);
        if (count != 0)
            throw new InvalidDataException("FINESSE_INF2CAT_UNEXPECTEDLY_SIGNED");
        int rechecked = 0;
        progress?.Report(("Rechecking candidate hashes after catalog generation", 0, beforeMap.Count));
        foreach ((string relative, string expectedHash) in beforeMap)
        {
            token.ThrowIfCancellationRequested();
            string file = Path.Combine(root,
                relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file) || ShaFile(file) != expectedHash)
                throw new InvalidDataException("FINESSE_INF2CAT_MODIFIED_CANDIDATE_FILE: " + relative);
            progress?.Report(("Rechecking candidate hashes after catalog generation", ++rechecked, beforeMap.Count));
        }
        progress?.Report(("Checking catalog output and unchanged inputs", 0, 0));
        // Component catalogs can be regenerated in scratch, but no generated
        // component catalog is ever copied into the installable candidate.
        // Confirm the isolated run did not change any non-catalog inputs.
        foreach (var entry in beforeMap)
        {
            if (entry.Key.EndsWith(".cat", StringComparison.OrdinalIgnoreCase))
                continue;
            string input = Path.Combine(scratch, entry.Key.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(input) || ShaFile(input) != entry.Value)
                throw new InvalidDataException("FINESSE_CATALOG_WORK_INPUT_CHANGED: " + entry.Key);
        }
        if (Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length != contract.SelectedFileCount)
            throw new InvalidDataException("FINESSE_CATALOG_CANDIDATE_FILESET_CHANGED");
        string generatedHash = ShaFile(generated);
        File.Copy(generated, target, overwrite: false);
        if (ShaFile(target) != generatedHash)
            throw new InvalidDataException("FINESSE_CATALOG_PUBLISH_HASH_MISMATCH");
        var afterFiles = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        if (afterFiles.Length != contract.SelectedFileCount + 1 ||
            afterFiles.Count(file => !beforeMap.ContainsKey(
                Path.GetRelativePath(root, file).Replace('\\', '/'))) != 1)
            throw new InvalidDataException("FINESSE_INF2CAT_UNEXPECTED_FILE_MUTATION");
        if (ShaFile(originalCat) != staged.OriginalCatalogSha256)
            throw new InvalidDataException("FINESSE_INF2CAT_ORIGINAL_CATALOG_MUTATED");

        return new Result(target, ShaFile(target), contract.SelectedFileCount, false,
            stdout, stderr, process.ExitCode);
        }
        finally
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true);
        }
    }

    private static int CountCmsSigners(string path)
    {
        var cms = new AsnReader(File.ReadAllBytes(path), AsnEncodingRules.BER);
        var content = cms.ReadSequence();
        if (content.ReadObjectIdentifier() != "1.2.840.113549.1.7.2")
            throw new InvalidDataException("FINESSE_INF2CAT_NOT_PKCS7_SIGNEDDATA");
        var wrapper = content.ReadSequence(new Asn1Tag(
            TagClass.ContextSpecific, 0, true));
        var signed = wrapper.ReadSequence();
        signed.ReadInteger();
        signed.ReadSetOf(skipSortOrderValidation: true);
        signed.ReadSequence();
        while (signed.HasData &&
               signed.PeekTag().TagClass == TagClass.ContextSpecific)
            signed.ReadEncodedValue();
        var signers = signed.ReadSetOf(skipSortOrderValidation: true);
        int count = 0;
        while (signers.HasData)
        {
            signers.ReadEncodedValue();
            count++;
        }
        signed.ThrowIfNotEmpty();
        wrapper.ThrowIfNotEmpty();
        content.ThrowIfNotEmpty();
        cms.ThrowIfNotEmpty();
        return count;
    }

    private static string ShaFile(string file)
    {
        using var stream = new FileStream(file, FileMode.Open,
            FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void RejectReparseAncestors(string path)
    {
        string? current = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FINESSE_INF2CAT_REPARSE_PATH_REJECTED");
            string? parent = Path.GetDirectoryName(current);
            if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                break;
            current = parent;
        }
    }
}
