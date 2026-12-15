using System.Globalization;
using CmmTracker.Core.Models;

namespace CmmTracker.Core.Analysis;

/// <summary>Reads the production date (MC_DATE) out of a trace field value.</summary>
public static class ProductionDateParser
{
    private static readonly string[] CommonFormats =
    {
        "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss",
        "dd/MM/yyyy", "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss",
        "d/M/yyyy", "d/M/yyyy H:mm", "d/M/yyyy H:mm:ss",
        "dd.MM.yyyy", "dd.MM.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss",
        "dd-MM-yyyy", "yyyy/MM/dd", "yyyyMMdd", "yyMMdd", "dd/MM/yy", "d/M/yy", "dd.MM.yy", "dd-MM-yy", "dd-MMM-yyyy", "d-MMM-yy", "dd MMM yyyy",
    };

    public static DateOnly? Parse(TraceValue? value, string? exactFormat = null)
    {
        if (value is null) return null;
        if (value.DateTime is { } dt) return DateOnly.FromDateTime(dt);

        var text = value.Text?.Trim();
        if (!string.IsNullOrEmpty(text))
        {
            if (!string.IsNullOrWhiteSpace(exactFormat) &&
                DateTime.TryParseExact(text, exactFormat.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var exact))
                return DateOnly.FromDateTime(exact);

            if (DateTime.TryParseExact(text, CommonFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var common))
                return DateOnly.FromDateTime(common);

            if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var local))
                return DateOnly.FromDateTime(local);
        }

        // QC-Calc can store dates as OLE automation numbers (days since 1899-12-30).
        if (value.Numeric is { } n && n > 30000 && n < 80000)
            return DateOnly.FromDateTime(DateTime.FromOADate(n));

        return null;
    }
}
