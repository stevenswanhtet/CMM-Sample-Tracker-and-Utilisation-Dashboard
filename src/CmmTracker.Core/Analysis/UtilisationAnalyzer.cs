using CmmTracker.Core.Models;
using CmmTracker.Core.Settings;

namespace CmmTracker.Core.Analysis;

/// <summary>Busy time of the CMM for one day (day shift start to the same time next day).</summary>
public sealed class UtilisationDay
{
    public DateOnly Day { get; init; }
    public string DayName => Day.DayOfWeek.ToString()[..3];
    public double BusyHours { get; init; }
    public double AvailableHours { get; init; }
    public double DayBusyHours { get; init; }
    public double DayAvailableHours { get; init; }
    public double NightBusyHours { get; init; }
    public double NightAvailableHours { get; init; }
    public int Parts { get; init; }
    public int DayParts { get; init; }
    public int NightParts { get; init; }
    public bool InProgress { get; init; }

    public double Utilisation => AvailableHours > 0 ? BusyHours / AvailableHours : 0;
    public double DayUtilisation => DayAvailableHours > 0 ? DayBusyHours / DayAvailableHours : 0;
    public double NightUtilisation => NightAvailableHours > 0 ? NightBusyHours / NightAvailableHours : 0;
    public double IdleHours => Math.Max(0, AvailableHours - BusyHours);
}

/// <summary>Share of each hour of the clock the CMM was busy, averaged over the range.</summary>
public sealed record HourUtilisation(int Hour, double Utilisation, double PartsPerDay);

public sealed class UtilisationResult
{
    public IReadOnlyList<UtilisationDay> Days { get; init; } = Array.Empty<UtilisationDay>();
    public IReadOnlyList<HourUtilisation> Hours { get; init; } = Array.Empty<HourUtilisation>();
    public double BusyHours => Days.Sum(d => d.BusyHours);
    public double AvailableHours => Days.Sum(d => d.AvailableHours);
    public double Utilisation => AvailableHours > 0 ? BusyHours / AvailableHours : 0;
    public double DayUtilisation => Ratio(Days.Sum(d => d.DayBusyHours), Days.Sum(d => d.DayAvailableHours));
    public double NightUtilisation => Ratio(Days.Sum(d => d.NightBusyHours), Days.Sum(d => d.NightAvailableHours));

    private static double Ratio(double a, double b) => b > 0 ? a / b : 0;
}

/// <summary>
/// Estimates how busy the single CMM was. QC-Calc stores when each part's results were saved, not when the
/// measurement started, so each part is taken to occupy the CMM for its program's cycle time plus load/unload time before that moment
/// (never overlapping the previous part, as there is one CMM).
/// </summary>
public static class UtilisationAnalyzer
{
    public static UtilisationResult Analyze(IEnumerable<PartRecord> parts, AppSettings settings, DateOnly from, DateOnly to, DateTime now)
    {
        if (to < from) (from, to) = (to, from);
        var dayStart = Math.Clamp(settings.DayShiftStartHour, 0, 23);
        var nightStart = Math.Clamp(settings.NightShiftStartHour, 0, 23);

        // Busy intervals on the CMM, in time order, never overlapping.
        var intervals = new List<(DateTime Start, DateTime End)>();
        var times = new List<DateTime>();
        var prevEnd = DateTime.MinValue;
        foreach (var p in parts.Where(p => p.MeasureDate is not null && settings.IsShownProgram(p.Program)).OrderBy(p => p.MeasureDate))
        {
            var end = p.MeasureDate!.Value;
            var start = end.AddMinutes(-(settings.CycleMinutesFor(p.Program) + Math.Max(0, settings.LoadUnloadMinutes)));
            if (start < prevEnd) start = prevEnd;
            if (start < end) intervals.Add((start, end));
            times.Add(end);
            prevEnd = end > prevEnd ? end : prevEnd;
        }

        var days = new List<UtilisationDay>();
        var hourBusy = new double[24];
        var hourAvail = new double[24];
        var hourParts = new int[24];
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var winStart = day.ToDateTime(new TimeOnly(dayStart, 0));
            var winEnd = winStart.AddDays(1);
            if (winStart >= now) break;
            var availEnd = winEnd < now ? winEnd : now;

            // Day shift and night shift windows inside this day.
            var nightBegin = day.ToDateTime(new TimeOnly(nightStart, 0));
            if (nightBegin <= winStart) nightBegin = nightBegin.AddDays(1);
            var dayWin = (winStart, nightBegin);
            var nightWin = (nightBegin, winEnd);

            double Busy((DateTime S, DateTime E) w) => intervals.Sum(i => Overlap(i.Start, i.End, w.S, Min(w.E, availEnd)));
            double Avail((DateTime S, DateTime E) w) => Math.Max(0, (Min(w.E, availEnd) - w.S).TotalHours);
            int Count((DateTime S, DateTime E) w) => times.Count(t => t >= w.S && t < Min(w.E, availEnd));

            days.Add(new UtilisationDay
            {
                Day = day,
                BusyHours = Busy((winStart, winEnd)),
                AvailableHours = Avail((winStart, winEnd)),
                DayBusyHours = Busy(dayWin),
                DayAvailableHours = Avail(dayWin),
                NightBusyHours = Busy(nightWin),
                NightAvailableHours = Avail(nightWin),
                Parts = Count((winStart, winEnd)),
                DayParts = Count(dayWin),
                NightParts = Count(nightWin),
                InProgress = winEnd > now,
            });

            for (var h = 0; h < 24; h++)
            {
                var hs = winStart.AddHours(h);
                var he = hs.AddHours(1);
                if (hs >= availEnd) break;
                var heCut = Min(he, availEnd);
                hourAvail[hs.Hour] += (heCut - hs).TotalHours;
                hourBusy[hs.Hour] += intervals.Sum(i => Overlap(i.Start, i.End, hs, heCut));
                hourParts[hs.Hour] += times.Count(t => t >= hs && t < heCut);
            }
        }

        var dayCount = Math.Max(1, days.Count);
        var hours = Enumerable.Range(0, 24).Select(h => new HourUtilisation(h, hourAvail[h] > 0 ? hourBusy[h] / hourAvail[h] : 0, (double)hourParts[h] / dayCount)).ToList();
        days.Reverse();
        return new UtilisationResult { Days = days, Hours = hours };
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

    private static double Overlap(DateTime s1, DateTime e1, DateTime s2, DateTime e2)
    {
        var s = s1 > s2 ? s1 : s2;
        var e = e1 < e2 ? e1 : e2;
        return e > s ? (e - s).TotalHours : 0;
    }
}
