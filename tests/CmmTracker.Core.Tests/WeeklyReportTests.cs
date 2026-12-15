using CmmTracker.Core.Analysis;
using CmmTracker.Core.Data;
using CmmTracker.Core.Reports;
using CmmTracker.Core.Settings;
using Xunit;

namespace CmmTracker.Core.Tests;

public class WeeklyReportTests
{
    private static async Task<WeeklyReport> DemoWeek(DateOnly weekStart, DateTime now)
    {
        var settings = AppSettings.CreateFirstRun();
        weekStart = WeeklyReport.MondayOf(weekStart);
        var from = weekStart;
        var to = weekStart.AddDays(6);
        var parts = await new DemoPartDataSource().GetPartsAsync(from.AddDays(-2).ToDateTime(TimeOnly.MinValue), to.AddDays(3).ToDateTime(TimeOnly.MinValue), settings.TraceFields.All());
        parts = parts.Where(p => p.MeasureDate <= now).ToList();
        var today = DateOnly.FromDateTime(now);
        var analysis = DailyAnalyzer.Analyze(parts, settings, from, to, today, now);
        var util = UtilisationAnalyzer.Analyze(parts, settings, from, to, now);
        return WeeklyReport.Build(analysis, util, settings, weekStart, now);
    }

    [Fact]
    public async Task Week50_HasThreeSectionsWithAlternatingFixtures()
    {
        var report = await DemoWeek(new DateOnly(2026, 12, 9), new DateTime(2026, 12, 15, 12, 0, 0));
        Assert.Equal(new DateOnly(2026, 12, 7), report.WeekStart);
        Assert.Equal(50, report.WeekNumber);
        Assert.Equal(new[] { "Transmission", "Clutch", "Clutch short program" }, report.Sections.Select(s => s.Title));
        var trans = report.Sections[0];
        Assert.Equal(12, trans.Rows.Count);
        Assert.Equal("30.1 F1", trans.Rows[0].Label);
        // 07/12/2026 is 8 days before 15/12 (F1), so F1 is due Monday and F2 Tuesday.
        Assert.NotEqual(CellMark.Blank, trans.Rows[0].Cells[0].Mark);
        Assert.Equal(CellMark.Blank, trans.Rows[0].Cells[1].Mark);
        Assert.Equal(CellMark.Blank, trans.Rows[1].Cells[0].Mark);
        Assert.NotEqual(CellMark.Blank, trans.Rows[1].Cells[1].Mark);
        Assert.Equal(6 * 7, trans.Due);
        Assert.True(trans.Measured > 30, $"measured {trans.Measured}");
        Assert.Equal(2, report.Masterpart.Count);
        Assert.Contains(report.OtherPrograms, p => p.Label == DemoPartDataSource.TmhOp10);
        Assert.DoesNotContain(report.OtherPrograms, p => p.Label == DemoPartDataSource.ClhShort || p.Label == DemoPartDataSource.OtherDept);

        var path = Path.Combine(Path.GetTempPath(), "cmm-week50-test.xlsx");
        WeeklyReportExcel.Save(report, path);
        Assert.True(new FileInfo(path).Length > 5000);
    }

    [Fact]
    public async Task CurrentWeek_FutureDaysBlank_TodayPending()
    {
        var now = new DateTime(2026, 12, 15, 9, 0, 0); // Tuesday morning
        var report = await DemoWeek(new DateOnly(2026, 12, 15), now);
        Assert.Equal(new DateOnly(2026, 12, 14), report.WeekStart);
        Assert.All(report.Sections.SelectMany(s => s.Rows), r => Assert.All(r.Cells.Skip(2), c => Assert.Equal(CellMark.Blank, c.Mark)));
        Assert.Contains(report.Sections.SelectMany(s => s.Rows), r => r.Cells[1].Mark == CellMark.Pending);
    }
}
