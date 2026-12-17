using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using CmmTracker.Core.Data;
using CmmTracker.Core.Settings;

namespace CmmTracker.App;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<SampleRule> _rules;
    private List<ProgramChoice> _programs = new();
    private readonly ObservableCollection<string> _extraFields;
    private readonly ObservableCollection<string> _shownPrograms;
    private readonly ObservableCollection<ProgramCycleTime> _cycleTimes;
    private readonly ObservableCollection<FixtureChangeRow> _fixtureChanges;
    private readonly ObservableCollection<MasterpartSlot> _slots;
    private IReadOnlyList<string>? _dbPrograms;
    private IReadOnlyList<string>? _dbFields;

    public AppSettings Result => _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        DemoMode.IsChecked = settings.DemoMode;
        Server.Text = settings.Connection.Server;
        Database.Text = settings.Connection.Database;
        UserName.Text = settings.Connection.UserName;
        Password.Password = settings.Connection.Password;
        Encrypt.IsChecked = settings.Connection.Encrypt;
        TrustCert.IsChecked = settings.Connection.TrustServerCertificate;

        FieldDate.Text = settings.TraceFields.ProductionDate;
        FieldMachine.Text = settings.TraceFields.Machine;
        FieldFixture.Text = settings.TraceFields.Fixture;
        FixturePattern.Text = settings.TraceFields.FixturePattern;
        Combined.IsChecked = settings.TraceFields.MachineAndFixtureCombined;
        FixturePattern.TextChanged += (_, _) => UpdateSplitPreview();
        Combined_Changed(this, new RoutedEventArgs());
        FieldSerial.Text = settings.TraceFields.Serial;
        DateFormat.Text = settings.ProductionDateFormat;
        _extraFields = new ObservableCollection<string>(settings.TraceFields.ExtraClean);
        ExtraFieldList.ItemsSource = _extraFields;

        var fx = settings.FixtureSchedule;
        FixtureEnabled.IsChecked = fx.Enabled;
        FixtureAlternate.IsChecked = fx.AlternateDaily;
        FixtureNames.Text = string.Join(", ", fx.Fixtures);
        _fixtureChanges = new ObservableCollection<FixtureChangeRow>(fx.ChangePoints.Select(c => new FixtureChangeRow { Date = c.Date.ToDateTime(TimeOnly.MinValue), Fixture = c.Fixture }));
        FixtureGrid.ItemsSource = _fixtureChanges;
        FixtureEnabled.Checked += (_, _) => UpdateFixturePreview();
        FixtureEnabled.Unchecked += (_, _) => UpdateFixturePreview();
        FixtureAlternate.Checked += (_, _) => UpdateFixturePreview();
        FixtureAlternate.Unchecked += (_, _) => UpdateFixturePreview();
        FixtureNames.TextChanged += (_, _) => UpdateFixturePreview();
        UpdateFixturePreview();

        _slots = new ObservableCollection<MasterpartSlot>(settings.MasterpartSlots);
        SlotGrid.ItemsSource = _slots;

        _rules = new ObservableCollection<SampleRule>(settings.SampleRules);
        RulesGrid.ItemsSource = _rules;

        _programs = settings.MasterpartPrograms.Take(1).Select(p => new ProgramChoice(p, true, false, "")).ToList();
        ApplyProgramFilter();

        DefaultDays.Text = settings.DefaultDays.ToString();
        AlertDays.Text = settings.NotMeasuredAlertDays.ToString();
        AutoRefresh.Text = settings.AutoRefreshMinutes.ToString();
        NightHour.Text = settings.NightShiftStartHour.ToString();
        DayHour.Text = settings.DayShiftStartHour.ToString();
        DefaultCycle.Text = settings.DefaultCycleMinutes.ToString("0.##");
        LoadUnload.Text = settings.LoadUnloadMinutes.ToString("0.##");
        ShownPattern.Text = settings.ShownProgramPattern;
        _shownPrograms = new ObservableCollection<string>(settings.ShownPrograms);
        ShownProgramList.ItemsSource = _shownPrograms;
        _cycleTimes = new ObservableCollection<ProgramCycleTime>(settings.CycleTimes);
        CycleGrid.ItemsSource = _cycleTimes;
        PaddingDays.Text = settings.FetchPaddingDays.ToString();
        FallBack.IsChecked = settings.FallBackToMeasureDate;
        SettingsPath.Text = "Settings file: " + AppSettings.ResolvePath();
    }

    /// <summary>Copies what is on screen into the settings object.</summary>
    /// <summary>Screenshot mode: saves each settings tab as a PNG.</summary>
    public async Task CaptureScreenshotsAsync(string folder)
    {
        for (var i = 0; i < SettingsTabs.Items.Count; i++)
        {
            SettingsTabs.SelectedIndex = i;
            var header = (SettingsTabs.Items[i] as System.Windows.Controls.TabItem)?.Header?.ToString()?.Trim() ?? $"{i + 1}";
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) header = header.Replace(c, '-');
            await Screenshots.SaveAsync(this, System.IO.Path.Combine(folder, $"6 Settings {i + 1} {header}.png"));
        }
    }


    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PasswordWindow("Change settings password", "New settings password (at least 6 characters).", true,
            pw => pw.Length < 6 ? "Use at least 6 characters." : null) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        _settings.SettingsPasswordHash = SettingsLock.Hash(dialog.Password);
        PasswordNote.Text = "New password set. Press Save to keep it.";
    }
    private void Collect()
    {
        RulesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        _settings.DemoMode = DemoMode.IsChecked == true;
        _settings.Connection.Server = Server.Text.Trim();
        _settings.Connection.Database = Database.Text.Trim();
        _settings.Connection.UserName = UserName.Text.Trim();
        _settings.Connection.Password = Password.Password;
        _settings.Connection.Encrypt = Encrypt.IsChecked == true;
        _settings.Connection.TrustServerCertificate = TrustCert.IsChecked == true;

        _settings.TraceFields.ProductionDate = FieldDate.Text.Trim();
        _settings.TraceFields.Machine = FieldMachine.Text.Trim();
        _settings.TraceFields.Fixture = FieldFixture.Text.Trim();
        _settings.TraceFields.MachineAndFixtureCombined = Combined.IsChecked == true;
        _settings.TraceFields.FixturePattern = string.IsNullOrWhiteSpace(FixturePattern.Text) ? @"F\d+" : FixturePattern.Text.Trim();
        _settings.TraceFields.Serial = FieldSerial.Text.Trim();
        _settings.ProductionDateFormat = DateFormat.Text.Trim();
        _settings.TraceFields.Extra = _extraFields.ToList();

        _settings.SampleRules = _rules.Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToList();
        FixtureGrid.CommitEdit(DataGridEditingUnit.Row, true);
        SlotGrid.CommitEdit(DataGridEditingUnit.Row, true);
        _settings.MasterpartSlots = _slots.Where(sl => !string.IsNullOrWhiteSpace(sl.Name))
            .Select(sl => new MasterpartSlot { Name = sl.Name.Trim(), FromHour = Math.Clamp(sl.FromHour, 0, 23), ToHour = Math.Clamp(sl.ToHour, 0, 24) % 24 }).ToList();
        _settings.FixtureSchedule = ReadFixtureSchedule();
        _settings.MasterpartPrograms = _programs.Where(p => p.IsSelected).Select(p => p.Name).Take(1).ToList();

        _settings.DefaultDays = ParseInt(DefaultDays.Text, _settings.DefaultDays, 1, 366);
        _settings.NotMeasuredAlertDays = ParseInt(AlertDays.Text, _settings.NotMeasuredAlertDays, 0, 60);
        _settings.AutoRefreshMinutes = ParseInt(AutoRefresh.Text, _settings.AutoRefreshMinutes, 0, 1440);
        _settings.NightShiftStartHour = ParseInt(NightHour.Text, _settings.NightShiftStartHour, 0, 23);
        _settings.DayShiftStartHour = ParseInt(DayHour.Text, _settings.DayShiftStartHour, 0, 23);
        if (double.TryParse(DefaultCycle.Text.Trim(), out var cycle) && cycle > 0) _settings.DefaultCycleMinutes = Math.Min(cycle, 1440);
        if (double.TryParse(LoadUnload.Text.Trim(), out var load) && load >= 0) _settings.LoadUnloadMinutes = Math.Min(load, 240);
        CycleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        _settings.ShownPrograms = _shownPrograms.ToList();
        _settings.ShownProgramPattern = ShownPattern.Text.Trim();
        _settings.CycleTimes = _cycleTimes.Where(c => !string.IsNullOrWhiteSpace(c.Program) && c.Minutes > 0).ToList();
        _settings.FetchPaddingDays = ParseInt(PaddingDays.Text, _settings.FetchPaddingDays, 0, 60);
        _settings.FallBackToMeasureDate = FallBack.IsChecked == true;
    }

    private FixtureSchedule ReadFixtureSchedule() => new()
    {
        Enabled = FixtureEnabled.IsChecked == true,
        AlternateDaily = FixtureAlternate.IsChecked == true,
        Fixtures = FixtureNames.Text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => f.ToUpperInvariant()).Distinct().ToList(),
        ChangePoints = _fixtureChanges.Where(c => c.Date is not null && !string.IsNullOrWhiteSpace(c.Fixture))
            .GroupBy(c => c.Date!.Value.Date).Select(g => g.Last())
            .Select(c => new FixtureChangePoint { Date = DateOnly.FromDateTime(c.Date!.Value), Fixture = c.Fixture.Trim().ToUpperInvariant() })
            .OrderBy(c => c.Date).ToList(),
    };

    private void UpdateFixturePreview()
    {
        if (FixturePreview is null || _fixtureChanges is null) return;
        var schedule = ReadFixtureSchedule();
        var today = DateOnly.FromDateTime(DateTime.Today);
        FixturePreview.Text = !schedule.Enabled
            ? "Off: samples on any fixture count, and mixed fixtures are flagged."
            : schedule.ExpectedFor(today) is { } t
                ? $"Today ({today:dd/MM}): {t}   ·   Tomorrow: {schedule.ExpectedFor(today.AddDays(1))}   ·   Yesterday: {schedule.ExpectedFor(today.AddDays(-1))}"
                : "Add a row saying which fixture is due on a date.";
    }

    private void AddFixtureChange_Click(object sender, RoutedEventArgs e)
    {
        var schedule = ReadFixtureSchedule();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var due = schedule.ExpectedFor(today) ?? schedule.Fixtures.FirstOrDefault() ?? "F1";
        var row = new FixtureChangeRow { Date = DateTime.Today, Fixture = due };
        _fixtureChanges.Add(row);
        FixtureGrid.SelectedItem = row;
        UpdateFixturePreview();
    }

    private void RemoveFixtureChange_Click(object sender, RoutedEventArgs e)
    {
        if (FixtureGrid.SelectedItem is FixtureChangeRow row) _fixtureChanges.Remove(row);
        UpdateFixturePreview();
    }

    private void FixtureGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e) =>
        Dispatcher.BeginInvoke(UpdateFixturePreview);

    private void FixtureDate_Changed(object? sender, SelectionChangedEventArgs e) => UpdateFixturePreview();

    private void Combined_Changed(object sender, RoutedEventArgs e)
    {
        if (FieldFixture is null || CombinedPanel is null) return;
        var combined = Combined.IsChecked == true;
        FieldFixture.IsEnabled = !combined;
        CombinedPanel.Visibility = combined ? Visibility.Visible : Visibility.Collapsed;
        UpdateSplitPreview();
    }

    private void UpdateSplitPreview()
    {
        if (SplitPreview is null) return;
        var (machine, fixture) = TraceFieldSettings.SplitMachineFixture("30.1 F1", FixturePattern.Text);
        SplitPreview.Text = fixture.Length > 0 ? $"\"30.1 F1\" reads as machine {machine}, fixture {fixture}" : "Pattern does not find F1 in \"30.1 F1\"";
    }

    private static int ParseInt(string text, int fallback, int min, int max) =>
        int.TryParse(text.Trim(), out var v) ? Math.Clamp(v, min, max) : fallback;

    private IPartDataSource Source()
    {
        Collect();
        return _settings.DemoMode ? new DemoPartDataSource() : new SqlPartDataSource(_settings.Connection);
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        Collect();
        if (_settings.DemoMode)
        {
            TestResult.Text = "Demo data is on, so no connection is needed. Untick it to test the SQL server.";
            return;
        }
        if (!_settings.Connection.IsConfigured)
        {
            TestResult.Text = "Fill in server, database and SQL login first.";
            return;
        }
        TestResult.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
        TestResult.Text = "Connecting…";
        try
        {
            TestResult.Text = await new SqlPartDataSource(_settings.Connection).TestConnectionAsync();
            TestResult.Foreground = (System.Windows.Media.Brush)FindResource("OkBrush");
        }
        catch (Exception ex)
        {
            TestResult.Text = "Failed: " + ex.Message;
            TestResult.Foreground = (System.Windows.Media.Brush)FindResource("BadBrush");
        }
    }

    private async void LoadFields_Click(object sender, RoutedEventArgs e)
    {
        FieldsStatus.Text = "Loading…";
        try
        {
            var names = await Source().GetTraceFieldNamesAsync();
            _dbFields = names;
            foreach (var box in new[] { FieldDate, FieldMachine, FieldFixture, FieldSerial, ExtraFieldInput })
            {
                var text = box.Text;
                box.ItemsSource = names;
                box.Text = text;
            }
            FieldsStatus.Text = $"{names.Count} trace field names loaded. Open a box to pick one.";
        }
        catch (Exception ex)
        {
            FieldsStatus.Text = "Failed: " + ex.Message;
        }
    }

    private async void LoadPrograms_Click(object sender, RoutedEventArgs e)
    {
        ProgramsStatus.Text = "Loading…";
        try
        {
            IEnumerable<CmmTracker.Core.Models.ProgramInfo> programs = await Source().GetProgramsAsync();
            _dbPrograms = programs.Select(p => p.Name).ToList();
            // Only list the department's programs (name pattern / list) when any match.
            if (_settings.HasProgramFilter && programs.Any(p => _settings.IsDepartmentProgram(p.Name)))
                programs = programs.Where(p => _settings.IsDepartmentProgram(p.Name)).ToList();
            var ticked = _programs.Where(p => p.IsSelected).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _programs = programs
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ProgramChoice(g.Key, ticked.Contains(g.Key), g.All(p => p.Archived), g.All(p => p.Archived) ? "(archived)" : ""))
                .ToList();
            // Keep ticked programs that are no longer in the database so they are not lost silently.
            foreach (var missing in ticked.Where(t => !_programs.Any(p => string.Equals(p.Name, t, StringComparison.OrdinalIgnoreCase))))
                _programs.Add(new ProgramChoice(missing, true, false, "(not found in database)"));
            _programs = _programs.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
            ApplyProgramFilter();
        }
        catch (Exception ex)
        {
            ProgramsStatus.Text = "Failed: " + ex.Message;
        }
    }

    private void ProgramSearch_TextChanged(object sender, RoutedEventArgs e) => ApplyProgramFilter();

    private void ProgramTick_Changed(object sender, RoutedEventArgs e)
    {
        // Only one masterpart program: ticking one unticks the rest.
        if (sender is FrameworkElement { DataContext: ProgramChoice ticked } && ticked.IsSelected)
            foreach (var other in _programs.Where(p => p != ticked && p.IsSelected)) other.IsSelected = false;
        UpdateProgramStatus();
    }

    private async Task<IReadOnlyList<string>?> GetDbProgramsAsync()
    {
        if (_dbPrograms is not null) return _dbPrograms;
        try
        {
            var programs = await Source().GetProgramsAsync();
            _dbPrograms = programs.Where(p => !p.Archived).Select(p => p.Name).ToList();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not load programs from the database:\n" + ex.Message, "Programs", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        return _dbPrograms;
    }

    private async Task<IReadOnlyList<string>?> GetDbFieldsAsync()
    {
        if (_dbFields is not null) return _dbFields;
        try
        {
            _dbFields = await Source().GetTraceFieldNamesAsync();
            var text = ExtraFieldInput.Text;
            ExtraFieldInput.ItemsSource = _dbFields;
            ExtraFieldInput.Text = text;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not load trace fields from the database:\n" + ex.Message, "Trace fields", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        return _dbFields;
    }

    private async void PickRulePrograms_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SampleRule rule }) return;
        RulesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var programs = await GetDepartmentProgramsAsync();
        if (programs is null) return;
        var picker = new PickListWindow($"Programs for {rule.Name}",
            $"Tick the last-op program(s) whose parts count as {rule.Name} daily samples.", programs, rule.Programs) { Owner = this };
        if (picker.ShowDialog() != true) return;
        rule.Programs = picker.Selected;
        RulesGrid.Items.Refresh();
    }

    private async void PickExtraFields_Click(object sender, RoutedEventArgs e)
    {
        var fields = await GetDbFieldsAsync();
        if (fields is null) return;
        var picker = new PickListWindow("Extra trace fields",
            "Tick the trace fields to show as extra columns on the Samples tab and in the export.", fields, _extraFields) { Owner = this };
        if (picker.ShowDialog() != true) return;
        _extraFields.Clear();
        foreach (var f in picker.Selected) _extraFields.Add(f);
    }

    private async void PickShownPrograms_Click(object sender, RoutedEventArgs e)
    {
        var programs = await GetDbProgramsAsync();
        if (programs is null) return;
        var picker = new PickListWindow("Programs to show",
            "Tick any programs to show that the name pattern does not already pick up.", programs, _shownPrograms) { Owner = this };
        if (picker.ShowDialog() != true) return;
        _shownPrograms.Clear();
        foreach (var p in picker.Selected) _shownPrograms.Add(p);
    }

    /// <summary>Programs from the database that belong to the department (pattern or list), or all when none match.</summary>
    private async Task<IReadOnlyList<string>?> GetDepartmentProgramsAsync()
    {
        var all = await GetDbProgramsAsync();
        if (all is null) return null;
        Collect();
        if (!_settings.HasProgramFilter) return all;
        var mine = all.Where(_settings.IsDepartmentProgram).ToList();
        return mine.Count > 0 ? mine : all;
    }

    private async void CheckPattern_Click(object sender, RoutedEventArgs e)
    {
        var all = await GetDbProgramsAsync();
        if (all is null) return;
        Collect();
        if (string.IsNullOrWhiteSpace(_settings.ShownProgramPattern))
        {
            PatternResult.Text = "No pattern: only the programs in the list below (or every program, if the list is empty) are shown.";
            return;
        }
        var matches = all.Where(p => CmmTracker.Core.Analysis.ProgramMatcher.Matches(p, _settings.ShownProgramPattern)).ToList();
        PatternResult.Text = matches.Count == 0
            ? $"No programs match {_settings.ShownProgramPattern}."
            : $"{matches.Count} program(s) match, e.g. {string.Join(", ", matches.Take(5))}{(matches.Count > 5 ? " …" : "")}";
    }

    private void ClearShownPrograms_Click(object sender, RoutedEventArgs e) => _shownPrograms.Clear();

    private async void AddCyclePrograms_Click(object sender, RoutedEventArgs e)
    {
        CycleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var programs = await GetDepartmentProgramsAsync();
        if (programs is null) return;
        var picker = new PickListWindow("Programs with their own cycle time",
            "Tick the programs to set a cycle time for. Then type the minutes per part in the table.", programs,
            _cycleTimes.Select(c => c.Program)) { Owner = this };
        if (picker.ShowDialog() != true) return;
        var keep = _cycleTimes.Where(c => picker.Selected.Contains(c.Program, StringComparer.OrdinalIgnoreCase)).ToList();
        _cycleTimes.Clear();
        foreach (var c in keep) _cycleTimes.Add(c);
        double.TryParse(DefaultCycle.Text.Trim(), out var def);
        foreach (var p in picker.Selected.Where(p => !keep.Any(k => string.Equals(k.Program, p, StringComparison.OrdinalIgnoreCase))))
            _cycleTimes.Add(new ProgramCycleTime { Program = p, Minutes = def > 0 ? def : 15 });
    }

    private void RemoveCycle_Click(object sender, RoutedEventArgs e)
    {
        if (CycleGrid.SelectedItem is ProgramCycleTime c) _cycleTimes.Remove(c);
    }

    private void AddExtraField_Click(object sender, RoutedEventArgs e)
    {
        var name = ExtraFieldInput.Text?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (!_extraFields.Contains(name, StringComparer.OrdinalIgnoreCase)) _extraFields.Add(name);
        ExtraFieldInput.Text = "";
    }

    private void RemoveExtraField_Click(object sender, RoutedEventArgs e)
    {
        foreach (var f in ExtraFieldList.SelectedItems.Cast<string>().ToList()) _extraFields.Remove(f);
    }

    private void ApplyProgramFilter()
    {
        if (ProgramList is null) return;
        IEnumerable<ProgramChoice> list = _programs;
        var text = ProgramSearch?.Text?.Trim();
        if (!string.IsNullOrEmpty(text)) list = list.Where(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
        if (ShowArchived?.IsChecked != true) list = list.Where(p => !p.Archived || p.IsSelected);
        if (ShowTickedOnly?.IsChecked == true) list = list.Where(p => p.IsSelected);
        ProgramList.ItemsSource = list.ToList();
        UpdateProgramStatus();
    }

    private void UpdateProgramStatus()
    {
        var ticked = _programs.Where(p => p.IsSelected).Select(p => p.Name).ToList();
        ProgramsStatus.Text = ticked.Count == 0
            ? "No masterpart program ticked."
            : $"Masterpart program: {ticked[0]}";
    }

    private void AddSlot_Click(object sender, RoutedEventArgs e)
    {
        var slot = new MasterpartSlot { Name = "Run", FromHour = 12, ToHour = 14 };
        _slots.Add(slot);
        SlotGrid.SelectedItem = slot;
    }

    private void RemoveSlot_Click(object sender, RoutedEventArgs e)
    {
        if (SlotGrid.SelectedItem is MasterpartSlot slot) _slots.Remove(slot);
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        var rule = new SampleRule { Name = "New", RequiredPerDay = 6 };
        _rules.Add(rule);
        RulesGrid.SelectedItem = rule;
        RulesGrid.ScrollIntoView(rule);
    }

    private void RemoveRule_Click(object sender, RoutedEventArgs e)
    {
        if (RulesGrid.SelectedItem is SampleRule rule) _rules.Remove(rule);
    }

    private void ResetRules_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Replace the rules with the default TMH and CLH rules?", "Reset rules", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _rules.Clear();
        foreach (var r in SampleRule.Defaults()) _rules.Add(r);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Collect();
        if (!_settings.DemoMode && !_settings.Connection.IsConfigured)
        {
            MessageBox.Show(this, "Fill in the SQL server, database and login, or tick demo data.", "Settings", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }
}

public sealed class ProgramChoice : INotifyPropertyChanged
{
    private bool _isSelected;

    public ProgramChoice(string name, bool isSelected, bool archived, string note)
    {
        Name = name;
        _isSelected = isSelected;
        Archived = archived;
        Note = note;
    }

    public string Name { get; }
    public bool Archived { get; }
    public string Note { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class FixtureChangeRow
{
    public DateTime? Date { get; set; }
    public string Fixture { get; set; } = "F1";

}
