using System.Text.Json;
using System.Text.Json.Serialization;

namespace CmmTracker.Core.Settings;

public sealed class AppSettings
{
    public ConnectionSettings Connection { get; set; } = new();
    public TraceFieldSettings TraceFields { get; set; } = new();
    public List<SampleRule> SampleRules { get; set; } = SampleRule.Defaults();

    /// <summary>QC-Calc file names (qcc_file_desc) that are masterpart programs. Picked by the user in Settings.</summary>
    public List<string> MasterpartPrograms { get; set; } = new();

    /// <summary>A measurement at or after this hour (or after midnight of the production date) counts as night shift. Set to 24 to only use the after-midnight rule.</summary>
    public int NightShiftStartHour { get; set; } = 22;

    /// <summary>Optional exact format for MC_DATE text values, e.g. dd/MM/yyyy. Blank means try common formats.</summary>
    public string ProductionDateFormat { get; set; } = "";

    /// <summary>When a part has no MC_DATE (e.g. a masterpart), use the measure date as its day.</summary>
    public bool FallBackToMeasureDate { get; set; } = true;

    /// <summary>Extra days of parts fetched either side of the range, because MC_DATE can differ from the measure date.</summary>
    public int FetchPaddingDays { get; set; } = 2;

    public int DefaultDays { get; set; } = 14;

    /// <summary>Auto refresh interval in minutes. 0 turns it off.</summary>
    public int AutoRefreshMinutes { get; set; } = 5;

    /// <summary>Use generated demo data instead of the SQL server.</summary>
    public bool DemoMode { get; set; } = true;

    /// <summary>Settings for a brand-new install: demo data with the demo masterpart programs picked.</summary>
    public static AppSettings CreateFirstRun() => new()
    {
        DemoMode = true,
        MasterpartPrograms = new() { Data.DemoPartDataSource.Masterpart, Data.DemoPartDataSource.ClhMasterpart },
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static AppSettings FromJson(string json) =>
        JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

    public AppSettings Clone() => FromJson(ToJson());

    /// <summary>
    /// settings.json next to the exe wins (portable use); otherwise %AppData%\CmmSampleTracker\settings.json.
    /// </summary>
    public static string ResolvePath()
    {
        var portable = Path.Combine(AppContext.BaseDirectory, "settings.json");
        if (File.Exists(portable)) return portable;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CmmSampleTracker");
        return Path.Combine(dir, "settings.json");
    }

    public static AppSettings Load(string? path = null)
    {
        path ??= ResolvePath();
        if (!File.Exists(path)) return CreateFirstRun();
        return FromJson(File.ReadAllText(path));
    }

    public void Save(string? path = null)
    {
        path ??= ResolvePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, ToJson());
    }
}

public sealed class ConnectionSettings
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public string UserName { get; set; } = "";

    /// <summary>Password, encrypted for the current Windows user (DPAPI). Never stored in plain text.</summary>
    public string EncryptedPassword { get; set; } = "";

    public bool Encrypt { get; set; } = false;
    public bool TrustServerCertificate { get; set; } = true;
    public int CommandTimeoutSeconds { get; set; } = 120;

    [JsonIgnore]
    public string Password
    {
        get => PasswordProtector.Unprotect(EncryptedPassword);
        set => EncryptedPassword = PasswordProtector.Protect(value);
    }

    [JsonIgnore]
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Server) && !string.IsNullOrWhiteSpace(Database) && !string.IsNullOrWhiteSpace(UserName);
}

/// <summary>Names of the QC-Calc trace fields (factor.factor_desc). Matching ignores case.</summary>
public sealed class TraceFieldSettings
{
    public string ProductionDate { get; set; } = "MC_DATE";
    public string Machine { get; set; } = "MACHINE";
    public string Fixture { get; set; } = "FIXTURE";
    public string Serial { get; set; } = "DMC";

    public IEnumerable<string> All() =>
        new[] { ProductionDate, Machine, Fixture, Serial }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// A daily sampling requirement, e.g. "TMH: one sample from each of the 6 OP30 machines, measured on the TMH OP30 program".
/// </summary>
public sealed class SampleRule
{
    public string Name { get; set; } = "";

    /// <summary>Which QC-Calc files hold the last-op samples. Wildcards * and ?; separate several with ';'.</summary>
    public string ProgramPattern { get; set; } = "";

    /// <summary>Expected machine names (trace field values). Blank means any machine counts, one sample per distinct machine.</summary>
    public string Machines { get; set; } = "";

    public int RequiredPerDay { get; set; } = 6;

    /// <summary>Flag a day where the samples come from more than one fixture.</summary>
    public bool CheckFixture { get; set; } = true;

    public bool Enabled { get; set; } = true;

    [JsonIgnore]
    public IReadOnlyList<string> MachineList =>
        Machines.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static List<SampleRule> Defaults() => new()
    {
        new SampleRule { Name = "TMH", ProgramPattern = "*TMH*OP30*", RequiredPerDay = 6 },
        new SampleRule { Name = "CLH", ProgramPattern = "*CLH*OP20*", RequiredPerDay = 6 },
    };
}
