namespace Finesse.Compatibility;

/// <summary>
/// The public Finesse preparation boundary intended to replace the *ordering*
/// of frozen M194's M80Recipe.LoadForM194-before-download dependency.
///
/// Step 1: authenticate the exact original AMD EXE with Windows trust and
/// frozen file identity. Step 2: validate already-extracted official source,
/// construct pinned INF/DAT in memory, and prepare a 194-file UNSIGNED folder.
///
/// Extraction itself is deliberately outside this method: the caller must
/// extract the authenticated installer with a separately reviewed extractor,
/// into an isolated directory, then supply that directory. All 194 original
/// files are SHA-pinned independently, preventing mismatched extraction.
/// </summary>
public static class Amd26111TwoPhasePreparation
{
    public sealed record PreparationReceipt(
        OfficialAmdInstallerVerifier.VerifiedSource Installer,
        Amd26111CandidateRecipe.VerifiedCandidate Candidate,
        AmdSourceFirstStager.UnsignedStageResult UnsignedStage);

    public static async Task<PreparationReceipt> VerifyAndStageAsync(
        string officialAmdInstallerPath,
        string extractedDisplayRoot,
        string original194Manifest,
        string authorizedLenovoRegistryPolicy,
        HandheldProfile exactProfile,
        string freshOutputDirectory,
        CancellationToken cancellationToken = default,
        IProgress<(string Phase, int Done, int Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(original194Manifest);
        ArgumentNullException.ThrowIfNull(authorizedLenovoRegistryPolicy);
        ArgumentNullException.ThrowIfNull(exactProfile);
        if (HandheldProfiles.Resolve(exactProfile.HardwareId) != exactProfile)
            throw new InvalidDataException("FINESSE_EXACT_HARDWARE_PROFILE_REQUIRED");

        // The existing public installer cannot proceed on unsigned or merely
        // name-matching AMD files. This is a REAL WinVerifyTrust check.
        progress?.Report(("Authenticating AMD installer", 0, 0));
        OfficialAmdInstallerVerifier.VerifiedSource source =
            await FinesseRelease.VerifyAsync(
                officialAmdInstallerPath, cancellationToken);

        var contract = FinesseRelease.Source;
        string root = Path.GetFullPath(extractedDisplayRoot);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("FINESSE_OFFICIAL_DISPLAY_ROOT_NOT_EXTRACTED");
        string infPath = Path.Combine(root,
            contract.OriginalInfRelative.Replace('/', Path.DirectorySeparatorChar));
        string datPath = Path.Combine(root,
            contract.OriginalDatRelative.Replace('/', Path.DirectorySeparatorChar));
        // The staging layer requires the whole 194-file inventory, including
        // the original original INF and DAT. Validate manifest identity first.
        var inventory = FinesseRelease.ParseDesktopManifest(original194Manifest);
        if (!File.Exists(infPath) || !File.Exists(datPath))
            throw new FileNotFoundException("FINESSE_ORIGINAL_AMD_INF_OR_DAT_MISSING");

        progress?.Report(("Rebuilding device-specific INF and DAT", 0, 0));
        Amd26111CandidateRecipe.VerifiedCandidate candidate = FinesseRelease.Is26112
            ? await Amd26112SourcePreparation.BuildCandidateAsync(
                root, exactProfile, authorizedLenovoRegistryPolicy, cancellationToken)
            : Amd26111CandidateRecipe.Build(
                await File.ReadAllBytesAsync(infPath, cancellationToken),
                await File.ReadAllBytesAsync(datPath, cancellationToken),
                authorizedLenovoRegistryPolicy, exactProfile);

        AmdSourceFirstStager.UnsignedStageResult staged =
            await AmdSourceFirstStager.StageAsync(
                root, freshOutputDirectory, inventory, candidate,
                FinesseRelease.CandidateManifestHash(exactProfile), contract,
                FinesseRelease.Is26112 ? FinesseRelease.CatalogSha256 : null, cancellationToken, progress);
        if (staged.VerifiedFiles != contract.SelectedFileCount || staged.SignedOrInstallable)
            throw new InvalidDataException("FINESSE_UNEXPECTED_SIGNED_OR_INCOMPLETE_STAGE");

        return new PreparationReceipt(source, candidate, staged);
    }
}
