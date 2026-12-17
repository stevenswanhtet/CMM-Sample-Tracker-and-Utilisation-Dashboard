using CmmTracker.Core.Analysis;
using CmmTracker.Core.Data;
using CmmTracker.Core.Models;
using CmmTracker.Core.Settings;
using Xunit;

namespace CmmTracker.Core.Tests;

public class DailyAnalyzerTests
{
    private static readonly DateOnly Day1 = new(2026, 12, 1);
    private int _id;

    private PartRecord Part(string program, string? machine, string? fixture, DateTime measured, string? mcDate)
    {
        var p = new PartRecord { PartId = ++_id, Program = program, MeasureDate = measured };
        if (mcDate is not null) p.Trace["MC_DATE"] = new TraceValue(mcDate);
        if (machine is not null) p.Trace["MACHINE"] = new TraceValue(machine);
        if (fixture is not null) p.Trace["FIXTURE"] = new TraceValue(fixture);
        p.Trace["DMC"] = new TraceValue("DMC" + _id);
        return p;
    }

    private static AppSettings Settings(params string[] masterparts) => new()
    {
        TraceFields = new TraceFieldSettings { MachineAndFixtureCombined = false },
        ShownProgramPattern = "",
        SampleRules = new()
        {
            new SampleRule { Name = "TMH", ProgramPattern = "*TMH*OP30*", Machines = "OP30-1,OP30-2,OP30-3,OP30-4,OP30-5,OP30-6", RequiredPerDay = 6 },
            new SampleRule { Name = "CLH", ProgramPattern = "*CLH*OP20*", RequiredPerDay = 6 },
        },
        MasterpartPrograms = masterparts.ToList(),
    };

    private List<PartRecord> FullDay(DateOnly day, string fixture)
    {
        var list = new List<PartRecord>();
        var mc = day.ToString("dd/MM/yyyy");
        var dt = day.ToDateTime(new TimeOnly(9, 0));
        for (var m = 1; m <= 6; m++)
        {
            list.Add(Part("TMH OP30", $"OP30-{m}", fixture, dt.AddMinutes(m), mc));
            list.Add(Part("CLH OP20", $"OP20-{m}", fixture, dt.AddMinutes(m), mc));
        }
        list.Add(Part("TMH MASTER", null, null, dt.AddHours(-2), null));      // 07:00 morning run
        list.Add(Part("TMH MASTER", null, null, dt.AddHours(14), null));      // 23:00 night run
        return list;
    }

    [Fact]
    public void FullDay_IsOk()
    {
        var r = DailyAnalyzer.Analyze(FullDay(Day1, "F1"), Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(5));
        var day = Assert.Single(r.Days);
        Assert.Equal(DayStatus.Ok, day.Status);
        Assert.All(day.Rules, rr => Assert.Equal("6/6", rr.CountText));
        Assert.True(day.MasterpartRan);
        Assert.Equal(3, day.ProgramsRun);
    }

    [Fact]
    public void MissingMachine_IsFlagged()
    {
        var parts = FullDay(Day1, "F1").Where(p => p.GetTraceText("MACHINE") != "OP30-4").ToList();
        var day = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.Equal(DayStatus.Missing, day.Status);
        var tmh = day.Rules.Single(r => r.Rule == "TMH");
        Assert.Equal(5, tmh.Measured);
        Assert.Equal(new[] { "OP30-4" }, tmh.MissingMachines);
        Assert.Contains("missing OP30-4", day.Issues);
    }

    [Fact]
    public void DuplicateMachine_DoesNotCountTwice()
    {
        var parts = FullDay(Day1, "F1").Where(p => p.GetTraceText("MACHINE") != "OP30-4").ToList();
        parts.Add(Part("TMH OP30", "OP30-1", "F1", Day1.ToDateTime(new TimeOnly(15, 0)), Day1.ToString("dd/MM/yyyy")));
        var r = DailyAnalyzer.Analyze(parts, Settings(), Day1, Day1, Day1.AddDays(5));
        Assert.Equal(5, r.Days.Single().Rules.Single(x => x.Rule == "TMH").Measured);
        Assert.Single(r.Samples, s => s.Duplicate);
    }

