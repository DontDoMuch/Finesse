using System.Globalization;

namespace Finesse.Compatibility;

/// <summary>
/// Exact identifiers required to read previous postboot records, recognize old
/// certificates and reproduce the archived 26.11.1 driver file byte for byte.
/// New files, tasks and messages use the product name.
/// </summary>
internal static class LegacyFormat
{
    internal static string Identifier(int version) => "M" + version.ToString(CultureInfo.InvariantCulture);
    internal static readonly string Postboot = Identifier(195);
    internal static readonly string ReportPrefix = Postboot + "-";
    internal static readonly string FirstReport = ReportPrefix + "FirstPostboot-";
    internal static readonly string Outcome = ReportPrefix + "Postboot-Outcome.json";
}
