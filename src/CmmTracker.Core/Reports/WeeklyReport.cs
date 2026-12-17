using System.Globalization;
using CmmTracker.Core.Analysis;
using CmmTracker.Core.Models;
using CmmTracker.Core.Settings;

namespace CmmTracker.Core.Reports;

public enum CellMark
{
    /// <summary>Nothing due (other fixture's day, or a day still to come).</summary>
    Blank,
    Measured,
    NotMeasured,
    /// <summary>Due today and not measured yet.</summary>
    Pending,
    /// <summary>Machine or fixture recorded as down: NA.</summary>
    Down,
}

public sealed record ReportCell(CellMark Mark, string Text = "");

/// <summary>One machine + fixture row, e.g. "30.1 F1", with a cell per day.</summary>
public sealed record ReportRow(string Label, IReadOnlyList<ReportCell> Cells);

/// <summary>A table in the weekly report: one per daily-sample rule (Transmission SC, Clutch SC, Metz Short).</summary>
public sealed record ReportSection(string Title, IReadOnlyList<ReportRow> Rows, int Measured, int Due);

public sealed record ReportCountRow(string Label, IReadOnlyList<int> Counts)
{
    public int Total => Counts.Sum();
}

/// <summary>The week's data laid out like the plant's "CMM SC Sample Tracker" sheet.</summary>
public sealed class WeeklyReport
{
    public DateOnly WeekStart { get; init; }
    public int WeekNumber { get; init; }
    public IReadOnlyList<DateOnly> Days { get; init; } = Array.Empty<DateOnly>();
    public IReadOnlyList<ReportSection> Sections { get; init; } = Array.Empty<ReportSection>();
    public string MasterpartProgram { get; init; } = "";
    public IReadOnlyList<ReportRow> Masterpart { get; init; } = Array.Empty<ReportRow>();
    public IReadOnlyList<ReportCountRow> OtherPrograms { get; init; } = Array.Empty<ReportCountRow>();
    public IReadOnlyList<ReportRow> Utilisation { get; init; } = Array.Empty<ReportRow>();
    public IReadOnlyList<(DateOnly Day, string Notes)> DayNotes { get; init; } = Array.Empty<(DateOnly, string)>();
    public DateTime GeneratedAt { get; init; }

    public string Title => $"DT2 CMM Samples Tracker Week {WeekNumber}";

    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static WeeklyReport Build(AnalysisResult analysis, UtilisationResult? util, AppSettings settings, DateOnly weekStart, DateTime now)
    {
        weekStart = MondayOf(weekStart);
        var days = Enumerable.Range(0, 7).Select(i => weekStart.AddDays(i)).ToList();
        var today = DateOnly.FromDateTime(now);
        var byDay = analysis.Days.ToDictionary(d => d.Day);
        var schedule = settings.FixtureSchedule;
        var fixtures = schedule.Fixtures.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim().ToUpperInvariant()).Distinct().ToList();
        if (fixtures.Count == 0) fixtures.Add("F1");

