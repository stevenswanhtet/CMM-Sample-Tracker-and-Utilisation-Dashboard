using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using CmmTracker.Core.Analysis;
using CmmTracker.Core.Data;
using CmmTracker.Core.Export;
using CmmTracker.Core.Models;
using CmmTracker.Core.Settings;
using Microsoft.Win32;

namespace CmmTracker.App;

public partial class MainWindow : Window
{
    private AppSettings _settings;
    private AnalysisResult? _result;
    private readonly DispatcherTimer _timer = new();
    private bool _loading;
    private DateTime? _lastRefresh;

    public MainWindow()
    {
        InitializeComponent();
        _settings = LoadSettings();
        SetRange(_settings.DefaultDays);
        _timer.Tick += async (_, _) => await RefreshAsync(silent: true);
        ApplyTimer();
        Loaded += async (_, _) => await RefreshAsync();
        SampleChart.DayClicked += day =>
        {
            DaysGrid.SelectedItem = day;
            DaysGrid.ScrollIntoView(day);
        };
    }

    private static AppSettings LoadSettings()
    {
        try
        {
            return AppSettings.Load();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Settings could not be read, so defaults are used.\n\n{ex.Message}", "CMM Sample Tracker", MessageBoxButton.OK, MessageBoxImage.Warning);
            return AppSettings.CreateFirstRun();
        }
    }

    private void SetRange(int days)
    {
        days = Math.Max(1, days);
        ToPicker.SelectedDate = DateTime.Today;
        FromPicker.SelectedDate = DateTime.Today.AddDays(-(days - 1));
    }

    private void ApplyTimer()
    {
        _timer.Stop();
        if (_settings.AutoRefreshMinutes > 0)
        {
            _timer.Interval = TimeSpan.FromMinutes(_settings.AutoRefreshMinutes);
            _timer.Start();
        }
        UpdateRefreshInfo();
    }

    private void UpdateRefreshInfo()
    {
        var auto = _settings.AutoRefreshMinutes > 0 ? $"Auto refresh every {_settings.AutoRefreshMinutes} min" : "Auto refresh off";
        RefreshInfo.Text = _lastRefresh is { } t ? $"Last refreshed {t:HH:mm:ss}  ·  {auto}" : auto;
    }

    private IPartDataSource CreateSource() =>
        _settings.DemoMode ? new DemoPartDataSource() : new SqlPartDataSource(_settings.Connection);

