using System.Text.Json;
using System.Text.Json.Serialization;

namespace CmmTracker.Core.Settings;

public sealed class AppSettings
{
    public ConnectionSettings Connection { get; set; } = new();
    public TraceFieldSettings TraceFields { get; set; } = new();
    public List<SampleRule> SampleRules { get; set; } = SampleRule.Defaults();

    /// <summary>The masterpart program (qcc_file_desc), picked by the user in Settings. The UI allows one.</summary>
    public List<string> MasterpartPrograms { get; set; } = new();

    /// <summary>
    /// Extra programs picked by hand. With <see cref="ShownProgramPattern"/>, these (plus the daily-sample and masterpart
    /// programs) are shown and counted for CMM utilisation. Both empty means every program in the database.
    /// </summary>
    public List<string> ShownPrograms { get; set; } = new();

    /// <summary>
    /// Programs whose name matches this pattern are picked up automatically (e.g. "MHEV*" for every program run on
    /// the department's CMM). Wildcards * and ?; separate several with ';'. Blank turns it off.
    /// </summary>
    public string ShownProgramPattern { get; set; } = "MHEV*";

    /// <summary>True when a name pattern or a picked list limits the programs shown.</summary>
    [JsonIgnore]
    public bool HasProgramFilter => ShownPrograms.Count > 0 || !string.IsNullOrWhiteSpace(ShownProgramPattern);

    /// <summary>True for programs picked up by the name pattern or the picked list.</summary>
    public bool IsDepartmentProgram(string program) =>
        ShownPrograms.Any(p => string.Equals(p.Trim(), program.Trim(), StringComparison.OrdinalIgnoreCase)) ||
        Analysis.ProgramMatcher.Matches(program, ShownProgramPattern);

    /// <summary>
    /// When the masterpart must run each day: one run inside each window. Default: a morning run around 7am and a
    /// night run any time in the night shift. Masterpart runs are placed on days by clock time (a run after midnight
    /// belongs to the night shift that started the evening before).
    /// </summary>
    public List<MasterpartSlot> MasterpartSlots { get; set; } = MasterpartSlot.Defaults();

    /// <summary>Which last-op fixture is expected on each MC_DATE. Samples on another fixture are not counted.</summary>
    public FixtureSchedule FixtureSchedule { get; set; } = new();

    /// <summary>Day shift starts at this hour; the whole day runs from here to the same time next day.</summary>
    public int DayShiftStartHour { get; set; } = 7;

    /// <summary>Night shift starts at this hour and runs past midnight to the day shift start. A sample measured
    /// in this window, or after midnight of its production date, counts as night shift.</summary>
    public int NightShiftStartHour { get; set; } = 19;

    /// <summary>Estimated CMM minutes per part, used for utilisation when a program has no time of its own.</summary>
    public double DefaultCycleMinutes { get; set; } = 15;

    /// <summary>Minutes the CMM is tied up loading and unloading each part, on top of its cycle time.</summary>
    public double LoadUnloadMinutes { get; set; } = 5;

    /// <summary>CMM minutes per part for particular programs.</summary>
    public List<ProgramCycleTime> CycleTimes { get; set; } = new();

    public double CycleMinutesFor(string program)
    {
        var match = CycleTimes.FirstOrDefault(c => string.Equals(c.Program?.Trim(), program.Trim(), StringComparison.OrdinalIgnoreCase));
        return match is { Minutes: > 0 } ? match.Minutes : Math.Max(0.5, DefaultCycleMinutes);
    }

    /// <summary>True when the program should be shown: in the picked list (or the list is empty), a sample program or the masterpart.</summary>
    public bool IsShownProgram(string program)
    {
        if (!HasProgramFilter) return true;
        if (IsDepartmentProgram(program)) return true;
        if (MasterpartPrograms.Any(p => string.Equals(p.Trim(), program.Trim(), StringComparison.OrdinalIgnoreCase))) return true;
        return SampleRules.Any(r => r.Enabled && r.MatchesProgram(program));
    }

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
        MasterpartPrograms = new() { Data.DemoPartDataSource.Masterpart },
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

    /// <summary>Machines or fixtures recorded as down on a day. Edited from the day panel, not behind the settings password.</summary>
    public List<DowntimeEntry> Downtime { get; set; } = new();

    /// <summary>Flag a machine + fixture with no counted sample for this many days in a row (0 = off).</summary>
    public int NotMeasuredAlertDays { get; set; } = 4;

