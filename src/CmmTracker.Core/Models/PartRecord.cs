namespace CmmTracker.Core.Models;

/// <summary>
/// One measured part (one row in QC-Calc's dbo.part) with the trace fields we care about.
/// </summary>
public sealed class PartRecord
{
    public int PartId { get; init; }
    public int QccFileId { get; init; }

    /// <summary>The QC-Calc file description (qcc_file.qcc_file_desc). Each program is its own file.</summary>
    public string Program { get; init; } = "";

    /// <summary>When the part was measured on the CMM (part.measure_date).</summary>
    public DateTime? MeasureDate { get; init; }

    /// <summary>Trace field values keyed by factor_desc (case-insensitive).</summary>
    public Dictionary<string, TraceValue> Trace { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public TraceValue? GetTrace(string? fieldName)
    {
        if (string.IsNullOrWhiteSpace(fieldName)) return null;
        return Trace.TryGetValue(fieldName.Trim(), out var v) ? v : null;
    }

    public string? GetTraceText(string? fieldName)
    {
        var v = GetTrace(fieldName);
        if (v is null) return null;
        if (!string.IsNullOrWhiteSpace(v.Text)) return v.Text!.Trim();
        if (v.DateTime is { } dt) return dt.ToString("yyyy-MM-dd HH:mm:ss");
        if (v.Numeric is { } n) return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return null;
    }
}

/// <summary>A single trace field value as stored in part_factor.</summary>
public sealed record TraceValue(string? Text, double? Numeric = null, DateTime? DateTime = null);

/// <summary>A QC-Calc file (program).</summary>
public sealed record ProgramInfo(int QccFileId, string Name, bool Archived);