    private async Task RefreshAsync(bool silent = false)
    {
        if (_loading) return;
        if (!_settings.DemoMode && !_settings.Connection.IsConfigured)
        {
            SourceText.Text = "Not connected";
            StatusText.Text = "Set up the SQL server in Settings, or turn on demo data.";
            return;
        }

        var from = DateOnly.FromDateTime(FromPicker.SelectedDate ?? DateTime.Today.AddDays(-13));
        var to = DateOnly.FromDateTime(ToPicker.SelectedDate ?? DateTime.Today);
        if (to < from) (from, to) = (to, from);

        _loading = true;
        RefreshButton.IsEnabled = false;
        if (!silent) BusyOverlay.Visibility = Visibility.Visible;
        StatusText.Text = "Loading…";
        try
        {
            var source = CreateSource();
            SourceText.Text = (_settings.DemoMode ? "DEMO DATA, not from QC-Calc" : $"QC-Calc: {source.Description}");
            var pad = Math.Max(0, _settings.FetchPaddingDays);
            var settings = _settings;
            var fetchFrom = from.AddDays(-pad).ToDateTime(TimeOnly.MinValue);
            var fetchTo = to.AddDays(pad + 1).ToDateTime(TimeOnly.MinValue);
            var parts = await source.GetPartsAsync(fetchFrom, fetchTo, settings.TraceFields.All());
            var today = DateOnly.FromDateTime(DateTime.Today);
            var result = await Task.Run(() => DailyAnalyzer.Analyze(parts, settings, from, to, today));
            _result = result;
            _lastRefresh = DateTime.Now;
            Render(result);
            var noDate = result.PartsWithoutProductionDate > 0 ? $"  ·  {result.PartsWithoutProductionDate} parts had no readable {settings.TraceFields.ProductionDate} and were skipped" : "";
            StatusText.Text = $"{parts.Count:N0} parts read, {result.Samples.Count:N0} daily samples, {result.Programs.Count} programs{noDate}";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Refresh failed: " + ex.Message;
            if (!silent)
                MessageBox.Show(this, ex.Message, "Could not load data", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _loading = false;
            RefreshButton.IsEnabled = true;
            BusyOverlay.Visibility = Visibility.Collapsed;
            UpdateRefreshInfo();
        }
    }

    private void Render(AnalysisResult r)
    {
        // Headline numbers.
        KpiDays.Text = r.DaysFinished == 0 ? "-" : $"{r.DaysComplete} / {r.DaysFinished}";
        KpiDays.Foreground = r.DaysComplete == r.DaysFinished ? Brushes2.Get("OkBrush") : Brushes2.Get("BadBrush");
        KpiSamples.Text = r.SamplesRequired == 0 ? "-" : $"{r.SamplesMeasured} / {r.SamplesRequired}";
        KpiSamplesSub.Text = r.SamplesRequired == 0 ? "finished days only" : $"{100.0 * r.SamplesMeasured / r.SamplesRequired:0.#}% of required, finished days";
        KpiSamples.Foreground = r.SamplesMeasured >= r.SamplesRequired ? Brushes2.Get("OkBrush") : Brushes2.Get("BadBrush");
        var masterConfigured = _settings.MasterpartPrograms.Count > 0;
        KpiMaster.Text = masterConfigured ? $"{r.MasterpartDays} / {r.Days.Count}" : "Not set";
        KpiMaster.Foreground = !masterConfigured ? Brushes2.Get("MutedBrush") : r.MasterpartDays == r.Days.Count ? Brushes2.Get("OkBrush") : Brushes2.Get("BadBrush");
        KpiMasterSub.Text = masterConfigured ? "days the masterpart was run" : "pick the program in Settings";
        KpiFixture.Text = r.FixtureMixDays.ToString();
        KpiFixture.Foreground = r.FixtureMixDays == 0 ? Brushes2.Get("OkBrush") : Brushes2.Get("WarnBrush");
        var night = r.Samples.Count(s => s.NightShift);
        KpiNight.Text = night.ToString();
        KpiNightSub.Text = r.Samples.Count == 0 ? "measured past midnight or late" : $"{100.0 * night / r.Samples.Count:0}% of samples";

        DayStrip.ItemsSource = r.Days.Reverse().ToList();

        SampleChart.SetData(r.Days, r.RuleNames);
        BuildDaysGrid(r);
        DaysGrid.ItemsSource = r.Days;
        if (r.Days.Count > 0) DaysGrid.SelectedIndex = 0; else ShowDay(null);

        BuildSampleExtraColumns(r);
        SampleRuleFilter.SelectionChanged -= SampleFilter_Changed;
        SampleRuleFilter.ItemsSource = new[] { "All" }.Concat(r.RuleNames).ToList();
        SampleRuleFilter.SelectedIndex = 0;
        SampleRuleFilter.SelectionChanged += SampleFilter_Changed;
        ApplySampleFilter();

        ProgramsGrid.ItemsSource = BuildProgramTable(r).DefaultView;

        MasterGrid.ItemsSource = r.Masterparts;
        MasterHelp.Text = masterConfigured
            ? $"Masterpart program: {string.Join(", ", _settings.MasterpartPrograms)}. Change it in Settings › Masterpart."
            : "No masterpart program picked yet. Open Settings › Masterpart, load the program list and tick the masterpart program.";
    }

    private readonly List<DataGridColumn> _extraSampleColumns = new();

    private void BuildSampleExtraColumns(AnalysisResult r)
    {
        foreach (var c in _extraSampleColumns) SamplesGrid.Columns.Remove(c);
        _extraSampleColumns.Clear();
        var notesIndex = SamplesGrid.Columns.Count - 1; // keep Notes last
        for (var i = 0; i < r.ExtraFields.Count; i++)
        {
            var col = new DataGridTextColumn { Header = r.ExtraFields[i], Binding = new Binding($"ExtraValues[{i}]") };
            SamplesGrid.Columns.Insert(notesIndex + i, col);
            _extraSampleColumns.Add(col);
        }
    }

    private void BuildDaysGrid(AnalysisResult r)
    {
        DaysGrid.Columns.Clear();
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Date", Binding = new Binding(nameof(DaySummary.Day)) { StringFormat = "dd/MM/yyyy" } });
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Day", Binding = new Binding(nameof(DaySummary.DayName)) });
        for (var i = 0; i < r.RuleNames.Count; i++)
        {
            DaysGrid.Columns.Add(new DataGridTextColumn
            {
                Header = $"{r.RuleNames[i]} samples",
                Binding = new Binding($"Rules[{i}].CountText"),
                CellStyle = FlagStyle($"Rules[{i}].Met", false, "BadBackBrush", "BadBrush"),
            });
            DaysGrid.Columns.Add(new DataGridTextColumn
            {
                Header = $"{r.RuleNames[i]} fixture",
                Binding = new Binding($"Rules[{i}].FixtureText"),
                CellStyle = FlagStyle($"Rules[{i}].FixtureMixed", true, "WarnBackBrush", "WarnBrush"),
            });
        }
        DaysGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Masterpart",
            Binding = new Binding(nameof(DaySummary.MasterpartText)),
            CellStyle = MasterpartStyle(),
        });
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Programs run", Binding = new Binding(nameof(DaySummary.ProgramsRun)) });
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Parts", Binding = new Binding(nameof(DaySummary.PartsMeasured)) });
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Night", Binding = new Binding(nameof(DaySummary.NightShiftSamples)) });

