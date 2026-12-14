using System.Globalization;
using System.Text.RegularExpressions;

namespace Overtray.Core.Updates;

// Release tags as the release workflow makes them: "v" and three numbers.
public static partial class ReleaseTag
{
    // "v1.2.3" → 1.2.3; null for anything else, pre-release tags included.
    public static Version? Parse(string? tag)
    {
        var match = tag is null ? null : TagPattern().Match(tag);
        if (match is not { Success: true })
            return null;

        int Part(int group) => int.Parse(match.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
        return new Version(Part(1), Part(2), Part(3));
    }

    // Compares three parts only: the assembly version carries a fourth (0.2.0.0), which would
    // otherwise sort above the tag's 0.2.0.
    public static bool IsNewer(string? tag, Version current) =>
        Parse(tag) is { } latest && latest > new Version(current.Major, current.Minor, Math.Max(current.Build, 0));

    [GeneratedRegex(@"^v(\d{1,9})\.(\d{1,9})\.(\d{1,9})$", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();
}
