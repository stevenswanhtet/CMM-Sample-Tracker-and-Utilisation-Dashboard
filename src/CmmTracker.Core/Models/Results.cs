namespace CmmTracker.Core.Models;

public enum DayStatus
{
    Ok,
    Warning,
    Missing,
    InProgress,
    NoRequirement,
}

/// <summary>A part that counts as a daily sample for a sampling rule.</summary>
public sealed class SampleRow
{
    public DateOnly ProductionDay { get; init; }
    public string Rule { get; init; } = "";
    public string Program { get; init; } = "";
    public string Machine { get; init; } = "";
    public string Fixture { get; init; } = "";
    public string Serial { get; init; } = "";
    public DateTime? MeasureDate { get; init; }
    public string ProductionDateRaw { get; init; } = "";
    public bool NightShift { get; init; }
    public bool ExpectedMachine { get; init; } = true;
    public bool Duplicate { get; init; }
    public int PartId { get; init; }

    /// <summary>Measured on the wrong fixture for its MC_DATE, so not counted as a sample.</summary>
    public bool WrongFixture { get; init; }

    /// <summary>Not a daily sample: a masterpart run or another program's part (listed on the Samples tab when picked).</summary>
    public bool OtherProgram { get; init; }

    /// <summary>Machine and fixture together, e.g. "30.1 F1".</summary>
    public string MachineFixture => $"{Machine} {Fixture}".Trim();

    /// <summary>Sorts by production date, then by the time the part was run.</summary>
    public string DateTimeSortKey => $"{ProductionDay:yyyyMMdd} {MeasureDate:yyyyMMddHHmmss}";

    /// <summary>All visible text of the row, for the Samples tab search box.</summary>
    public string SearchText => string.Join("\n", new[] { Program, Rule, MachineFixture, Serial, ProductionDateRaw }.Concat(ExtraValues));

    /// <summary>Values of the extra trace fields, in the same order as <see cref="AnalysisResult.ExtraFields"/>.</summary>
    public string[] ExtraValues { get; init; } = Array.Empty<string>();

    public string ShiftText => NightShift ? "Night" : "Day";
    public string Notes
    {
        get
        {
            var notes = new List<string>();
            if (WrongFixture) notes.Add("Wrong fixture for this day, not counted");
            if (OtherProgram) return "";
            if (!ExpectedMachine) notes.Add("Machine not in rule's list");
            if (Duplicate) notes.Add("Extra sample for this machine");
            return string.Join("; ", notes);
        }
    }
}