    [Fact]
    public void MixedFixture_IsWarning_WhenScheduleOff()
    {
        var parts = FullDay(Day1, "F1");
        parts.Add(Part("TMH OP30", "OP30-1", "F2", Day1.ToDateTime(new TimeOnly(15, 0)), Day1.ToString("dd/MM/yyyy")));
        var settings = Settings("TMH MASTER");
        settings.FixtureSchedule.Enabled = false;
        var day = DailyAnalyzer.Analyze(parts, settings, Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.Equal(DayStatus.Warning, day.Status);
        Assert.True(day.Rules.Single(r => r.Rule == "TMH").FixtureMixed);
        Assert.Equal("F1 + F2", day.Rules.Single(r => r.Rule == "TMH").FixtureText);
    }

    [Fact]
    public void NoMasterpart_IsMissing()
    {
        var parts = FullDay(Day1, "F1").Where(p => p.Program != "TMH MASTER").ToList();
        var day = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.Equal(DayStatus.Missing, day.Status);
        Assert.False(day.MasterpartRan);
        Assert.Equal("0/2 (no morning, night)", day.MasterpartText);
    }

    [Fact]
    public void SampleAfterMidnight_CountsForMcDate_AndIsNightShift()
    {
        var parts = FullDay(Day1, "F1").Where(p => p.GetTraceText("MACHINE") != "OP30-6").ToList();
        // Measured at 01:30 the next calendar day but produced on Day1.
        parts.Add(Part("TMH OP30", "OP30-6", "F1", Day1.AddDays(1).ToDateTime(new TimeOnly(1, 30)), Day1.ToString("dd/MM/yyyy")));
        var r = DailyAnalyzer.Analyze(parts, Settings(), Day1, Day1.AddDays(1), Day1.AddDays(5));
        var day1 = r.Days.Single(d => d.Day == Day1);
        Assert.Equal(6, day1.Rules.Single(x => x.Rule == "TMH").Measured);
        Assert.Equal(1, day1.NightShiftSamples);
        Assert.Equal(0, r.Days.Single(d => d.Day == Day1.AddDays(1)).Rules.Sum(x => x.Measured));
    }

    [Fact]
    public void MasterpartProgram_IsNotCountedAsSample()
    {
        var parts = FullDay(Day1, "F1");
        parts.Add(Part("TMH OP30 MASTER", "OP30-1", "F1", Day1.ToDateTime(new TimeOnly(7, 30)), null));
        var r = DailyAnalyzer.Analyze(parts, Settings("TMH OP30 MASTER"), Day1, Day1, Day1.AddDays(5));
        Assert.DoesNotContain(r.Samples, s => s.Program == "TMH OP30 MASTER");
        Assert.Equal(1, r.Days.Single().MasterpartRuns);
    }

    [Fact]
    public void Today_IsInProgress_AndFutureDaysSkipped()
    {
        var parts = FullDay(Day1, "F1").Take(3).ToList();
        var r = DailyAnalyzer.Analyze(parts, Settings(), Day1, Day1.AddDays(3), Day1);
        Assert.Equal(DayStatus.InProgress, Assert.Single(r.Days).Status);
    }

    [Theory]
    [InlineData("01/12/2026", "", 2026, 12, 1)]
    [InlineData("15/12/2026", "", 2026, 12, 15)]
    [InlineData("15/12/26", "", 2026, 12, 15)]
    [InlineData("5/1/26", "", 2026, 1, 5)]
    [InlineData(" 15/12/26 ", "", 2026, 12, 15)]
    [InlineData("15/12/26", "dd/MM/yyyy", 2026, 12, 15)]
    [InlineData("2026-12-01", "", 2026, 12, 1)]
    [InlineData("20261201", "", 2026, 12, 1)]
    [InlineData("12-01-26", "MM-dd-yy", 2026, 12, 1)]
    public void ParsesProductionDates(string text, string format, int y, int m, int d) =>
        Assert.Equal(new DateOnly(y, m, d), ProductionDateParser.Parse(new TraceValue(text), format));

    [Fact]
    public void ParsesDateTimeValue() =>
        Assert.Equal(Day1, ProductionDateParser.Parse(new TraceValue(null, null, Day1.ToDateTime(new TimeOnly(23, 0)))));

    [Theory]
    [InlineData("TMH OP30", "*TMH*OP30*", true)]
    [InlineData("tmh_op30_v2", "*TMH*OP30*", true)]
    [InlineData("TMH OP20", "*TMH*OP30*", false)]
    [InlineData("CLH-OP20", "*TMH*OP30*;CLH?OP20", true)]
    public void MatchesPrograms(string program, string pattern, bool expected) =>
        Assert.Equal(expected, ProgramMatcher.Matches(program, pattern));

    [Fact]
    public void NaturalSort() =>
        Assert.Equal(new[] { "OP30-1", "OP30-2", "OP30-10" }, new[] { "OP30-10", "OP30-2", "OP30-1" }.OrderBy(x => x, NaturalComparer.Instance));

    [Fact]
    public async Task DemoData_ProducesTwelveSamplesOnMostDays()
    {
        var from = new DateOnly(2026, 11, 1);
        var to = new DateOnly(2026, 11, 30);
        var parts = await new DemoPartDataSource().GetPartsAsync(from.ToDateTime(TimeOnly.MinValue), to.AddDays(2).ToDateTime(TimeOnly.MinValue), Array.Empty<string>());
        var settings = AppSettings.CreateFirstRun();
        var r = DailyAnalyzer.Analyze(parts, settings, from, to, new DateOnly(2026, 12, 15));
        Assert.Equal(30, r.Days.Count);
        Assert.True(r.Days.Count(d => d.Status == DayStatus.Ok) >= 8, $"OK days: {r.Days.Count(d => d.Status == DayStatus.Ok)}");
        Assert.True(r.Days.Average(d => d.Measured) > 16);
        Assert.NotEmpty(r.WrongFixtureSamples);
        Assert.All(r.Days, d => Assert.True(d.Rules.All(x => x.Fixtures.Count <= 1)));
        Assert.All(r.Samples, s => Assert.Equal(settings.FixtureSchedule.ExpectedFor(s.ProductionDay), s.Fixture));
    }

    [Fact]
    public void PickedProgram_MatchesWithoutPattern()
    {
        var parts = FullDay(Day1, "F1");
        var settings = Settings("TMH MASTER");
        settings.SampleRules[0].ProgramPattern = "";
        settings.SampleRules[0].Programs = new() { "tmh op30" };
        var day = DailyAnalyzer.Analyze(parts, settings, Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.Equal(6, day.Rules.Single(r => r.Rule == "TMH").Measured);
    }

    [Fact]
    public void ExtraTraceFields_AreCarriedOnSamples()
    {
        var parts = FullDay(Day1, "F1");
        foreach (var p in parts) p.Trace["OPERATOR"] = new TraceValue("Ann");
        var settings = Settings();
        settings.TraceFields.Extra = new() { "OPERATOR", " ", "Missing field" };
        var r = DailyAnalyzer.Analyze(parts, settings, Day1, Day1, Day1.AddDays(5));
        Assert.Equal(new[] { "OPERATOR", "Missing field" }, r.ExtraFields);
        Assert.All(r.Samples, s => Assert.Equal(new[] { "Ann", "" }, s.ExtraValues));
        Assert.Contains("OPERATOR", settings.TraceFields.All());
        Assert.Contains("Ann", CmmTracker.Core.Export.CsvExporter.Samples(r));
    }

    [Theory]
    [InlineData("30.1 F1", "30.1", "F1")]
    [InlineData("30.1F2", "30.1", "F2")]
    [InlineData("30.6f1", "30.6", "F1")]
    [InlineData("OP20-3F1", "OP20-3", "F1")]
    [InlineData("CELLF1", "CELLF1", "")]
    [InlineData("30.1 - f2", "30.1", "F2")]
    [InlineData(" 20.6   F1 ", "20.6", "F1")]
    [InlineData("F1 30.4", "30.4", "F1")]
    [InlineData("30.1", "30.1", "")]
    [InlineData("", "", "")]
    public void SplitsCombinedMachineFixture(string value, string machine, string fixture) =>
        Assert.Equal((machine, fixture), TraceFieldSettings.SplitMachineFixture(value, @"F\d+"));

    [Fact]
    public void CombinedField_DrivesMachinesAndFixtureFlag()
    {
        var settings = Settings();
        settings.TraceFields.MachineAndFixtureCombined = true;
        settings.FixtureSchedule.Enabled = false;
        settings.SampleRules[0].Machines = "30.1, 30.2, 30.3, 30.4, 30.5, 30.6";
        var mc = Day1.ToString("dd/MM/yyyy");
        var parts = Enumerable.Range(1, 6).Select(m =>
        {
            var p = Part("TMH OP30", $"30.{m} {(m == 6 ? "F2" : "F1")}", null, Day1.ToDateTime(new TimeOnly(9, m)), mc);
            return p;
        }).ToList();
        var tmh = DailyAnalyzer.Analyze(parts, settings, Day1, Day1, Day1.AddDays(5)).Days.Single().Rules.Single(r => r.Rule == "TMH");
        Assert.Equal(6, tmh.Measured);
        Assert.True(tmh.FixtureMixed);
        Assert.Equal("F1 + F2", tmh.FixtureText);
        Assert.DoesNotContain("FIXTURE", settings.TraceFields.All());
    }

    [Fact]
    public void WrongFixtureForDay_IsNotCounted()
    {
        // Default schedule: F1 on 15/12/2026, alternating, so 01/12/2026 (14 days earlier) is F1 and 02/12 is F2.
        var day2 = Day1.AddDays(1);
        var parts = FullDay(day2, "F1"); // all on F1 but F2 is due
        parts.Add(Part("TMH OP30", "OP30-1", "F2", day2.ToDateTime(new TimeOnly(15, 0)), day2.ToString("dd/MM/yyyy")));
        var settings = Settings("TMH MASTER");
        var r = DailyAnalyzer.Analyze(parts, settings, day2, day2, day2.AddDays(5));
        var tmh = r.Days.Single().Rules.Single(x => x.Rule == "TMH");
        Assert.Equal("F2", tmh.ExpectedFixture);
        Assert.Equal(1, tmh.Measured);
        Assert.Equal(6, tmh.WrongFixtureParts);
        Assert.Equal(new[] { "F1" }, tmh.WrongFixtures);
        Assert.DoesNotContain(r.Samples, s => s.Fixture == "F1");
        Assert.Contains("not counted", r.Days.Single().Issues);
    }

    [Fact]
    public void FixtureSchedule_AlternatesAndCanBeChanged()
    {
        var s = new FixtureSchedule();
        var today = new DateOnly(2026, 12, 15);
        Assert.Equal("F1", s.ExpectedFor(today));
        Assert.Equal("F2", s.ExpectedFor(today.AddDays(1)));
        Assert.Equal("F1", s.ExpectedFor(today.AddDays(2)));
        Assert.Equal("F2", s.ExpectedFor(today.AddDays(-1)));
        // A change on the 17th: F2 instead of F1, then alternating from there.
        s.SetFrom(today.AddDays(2), "f2");
        Assert.Equal("F2", s.ExpectedFor(today.AddDays(1)));
        Assert.Equal("F2", s.ExpectedFor(today.AddDays(2)));
        Assert.Equal("F1", s.ExpectedFor(today.AddDays(3)));
        Assert.Equal("F1", s.ExpectedFor(today));
        Assert.Equal("F1", s.Next("F2"));
        s.Enabled = false;
        Assert.Null(s.ExpectedFor(today));
        var json = new AppSettings { FixtureSchedule = new FixtureSchedule() }.ToJson();
        Assert.Equal("F1", AppSettings.FromJson(json).FixtureSchedule.ExpectedFor(today));
    }

    [Fact]
    public void OtherPrograms_ListsNonSampleNonMasterPrograms()
    {
        var parts = FullDay(Day1, "F1");
        var t = Day1.ToDateTime(new TimeOnly(10, 0));
        parts.Add(Part("TMH OP10", "10.1", "F1", t, Day1.ToString("dd/MM/yyyy")));
        parts.Add(Part("TMH OP10", "10.2", "F2", t, Day1.ToString("dd/MM/yyyy")));
        parts.Add(Part("CLH OP10", "10.3", "F1", t, Day1.ToString("dd/MM/yyyy")));
        var day = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.Equal(new[] { ("TMH OP10", 2), ("CLH OP10", 1) }, day.OtherPrograms.Select(p => (p.Program, p.Parts)));
    }

    [Fact]
    public void Masterpart_NeedsMorningAndNightRuns()
    {
        var parts = FullDay(Day1, "F1").Where(p => p.Program != "TMH MASTER").ToList();
        parts.Add(Part("TMH MASTER", null, null, Day1.ToDateTime(new TimeOnly(7, 5)), null));
        var day = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.Equal(DayStatus.Missing, day.Status);
        Assert.Equal("1/2 (no night)", day.MasterpartText);
        Assert.Contains("Masterpart night run missing", day.Issues);

        // Night run after midnight still counts for the evening before.
        parts.Add(Part("TMH MASTER", null, null, Day1.AddDays(1).ToDateTime(new TimeOnly(2, 30)), null));
        var r = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1.AddDays(1), Day1.AddDays(5));
        var d1 = r.Days.Single(d => d.Day == Day1);
        Assert.Equal(DayStatus.Ok, d1.Status);
        Assert.Equal("2/2", d1.MasterpartText);
        Assert.Equal(0, r.Days.Single(d => d.Day == Day1.AddDays(1)).MasterpartRuns);
    }

    [Fact]
    public void Masterpart_TwoMorningRunsDoNotCoverNight()
    {
        var parts = FullDay(Day1, "F1").Where(p => p.Program != "TMH MASTER").ToList();
        parts.Add(Part("TMH MASTER", null, null, Day1.ToDateTime(new TimeOnly(7, 0)), null));
        parts.Add(Part("TMH MASTER", null, null, Day1.ToDateTime(new TimeOnly(8, 0)), null));
        var day = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.False(day.MasterpartRan);
        Assert.Equal(2, day.MasterpartRuns);
    }

    [Fact]
    public void Masterpart_NightStillOpen_IsInProgress()
    {
        var parts = FullDay(Day1, "F1").Where(p => p.Program != "TMH MASTER").ToList();
        parts.Add(Part("TMH MASTER", null, null, Day1.ToDateTime(new TimeOnly(7, 0)), null));
        // It is 03:00 the next morning: the night window (18:00-06:00) is still open.
        var day = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(1), Day1.AddDays(1).ToDateTime(new TimeOnly(3, 0))).Days.Single();
        Assert.Equal(DayStatus.InProgress, day.Status);
        Assert.Equal("1/2 so far", day.MasterpartText);
    }

