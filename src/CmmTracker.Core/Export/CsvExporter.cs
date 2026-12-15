using System.Globalization;
using System.Text;
using CmmTracker.Core.Models;

namespace CmmTracker.Core.Export;

/// <summary>Writes the analysis to CSV files that open directly in Excel.</summary>
public static class CsvExporter
{
    public static string DailySummary(AnalysisResult result)
    {
        var sb = new StringBuilder();
        var header = new List<string> { "Date", "Day" };
        foreach (var r in result.RuleNames) header.AddRange(new[] { $"{r} measured", $"{r} required", $"{r} fixtures", $"{r} fixture mixed", $"{r} missing machines" });
        header.AddRange(new[] { "Masterpart", "Masterpart runs", "Programs run", "Parts measured", "Night shift samples", "Status", "Issues" });
        Line(sb, header);
        foreach (var d in result.Days)
        {
            var row = new List<string> { d.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), d.DayName };
            foreach (var r in d.Rules)
                row.AddRange(new[] { r.Measured.ToString(), r.Required.ToString(), r.FixtureText, r.FixtureMixed ? "YES" : "", string.Join(" ", r.MissingMachines) });
            row.AddRange(new[] { d.MasterpartText, d.MasterpartRuns.ToString(), d.ProgramsRun.ToString(), d.PartsMeasured.ToString(), d.NightShiftSamples.ToString(), d.StatusText, d.Issues });
            Line(sb, row);
        }
        return sb.ToString();
    }

    public static string Samples(AnalysisResult result)
    {
        var sb = new StringBuilder();
        Line(sb, new[] { "Production date", "Rule", "Program", "Machine", "Fixture", "DMC serial", "Measured", "Shift", "MC_DATE value", "Notes", "Part id" }.Concat(result.ExtraFields));
        foreach (var s in result.Samples)
            Line(sb, new[]
            {
                s.ProductionDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), s.Rule, s.Program, s.Machine, s.Fixture, s.Serial,
                s.MeasureDate?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "", s.ShiftText, s.ProductionDateRaw, s.Notes, s.PartId.ToString(),
            }.Concat(s.ExtraValues));
        return sb.ToString();
    }

    public static string ProgramsRun(AnalysisResult result)
    {
        var sb = new StringBuilder();
        var days = Enumerable.Range(0, result.To.DayNumber - result.From.DayNumber + 1).Select(i => result.From.AddDays(i)).ToList();
        Line(sb, new[] { "Program", "Type" }.Concat(days.Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).Append("Total"));
        var lookup = result.ProgramCounts.ToDictionary(p => (p.Program, p.Day), p => p);
        foreach (var program in result.Programs)
        {
            var first = result.ProgramCounts.First(p => p.Program == program);
            var type = first.IsMasterpart ? "Masterpart" : first.SampleRule is { } r ? $"{r} sample" : "";
            var counts = days.Select(d => lookup.TryGetValue((program, d), out var c) ? c.Parts : 0).ToList();
            Line(sb, new[] { program, type }.Concat(counts.Select(c => c.ToString())).Append(counts.Sum().ToString()));
        }
        return sb.ToString();
    }

    public static string Utilisation(Analysis.UtilisationResult u)
    {
        var sb = new StringBuilder();
        Line(sb, new[] { "Date", "Whole day %", "Day shift %", "Night shift %", "Busy hours", "Available hours", "Idle hours", "Parts", "Day shift parts", "Night shift parts", "In progress" });
        foreach (var d in u.Days)
            Line(sb, new[]
            {
                d.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Pct(d.Utilisation), Pct(d.DayUtilisation), Pct(d.NightUtilisation),
                d.BusyHours.ToString("0.00", CultureInfo.InvariantCulture), d.AvailableHours.ToString("0.00", CultureInfo.InvariantCulture),
                d.IdleHours.ToString("0.00", CultureInfo.InvariantCulture), d.Parts.ToString(), d.DayParts.ToString(), d.NightParts.ToString(), d.InProgress ? "YES" : "",
            });
        sb.AppendLine();
        Line(sb, new[] { "Hour", "Busy %", "Parts per day" });
        foreach (var h in u.Hours)
            Line(sb, new[] { $"{h.Hour:00}:00", Pct(h.Utilisation), h.PartsPerDay.ToString("0.0", CultureInfo.InvariantCulture) });
        return sb.ToString();
    }

    private static string Pct(double v) => (v * 100).ToString("0.0", CultureInfo.InvariantCulture);

    private static void Line(StringBuilder sb, IEnumerable<string> cells) =>
        sb.AppendLine(string.Join(",", cells.Select(Escape)));

    private static string Escape(string? value)
    {
        value ??= "";
        return value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