    public bool IsDown(DateOnly day, string rule, string machine, string? fixture) =>
        Downtime.Any(d => d.Matches(day, rule, machine, fixture));

    /// <summary>Programs listed on the Samples tab. Empty shows the daily-sample programs only.</summary>
    public List<string> SamplesTabPrograms { get; set; } = new();

    /// <summary>Hash of the password needed to open Settings (see <see cref="SettingsLock"/>). Blank uses the default.</summary>
    public string SettingsPasswordHash { get; set; } = SettingsLock.DefaultHash;

    /// <summary>Bumped when defaults change in a way saved settings should pick up.</summary>
    public int SettingsVersion { get; set; } = CurrentVersion;

    public const int CurrentVersion = 5;

    public static AppSettings Load(string? path = null)
    {
        path ??= ResolvePath();
        if (!File.Exists(path)) return CreateFirstRun();
        var json = File.ReadAllText(path);
        var settings = FromJson(json);
        if (!json.Contains("\"SettingsVersion\"", StringComparison.OrdinalIgnoreCase)) settings.SettingsVersion = 1;
        settings.Upgrade();
        // There is one masterpart program; older settings files could hold more.
        if (settings.MasterpartPrograms.Count > 1) settings.MasterpartPrograms = settings.MasterpartPrograms.Take(1).ToList();
        return settings;
    }

    /// <summary>Moves settings saved by older versions onto newer defaults (07:00 / 19:00 shifts, report table titles).</summary>
    public void Upgrade()
    {
        if (SettingsVersion < 2)
        {
            if (DayShiftStartHour == 6 && NightShiftStartHour is 18 or 22)
            {
                DayShiftStartHour = 7;
                NightShiftStartHour = 19;
            }
            foreach (var slot in MasterpartSlots.Where(s => s.FromHour == 18 && s.ToHour == 6))
            {
                slot.FromHour = 19;
                slot.ToHour = 7;
            }
        }
        if (SettingsVersion < 3)
        {
            // Weekly report table titles: Transmission SC, Clutch SC, Metz Short.
            foreach (var rule in SampleRules)
            {
                var title = rule.Title.Trim();
                var key = rule.Name.Trim().ToUpperInvariant();
                if (key == "TMH" && title is "" or "Transmission") rule.Title = "Transmission SC";
                else if (key == "CLH" && title is "" or "Clutch") rule.Title = "Clutch SC";
                else if (key == "CLH SHORT" && title is "" or "Clutch short program") rule.Title = "Metz Short";
            }
        }
        if (SettingsVersion < 4)
        {
            // Clutch samples keep machine + fixture in the "OP20" trace field (Swan, 16/12/2026).
            foreach (var rule in SampleRules.Where(r => string.IsNullOrWhiteSpace(r.MachineField)
                         && (r.Name.Trim().StartsWith("CLH", StringComparison.OrdinalIgnoreCase)
                             || r.Programs.Any(p => p.Contains("CLH", StringComparison.OrdinalIgnoreCase)))))
                rule.MachineField = "OP20";
        }
        if (SettingsVersion < 5)
        {
            // Rules with no machine list made the weekly report build rows from whatever was measured, so a machine or
            // fixture missed all week vanished. Fill in the plant's machines (30.1-30.6 for TMH, 20.1-20.6 for clutch).
            foreach (var rule in SampleRules.Where(r => string.IsNullOrWhiteSpace(r.Machines)))
            {
                var text = (rule.Name + " " + string.Join(" ", rule.Programs) + " " + rule.ProgramPattern).ToUpperInvariant();
                if (text.Contains("TMH")) rule.Machines = "30.1, 30.2, 30.3, 30.4, 30.5, 30.6";
                else if (text.Contains("CLH") || text.Contains("CLUTCH") || text.Contains("METZ")) rule.Machines = "20.1, 20.2, 20.3, 20.4, 20.5, 20.6";
            }
        }
        SettingsVersion = CurrentVersion;
    }

    /// <summary>Every trace field to read from QC-Calc: the shared fields plus each rule's own machine field.</summary>
    public IEnumerable<string> TraceFieldsToFetch() =>
        TraceFields.All().Concat(SampleRules.Select(r => r.MachineField))
            .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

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
    /// <summary>The machine trace field. When <see cref="MachineAndFixtureCombined"/> is on it holds both, e.g. "30.1 F1".</summary>
    public string Machine { get; set; } = "MACHINE";
    public string Fixture { get; set; } = "FIXTURE";

