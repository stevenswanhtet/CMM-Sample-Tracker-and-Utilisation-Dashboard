using CmmTracker.Core.Models;

namespace CmmTracker.Core.Data;

/// <summary>
/// Made-up data that follows the plant's sampling rules, so the app can be tried without the SQL server.
/// Every day: 6 TMH samples on TMH OP30 (one per OP30 machine) and 6 CLH samples on CLH OP20 (one per OP20 machine),
/// last-op fixture alternating F1/F2 by day, plus OP10/OP20 runs and a daily masterpart run (one masterpart program).
/// A few days have a missing sample, a mixed fixture or no masterpart so the flags show up.
/// </summary>
public sealed class DemoPartDataSource : IPartDataSource
{
    public const string TmhOp10 = "MHEV TMH OP10";
    public const string TmhOp20 = "MHEV TMH OP20";
    public const string TmhOp30 = "MHEV TMH OP30";
    public const string ClhOp10 = "MHEV CLH OP10";
    public const string ClhOp20 = "MHEV CLH OP20";
    public const string ClhShort = "MHEV CLH OP20 SHORT";
    public const string OtherDept = "GBX HOUSING OP40";
    public const string Masterpart = "MHEV MASTERPART";

    public string Description => "Demo data";

    public Task<IReadOnlyList<ProgramInfo>> GetProgramsAsync(CancellationToken ct = default)
    {
        var names = new[] { ClhOp10, ClhOp20, ClhShort, Masterpart, TmhOp10, TmhOp20, TmhOp30, OtherDept };
        IReadOnlyList<ProgramInfo> list = names.Select((n, i) => new ProgramInfo(i + 1, n, false)).ToList();
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<string>> GetTraceFieldNamesAsync(CancellationToken ct = default)
    {
        IReadOnlyList<string> list = new[] { "DMC", "MACHINE", "MC_DATE", "OP20", "OPERATOR" };
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<PartRecord>> GetPartsAsync(DateTime fromInclusive, DateTime toExclusive, IEnumerable<string> traceFields, CancellationToken ct = default)
    {
        var parts = new List<PartRecord>();
        var id = 1;
        var now = DateTime.Now;
        for (var day = fromInclusive.Date; day < toExclusive; day = day.AddDays(1))
        {
            var rnd = new Random(day.DayOfYear * 7919 + day.Year);
            // Follows the default fixture schedule (F1 on 15/12/2026, alternating daily).
            var fixture = new Settings.FixtureSchedule().ExpectedFor(DateOnly.FromDateTime(day)) ?? "F1";

            void Add(string program, string machine, string fix, DateTime measured, string? mcDate)
            {
                if (measured > now) return;
                var p = new PartRecord { PartId = id++, QccFileId = program.GetHashCode() & 0xffff, Program = program, MeasureDate = measured };
                if (mcDate is not null) p.Trace["MC_DATE"] = new TraceValue(mcDate);
                // Machine and fixture share one trace field, e.g. "30.1 F1". Clutch parts keep it in "OP20".
                p.Trace[program.Contains("CLH") ? "OP20" : "MACHINE"] = new TraceValue(fix.Length > 0 ? $"{machine} {fix}" : machine);
                p.Trace["OPERATOR"] = new TraceValue(rnd.Next(2) == 0 ? "A. Smith" : "J. Patel");
                p.Trace["DMC"] = new TraceValue($"{program.Replace("MHEV ", "")[..3]}{day:yyMMdd}{rnd.Next(10000, 99999)}");
                parts.Add(p);
            }

            var mc = day.ToString("dd/MM/yyyy");
            var missingDay = rnd.NextDouble() < 0.12;
            var mixedDay = rnd.NextDouble() < 0.1;

            foreach (var (program, prefix, upstream) in new[] { (TmhOp30, "30", new[] { TmhOp10, TmhOp20 }), (ClhOp20, "20", new[] { ClhOp10 }) })
            {
                var skip = missingDay ? rnd.Next(1, 7) : -1;
                for (var m = 1; m <= 6; m++)
                {
                    if (m == skip) continue;
                    // Most samples on day shift, some run past midnight (night shift).
                    var hour = rnd.NextDouble() < 0.25 ? 22 + rnd.Next(0, 5) : 7 + rnd.Next(0, 12);
                    var measured = day.AddHours(hour).AddMinutes(rnd.Next(0, 60));
                    var fix = mixedDay && m == 6 ? (fixture == "F1" ? "F2" : "F1") : fixture;
                    Add(program, $"{prefix}.{m}", fix, measured, mc);
                }
                foreach (var up in upstream)
                {
                    var runs = rnd.Next(0, 4);
                    for (var r = 0; r < runs; r++)
                    {
                        var op = up.EndsWith("OP10") ? "10" : "20";
                        Add(up, $"{op}.{rnd.Next(1, 7)}", rnd.Next(2) == 0 ? "F1" : "F2", day.AddHours(6 + rnd.Next(0, 14)).AddMinutes(rnd.Next(60)), mc);
                    }
                }
            }

            // Clutch short program: one part per OP20 machine on the day's fixture.
            var shortMiss = rnd.NextDouble() < 0.15 ? rnd.Next(1, 7) : -1;
            for (var m = 1; m <= 6; m++)
                if (m != shortMiss) Add(ClhShort, $"20.{m}", fixture, day.AddHours(10 + rnd.Next(0, 8)).AddMinutes(rnd.Next(60)), mc);

            // Another department's program, which the MHEV* filter hides.
            for (var k = rnd.Next(0, 4); k > 0; k--) Add(OtherDept, "40.1", "F1", day.AddHours(8 + rnd.Next(0, 10)), mc);
            // Masterpart: morning around 7am, and one in the night shift (time varies).
            if (rnd.NextDouble() > 0.08) Add(Masterpart, "CMM", "", day.AddHours(6).AddMinutes(40 + rnd.Next(0, 50)), null);
            if (rnd.NextDouble() > 0.12) Add(Masterpart, "CMM", "", day.AddHours(18).AddMinutes(45 + rnd.Next(0, 300)), null);
        }
        IReadOnlyList<PartRecord> result = parts;
        return Task.FromResult(result);
    }
}
