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
        list.Add(Part("TMH MASTER", null, null, dt.AddHours(-3), null));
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
    public void MixedFixture_IsWarning()
    {
        var parts = FullDay(Day1, "F1");
        parts.Add(Part("TMH OP30", "OP30-1", "F2", Day1.ToDateTime(new TimeOnly(15, 0)), Day1.ToString("dd/MM/yyyy")));
        var day = DailyAnalyzer.Analyze(parts, Settings("TMH MASTER"), Day1, Day1, Day1.AddDays(5)).Days.Single();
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
        Assert.Equal("No", day.MasterpartText);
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
        parts.Add(Part("TMH OP30 MASTER", "OP30-1", "F1", Day1.ToDateTime(new TimeOnly(6, 0)), null));
        var r = DailyAnalyzer.Analyze(parts, Settings("TMH OP30 MASTER"), Day1, Day1, Day1.AddDays(5));
        Assert.DoesNotContain(r.Samples, s => s.Program == "TMH OP30 MASTER");
        Assert.True(r.Days.Single().MasterpartRan);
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
        Assert.True(r.Days.Count(d => d.Status == DayStatus.Ok) > 15);
        Assert.Contains(r.Days, d => d.AnyFixtureMixed);
        Assert.All(r.Days.Where(d => !d.AnyFixtureMixed), d => Assert.True(d.Rules.All(x => x.Fixtures.Count <= 1)));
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