    /// <summary>Machine and fixture are in one trace field (the Machine field), e.g. "30.1 F1".</summary>
    public bool MachineAndFixtureCombined { get; set; } = true;

    /// <summary>How the fixture is recognised inside the combined field (regular expression).</summary>
    public string FixturePattern { get; set; } = @"F\d+";

    /// <summary>Reads machine and fixture for a part, splitting the combined field when set.</summary>
    public (string Machine, string Fixture) ReadMachineAndFixture(Models.PartRecord part, string? machineField = null)
    {
        // A rule can use its own field (e.g. clutch samples keep machine + fixture in "OP20"); when that field is
        // empty on a part, the default machine field is used.
        var machineText = string.IsNullOrWhiteSpace(machineField) ? null : part.GetTraceText(machineField.Trim());
        if (string.IsNullOrWhiteSpace(machineText)) machineText = part.GetTraceText(Machine) ?? "";
        if (!MachineAndFixtureCombined)
            return (machineText, part.GetTraceText(Fixture) ?? "");
        return SplitMachineFixture(machineText, FixturePattern);
    }

    /// <summary>"30.1 F1" -> ("30.1", "F1"). The fixture is the last match of the pattern; the rest is the machine.</summary>
    public static (string Machine, string Fixture) SplitMachineFixture(string value, string? fixturePattern)
    {
        value = value.Trim();
        if (value.Length == 0) return ("", "");
        var pattern = string.IsNullOrWhiteSpace(fixturePattern) ? @"F\d+" : fixturePattern;
        System.Text.RegularExpressions.Match? last = null;
        try
        {
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(value, $@"(?<![A-Za-z])(?:{pattern})(?![A-Za-z0-9])", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                last = m;
        }
        catch (ArgumentException)
        {
            return (value, "");
        }
        if (last is null) return (value, "");
        var machine = (value[..last.Index] + " " + value[(last.Index + last.Length)..]).Trim(' ', '-', '_', '/', ',', ';', '\t');
        return (System.Text.RegularExpressions.Regex.Replace(machine, @"\s+", " "), last.Value.ToUpperInvariant());
    }
    public string Serial { get; set; } = "DMC";

    /// <summary>Any other trace fields to show as columns on the Samples tab and in the CSV export.</summary>
    public List<string> Extra { get; set; } = new();

    /// <summary>Extra fields, trimmed, without blanks or repeats.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> ExtraClean =>
        Extra.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public IEnumerable<string> All() =>
        new[] { ProductionDate, Machine, MachineAndFixtureCombined ? "" : Fixture, Serial }.Concat(Extra)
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

    /// <summary>Heading used for this rule in the weekly report, e.g. "Transmission SC". Blank uses the name.</summary>
    public string Title { get; set; } = "";

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Name : Title.Trim();

    /// <summary>QC-Calc programs (exact file names) picked from the database that hold the last-op samples.</summary>
    public List<string> Programs { get; set; } = new();

    /// <summary>Optional: also match programs by name pattern. Wildcards * and ?; separate several with ';'.</summary>
    public string ProgramPattern { get; set; } = "";

    [JsonIgnore]
    public string ProgramsText => Programs.Count == 0 ? "(none picked)" : string.Join(", ", Programs);

    /// <summary>True when the program is one of the picked programs or matches the pattern.</summary>
    public bool MatchesProgram(string? program) =>
        !string.IsNullOrWhiteSpace(program) &&
        (Programs.Any(p => string.Equals(p.Trim(), program.Trim(), StringComparison.OrdinalIgnoreCase)) ||
         Analysis.ProgramMatcher.Matches(program, ProgramPattern));

    /// <summary>Trace field holding machine (and fixture) for this rule's parts, e.g. "OP20". Blank uses the default machine field.</summary>
    public string MachineField { get; set; } = "";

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
        new SampleRule { Name = "TMH", Title = "Transmission SC", Programs = new() { Data.DemoPartDataSource.TmhOp30 }, Machines = "30.1, 30.2, 30.3, 30.4, 30.5, 30.6", RequiredPerDay = 6 },
        new SampleRule { Name = "CLH", Title = "Clutch SC", Programs = new() { Data.DemoPartDataSource.ClhOp20 }, MachineField = "OP20", Machines = "20.1, 20.2, 20.3, 20.4, 20.5, 20.6", RequiredPerDay = 6 },
        new SampleRule { Name = "CLH short", Title = "Metz Short", Programs = new() { Data.DemoPartDataSource.ClhShort }, MachineField = "OP20", Machines = "20.1, 20.2, 20.3, 20.4, 20.5, 20.6", RequiredPerDay = 6 },
    };
}