    [Fact]
    public void RuleWithNoMatchingProgram_IsReported()
    {
        var parts = FullDay(Day1, "F1").Where(p => p.Program != "CLH OP20").ToList();
        parts.Add(Part("MHEV CLUTCH OP20", "20.1", "F1", Day1.ToDateTime(new TimeOnly(9, 0)), Day1.ToString("dd/MM/yyyy")));
        var r = DailyAnalyzer.Analyze(parts, Settings(), Day1, Day1, Day1.AddDays(5));
        Assert.Equal(new[] { "CLH" }, r.RulesWithNoParts);
    }

    [Fact]
    public void Masterpart_RunJustBeforeDayStart_CountsAsMorning()
    {
        // Day starts 07:00; a 06:40 morning run and a 20:00 night run.
        var parts = FullDay(Day1, "F1").Where(p => p.Program != "TMH MASTER").ToList();
        parts.Add(Part("TMH MASTER", null, null, Day1.ToDateTime(new TimeOnly(6, 40)), null));
        parts.Add(Part("TMH MASTER", null, null, Day1.ToDateTime(new TimeOnly(20, 0)), null));
        var day = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.True(day.MasterpartRan, day.MasterpartText);
        Assert.Equal(new TimeOnly(6, 40), TimeOnly.FromDateTime(day.Masterparts[0].Slots.First(s => s.Name == "Morning").RunAt!.Value));
    }

