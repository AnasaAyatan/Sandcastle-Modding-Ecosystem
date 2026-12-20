using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Core;

// Phase 1 supports stable three-component versions only, deliberately rejecting
// unsupported prerelease, build metadata, caret, tilde and OR syntax.
public static class StableVersions
{
    private static readonly Regex VersionPattern = new(
        @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex TermPattern = new(
        @"\A(>=|<=|>|<|=)?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z",
        RegexOptions.CultureInvariant);

    public static bool TryVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (text is null || text.Length > 32 || !VersionPattern.IsMatch(text))
            return false;
        if (!Version.TryParse(text, out var parsed) || parsed is null)
            return false;
        version = parsed;
        return true;
    }

    public static bool TrySatisfies(string? range, Version candidate, out bool satisfied)
    {
        satisfied = false;
        if (range is null || string.IsNullOrWhiteSpace(range) || range.Length > 256)
            return false;
        if (range == "*") { satisfied = true; return true; }
        var terms = range.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var all = true;
        foreach (var term in terms)
        {
            var match = TermPattern.Match(term);
            if (!match.Success) return false;
            var op = match.Groups[1].Value;
            var rawVersion = term.Substring(op.Length);
            if (!TryVersion(rawVersion, out var target)) return false;
            var cmp = candidate.CompareTo(target);
            all &= op switch
            {
                ">=" => cmp >= 0,
                "<=" => cmp <= 0,
                ">" => cmp > 0,
                "<" => cmp < 0,
                "=" or "" => cmp == 0,
                _ => false
            };
        }
        satisfied = all;
        return true;
    }
}
