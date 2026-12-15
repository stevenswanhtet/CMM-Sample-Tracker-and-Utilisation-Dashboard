using CmmTracker.Core.Models;
using CmmTracker.Core.Settings;
using Microsoft.Data.SqlClient;

namespace CmmTracker.Core.Data;

/// <summary>
/// Reads QC-Calc's SQL Server database. Only SELECT statements are run, with NOLOCK so the dashboard
/// never blocks QC-Calc writing new results.
/// </summary>
public sealed class SqlPartDataSource : IPartDataSource
{
    private readonly ConnectionSettings _settings;

    public SqlPartDataSource(ConnectionSettings settings) => _settings = settings;

    public string Description => $"{_settings.Server} / {_settings.Database}";

    public static string BuildConnectionString(ConnectionSettings s) => new SqlConnectionStringBuilder
    {
        DataSource = s.Server,
        InitialCatalog = s.Database,
        UserID = s.UserName,
        Password = s.Password,
        IntegratedSecurity = false,
        Encrypt = s.Encrypt ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
        TrustServerCertificate = s.TrustServerCertificate,
        ApplicationIntent = ApplicationIntent.ReadOnly,
        ApplicationName = "CMM Sample Tracker",
        ConnectTimeout = 15,
    }.ConnectionString;

    /// <summary>
    /// Parts in the window with only the requested trace fields joined. Factors are per file model, so the
    /// join is on factor_id and filtered by factor_desc.
    /// </summary>
    public const string PartsQueryTemplate = @"
SELECT p.part_id, p.qcc_file_id, f.qcc_file_desc, p.measure_date,
       tf.factor_desc, tf.value, tf.value_numeric, tf.value_datetime
FROM dbo.part p WITH (NOLOCK)
JOIN dbo.qcc_file f WITH (NOLOCK) ON f.qcc_file_id = p.qcc_file_id
LEFT JOIN (
    SELECT pf.part_id, fa.factor_desc, pf.value, pf.value_numeric, pf.value_datetime
    FROM dbo.part_factor pf WITH (NOLOCK)
    JOIN dbo.factor fa WITH (NOLOCK) ON fa.factor_id = pf.factor_id
    WHERE fa.factor_desc IN ({0})
) tf ON tf.part_id = p.part_id
WHERE ISNULL(p.deleted_flag, 0) = 0
  AND p.measure_date >= @from AND p.measure_date < @to
ORDER BY p.part_id;";

    public async Task<IReadOnlyList<PartRecord>> GetPartsAsync(DateTime fromInclusive, DateTime toExclusive, IEnumerable<string> traceFields, CancellationToken ct = default)
    {
        var fields = traceFields.ToList();
        if (fields.Count == 0) fields.Add("MC_DATE");

        await using var conn = new SqlConnection(BuildConnectionString(_settings));
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = _settings.CommandTimeoutSeconds;
        var names = new List<string>();
        for (var i = 0; i < fields.Count; i++)
        {
            names.Add("@f" + i);
            cmd.Parameters.AddWithValue("@f" + i, fields[i]);
        }
        cmd.CommandText = string.Format(PartsQueryTemplate, string.Join(", ", names));
        cmd.Parameters.AddWithValue("@from", fromInclusive);
        cmd.Parameters.AddWithValue("@to", toExclusive);

        var parts = new Dictionary<int, PartRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var partId = reader.GetInt32(0);
            if (!parts.TryGetValue(partId, out var part))
            {
                part = new PartRecord
                {
                    PartId = partId,
                    QccFileId = reader.GetInt32(1),
                    Program = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    MeasureDate = reader.IsDBNull(3) ? null : reader.GetDateTime(3),
                };
                parts.Add(partId, part);
            }
            if (!reader.IsDBNull(4))
            {
                part.Trace[reader.GetString(4)] = new TraceValue(
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetDouble(6),
                    reader.IsDBNull(7) ? null : reader.GetDateTime(7));
            }
        }
        return parts.Values.ToList();
    }

    public async Task<IReadOnlyList<ProgramInfo>> GetProgramsAsync(CancellationToken ct = default)
    {
        const string sql = "SELECT qcc_file_id, qcc_file_desc, ISNULL(archive_ind, 0) FROM dbo.qcc_file WITH (NOLOCK) ORDER BY qcc_file_desc;";
        var list = new List<ProgramInfo>();
        await using var conn = new SqlConnection(BuildConnectionString(_settings));
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = _settings.CommandTimeoutSeconds };
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add(new ProgramInfo(reader.GetInt32(0), reader.IsDBNull(1) ? "" : reader.GetString(1), Convert.ToInt32(reader.GetValue(2)) != 0));
        return list;
    }

    public async Task<IReadOnlyList<string>> GetTraceFieldNamesAsync(CancellationToken ct = default)
    {
        const string sql = "SELECT DISTINCT factor_desc FROM dbo.factor WITH (NOLOCK) WHERE factor_desc IS NOT NULL ORDER BY factor_desc;";
        var list = new List<string>();
        await using var conn = new SqlConnection(BuildConnectionString(_settings));
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = _settings.CommandTimeoutSeconds };
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add(reader.GetString(0));
        return list;
    }

    /// <summary>Opens a connection and returns the server version, or throws with the SQL error.</summary>
    public async Task<string> TestConnectionAsync(CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(BuildConnectionString(_settings));
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SELECT COUNT(*) FROM dbo.qcc_file WITH (NOLOCK);", conn);
        var files = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        return $"Connected to SQL Server {conn.ServerVersion}. {files} QC-Calc files found.";
    }
}