/// <summary>How one sampling rule (e.g. TMH) did on one day.</summary>
public sealed class RuleDayResult
{
    public string Rule { get; init; } = "";
    public int Required { get; init; }
    public int Measured { get; init; }
    public int TotalParts { get; init; }
    public IReadOnlyList<string> MissingMachines { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DownMachines { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Fixtures { get; init; } = Array.Empty<string>();
    public bool FixtureCheck { get; init; }
    public bool FixtureMixed => FixtureCheck && Fixtures.Count > 1;
    public IReadOnlyList<SampleRow> Samples { get; init; } = Array.Empty<SampleRow>();
    public bool Met => Measured >= Required;

    /// <summary>Each expected machine (or each machine seen, when the rule has no list) and whether it was sampled.</summary>
    public IReadOnlyList<MachineCheck> MachineChecks { get; init; } = Array.Empty<MachineCheck>();

    public string CountText => $"{Measured}/{Required}";
    public string FixtureText => (Fixtures.Count == 0 ? ExpectedFixture ?? "-" : string.Join(" + ", Fixtures))
                                 + (WrongFixtureParts > 0 ? $" ({WrongFixtureParts} on {string.Join("/", WrongFixtures)} not counted)" : "");

    /// <summary>The fixture expected for this production day, when the fixture schedule is on.</summary>
    public string? ExpectedFixture { get; init; }

    /// <summary>Parts on the program measured from the wrong fixture for the day. They are not counted as samples.</summary>
    public int WrongFixtureParts { get; init; }
    public IReadOnlyList<string> WrongFixtures { get; init; } = Array.Empty<string>();
    public bool FixtureIssue => FixtureMixed || WrongFixtureParts > 0;
    /// <summary>Programs whose parts fed this rule on the day.</summary>
    public IReadOnlyList<string> Programs => Samples.Select(x => x.Program).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    public string ProgramsText => Programs.Count == 0 ? (WrongFixtureParts > 0 ? "Only wrong-fixture parts this day" : "No parts on this rule's programs this day") : "Program: " + string.Join(", ", Programs);

    /// <summary>Compact cell text for the day table, e.g. "5/6" or "6/6 +1 F2" when parts on the wrong fixture were left out.</summary>
    public string CompactText => WrongFixtureParts > 0 || FixtureMixed
        ? $"{CountText}  +{(WrongFixtureParts > 0 ? WrongFixtureParts : Fixtures.Count - 1)} {string.Join("/", WrongFixtureParts > 0 ? WrongFixtures : Fixtures.Skip(1))}"
        : CountText;

    public string CompactTooltip => WrongFixtureParts > 0
        ? $"{Measured} of {Required} machines sampled. {WrongFixtureParts} part(s) on {string.Join("/", WrongFixtures)} not counted (wrong fixture for this day)."
        : FixtureMixed ? $"{Measured} of {Required} machines sampled. Mixed fixtures: {string.Join(" + ", Fixtures)}."
        : $"{Measured} of {Required} machines sampled.";

    public string ExpectedFixtureText => ExpectedFixture is null ? "" : $"Expected fixture: {ExpectedFixture}";
}

public sealed record MachineCheck(string Machine, bool Measured, int Parts, string Fixture, bool Down = false)
{
    /// <summary>Machine and fixture on one line, e.g. "30.1 F1"; "30.1 F1 down" when recorded as down.</summary>
    public string Label => $"{Machine} {Fixture}".Trim() + (Down && !Measured ? " down" : "");
    public string PartsText => Down && !Measured ? "Recorded as down this day" : Parts == 1 ? "1 part" : $"{Parts} parts";
    public bool IsMissing => !Measured && !Down;
    public bool IsDown => Down && !Measured;
}

/// <summary>A machine + fixture with no counted sample for several days in a row.</summary>
public sealed record FixtureAlert(string Rule, string Machine, string Fixture, DateOnly? LastMeasured, int Days)
{
    public string Text => $"{Rule} {Machine} {Fixture}: not measured for {Days} days" + (LastMeasured is { } d ? $" (last {d:dd/MM})" : "");
}

/// <summary>Masterpart runs for one masterpart program on one day.</summary>
public sealed class MasterpartDayResult
{
    public DateOnly Day { get; init; }
    public string Program { get; init; } = "";
    public int Runs { get; init; }
    public DateTime? FirstRun { get; init; }
    public DateTime? LastRun { get; init; }
    public IReadOnlyList<MasterpartSlotResult> Slots { get; init; } = Array.Empty<MasterpartSlotResult>();

    /// <summary>Required runs: one per slot (or one a day when no slots are set).</summary>
    public int Required => Math.Max(1, Slots.Count);

    /// <summary>Every slot has its run (or, with no slots, it ran at least once).</summary>
    public bool Ran => Slots.Count == 0 ? Runs > 0 : Slots.All(s => s.Done);

    /// <summary>A slot has no run yet but its window is still open.</summary>
    public bool Pending => Slots.Any(s => !s.Done && !s.Due);

    public int SlotsDone => Slots.Count(s => s.Done);
    public string SlotsText => Slots.Count == 0 ? (Ran ? "Yes" : "No") : string.Join("  ·  ", Slots.Select(s => s.Text));
    public IEnumerable<MasterpartSlotResult> MissedSlots => Slots.Where(s => !s.Done && s.Due);
}

/// <summary>One required masterpart run (e.g. morning) on one day.</summary>
public sealed class MasterpartSlotResult
{
    public string Name { get; init; } = "";
    public string Window { get; init; } = "";
    public DateTime? RunAt { get; init; }

    /// <summary>The window has closed.</summary>
    public bool Due { get; init; }
    public bool Done => RunAt is not null;
    public string Text => Done ? $"{Name} {RunAt:HH:mm}" : Due ? $"{Name} missed ({Window})" : $"{Name} due {Window}";
}

/// <summary>Everything about one production day.</summary>
public sealed class DaySummary
{
    public DateOnly Day { get; init; }
    public string DayName => Day.DayOfWeek.ToString()[..3];
    public string DateText => $"{DayName} {Day:dd/MM}";

    /// <summary>The fixture due that day (or the fixtures seen, when no schedule is set), e.g. "F1".</summary>
    public string Fixture
    {
        get
        {
            var due = Rules.Select(r => r.ExpectedFixture).FirstOrDefault(f => !string.IsNullOrEmpty(f));
            if (due is not null) return due;
            var seen = Rules.SelectMany(r => r.Fixtures).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f).ToList();
            return seen.Count == 0 ? "" : string.Join("+", seen);
        }
    }
    public IReadOnlyList<RuleDayResult> Rules { get; init; } = Array.Empty<RuleDayResult>();
    public IReadOnlyList<MasterpartDayResult> Masterparts { get; init; } = Array.Empty<MasterpartDayResult>();
    public bool MasterpartConfigured => Masterparts.Count > 0;

    /// <summary>True when every configured masterpart program ran at least once that day.</summary>
    public bool MasterpartRan => Masterparts.Count > 0 && Masterparts.All(m => m.Ran);
    public int MasterpartRuns => Masterparts.Sum(m => m.Runs);
    public int ProgramsRun { get; init; }

    /// <summary>Programs run that day other than the daily-sample and masterpart programs.</summary>
    public IReadOnlyList<ProgramDayCount> OtherPrograms { get; init; } = Array.Empty<ProgramDayCount>();

    /// <summary>Parts from other programs only (not daily samples, not masterpart).</summary>
    public int OtherParts => OtherPrograms.Sum(p => p.Parts);
    public int PartsMeasured { get; init; }
    public int NightShiftSamples => Rules.Sum(r => r.Samples.Count(s => s.NightShift));
    public bool AnyFixtureMixed => Rules.Any(r => r.FixtureMixed);
    public int Required => Rules.Sum(r => r.Required);
    public int Measured => Rules.Sum(r => Math.Min(r.Measured, r.Required));
    public DayStatus Status { get; init; }

    public string MasterpartText
    {
        get
        {
            if (!MasterpartConfigured) return "Not set";
            var m = Masterparts[0];
            if (m.Slots.Count == 0) return MasterpartRan ? $"Yes ({MasterpartRuns})" : "No";
            var missed = m.MissedSlots.Select(s => s.Name).ToList();
            var text = $"{m.SlotsDone}/{m.Slots.Count}";
            return missed.Count > 0 ? $"{text} (no {string.Join(", ", missed).ToLowerInvariant()})" : m.Pending ? $"{text} so far" : text;
        }
    }

    public string StatusText => Status switch
    {
        DayStatus.Ok => "OK",
        DayStatus.Warning => "Check",
        DayStatus.Missing => "Missing",
        DayStatus.InProgress => "In progress",
        _ => "-",
    };

    public string Issues
    {
        get
        {
            var issues = new List<string>();
            foreach (var r in Rules)
            {
                if (!r.Met)
                {
                    var missing = r.MissingMachines.Count > 0 ? $" (missing {string.Join(", ", r.MissingMachines)})" : "";
                    issues.Add($"{r.Rule} {r.CountText}{missing}");
                }
                if (r.FixtureMixed) issues.Add($"{r.Rule} mixed fixtures {r.FixtureText}");
                if (r.WrongFixtureParts > 0) issues.Add($"{r.Rule} {r.WrongFixtureParts} part(s) on {string.Join("/", r.WrongFixtures)} not counted (expected {r.ExpectedFixture})");
            }
            if (MasterpartConfigured)
            {
                foreach (var m in Masterparts)
                {
                    if (m.Slots.Count == 0 && !m.Ran) issues.Add($"Masterpart not run: {m.Program}");
                    foreach (var slot in m.MissedSlots) issues.Add($"Masterpart {slot.Name.ToLowerInvariant()} run missing ({slot.Window})");
                }
            }
            return string.Join("; ", issues);
        }
    }
}

/// <summary>Count of parts per program per day.</summary>
public sealed record ProgramDayCount(string Program, DateOnly Day, int Parts, bool IsMasterpart, string? SampleRule);

public sealed class AnalysisResult
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public IReadOnlyList<DaySummary> Days { get; init; } = Array.Empty<DaySummary>();
    public IReadOnlyList<SampleRow> Samples { get; init; } = Array.Empty<SampleRow>();
    public IReadOnlyList<ProgramDayCount> ProgramCounts { get; init; } = Array.Empty<ProgramDayCount>();
    public IReadOnlyList<MasterpartDayResult> Masterparts { get; init; } = Array.Empty<MasterpartDayResult>();
    public IReadOnlyList<string> RuleNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ExtraFields { get; init; } = Array.Empty<string>();