        var statusStyle = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));
        statusStyle.Setters.Add(new Setter(BackgroundProperty, new Binding(nameof(DaySummary.Status)) { Converter = (IValueConverter)FindResource("StatusBack") }));
        statusStyle.Setters.Add(new Setter(ForegroundProperty, new Binding(nameof(DaySummary.Status)) { Converter = (IValueConverter)FindResource("StatusFore") }));
        statusStyle.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new Binding(nameof(DaySummary.StatusText)), CellStyle = statusStyle });
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Issues", Binding = new Binding(nameof(DaySummary.Issues)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
    }

    private Style FlagStyle(string path, bool flagValue, string backKey, string foreKey)
    {
        var style = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));
        var trigger = new DataTrigger { Binding = new Binding(path), Value = flagValue };
        trigger.Setters.Add(new Setter(BackgroundProperty, Brushes2.Get(backKey)));
        trigger.Setters.Add(new Setter(ForegroundProperty, Brushes2.Get(foreKey)));
        trigger.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        style.Triggers.Add(trigger);
        return style;
    }

    private Style MasterpartStyle()
    {
        var style = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));
        var multi = new MultiDataTrigger();
        multi.Conditions.Add(new Condition(new Binding(nameof(DaySummary.MasterpartConfigured)), true));
        multi.Conditions.Add(new Condition(new Binding(nameof(DaySummary.MasterpartRan)), false));
        multi.Setters.Add(new Setter(BackgroundProperty, Brushes2.Get("BadBackBrush")));
        multi.Setters.Add(new Setter(ForegroundProperty, Brushes2.Get("BadBrush")));
        multi.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        style.Triggers.Add(multi);
        return style;
    }

    private static DataTable BuildProgramTable(AnalysisResult r)
    {
        var table = new DataTable();
        table.Columns.Add("Program", typeof(string));
        table.Columns.Add("Type", typeof(string));
        var days = Enumerable.Range(0, r.To.DayNumber - r.From.DayNumber + 1).Select(i => r.From.AddDays(i))
            .Where(d => d <= DateOnly.FromDateTime(DateTime.Today)).Reverse().ToList();
        foreach (var d in days) table.Columns.Add(d.ToString("ddd dd MMM"), typeof(int));
        table.Columns.Add("Total", typeof(int));

        var lookup = r.ProgramCounts.ToDictionary(p => (p.Program, p.Day), p => p.Parts);
        foreach (var program in r.Programs)
        {
            var first = r.ProgramCounts.First(p => p.Program == program);
            var row = table.NewRow();
            row[0] = program;
            row[1] = first.IsMasterpart ? "Masterpart" : first.SampleRule is { } rule ? $"{rule} sample" : "";
            var total = 0;
            for (var i = 0; i < days.Count; i++)
            {
                if (lookup.TryGetValue((program, days[i]), out var n))
                {
                    row[i + 2] = n;
                    total += n;
                }
            }
            row["Total"] = total;
            table.Rows.Add(row);
        }
        return table;
    }

    private void ProgramsGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        // Column names hold spaces, so bind by indexer rather than letting WPF parse the name as a path.
        if (e.Column is DataGridBoundColumn bound)
            bound.Binding = new Binding($"[{e.PropertyName}]");
        if (e.PropertyType == typeof(int) && e.Column is DataGridTextColumn col)
        {
            var style = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));
            style.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
            col.CellStyle = style;
            col.MinWidth = 54;
        }
        if (e.PropertyName == "Program") e.Column.MinWidth = 200;
    }

    private void DaysGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowDay(DaysGrid.SelectedItem as DaySummary);

    private void ShowDay(DaySummary? day)
    {
        if (day is null)
        {
            DetailTitle.Text = "Select a day";
            DetailIssues.Text = "";
            RuleCards.ItemsSource = null;
            MasterCards.ItemsSource = null;
            return;
        }
        DetailTitle.Text = $"{day.Day:dddd dd MMMM yyyy}  ·  {day.StatusText}";
        DetailTitle.Foreground = Brushes2.ForStatus(day.Status, false);
        DetailIssues.Text = day.Issues;
        RuleCards.ItemsSource = day.Rules;
        MasterCards.ItemsSource = day.Masterparts;
        NoMasterText.Visibility = day.MasterpartConfigured ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DayTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DaySummary day })
        {
            Tabs.SelectedIndex = 0;
            DaysGrid.SelectedItem = day;
            DaysGrid.ScrollIntoView(day);
        }
    }

    private void SampleFilter_Changed(object sender, RoutedEventArgs e) => ApplySampleFilter();

    private void ApplySampleFilter()
    {
        if (_result is null || SamplesGrid is null) return;
        IEnumerable<SampleRow> rows = _result.Samples.OrderByDescending(s => s.ProductionDay).ThenBy(s => s.Rule).ThenBy(s => s.Machine, NaturalComparer.Instance);
        if (SampleRuleFilter.SelectedItem is string rule && rule != "All") rows = rows.Where(s => s.Rule == rule);
        var text = SampleSearch.Text?.Trim();
        if (!string.IsNullOrEmpty(text))
            rows = rows.Where(s => s.Machine.Contains(text, StringComparison.OrdinalIgnoreCase) || s.Serial.Contains(text, StringComparison.OrdinalIgnoreCase));
        if (SampleNightOnly.IsChecked == true) rows = rows.Where(s => s.NightShift);
        if (SampleIssuesOnly.IsChecked == true) rows = rows.Where(s => s.Duplicate || !s.ExpectedMachine);
        var list = rows.ToList();
        SamplesGrid.ItemsSource = list;
        SampleCount.Text = $"{list.Count} sample(s)";
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void QuickRange_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var days))
        {
            SetRange(days);
            await RefreshAsync();
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_result is null)
        {
            MessageBox.Show(this, "Load some data first.", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new SaveFileDialog
        {
            Title = "Export to CSV (opens in Excel)",
            Filter = "CSV file (*.csv)|*.csv",
            FileName = $"CMM daily summary {_result.From:yyyy-MM-dd} to {_result.To:yyyy-MM-dd}.csv",
        };
        if (dialog.ShowDialog(this) != true) return;

        var dir = Path.GetDirectoryName(dialog.FileName)!;
        var stem = Path.GetFileNameWithoutExtension(dialog.FileName);
        var samplesPath = Path.Combine(dir, stem + " - samples.csv");
        var programsPath = Path.Combine(dir, stem + " - programs run.csv");
        var utf8Bom = new System.Text.UTF8Encoding(true);
        File.WriteAllText(dialog.FileName, CsvExporter.DailySummary(_result), utf8Bom);
        File.WriteAllText(samplesPath, CsvExporter.Samples(_result), utf8Bom);
        File.WriteAllText(programsPath, CsvExporter.ProgramsRun(_result), utf8Bom);
        StatusText.Text = $"Exported 3 files to {dir}";
        MessageBox.Show(this, $"Saved:\n{Path.GetFileName(dialog.FileName)}\n{Path.GetFileName(samplesPath)}\n{Path.GetFileName(programsPath)}",
            "Export", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_settings.Clone()) { Owner = this };
        if (window.ShowDialog() != true) return;
        _settings = window.Result;
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Settings could not be saved: " + ex.Message, "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        ApplyTimer();
        await RefreshAsync();
    }
}
