internal static class ReleaseVersion
{
    internal const string Current = "26.12.1";
    internal const string Previous = "26.11.2";
    internal const string File = Current + ".0";
    internal static string Notes(bool recovery)
    {
        return "https://www.amd.com/en/resources/support-articles/release-notes/rn-rad-win-" +
            (recovery ? Previous : Current).Replace('.', '-') + ".html";
    }
}
