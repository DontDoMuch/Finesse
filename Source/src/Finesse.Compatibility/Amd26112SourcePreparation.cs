namespace Finesse.Compatibility;

/// <summary>
/// Pinned AMD 26.11.2 source preparation for all three Finesse profiles.
/// Outputs unsigned packages and keeps the original AMD catalog separate.
/// </summary>
public static class Amd26112SourcePreparation
{
    private static readonly OfficialAmd26111SourceContract Contract =
        OfficialAmd26111SourceContract.VerifiedRelease26112;

    internal const string SourceManifestSha256 =
        "09B2E1B8CC965E4694CA9D0DDFB422B6C9FC15D601B4EDA848BAAE4D6CB8A82C";
    internal const string OriginalCatalogSha256 =
        "1B53FA77D2C0CD1BE20D5A044F6A60895945AB3BC5447F612D7EC75ECFE8E954";
    private const string ReleaseMarker =
        "26.20.29.02-261116a-206168C-AMD-Software-Adrenalin-Edition";
    private const string Annotation = "\r\n; Finesse 26.11.2 device profile\r\n\r\n";
    private const string PhoenixDatSha256 =
        "216C16F28D44D16A182618F6C9D0C75428DDB0EA06D3026BF3DCD8EA2A043368";

    public static async Task<AmdSourceFirstStager.UnsignedStageResult> PrepareAsync(
        string installer, string extractor, string manifestText, HandheldProfile profile,
        string freshOutputDirectory, string? inf2Cat = null, CancellationToken token = default)
    {
        string output = Path.GetFullPath(freshOutputDirectory);
        if (Directory.Exists(output) || File.Exists(output))
            throw new IOException("Choose a fresh preparation output directory.");

        AmdVerifiedSourceInventory inventory = ParseInventory(manifestText);
        var extracted = await Amd26111ArchiveExtraction.ExtractAsync(
            installer, extractor, Path.Combine(output, "OfficialOriginal"),
            inventory, Contract, OriginalCatalogSha256, token, null);
        return await StageAsync(extracted.DisplayRoot, inventory,
            profile, Path.Combine(output, "UnsignedCandidate"), inf2Cat, token);
    }

    public static Task<AmdSourceFirstStager.UnsignedStageResult> StageExtractedAsync(
        string displayRoot, string manifestText, HandheldProfile profile,
        string freshOutputDirectory, CancellationToken token = default) =>
        StageAsync(displayRoot, ParseInventory(manifestText), profile,
            freshOutputDirectory, null, token);

    private static AmdVerifiedSourceInventory ParseInventory(string manifestText) =>
        Amd26111SourceInventory.ParseAndVerify(manifestText, Contract, SourceManifestSha256);

    private static async Task<AmdSourceFirstStager.UnsignedStageResult> StageAsync(
        string displayRoot, AmdVerifiedSourceInventory inventory, HandheldProfile profile,
        string freshOutputDirectory, string? inf2Cat, CancellationToken token)
    {
        string policy = FrozenProfileRegistryPolicies.RequireAuthorized(profile);
        var pins = PinsFor(profile);
        var candidate = await BuildCandidateAsync(displayRoot, profile, policy, token);
        var staged = await AmdSourceFirstStager.StageAsync(
            displayRoot, freshOutputDirectory, inventory, candidate,
            pins.Inventory, Contract, OriginalCatalogSha256, token, null);
        if (inf2Cat is not null)
            await Amd26111UnsignedCatalogGenerator.GenerateAsync(
                staged, candidate, inventory, pins.Inventory, Contract, inf2Cat, token, null);
        return staged;
    }

    internal static (string ProfileInf, string CleanedInf, string Dat, string Inventory)
        PinsFor(HandheldProfile profile) =>
        profile.Id switch
        {
            "LegionGo1" => (
                "0C7E3D1E29E87BA24D05E81C32F4B5A4BA6DE56F4D710CBA4801266D8F19A191",
                "ECC0B26F916DE9B8FCE97C0798BFF9D34CFEE68AFA0EE640964035494B7364B2",
                PhoenixDatSha256,
                "06BD47E0A8E35A97A0830FA077B84A61CF1BA673881FB82A0B9FC9D983819618"),
            "LegionGoS-Z1Extreme" => (
                "497AF5FA7CA752F35CA0B7F267179DF511F1C1FC55FF3BE9F0DF29770CD159FE",
                "5E4E9005664506BB70D5274BD41521A6894B76EDCC3C140625DDD3228B13B8C1",
                PhoenixDatSha256,
                "E03A380115946238D36EBEA8B901495722DBC8BA8EE5876EA67786685D4D2CF3"),
            "LegionGo2-Z2Extreme" => (
                "C3BC526AA97CEFBE0FC034D5E635AD613E9C3C8E55E56C9C06D59A9992FA1D75",
                "082FC2BB6A78C390ABD502A56E0DC27DD6364764D6E5D47CF5A2C1F9135570CC",
                "6260C544F7843A55B2F9A8BC2A65B080ACA73402BC3C6949D90CDE4DC1A73D37",
                "690E644C8E9767D0056EBCB22F25CDF2C6AF1D3F645BCBEA9D25E0D9B52E487A"),
            _ => throw new InvalidDataException("Unsupported 26.11.2 profile.")
        };

    internal static async Task<Amd26111CandidateRecipe.VerifiedCandidate> BuildCandidateAsync(
        string displayRoot, HandheldProfile profile, string policy, CancellationToken token)
    {
        var (expectedProfileInf, expectedCleanedInf, expectedDat, _) = PinsFor(profile);

        byte[] originalInf = await File.ReadAllBytesAsync(
            Path.Combine(displayRoot, Contract.OriginalInfRelative), token);
        byte[] originalDat = await File.ReadAllBytesAsync(
            Path.Combine(displayRoot, Contract.OriginalDatRelative), token);
        if (AmdInfSourceRebuilder.Sha256(originalInf) != Contract.OriginalInfSha256 ||
            AmdInfSourceRebuilder.Sha256(originalDat) != Contract.OriginalDatSha256)
            throw new InvalidDataException("AMD 26.11.2 original INF/DAT hashes do not match.");

        byte[] preparedInf = AmdInfSourceRebuilder.BuildProfileInf(
            originalInf, profile, policy, Annotation);
        if (AmdInfSourceRebuilder.Sha256(preparedInf) != expectedProfileInf)
            throw new InvalidDataException("AMD 26.11.2 profile INF hash mismatch.");

        // These are the two absent companion INFs in the pinned source archive.
        string cleanedInf = AmdInfCopyInfClosure.RemoveVerifiedDependencies(
            System.Text.Encoding.Latin1.GetString(preparedInf), profile,
            [new("CopyINF = .\\amdcp\\amdcp.inf\r\n", 11),
             new("CopyINF=amduw23e.inf\r\n", 11)]);
        byte[] inf = System.Text.Encoding.Latin1.GetBytes(cleanedInf);
        byte[] dat = AmdDatReleaseRebuilder.BuildForVerifiedProfile(originalDat, ReleaseMarker, profile);
        if (AmdInfSourceRebuilder.Sha256(inf) != expectedCleanedInf ||
            AmdInfSourceRebuilder.Sha256(dat) != expectedDat)
            throw new InvalidDataException("AMD 26.11.2 rebuilt INF/DAT hashes do not match.");

        return new Amd26111CandidateRecipe.VerifiedCandidate(
            profile, inf, dat, expectedCleanedInf, expectedDat, ReleaseMarker);
    }
}
