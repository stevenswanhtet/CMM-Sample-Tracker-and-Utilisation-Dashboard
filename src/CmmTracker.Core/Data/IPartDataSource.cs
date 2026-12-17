using CmmTracker.Core.Models;

namespace CmmTracker.Core.Data;

public interface IPartDataSource
{
    string Description { get; }

    /// <summary>Parts measured between <paramref name="fromInclusive"/> and <paramref name="toExclusive"/> with the given trace fields.</summary>
    Task<IReadOnlyList<PartRecord>> GetPartsAsync(DateTime fromInclusive, DateTime toExclusive, IEnumerable<string> traceFields, CancellationToken ct = default);

    Task<IReadOnlyList<ProgramInfo>> GetProgramsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<string>> GetTraceFieldNamesAsync(CancellationToken ct = default);
}