    /// <summary>Rules that matched no program with parts in the range (usually a program not picked in Settings).</summary>
    public IReadOnlyList<string> RulesWithNoParts { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Programs { get; init; } = Array.Empty<string>();
    public int PartsWithoutProductionDate { get; init; }

    /// <summary>Parts on a sample program measured from the wrong fixture for their day (not counted).</summary>
    public IReadOnlyList<SampleRow> WrongFixtureSamples { get; init; } = Array.Empty<SampleRow>();

    /// <summary>Every part of programs that are not daily samples (masterpart and other programs), for the Samples tab.</summary>
    public IReadOnlyList<SampleRow> OtherPartRows { get; init; } = Array.Empty<SampleRow>();

    /// <summary>Machines and fixtures not measured for <see cref="Settings.AppSettings.NotMeasuredAlertDays"/> days or more.</summary>
    public IReadOnlyList<FixtureAlert> Alerts { get; init; } = Array.Empty<FixtureAlert>();

    // Headline numbers, counted over finished days only (today is still in progress).
    public int DaysComplete => Days.Count(d => d.Status == DayStatus.Ok);
    public int DaysFinished => Days.Count(d => d.Status is DayStatus.Ok or DayStatus.Warning or DayStatus.Missing);
    public int SamplesRequired => Days.Where(d => d.Status != DayStatus.InProgress).Sum(d => d.Required);
    public int SamplesMeasured => Days.Where(d => d.Status != DayStatus.InProgress).Sum(d => d.Measured);
    public int MasterpartDays => Days.Count(d => d.MasterpartRan);
    public int FixtureMixDays => Days.Count(d => d.AnyFixtureMixed);
}
