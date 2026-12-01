using System.Security.Cryptography;

namespace Finesse.Compatibility;

/// <summary>Persistent untrusted AMD cache input; authenticate a protected copy before use.</summary>
internal static class FinesseAmdCache
{
    internal static async Task<OfficialAmdInstallerVerifier.VerifiedSource> AcquireAsync(
        string freshProtectedRoot, IProgress<(long Copied, long Total)>? progress,
        CancellationToken token,
        IProgress<(string Phase, long Copied, long Total)>? acquisitionProgress = null)
    {
        var contract = OfficialAmd26111SourceContract.VerifiedRelease26111;
        string? cache = null;
        try { cache = Path.Combine(FinessePaths.AmdCacheRoot(), contract.InstallerFileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
        string root = Path.GetFullPath(freshProtectedRoot);
        if (Directory.Exists(root) || File.Exists(root))
            throw new IOException("FINESSE_AMD_STAGE_ALREADY_EXISTS");
        if (cache is not null && File.Exists(cache))
        {
            string attempt = root + ".cache-" + Guid.NewGuid().ToString("N");
            try
            {
                acquisitionProgress?.Report(("Checking cached AMD package", 0, 0));
                Directory.CreateDirectory(attempt);
                string staged = Path.Combine(attempt, contract.InstallerFileName);
                await using (var source = new FileStream(cache, FileMode.Open, FileAccess.Read, FileShare.Read,
                    1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    if (source.Length != contract.ExactInstallerBytes)
                        throw new InvalidDataException("FINESSE_CACHE_LENGTH_MISMATCH");
                    await using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    byte[] buffer = new byte[1024 * 1024];
                    long copied = 0;
                    int count;
                    while ((count = await source.ReadAsync(buffer.AsMemory(), token)) != 0)
                    {
                        copied += count;
                        if (copied > contract.ExactInstallerBytes)
                            throw new InvalidDataException("FINESSE_CACHE_LENGTH_MISMATCH");
                        await output.WriteAsync(buffer.AsMemory(0, count), token);
                        progress?.Report((copied, contract.ExactInstallerBytes));
                        acquisitionProgress?.Report(("Copying cached AMD package", copied, contract.ExactInstallerBytes));
                    }
                }
                await OfficialAmdInstallerVerifier.Verify26111Async(staged, token, acquisitionProgress);
                acquisitionProgress?.Report(("Finalizing protected AMD package", 0, 0));
                Directory.Move(attempt, root);
                return await OfficialAmdInstallerVerifier.Verify26111Async(
                    Path.Combine(root, contract.InstallerFileName), token, acquisitionProgress);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidDataException)
            {
                if (Directory.Exists(root)) throw;
                acquisitionProgress?.Report(("Cached package could not be verified; downloading from AMD", 0, 0));
                // Untrusted, missing or unreadable cache is not an install failure.
            }
            finally
            {
                if (Directory.Exists(attempt)) Directory.Delete(attempt, recursive: true);
            }
        }
        // Only official AMD acquisition supplies the fallback. Persistent cache
        // publishing is deferred to a non-elevated user-context operation.
        return await OfficialAmd26111Downloader.DownloadFreshAsync(root, progress, token, acquisitionProgress);
    }
}
