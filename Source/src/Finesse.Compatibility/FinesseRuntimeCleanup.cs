namespace Finesse.Compatibility;

/// <summary>Identify only reproducible extraction data from a completed session.
/// Keep the backup, downloaded inputs, reports and staged validation executable.</summary>
internal static class FinesseRuntimeCleanup
{
    private static readonly string[] DisposableDirectories =
        ["OriginalAmdExtraction", "SoftwareExtraction"];

    internal sealed record Result(string[] Candidates, string[] Warnings);

    internal static Result InspectDisposableExtractions(string? session)
    {
        if (session is null) return new([], ["Session unavailable"]);
        string root = Path.GetFullPath(session);
        string name = Path.GetFileName(root);
        if (!string.Equals(Path.GetDirectoryName(root), FinessePaths.SessionsRoot(),
                StringComparison.OrdinalIgnoreCase) ||
            !name.StartsWith("Finesse-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[8..], "N", out _))
            throw new InvalidDataException("FINESSE_CLEANUP_SESSION_IDENTITY_INVALID");
        RequireOrdinaryAncestors(root);
        var removed = new List<string>();
        var warnings = new List<string>();
        foreach (string relative in DisposableDirectories)
        {
            string directory = Path.Combine(root, relative);
            try
            {
                if (!Directory.Exists(directory)) continue;
                // Preflight the complete owned subtree. Never traverse a junction.
                RequireOrdinaryAncestors(directory);
                var pending = new Stack<string>();
                pending.Push(directory);
                while (pending.Count > 0)
                {
                    string current = pending.Pop();
                    foreach (string entry in Directory.EnumerateFileSystemEntries(current))
                    {
                        FileAttributes attributes = File.GetAttributes(entry);
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException("FINESSE_CLEANUP_REPARSE_ENTRY");
                        if ((attributes & FileAttributes.Directory) != 0)
                            pending.Push(entry);
                    }
                }
                // Inspection only: deletion requires verified ownership and ACLs.
                removed.Add(relative);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                warnings.Add(relative + ": " + error.Message);
            }
        }
        return new(removed.ToArray(), warnings.ToArray());
    }

    private static void RequireOrdinaryAncestors(string path)
    {
        string? current = Path.GetFullPath(path);
        while (current is not null)
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FINESSE_CLEANUP_REPARSE_ANCESTOR");
            current = Path.GetDirectoryName(current);
        }
    }
}