    [Fact]
    public void Masterpart_EarlyMorningRun_IsNotTakenByLastNightsWindow()
    {
        // No evening run on day 1; the 06:50 run on day 2 is day 2's morning run, so day 1's night is missed.
        var day2 = Day1.AddDays(1);
        var parts = FullDay(Day1, "F1").Where(p => p.Program != "TMH MASTER").ToList();
        parts.Add(Part("TMH MASTER", null, null, Day1.ToDateTime(new TimeOnly(7, 10)), null));
        parts.Add(Part("TMH MASTER", null, null, day2.ToDateTime(new TimeOnly(6, 50)), null));
        parts.Add(Part("TMH MASTER", null, null, day2.ToDateTime(new TimeOnly(21, 0)), null));
        var days = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, day2, Day1.AddDays(5)).Days;
        var first = days.Single(d => d.Day == Day1).Masterparts[0];
        var second = days.Single(d => d.Day == day2).Masterparts[0];
        Assert.Null(first.Slots.First(s => s.Name == "Night").RunAt);
        Assert.Equal(1, first.Runs);
        Assert.True(second.Ran);
        Assert.Equal(2, second.Runs);
        Assert.Equal(new TimeOnly(6, 50), TimeOnly.FromDateTime(second.FirstRun!.Value));
    }

    [Fact]
    public void Rule_CanReadMachineAndFixtureFromItsOwnField()
    {
        var s = new AppSettings
        {
            ShownProgramPattern = "",
            FixtureSchedule = new FixtureSchedule { Enabled = false },
            SampleRules = new() { new SampleRule { Name = "CLH", ProgramPattern = "*CLH*OP20*", MachineField = "OP20", Machines = "20.1, 20.2", RequiredPerDay = 2 } },
        };
        Assert.Contains("OP20", s.TraceFieldsToFetch());
        var parts = new[] { "20.1 F1", "20.2 F1" }.Select(v =>
        {
            var p = Part("CLH OP20", null, null, Day1.ToDateTime(new TimeOnly(10, 0)), Day1.ToString("dd/MM/yyyy"));
            p.Trace["OP20"] = new TraceValue(v);
            return p;
        }).ToList();
        var day = DailyAnalyzer.Analyze(parts, s, Day1, Day1, Day1.AddDays(5)).Days.Single();
        Assert.Equal("2/2", day.Rules[0].CountText);
        Assert.Equal("F1", day.Rules[0].Fixtures.Single());
    }

    [Fact]
    public void OldSettings_ClutchRulesUseOp20Field()
    {
        var json = "{ \"SettingsVersion\": 3, \"SampleRules\": [ { \"Name\": \"TMH\" }, { \"Name\": \"CLH\" }, { \"Name\": \"Short\", \"Programs\": [\"MHEV CLH OP20 SHORT\"] } ] }";
        var path = Path.Combine(Path.GetTempPath(), $"cmm-old-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        var s = AppSettings.Load(path);
        Assert.Equal(new[] { "", "OP20", "OP20" }, s.SampleRules.Select(r => r.MachineField));
    }

    [Fact]
    public void SettingsLock_VerifiesOnlyTheRightPassword()
    {
        Assert.Equal(32, Convert.FromBase64String(SettingsLock.DefaultHash).Length);
        Assert.False(SettingsLock.Verify("wrong", null));
        var hash = SettingsLock.Hash("Changed123");
        Assert.True(SettingsLock.Verify("Changed123", hash));
        Assert.False(SettingsLock.Verify("changed123", hash));
        Assert.Equal(SettingsLock.DefaultHash, new AppSettings().SettingsPasswordHash);
        Assert.Equal(hash, AppSettings.FromJson(new AppSettings { SettingsPasswordHash = hash }.ToJson()).SettingsPasswordHash);
    }

    [Fact]
    public void OtherProgramsAndWrongFixtureParts_AreListedForTheSamplesTab()
    {
        var s = Settings("TMH OP30 MASTER");
        s.FixtureSchedule = new FixtureSchedule { Enabled = true, ChangePoints = new() { new FixtureChangePoint { Date = Day1, Fixture = "F1" } } };
        var parts = FullDay(Day1, "F1");
        parts.Add(Part("TMH OP30", "OP30-1", "F2", Day1.ToDateTime(new TimeOnly(11, 0)), Day1.ToString("dd/MM/yyyy")));
        parts.Add(Part("GBX OP40", "40.1", "F1", Day1.ToDateTime(new TimeOnly(12, 0)), Day1.ToString("dd/MM/yyyy")));
        parts.Add(Part("TMH OP30 MASTER", null, null, Day1.ToDateTime(new TimeOnly(7, 30)), null));
        var r = DailyAnalyzer.Analyze(parts, s, Day1, Day1, Day1.AddDays(5));
        Assert.Contains(r.WrongFixtureSamples, x => x.WrongFixture && x.Notes.Contains("Wrong fixture"));
        Assert.Contains(r.OtherPartRows, x => x.Program == "GBX OP40" && x.Rule == "Other" && x.MachineFixture == "40.1 F1");
        Assert.Contains(r.OtherPartRows, x => x.Program == "TMH OP30 MASTER" && x.Rule == "Masterpart");
    }

    [Fact]
    public void DownMachine_IsNotRequired_AndShowsAsDown()
    {
        var s = Settings("TMH MASTER");
        s.FixtureSchedule = new FixtureSchedule { Enabled = false };
        s.Downtime.Add(new DowntimeEntry { Date = Day1, Rule = "TMH", Machine = "OP30-3", Reason = "Spindle" });
        var parts = FullDay(Day1, "F1").Where(p => !(p.Program == "TMH OP30" && p.GetTraceText("MACHINE") == "OP30-3")).ToList();
        var day = DailyAnalyzer.Analyze(parts, s, Day1, Day1, Day1.AddDays(5)).Days.Single();
        var tmh = day.Rules.Single(r => r.Rule == "TMH");
        Assert.True(tmh.Met);
        Assert.Equal("5/5", tmh.CountText);
        Assert.Empty(tmh.MissingMachines);
        Assert.True(tmh.MachineChecks.Single(c => c.Machine == "OP30-3").IsDown);
        Assert.Equal(DayStatus.Ok, day.Status);
        // Another day, or another rule, is not affected.
        Assert.False(s.IsDown(Day1.AddDays(1), "TMH", "OP30-3", "F1"));
        Assert.False(s.IsDown(Day1, "CLH", "OP30-3", "F1"));
    }

    [Fact]
    public void FixtureNotMeasuredForDays_IsFlagged_DownDaysSkipped()
    {
        var s = Settings();
        s.FixtureSchedule = new FixtureSchedule { Enabled = false };
        s.SampleRules[1].Machines = "OP20-1,OP20-2,OP20-3,OP20-4,OP20-5,OP20-6";
        var parts = new List<PartRecord>();
        for (var i = 0; i < 6; i++)
        {
            var fixture = i % 2 == 0 ? "F1" : "F2";
            parts.AddRange(FullDay(Day1.AddDays(i), fixture).Where(p => !(fixture == "F2" && p.GetTraceText("MACHINE") == "OP30-3")));
        }
        var today = Day1.AddDays(6);
        var r = DailyAnalyzer.Analyze(parts, s, Day1, today, today);
        var alert = Assert.Single(r.Alerts);
        Assert.Equal(("TMH", "OP30-3", "F2"), (alert.Rule, alert.Machine, alert.Fixture));
        Assert.Equal(6, alert.Days);

        // Recording it as down on three of those days brings it under the limit of 4.
        foreach (var d in new[] { 1, 3, 5 }) s.Downtime.Add(new DowntimeEntry { Date = Day1.AddDays(d), Machine = "OP30-3", Fixture = "F2" });
        Assert.Empty(DailyAnalyzer.Analyze(parts, s, Day1, today, today).Alerts);
        s.NotMeasuredAlertDays = 0;
        s.Downtime.Clear();
        Assert.Empty(DailyAnalyzer.Analyze(parts, s, Day1, today, today).Alerts);
    }

    [Fact]
    public void OldSettings_EmptyMachineListsAreFilledIn()
    {
        var json = "{ \"SettingsVersion\": 4, \"SampleRules\": [ { \"Name\": \"TMH SC\", \"Programs\": [\"MHEV_TMH_507870_SC\"] }, { \"Name\": \"CLH SC\", \"Programs\": [\"MHEV_CLH_ASSY_507882_SC\"] }, { \"Name\": \"Short\", \"Programs\": [\"MHEV_CLH_METZ_SHORT_V3\"] }, { \"Name\": \"X\", \"Machines\": \"1, 2\" } ] }";
        var path = Path.Combine(Path.GetTempPath(), $"cmm-old-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        var s = AppSettings.Load(path);
        Assert.Equal(new[] { "30.1, 30.2, 30.3, 30.4, 30.5, 30.6", "20.1, 20.2, 20.3, 20.4, 20.5, 20.6", "20.1, 20.2, 20.3, 20.4, 20.5, 20.6", "1, 2" },
            s.SampleRules.Select(r => r.Machines));
    }

    [Fact]
    public void OldSettings_MoveToSevenOClockShifts()
    {
        var json = "{ \"DayShiftStartHour\": 6, \"NightShiftStartHour\": 18, \"MasterpartSlots\": [ { \"Name\": \"Morning\", \"FromHour\": 6, \"ToHour\": 9 }, { \"Name\": \"Night\", \"FromHour\": 18, \"ToHour\": 6 } ] }";
        var path = Path.Combine(Path.GetTempPath(), $"cmm-old-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        var s = AppSettings.Load(path);
        Assert.Equal(7, s.DayShiftStartHour);
        Assert.Equal(19, s.NightShiftStartHour);
        Assert.Equal((19, 7), (s.MasterpartSlots[1].FromHour, s.MasterpartSlots[1].ToHour));
        Assert.Equal((6, 9), (s.MasterpartSlots[0].FromHour, s.MasterpartSlots[0].ToHour));
        s.DayShiftStartHour = 6; // a later choice by the user is kept
        s.Save(path);
        Assert.Equal(6, AppSettings.Load(path).DayShiftStartHour);
    }

    [Fact]
    public void OldSettings_GetNewReportTitles_ButKeepCustomOnes()
    {
        var json = "{ \"SettingsVersion\": 2, \"SampleRules\": [ { \"Name\": \"TMH\", \"Title\": \"Transmission\" }, { \"Name\": \"CLH\" }, { \"Name\": \"CLH short\", \"Title\": \"Clutch short program\" }, { \"Name\": \"X\", \"Title\": \"My table\" } ] }";
        var path = Path.Combine(Path.GetTempPath(), $"cmm-old-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        var s = AppSettings.Load(path);
        Assert.Equal(new[] { "Transmission SC", "Clutch SC", "Metz Short", "My table" }, s.SampleRules.Select(r => r.DisplayTitle));
    }

    [Fact]
    public void Settings_RoundTripJson()
    {
        var s = Settings("A", "B");
        s.Connection.Password = "secret";
        var back = AppSettings.FromJson(s.ToJson());
        Assert.Equal("secret", back.Connection.Password);
        Assert.DoesNotContain("secret", s.ToJson());
        Assert.Equal(new[] { "A", "B" }, back.MasterpartPrograms);
        Assert.Equal(6, back.SampleRules[0].MachineList.Count);
    }
}

public class UtilisationTests
{
    private static PartRecord P(string program, DateTime t) => new() { Program = program, MeasureDate = t };

    [Fact]
    public void BusyTime_SplitsIntoShifts_AndNeverOverlaps()
    {
        var s = new AppSettings { DefaultCycleMinutes = 30, LoadUnloadMinutes = 0, DayShiftStartHour = 6, NightShiftStartHour = 18, ShownProgramPattern = "" };
        var d = new DateTime(2026, 12, 1);
        var parts = new[]
        {
            P("A", d.AddHours(10)),             // 09:30-10:00 day
            P("A", d.AddHours(10).AddMinutes(10)), // only 10 min after the last one: 10:00-10:10
            P("A", d.AddDays(1).AddHours(2)),   // 01:30-02:00 next calendar day = night shift of Dec 1
        };
        var r = UtilisationAnalyzer.Analyze(parts, s, DateOnly.FromDateTime(d), DateOnly.FromDateTime(d), d.AddDays(5));
        var day = Assert.Single(r.Days);
        Assert.Equal(24, day.AvailableHours, 3);
        Assert.Equal(40.0 / 60, day.DayBusyHours, 3);
        Assert.Equal(0.5, day.NightBusyHours, 3);
        Assert.Equal(2, day.DayParts);
        Assert.Equal(1, day.NightParts);
        Assert.Equal((40.0 / 60 + 0.5) / 24, day.Utilisation, 3);
        Assert.Equal(0.5, r.Hours.Single(h => h.Hour == 9).Utilisation, 3);
    }

    [Fact]
    public void ProgramCycleTime_AndShownPrograms_AreUsed()
    {
        var s = new AppSettings
        {
            DefaultCycleMinutes = 30,
            LoadUnloadMinutes = 0,
            CycleTimes = new() { new ProgramCycleTime { Program = "fast", Minutes = 6 } },
            ShownPrograms = new() { "FAST" },
            ShownProgramPattern = "",
            SampleRules = new(),
        };
        var d = new DateTime(2026, 12, 1);
        var parts = new[] { P("FAST", d.AddHours(8)), P("OTHER DEPT", d.AddHours(12)) };
        var r = UtilisationAnalyzer.Analyze(parts, s, DateOnly.FromDateTime(d), DateOnly.FromDateTime(d), d.AddDays(5));
        Assert.Equal(0.1, r.Days[0].BusyHours, 3);
        Assert.Equal(1, r.Days[0].Parts);
    }

    [Fact]
    public void Today_OnlyCountsElapsedTime()
    {
        var s = new AppSettings { DefaultCycleMinutes = 55, LoadUnloadMinutes = 5, ShownProgramPattern = "", DayShiftStartHour = 6 };
        var d = new DateTime(2026, 12, 1);
        var r = UtilisationAnalyzer.Analyze(new[] { P("A", d.AddHours(9)) }, s, DateOnly.FromDateTime(d), DateOnly.FromDateTime(d), d.AddHours(10));
        Assert.Equal(4, r.Days[0].AvailableHours, 3);
        Assert.Equal(0.25, r.Days[0].Utilisation, 3);
        Assert.True(r.Days[0].InProgress);
    }

    [Fact]
    public void ShownPrograms_FilterProgramsRun_ButKeepSampleAndMasterpartPrograms()
    {
        var d = new DateTime(2026, 12, 1);
        var s = new AppSettings
        {
            ShownPrograms = new() { "MINE" },
            ShownProgramPattern = "",
            MasterpartPrograms = new() { "MASTER" },
            SampleRules = new() { new SampleRule { Name = "TMH", Programs = new() { "TMH OP30" } } },
        };
        var parts = new[] { P("MINE", d.AddHours(8)), P("OTHER", d.AddHours(8)), P("MASTER", d.AddHours(7)), P("TMH OP30", d.AddHours(9)) };
        var r = DailyAnalyzer.Analyze(parts, s, DateOnly.FromDateTime(d), DateOnly.FromDateTime(d), DateOnly.FromDateTime(d.AddDays(3)));
        Assert.Equal(new[] { "MASTER", "MINE", "TMH OP30" }, r.Programs);
    }

    [Fact]
    public void ProgramNamePattern_PicksUpDepartmentPrograms()
    {
        var d = new DateTime(2026, 12, 1);
        var s = new AppSettings { MasterpartPrograms = new(), SampleRules = new() }; // default pattern MHEV*
        var parts = new[] { P("MHEV TMH OP10", d.AddHours(8)), P("mhev clh op10", d.AddHours(9)), P("GBX OP40", d.AddHours(8)) };
        var r = DailyAnalyzer.Analyze(parts, s, DateOnly.FromDateTime(d), DateOnly.FromDateTime(d), DateOnly.FromDateTime(d.AddDays(3)));
        Assert.Equal(new[] { "MHEV TMH OP10", "mhev clh op10" }.OrderBy(x => x, StringComparer.Ordinal), r.Programs.OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(2, UtilisationAnalyzer.Analyze(parts, s, DateOnly.FromDateTime(d), DateOnly.FromDateTime(d), d.AddDays(3)).Days[0].Parts);
        s.ShownProgramPattern = "";
        Assert.Equal(3, DailyAnalyzer.Analyze(parts, s, DateOnly.FromDateTime(d), DateOnly.FromDateTime(d), DateOnly.FromDateTime(d.AddDays(3))).Programs.Count);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    [InlineData(17, true)]
    [InlineData(18, false)]
    [InlineData(23, false)]
    public void ShiftOf_UsesShiftHours(int hour, bool isDay) =>
        Assert.Equal(isDay ? DailyAnalyzer.Shift.Day : DailyAnalyzer.Shift.Night, DailyAnalyzer.ShiftOf(new DateTime(2026, 1, 1, hour, 30, 0), 6, 18));
}
