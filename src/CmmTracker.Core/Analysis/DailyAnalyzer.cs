using CmmTracker.Core.Models;
using CmmTracker.Core.Settings;

namespace CmmTracker.Core.Analysis;

/// <summary>
/// Turns raw QC-Calc parts into per-day results: which programs ran, whether the masterpart ran,
/// and whether the required daily samples were measured.
/// </summary>
public static class DailyAnalyzer
{
    private sealed record Classified(PartRecord Part, DateOnly Day, bool IsMasterpart, SampleRule? Rule);

    public static AnalysisResult Analyze(IEnumerable<PartRecord> parts, AppSettings settings, DateOnly from, DateOnly to, DateOnly today, DateTime? now = null)
    {
        var clock = now ?? today.ToDateTime(TimeOnly.MinValue);
        if (to < from) (from, to) = (to, from);
        var fields = settings.TraceFields;
        var extraFields = fields.ExtraClean;
        var rules = settings.SampleRules.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Name)).ToList();
        var masterSet = new HashSet<string>(settings.MasterpartPrograms.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()),
            StringComparer.OrdinalIgnoreCase);

        // Every masterpart run by program, so a window that crosses the day boundary (e.g. a 06:30 morning run when
        // the day starts at 07:00) still finds its run. Runs are given to windows in time order, earliest first.
        var partList = parts as IReadOnlyCollection<PartRecord> ?? parts.ToList();
        parts = partList;
        var masterTimes = masterSet.ToDictionary(p => p, p => partList
            .Where(x => x.MeasureDate is not null && string.Equals(x.Program.Trim(), p, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.MeasureDate!.Value).OrderBy(t => t).ToList(), StringComparer.OrdinalIgnoreCase);

        // Give masterpart runs to the windows first, in time order. Where windows overlap (night 19:00-07:00 and
        // morning 06:00-09:00), the later window owns the overlap, so a 06:50 run is the morning run, not last night's.
        // A run counts on the day of the window it filled; other runs go by clock time.
        var slotDefs = settings.MasterpartSlots.Where(sl => !string.IsNullOrWhiteSpace(sl.Name)).ToList();
        var lastMatchDay = to > today ? today : to;
        var masterSlots = new Dictionary<(string Program, DateOnly Day), List<MasterpartSlotResult>>();
        var runDay = new Dictionary<(string Program, DateTime At), DateOnly>();
        foreach (var program in masterSet)
        {
            var used = new HashSet<DateTime>();
            var times = masterTimes[program];
            for (var d = from; d <= lastMatchDay; d = d.AddDays(1))
            {
                var nextStarts = new[] { d, d.AddDays(1) }
                    .SelectMany(x => slotDefs.Select(sl => sl.WindowFor(x, settings.DayShiftStartHour).Start)).ToList();
                var day = d;
                masterSlots[(program, d)] = slotDefs
                    .Select(sl => (Slot: sl, Window: sl.WindowFor(day, settings.DayShiftStartHour)))
                    .OrderBy(x => x.Window.Start).ToList()
                    .Select(x =>
                    {
                        var (start, end) = x.Window;
                        var cut = nextStarts.Where(t => t > start && t < end).DefaultIfEmpty(end).Min();
                        var run = times.FirstOrDefault(t => t >= start && t < cut && !used.Contains(t));
                        DateTime? runAt = run == default ? null : run;
                        if (runAt is { } r)
                        {
                            used.Add(r);
                            runDay[(program.ToUpperInvariant(), r)] = day;
                        }
                        return new MasterpartSlotResult { Name = x.Slot.Name, Window = x.Slot.WindowText, RunAt = runAt, Due = end <= clock };
                    }).ToList();
            }
        }

        var classified = new List<Classified>();
        var noDate = 0;
        foreach (var part in parts)
        {
            if (!settings.IsShownProgram(part.Program)) continue;
            var isMasterPart = masterSet.Contains(part.Program.Trim());
            DateOnly? day;
            if (isMasterPart && part.MeasureDate is { } mt)
                day = runDay.TryGetValue((part.Program.Trim().ToUpperInvariant(), mt), out var slotDay) ? slotDay
                    : ShiftDay(mt, settings.DayShiftStartHour); // otherwise by clock time: a 01:00 run is last night's
            else
            {
                day = ProductionDateParser.Parse(part.GetTrace(fields.ProductionDate), settings.ProductionDateFormat);
                if (day is null && settings.FallBackToMeasureDate && part.MeasureDate is { } md)
                    day = DateOnly.FromDateTime(md);
            }
            if (day is null)
            {
                noDate++;
                continue;
            }
            if (day < from || day > to) continue;

            var isMaster = masterSet.Contains(part.Program.Trim());
            var rule = isMaster ? null : rules.FirstOrDefault(r => r.MatchesProgram(part.Program));
            classified.Add(new Classified(part, day.Value, isMaster, rule));
        }

        // Programs run per day.
        var programCounts = classified
            .GroupBy(c => (Program: c.Part.Program, c.Day))
            .Select(g => new ProgramDayCount(g.Key.Program, g.Key.Day, g.Count(), g.First().IsMasterpart, g.First().Rule?.Name))
            .OrderBy(p => p.Program, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Day)
            .ToList();

        // Daily sample rows. Parts on the wrong fixture for their MC_DATE are kept aside, not counted.
        var samples = new List<SampleRow>();
        var wrongFixture = new List<SampleRow>();
        foreach (var group in classified.Where(c => c.Rule is not null).GroupBy(c => (c.Day, Rule: c.Rule!)))
        {
            var expected = group.Key.Rule.MachineList;
            var expectedFixture = group.Key.Rule.CheckFixture ? settings.FixtureSchedule.ExpectedFor(group.Key.Day) : null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in group.OrderBy(c => c.Part.MeasureDate ?? DateTime.MaxValue).ThenBy(c => c.Part.PartId))
            {
                var (machine, fixture) = fields.ReadMachineAndFixture(c.Part, group.Key.Rule.MachineField);
                var wrong = expectedFixture is not null && fixture.Length > 0 && !string.Equals(fixture, expectedFixture, StringComparison.OrdinalIgnoreCase);
                var dup = !wrong && machine.Length > 0 && !seen.Add(machine);
                (wrong ? wrongFixture : samples).Add(new SampleRow
                {
                    ProductionDay = c.Day,
                    Rule = group.Key.Rule.Name,
                    Program = c.Part.Program,
                    Machine = machine,
                    Fixture = fixture,
                    Serial = c.Part.GetTraceText(fields.Serial) ?? "",
                    MeasureDate = c.Part.MeasureDate,
                    ProductionDateRaw = c.Part.GetTraceText(fields.ProductionDate) ?? "",
                    NightShift = IsNightShift(c.Part.MeasureDate, c.Day, settings.DayShiftStartHour, settings.NightShiftStartHour),
                    ExpectedMachine = expected.Count == 0 || expected.Contains(machine, StringComparer.OrdinalIgnoreCase),
                    Duplicate = dup,
                    WrongFixture = wrong,
                    PartId = c.Part.PartId,
                    ExtraValues = extraFields.Select(f => c.Part.GetTraceText(f) ?? "").ToArray(),
                });
            }
        }
        samples = samples.OrderBy(s => s.ProductionDay).ThenBy(s => s.Rule).ThenBy(s => s.Machine, NaturalComparer.Instance).ThenBy(s => s.MeasureDate).ToList();

        var otherRows = classified.Where(c => c.Rule is null).Select(c =>
        {
            var (machine, fixture) = fields.ReadMachineAndFixture(c.Part);
            return new SampleRow
            {
                ProductionDay = c.Day,
                Rule = c.IsMasterpart ? "Masterpart" : "Other",
                Program = c.Part.Program,
                Machine = machine,
                Fixture = fixture,
                Serial = c.Part.GetTraceText(fields.Serial) ?? "",
                MeasureDate = c.Part.MeasureDate,
                ProductionDateRaw = c.Part.GetTraceText(fields.ProductionDate) ?? "",
                NightShift = IsNightShift(c.Part.MeasureDate, c.Day, settings.DayShiftStartHour, settings.NightShiftStartHour),
                OtherProgram = true,
                PartId = c.Part.PartId,
                ExtraValues = extraFields.Select(f => c.Part.GetTraceText(f) ?? "").ToArray(),
            };
        }).ToList();

        var samplesByDayRule = samples.ToLookup(s => (s.ProductionDay, s.Rule));
        var wrongByDayRule = wrongFixture.ToLookup(s => (s.ProductionDay, s.Rule));
        var partsByDay = classified.ToLookup(c => c.Day);

        var days = new List<DaySummary>();
        var allMasterparts = new List<MasterpartDayResult>();
        var lastDay = to > today ? today : to;
        for (var day = from; day <= lastDay; day = day.AddDays(1))
        {
            var ruleResults = rules.Select(r => EvaluateRule(r, settings, day, samplesByDayRule[(day, r.Name)].ToList(), wrongByDayRule[(day, r.Name)].ToList(),
                r.CheckFixture ? settings.FixtureSchedule.ExpectedFor(day) : null)).ToList();

            var dayParts = partsByDay[day].ToList();
            var masterparts = masterSet.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(program =>
            {
                var runs = dayParts.Where(c => string.Equals(c.Part.Program.Trim(), program, StringComparison.OrdinalIgnoreCase)).ToList();
                var times = runs.Select(r => r.Part.MeasureDate).OfType<DateTime>().OrderBy(t => t).ToList();
                var slots = masterSlots.TryGetValue((program, day), out var found) ? found : new List<MasterpartSlotResult>();
                return new MasterpartDayResult
                {
                    Day = day,
                    Program = program,
                    Runs = runs.Count,
                    FirstRun = times.Count > 0 ? times[0] : null,
                    LastRun = times.Count > 0 ? times[^1] : null,
                    Slots = slots,
                };
            }).ToList();
            allMasterparts.AddRange(masterparts);

            var summary = new DaySummary
            {
                Day = day,
                Rules = ruleResults,
                Masterparts = masterparts,
                ProgramsRun = dayParts.Select(c => c.Part.Program).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                OtherPrograms = dayParts.Where(c => c.Rule is null && !c.IsMasterpart)
                    .GroupBy(c => c.Part.Program, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new ProgramDayCount(g.Key, day, g.Count(), false, null))
                    .OrderByDescending(p => p.Parts).ThenBy(p => p.Program, StringComparer.OrdinalIgnoreCase).ToList(),
                PartsMeasured = dayParts.Count,
                Status = GetStatus(ruleResults, masterparts, day, today),
            };
            days.Add(summary);
        }
        days.Reverse(); // newest first

        return new AnalysisResult
        {
            From = from,
            To = to,
            Days = days,
            Samples = samples,
            ProgramCounts = programCounts,
            Masterparts = allMasterparts.OrderByDescending(m => m.Day).ThenBy(m => m.Program).ToList(),
            RuleNames = rules.Select(r => r.Name).ToList(),
            ExtraFields = extraFields,
            RulesWithNoParts = rules.Where(r => !classified.Any(c => c.Rule == r)).Select(r => r.Name).ToList(),
            Programs = programCounts.Select(p => p.Program).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(),
            PartsWithoutProductionDate = noDate,
            WrongFixtureSamples = wrongFixture,
            OtherPartRows = otherRows,
            Alerts = FindAlerts(rules, samples, settings,
                classified.Count > 0 ? classified.Min(c => c.Day) : from,
                to < today ? to : today.AddDays(-1)),
        };
    }

    /// <summary>The day a clock time belongs to when days run from the day shift start to the next morning.</summary>
    public static DateOnly ShiftDay(DateTime t, int dayShiftStartHour) => DateOnly.FromDateTime(t.AddHours(-Math.Clamp(dayShiftStartHour, 0, 23)));

    public static bool IsNightShift(DateTime? measured, DateOnly productionDay, int dayShiftStartHour, int nightShiftStartHour)
    {
        if (measured is not { } m) return false;
        if (DateOnly.FromDateTime(m) > productionDay) return true; // ran past midnight
        return ShiftOf(m, dayShiftStartHour, nightShiftStartHour) == Shift.Night;
    }

    public enum Shift { Day, Night }

    /// <summary>Which shift a clock time falls in, given the hours the day and night shifts start.</summary>
    public static Shift ShiftOf(DateTime t, int dayStartHour, int nightStartHour)
    {
        var h = t.TimeOfDay.TotalHours;
        bool inDay = dayStartHour <= nightStartHour
            ? h >= dayStartHour && h < nightStartHour
            : h >= dayStartHour || h < nightStartHour;
        return inDay ? Shift.Day : Shift.Night;
    }

    private static RuleDayResult EvaluateRule(SampleRule rule, AppSettings settings, DateOnly day, List<SampleRow> samples, List<SampleRow> wrong, string? expectedFixture)
    {
        var expected = rule.MachineList;
        int measured;
        IReadOnlyList<string> missing;
        var required = rule.RequiredPerDay > 0 ? rule.RequiredPerDay : expected.Count;
        var byMachine = samples.Where(s => s.Machine.Length > 0).GroupBy(s => s.Machine, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        // Machines recorded as down (on the day's fixture) and not measured anyway are not required that day.
        var down = expected.Where(m => !byMachine.ContainsKey(m) && settings.IsDown(day, rule.Name, m, expectedFixture)).ToList();

        if (expected.Count > 0)
        {
            var covered = samples.Where(s => s.ExpectedMachine).Select(s => s.Machine).ToHashSet(StringComparer.OrdinalIgnoreCase);
            measured = covered.Count;
            missing = expected.Where(m => !covered.Contains(m) && !down.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
            required = Math.Max(0, required - down.Count);
        }
        else
        {
            // No machine list: one sample per distinct machine; parts with no machine value count one each.
            measured = samples.Where(s => s.Machine.Length > 0).Select(s => s.Machine).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                       + samples.Count(s => s.Machine.Length == 0);
            missing = Array.Empty<string>();
            if (settings.IsDown(day, rule.Name, "", expectedFixture) && settings.Downtime.Any(d => d.Matches(day, rule.Name, "", expectedFixture) && string.IsNullOrWhiteSpace(d.Machine)))
                required = Math.Min(required, measured);
        }

        var machineNames = expected.Count > 0 ? expected : byMachine.Keys.OrderBy(m => m, NaturalComparer.Instance).ToList();
        var checks = machineNames.Select(m => byMachine.TryGetValue(m, out var list)
            ? new MachineCheck(m, true, list.Count, string.Join("+", list.Select(x => x.Fixture).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)))
            : new MachineCheck(m, false, 0, expectedFixture ?? "", down.Contains(m, StringComparer.OrdinalIgnoreCase))).ToList();
        if (expected.Count > 0)
        {
            // Machines sampled that are not in the rule's list still show, so a typo in the list is easy to spot.
            checks.AddRange(byMachine.Keys.Where(m => !expected.Contains(m, StringComparer.OrdinalIgnoreCase)).OrderBy(m => m, NaturalComparer.Instance)
                .Select(m => new MachineCheck(m, true, byMachine[m].Count, string.Join("+", byMachine[m].Select(x => x.Fixture).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)) + " (not in list)")));
        }

        return new RuleDayResult
        {
            MachineChecks = checks,
            ExpectedFixture = expectedFixture,
            WrongFixtureParts = wrong.Count,
            WrongFixtures = wrong.Select(w => w.Fixture).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f).ToList(),
            Rule = rule.Name,
            Required = required,
            Measured = measured,
            TotalParts = samples.Count,
            MissingMachines = missing,
            DownMachines = down,
            Fixtures = samples.Select(s => s.Fixture).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(f => f, NaturalComparer.Instance).ToList(),
            FixtureCheck = rule.CheckFixture,
            Samples = samples,
        };
    }

    /// <summary>
    /// Machines and fixtures with no counted sample for <see cref="AppSettings.NotMeasuredAlertDays"/> days in a row,
    /// up to the last finished day. Days recorded as down for that machine and fixture are not counted.
    /// </summary>
    private static List<FixtureAlert> FindAlerts(IReadOnlyList<SampleRule> rules, List<SampleRow> samples, AppSettings settings, DateOnly earliest, DateOnly lastFinished)
    {
        var alerts = new List<FixtureAlert>();
        var limit = settings.NotMeasuredAlertDays;
        if (limit <= 0 || lastFinished < earliest) return alerts;
        var fixtures = settings.FixtureSchedule.Fixtures.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim().ToUpperInvariant()).Distinct().ToList();
        if (fixtures.Count == 0) return alerts;
        foreach (var rule in rules.Where(r => r.MachineList.Count > 0))
        {
            foreach (var machine in rule.MachineList)
            {
                foreach (var fixture in fixtures)
                {
                    var last = samples.Where(s => s.Rule == rule.Name && s.ProductionDay <= lastFinished
                                                  && string.Equals(s.Machine, machine, StringComparison.OrdinalIgnoreCase)
                                                  && string.Equals(s.Fixture, fixture, StringComparison.OrdinalIgnoreCase))
                        .Select(s => (DateOnly?)s.ProductionDay).DefaultIfEmpty(null).Max();
                    var start = last?.AddDays(1) ?? earliest;
                    var days = 0;
                    for (var d = start; d <= lastFinished; d = d.AddDays(1))
                        if (!settings.IsDown(d, rule.Name, machine, fixture)) days++;
                    if (days >= limit) alerts.Add(new FixtureAlert(rule.DisplayTitle, machine, fixture, last, days));
                }
            }
        }
        return alerts.OrderByDescending(a => a.Days).ThenBy(a => a.Rule).ThenBy(a => a.Machine, NaturalComparer.Instance).ThenBy(a => a.Fixture).ToList();
    }

    private static DayStatus GetStatus(List<RuleDayResult> rules, List<MasterpartDayResult> masterparts, DateOnly day, DateOnly today)
    {
        if (rules.Count == 0 && masterparts.Count == 0) return DayStatus.NoRequirement;
        var complete = rules.All(r => r.Met) && masterparts.All(m => m.Ran);
        var fixtureMixed = rules.Any(r => r.FixtureMixed);
        if (!complete && (day >= today || (masterparts.Any(m => m.Pending) && rules.All(r => r.Met) && !masterparts.Any(m => m.MissedSlots.Any()))))
            return DayStatus.InProgress;
        if (!complete) return DayStatus.Missing;
        return fixtureMixed ? DayStatus.Warning : DayStatus.Ok;
    }
}

/// <summary>Sorts "OP30-2" before "OP30-10".</summary>
public sealed class NaturalComparer : IComparer<string?>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsDigit(x[i])) i++;
                while (j < y.Length && char.IsDigit(y[j])) j++;
                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                var c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (c != 0) return c;
            }
            else
            {
                var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (c != 0) return c;
                i++;
                j++;
            }
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