        var sections = new List<ReportSection>();
        foreach (var rule in settings.SampleRules.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Name)))
        {
            var dayResults = days.Select(d => byDay.TryGetValue(d, out var s) ? s.Rules.FirstOrDefault(r => r.Rule == rule.Name) : null).ToList();
            // Every machine gets a row for every fixture, even one not measured all week. With no machine list on the
            // rule, the machines seen anywhere in the loaded data are used.
            var machines = rule.MachineList.Count > 0
                ? rule.MachineList.ToList()
                : analysis.Samples.Concat(analysis.WrongFixtureSamples).Where(x => x.Rule == rule.Name).Select(x => x.Machine).Where(m => m.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m, NaturalComparer.Instance).ToList();

            var rows = new List<ReportRow>();
            int measured = 0, due = 0;
            foreach (var machine in machines)
            {
                foreach (var fixture in fixtures)
                {
                    var cells = new List<ReportCell>();
                    for (var i = 0; i < days.Count; i++)
                    {
                        var day = days[i];
                        var result = dayResults[i];
                        var samples = result?.Samples.Where(x => string.Equals(x.Machine, machine, StringComparison.OrdinalIgnoreCase)).ToList() ?? new List<SampleRow>();
                        var expected = rule.CheckFixture ? schedule.ExpectedFor(day) : null;
                        bool isDue;
                        bool done;
                        if (expected is not null)
                        {
                            isDue = string.Equals(expected, fixture, StringComparison.OrdinalIgnoreCase);
                            done = isDue && samples.Count > 0;
                        }
                        else
                        {
                            // No schedule: tick the fixture the sample came from; a missing machine is crossed on the first fixture row.
                            var onThis = samples.Any(x => string.Equals(x.Fixture, fixture, StringComparison.OrdinalIgnoreCase) || (x.Fixture.Length == 0 && fixture == fixtures[0]));
                            done = onThis;
                            isDue = onThis || (samples.Count == 0 && fixture == fixtures[0]);
                        }

                        if (day > today) { cells.Add(new ReportCell(CellMark.Blank)); continue; }
                        if (!isDue) { cells.Add(new ReportCell(CellMark.Blank)); continue; }
                        if (!done && settings.IsDown(day, rule.Name, machine, fixture)) { cells.Add(new ReportCell(CellMark.Down)); continue; }
                        due++;
                        if (done)
                        {
                            measured++;
                            cells.Add(new ReportCell(CellMark.Measured));
                        }
                        else cells.Add(new ReportCell(day == today ? CellMark.Pending : CellMark.NotMeasured));
                    }
                    rows.Add(new ReportRow($"{machine} {fixture}", cells));
                }
            }
            sections.Add(new ReportSection(rule.DisplayTitle, rows, measured, due));
        }

        // Masterpart: one row per required run (morning, night).
        var masterRows = new List<ReportRow>();
        var masterProgram = settings.MasterpartPrograms.FirstOrDefault() ?? "";
        if (masterProgram.Length > 0)
        {
            var slotNames = settings.MasterpartSlots.Where(s => !string.IsNullOrWhiteSpace(s.Name)).ToList();
            foreach (var slot in slotNames)
            {
                var cells = days.Select(d =>
                {
                    if (d > today || !byDay.TryGetValue(d, out var sum)) return new ReportCell(CellMark.Blank);
                    var r = sum.Masterparts.FirstOrDefault()?.Slots.FirstOrDefault(x => x.Name == slot.Name);
                    if (r is null) return new ReportCell(CellMark.Blank);
                    if (r.Done) return new ReportCell(CellMark.Measured, r.RunAt!.Value.ToString("HH:mm", CultureInfo.InvariantCulture));
                    return new ReportCell(r.Due ? CellMark.NotMeasured : CellMark.Pending);
                }).ToList();
                masterRows.Add(new ReportRow($"{slot.Name} ({slot.WindowText})", cells));
            }
        }

        // Other programs: everything shown except the daily-sample and masterpart programs.
        var others = days.SelectMany(d => byDay.TryGetValue(d, out var s) ? s.OtherPrograms : Array.Empty<ProgramDayCount>())
            .Select(p => p.Program).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        var otherRows = others.Select(program => new ReportCountRow(program, days.Select(d =>
            byDay.TryGetValue(d, out var s) ? s.OtherPrograms.Where(p => string.Equals(p.Program, program, StringComparison.OrdinalIgnoreCase)).Sum(p => p.Parts) : 0).ToList()))
            .OrderByDescending(r => r.Total).ToList();

        var utilRows = new List<ReportRow>();
        if (util is not null)
        {
            var utilByDay = util.Days.ToDictionary(d => d.Day);
            ReportCell Pct(DateOnly d, Func<UtilisationDay, double> f) =>
                utilByDay.TryGetValue(d, out var u) && u.AvailableHours > 0 ? new ReportCell(CellMark.Blank, f(u).ToString("0%", CultureInfo.InvariantCulture)) : new ReportCell(CellMark.Blank);
            utilRows.Add(new ReportRow("Whole day", days.Select(d => Pct(d, u => u.Utilisation)).ToList()));
            utilRows.Add(new ReportRow($"Day shift ({settings.DayShiftStartHour:00}-{settings.NightShiftStartHour:00})", days.Select(d => Pct(d, u => u.DayUtilisation)).ToList()));
            utilRows.Add(new ReportRow($"Night shift ({settings.NightShiftStartHour:00}-{settings.DayShiftStartHour:00})", days.Select(d => Pct(d, u => u.NightUtilisation)).ToList()));
        }

        var notes = days.Where(d => d <= today && byDay.ContainsKey(d) && byDay[d].Issues.Length > 0).Select(d => (d, byDay[d].Issues)).ToList();

        return new WeeklyReport
        {
            WeekStart = weekStart,
            WeekNumber = ISOWeek.GetWeekOfYear(weekStart.ToDateTime(TimeOnly.MinValue)),
            Days = days,
            Sections = sections,
            MasterpartProgram = masterProgram,
            Masterpart = masterRows,
            OtherPrograms = otherRows,
            Utilisation = utilRows,
            DayNotes = notes,
            GeneratedAt = now,
        };
    }
}
