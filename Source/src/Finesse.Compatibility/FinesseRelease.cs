namespace Finesse.Compatibility;

/// <summary>
/// The desktop entry point opts into 26.11.2 once per process, including
/// elevated and postboot launches. Standalone 26.11.1 tools retain their
/// original default and explicitly pinned recipes.
/// </summary>
public static class FinesseRelease
{
    private static int _desktop26112;

    public static void Select26112Desktop() => Interlocked.Exchange(ref _desktop26112, 1);

    internal static bool Is26112 => Volatile.Read(ref _desktop26112) != 0;
    internal static string Version => Is26112 ? "26.11.2" : "26.11.1";

    internal static OfficialAmd26111SourceContract Source => Is26112
        ? OfficialAmd26111SourceContract.VerifiedRelease26112
        : OfficialAmd26111SourceContract.VerifiedRelease26111;

    internal static string ManifestSha256 => Is26112
        ? Amd26112SourcePreparation.SourceManifestSha256
        : Amd26111SourceInventory.PinnedOriginalManifestSha256;

    internal static string CatalogSha256 => Is26112
        ? Amd26112SourcePreparation.OriginalCatalogSha256
        : LiveSigningPreflight.PinnedOriginalAmdMainCatalogSha256;

    public static AmdVerifiedSourceInventory ParseDesktopManifest(string text) =>
        Amd26111SourceInventory.ParseAndVerify(text, Source, ManifestSha256);

    internal static string CandidateManifestHash(HandheldProfile profile) => Is26112
        ? Amd26112SourcePreparation.PinsFor(profile).Inventory
        : Amd26111SourceInventory.PinnedCandidateManifestHash(profile);

    internal static Task<OfficialAmdInstallerVerifier.VerifiedSource> VerifyAsync(
        string path, CancellationToken token,
        IProgress<(string Phase, long Copied, long Total)>? progress = null) =>
        OfficialAmdInstallerVerifier.VerifyAsync(path, Source, token, progress);

    internal static Task<OfficialAmdInstallerVerifier.VerifiedSource> DownloadAsync(
        string path, IProgress<(long Copied, long Total)>? progress, CancellationToken token,
        IProgress<(string Phase, long Copied, long Total)>? acquisitionProgress) =>
        Is26112
            ? OfficialAmd26111Downloader.Download26112FreshAsync(path, progress, token, acquisitionProgress)
            : OfficialAmd26111Downloader.DownloadFreshAsync(path, progress, token, acquisitionProgress);
}
