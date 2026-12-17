using System.Text.RegularExpressions;

namespace CmmTracker.Core.Analysis;

/// <summary>Matches program (QC-Calc file) names against wildcard patterns like "*TMH*OP30*;*TMH_OP30*".</summary>
public static class ProgramMatcher
{
    public static bool Matches(string? program, string? patterns)
    {
        if (string.IsNullOrWhiteSpace(program) || string.IsNullOrWhiteSpace(patterns)) return false;
        foreach (var pattern in patterns.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var regex = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
            if (Regex.IsMatch(program.Trim(), regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return true;
        }
        return false;
    }
}
