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

    /// <summary>Values of the extra trace fields, in the same order as <see cref="AnalysisResult.ExtraFields"/>.</summary>
    public string[] ExtraValues { get; init; } = Array.Empty<string>();

    public string ShiftText => NightShift ? "Night" : "Day";
    public string Notes
    {
        get
        {
            var notes = new List<string>();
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
    public string ExpectedFixtureText => ExpectedFixture is null ? "" : $"Expected fixture: {ExpectedFixture}";
}

public sealed record MachineCheck(string Machine, bool Measured, int Parts, string Fixture);

/// <summary>Masterpart runs for one masterpart program on one day.</summary>
public sealed class MasterpartDayResult
{
    public DateOnly Day { get; init; }
    public string Program { get; init; } = "";
    public int Runs { get; init; }
    public DateTime? FirstRun { get; init; }
    public DateTime? LastRun { get; init; }
    public bool Ran => Runs > 0;
}

/// <summary>Everything about one production day.</summary>
public sealed class DaySummary
{
    public DateOnly Day { get; init; }
    public string DayName => Day.DayOfWeek.ToString()[..3];
    public IReadOnlyList<RuleDayResult> Rules { get; init; } = Array.Empty<RuleDayResult>();
    public IReadOnlyList<MasterpartDayResult> Masterparts { get; init; } = Array.Empty<MasterpartDayResult>();
    public bool MasterpartConfigured => Masterparts.Count > 0;

    /// <summary>True when every configured masterpart program ran at least once that day.</summary>
    public bool MasterpartRan => Masterparts.Count > 0 && Masterparts.All(m => m.Ran);
    public int MasterpartRuns => Masterparts.Sum(m => m.Runs);
    public int ProgramsRun { get; init; }

    /// <summary>Programs run that day other than the daily-sample and masterpart programs.</summary>
    public IReadOnlyList<ProgramDayCount> OtherPrograms { get; init; } = Array.Empty<ProgramDayCount>();
    public int PartsMeasured { get; init; }
    public int NightShiftSamples => Rules.Sum(r => r.Samples.Count(s => s.NightShift));
    public bool AnyFixtureMixed => Rules.Any(r => r.FixtureMixed);
    public int Required => Rules.Sum(r => r.Required);
    public int Measured => Rules.Sum(r => Math.Min(r.Measured, r.Required));
    public DayStatus Status { get; init; }

    public string MasterpartText => !MasterpartConfigured ? "Not set" : MasterpartRan ? $"Yes ({MasterpartRuns})" : MasterpartRuns > 0 ? $"Partly ({MasterpartRuns})" : "No";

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
                foreach (var m in Masterparts.Where(m => !m.Ran))
                    issues.Add($"Masterpart not run: {m.Program}");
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
    public IReadOnlyList<string> Programs { get; init; } = Array.Empty<string>();
    public int PartsWithoutProductionDate { get; init; }

    /// <summary>Parts on a sample program measured from the wrong fixture for their day (not counted).</summary>
    public IReadOnlyList<SampleRow> WrongFixtureSamples { get; init; } = Array.Empty<SampleRow>();

    // Headline numbers, counted over finished days only (today is still in progress).
    public int DaysComplete => Days.Count(d => d.Status == DayStatus.Ok);
    public int DaysFinished => Days.Count(d => d.Status is DayStatus.Ok or DayStatus.Warning or DayStatus.Missing);
    public int SamplesRequired => Days.Where(d => d.Status != DayStatus.InProgress).Sum(d => d.Required);
    public int SamplesMeasured => Days.Where(d => d.Status != DayStatus.InProgress).Sum(d => d.Measured);
    public int MasterpartDays => Days.Count(d => d.MasterpartRan);
    public int FixtureMixDays => Days.Count(d => d.AnyFixtureMixed);
}
