namespace CmmTracker.Core.Settings;

/// <summary>
/// A machine (or a single fixture on it, or a whole line) recorded as down for one production day.
/// Down machines are not required that day: they show as "down" in the app and NA in the weekly report.
/// </summary>
public sealed class DowntimeEntry
{
    public DateOnly Date { get; set; }

    /// <summary>Daily-sample rule name, e.g. "TMH". Blank means every rule.</summary>
    public string Rule { get; set; } = "";

    /// <summary>Machine, e.g. "30.3". Blank means every machine on the rule (the whole line).</summary>
    public string Machine { get; set; } = "";

    /// <summary>Fixture, e.g. "F2". Blank means both fixtures.</summary>
    public string Fixture { get; set; } = "";

    public string Reason { get; set; } = "";

    public bool Matches(DateOnly day, string rule, string machine, string? fixture) =>
        Date == day
        && (string.IsNullOrWhiteSpace(Rule) || string.Equals(Rule.Trim(), rule.Trim(), StringComparison.OrdinalIgnoreCase))
        && (string.IsNullOrWhiteSpace(Machine) || string.Equals(Machine.Trim(), machine.Trim(), StringComparison.OrdinalIgnoreCase))
        && (string.IsNullOrWhiteSpace(Fixture) || string.IsNullOrWhiteSpace(fixture) || string.Equals(Fixture.Trim(), fixture.Trim(), StringComparison.OrdinalIgnoreCase));

    public string Text
    {
        get
        {
            var what = string.IsNullOrWhiteSpace(Machine) ? "All machines" : $"{Machine.Trim()} {Fixture.Trim()}".Trim();
            var rule = string.IsNullOrWhiteSpace(Rule) ? "" : $"{Rule.Trim()}: ";
            var reason = string.IsNullOrWhiteSpace(Reason) ? "" : $" ({Reason.Trim()})";
            return $"{rule}{what} down{reason}";
        }
    }
}