public sealed class ProgramCycleTime
{
    public string Program { get; set; } = "";
    public double Minutes { get; set; }
}

/// <summary>
/// The fixture the last op should use on each production day. Each change point fixes the fixture from its date on;
/// with alternation the fixture then swaps every day (F1, F2, F1 …). Add a change point to correct the schedule.
/// </summary>
public sealed class FixtureSchedule
{
    public bool Enabled { get; set; } = true;
    public bool AlternateDaily { get; set; } = true;
    public List<string> Fixtures { get; set; } = new() { "F1", "F2" };
    public List<FixtureChangePoint> ChangePoints { get; set; } = new() { new FixtureChangePoint { Date = new DateOnly(2026, 12, 15), Fixture = "F1" } };

    /// <summary>The expected fixture for a production day, or null when the schedule is off or empty.</summary>
    public string? ExpectedFor(DateOnly day)
    {
        if (!Enabled) return null;
        var points = ChangePoints.Where(p => !string.IsNullOrWhiteSpace(p.Fixture)).OrderBy(p => p.Date).ToList();
        if (points.Count == 0) return null;
        var anchor = points.LastOrDefault(p => p.Date <= day) ?? points[0];
        var fixtures = Fixtures.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim().ToUpperInvariant()).ToList();
        var anchorFixture = anchor.Fixture.Trim().ToUpperInvariant();
        var index = fixtures.IndexOf(anchorFixture);
        if (!AlternateDaily || fixtures.Count < 2 || index < 0) return anchorFixture;
        var diff = day.DayNumber - anchor.Date.DayNumber;
        var n = fixtures.Count;
        return fixtures[((index + diff) % n + n) % n];
    }

    /// <summary>The fixture after <paramref name="fixture"/> in the rotation.</summary>
    public string Next(string fixture)
    {
        var fixtures = Fixtures.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim().ToUpperInvariant()).ToList();
        if (fixtures.Count == 0) return fixture;
        var i = fixtures.IndexOf(fixture.Trim().ToUpperInvariant());
        return fixtures[(i + 1) % fixtures.Count];
    }

    /// <summary>Sets the fixture from <paramref name="day"/> on (replacing a change point on that day).</summary>
    public void SetFrom(DateOnly day, string fixture)
    {
        ChangePoints.RemoveAll(p => p.Date == day);
        ChangePoints.Add(new FixtureChangePoint { Date = day, Fixture = fixture.Trim().ToUpperInvariant() });
        ChangePoints.Sort((a, b) => a.Date.CompareTo(b.Date));
    }
}

public sealed class FixtureChangePoint
{
    public DateOnly Date { get; set; }
    public string Fixture { get; set; } = "F1";
}

/// <summary>A window in the day when the masterpart must be run once.</summary>
public sealed class MasterpartSlot
{
    public string Name { get; set; } = "";
    public int FromHour { get; set; }
    public int ToHour { get; set; }

    public static List<MasterpartSlot> Defaults() => new()
    {
        new MasterpartSlot { Name = "Morning", FromHour = 6, ToHour = 9 },
        new MasterpartSlot { Name = "Night", FromHour = 19, ToHour = 7 },
    };

    /// <summary>The window on a given day. Hours before the day shift start belong to the next calendar morning.</summary>
    public (DateTime Start, DateTime End) WindowFor(DateOnly day, int dayShiftStartHour)
    {
        var start = day.ToDateTime(new TimeOnly(Math.Clamp(FromHour, 0, 23), 0));
        // A window wholly after midnight and before the day starts (e.g. 01:00-05:00) belongs to the night that began the evening before.
        var to = ToHour % 24;
        if (FromHour < dayShiftStartHour && to <= dayShiftStartHour && to > FromHour) start = start.AddDays(1);
        var hours = ((ToHour - FromHour) % 24 + 24) % 24;
        if (hours == 0) hours = 24;
        return (start, start.AddHours(hours));
    }

    public string WindowText => $"{FromHour:00}:00-{ToHour % 24:00}:00";
}
