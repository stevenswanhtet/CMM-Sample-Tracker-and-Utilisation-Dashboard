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
    private UtilisationResult? _util;
    private readonly DispatcherTimer _timer = new();
    private bool _loading;
    private DateTime? _lastRefresh;

    public MainWindow() : this(null) { }

    /// <summary>Opens with the given settings (used by screenshot mode); null loads the saved settings.</summary>
    public MainWindow(AppSettings? settings)
    {
        InitializeComponent();
        _settings = settings ?? LoadSettings();
        SetRange(_settings.DefaultDays);
        _timer.Tick += async (_, _) => await RefreshAsync(silent: true);
        ApplyTimer();
        Loaded += async (_, _) => await RefreshAsync();
        SampleChart.CategoryClicked += tag => SelectDay(tag as DaySummary);
        MasterChart.CategoryClicked += tag =>
        {
            if (_result?.Days.FirstOrDefault(d => Equals(d.Day, tag)) is { } day) SelectDay(day);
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
            MessageBox.Show($"Settings could not be read, so defaults are used.\n\n{ex.Message}", "DT2 CMM Sample Tracker", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            var parts = await source.GetPartsAsync(fetchFrom, fetchTo, settings.TraceFieldsToFetch());
            var today = DateOnly.FromDateTime(DateTime.Today);
            var now = DateTime.Now;
            var result = await Task.Run(() => DailyAnalyzer.Analyze(parts, settings, from, to, today, now));
            var util = await Task.Run(() => UtilisationAnalyzer.Analyze(parts, settings, from, to, now));
            _result = result;
            _util = util;
            _lastRefresh = DateTime.Now;
            Render(result);
            RenderUtilisation(util);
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
        var masterConfigured = _settings.MasterpartPrograms.Count > 0;
        DayStrip.ItemsSource = r.Days.Reverse().ToList();

        RenderSampleChart(r);
        RenderMasterChart(r);
        BuildDaysGrid(r);
        DaysGrid.ItemsSource = r.Days;
        if (r.Days.Count > 0) DaysGrid.SelectedIndex = 0; else ShowDay(null);

        BuildSampleExtraColumns(r);
        RenderAlerts(r);
        ApplySampleFilter();


        MasterGrid.ItemsSource = r.Masterparts;
        MasterHelp.Text = masterConfigured
            ? $"Masterpart program: {string.Join(", ", _settings.MasterpartPrograms)}. Change it in Settings › Masterpart."
            : "No masterpart program picked yet. Open Settings › Masterpart, load the program list and tick the masterpart program.";
    }

    /// <summary>Screenshot mode: waits for the first load, then saves each tab as a PNG.</summary>
    public async Task CaptureScreenshotsAsync(string folder)
    {
        while (_result is null || _loading) await Task.Delay(200);
        // Yesterday is a finished day, so its card shows a complete picture (Days is newest first).
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (_result.Days.FirstOrDefault(d => d.Day < today) is { } yesterday) SelectDay(yesterday);
        var names = new[] { "1 Daily overview", "2 Samples", "3 Masterpart", "4 CMM utilisation" };
        for (var i = 0; i < Tabs.Items.Count && i < names.Length; i++)
        {
            Tabs.SelectedIndex = i;
            await Screenshots.SaveAsync(this, Path.Combine(folder, names[i] + ".png"));
        }
        Tabs.SelectedIndex = 0;
    }

    private void RenderAlerts(AnalysisResult r)
    {
        if (r.Alerts.Count == 0)
        {
            AlertBanner.Visibility = Visibility.Collapsed;
            return;
        }
        AlertBanner.Visibility = Visibility.Visible;
        AlertTitle.Text = r.Alerts.Count == 1
            ? $"1 machine and fixture not measured for {_settings.NotMeasuredAlertDays} days or more"
            : $"{r.Alerts.Count} machines and fixtures not measured for {_settings.NotMeasuredAlertDays} days or more";
        AlertText.Text = string.Join("     ", r.Alerts.Select(a => a.Text));
    }

    private async void Downtime_Click(object sender, RoutedEventArgs e)
    {
        if (DaysGrid.SelectedItem is not DaySummary day) return;
        var dialog = new DowntimeWindow(day.Day, _settings) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        _settings.Downtime = _settings.Downtime.Where(d => d.Date != day.Day).Concat(dialog.Entries)
            .OrderBy(d => d.Date).ToList();
        SaveViewSettings();
        var selected = day.Day;
        await RefreshAsync();
        if (_result?.Days.FirstOrDefault(d => d.Day == selected) is { } again) SelectDay(again);
    }

    private void SelectDay(DaySummary? day)
    {
        if (day is null) return;
        Tabs.SelectedIndex = 0;
        DaysGrid.SelectedItem = day;
        DaysGrid.ScrollIntoView(day);
    }

    private static string DayTooltip(DaySummary day)
    {
        var lines = new List<string> { $"{day.Day:ddd dd/MM/yyyy}  ·  {day.StatusText}" };
        foreach (var r in day.Rules)
        {
            var missing = r.MissingMachines.Count > 0 ? $"  (missing {string.Join(", ", r.MissingMachines)})" : "";
            lines.Add($"{r.Rule}: {r.Measured} of {r.Required}{missing}  ·  fixture {r.FixtureText}");
        }
        if (day.MasterpartConfigured) lines.Add($"Masterpart: {day.MasterpartText}");
        lines.Add("Click to see the day");
        return string.Join("\n", lines);
    }

    private void RenderSampleChart(AnalysisResult r)
    {
        var days = r.Days.Reverse().ToList();
        var required = days.SelectMany(d => d.Rules).Select(x => x.Required).DefaultIfEmpty(0).Max();
        var cats = days.Select(d => new BarCategory
        {
            Label = d.Day.ToString("dd/MM"),
            Values = d.Rules.Select(x => (double)x.Measured).ToArray(),
            // Label only the shortfalls on finished days, so gaps stand out.
            ShowLabel = d.Rules.Select(x => !x.Met && d.Status != DayStatus.InProgress).ToArray(),
            Tooltip = DayTooltip(d),
            Tag = d,
            Marker = Brushes2.ForStatus(d.Status, false),
        }).ToList();
        SampleChart.SetData("Daily samples measured", "One sample per machine counts. Numbers mark days short of the requirement; the dot under each day is its status.",
            r.RuleNames, cats, v => v.ToString("0"), reference: required > 0 ? ("Required", required) : null, emptyText: "No daily sample rules set up.");
    }

    private void RenderMasterChart(AnalysisResult r)
    {
        if (_settings.MasterpartPrograms.Count == 0)
        {
            MasterChart.SetData("Masterpart runs per day", null, Array.Empty<string>(), Array.Empty<BarCategory>(), emptyText: "Pick the masterpart program in Settings › Masterpart.");
            return;
        }
        var slots = _settings.MasterpartSlots.Where(s => !string.IsNullOrWhiteSpace(s.Name)).ToList();
        var required = Math.Max(1, slots.Count);
        var cats = r.Days.Reverse().Select(d =>
        {
            var m = d.Masterparts.FirstOrDefault();
            var missed = m?.MissedSlots.Any() == true || (m is { Slots.Count: 0, Ran: false } && d.Status != DayStatus.InProgress);
            return new BarCategory
            {
                Label = d.Day.ToString("dd/MM"),
                Values = new[] { (double)(m?.Runs ?? 0) },
                ShowLabel = new[] { missed },
                Marker = d.MasterpartRan ? Brushes2.Get("OkBrush") : missed ? Brushes2.Get("BadBrush") : Brushes2.Get("InfoBrush"),
                Tooltip = $"{d.Day:ddd dd/MM/yyyy}\nMasterpart: {d.MasterpartText}" + (m is null ? "" : "\n" + m.SlotsText.Replace("  ·  ", "\n")),
                Tag = d.Day,
            };
        }).ToList();
        var slotText = slots.Count == 0 ? "at least once a day" : string.Join(" and ", slots.Select(s => $"{s.Name.ToLowerInvariant()} ({s.WindowText})"));
        MasterChart.SetData($"Masterpart runs per day: {_settings.MasterpartPrograms[0]}",
            $"Needs one run {slotText}. A number marks a day with a missed run; the dot under each day is green when every run was done.",
            new[] { "Runs" }, cats, v => v.ToString("0"), reference: ("Required", required));
    }

    private void RenderUtilisation(UtilisationResult u)
    {
        string Pct(double v) => v.ToString("0%");
        var dayH = _settings.DayShiftStartHour;
        var nightH = _settings.NightShiftStartHour;
        UtilDayLabel.Text = $"Day shift ({dayH:00}:00 to {nightH:00}:00)";
        UtilNightLabel.Text = $"Night shift ({nightH:00}:00 to {dayH:00}:00)";
        UtilAll.Text = Pct(u.Utilisation);
        UtilAllSub.Text = $"{u.BusyHours:0.0} h busy of {u.AvailableHours:0} h";
        UtilDay.Text = Pct(u.DayUtilisation);
        UtilDaySub.Text = $"{u.Days.Sum(d => d.DayBusyHours):0.0} h busy, {u.Days.Sum(d => d.DayParts)} parts";
        UtilNight.Text = Pct(u.NightUtilisation);
        UtilNightSub.Text = $"{u.Days.Sum(d => d.NightBusyHours):0.0} h busy, {u.Days.Sum(d => d.NightParts)} parts";
        var idle = u.Days.Sum(d => d.IdleHours);
        UtilIdle.Text = $"{idle:0} h";
        UtilIdleSub.Text = u.Days.Count == 0 ? "" : $"{idle / u.Days.Count:0.0} h a day on average";

        var days = u.Days.Reverse().ToList();
        var cats = days.Select(d => new BarCategory
        {
            Label = d.Day.ToString("dd/MM"),
            Values = new[] { d.DayUtilisation, d.NightUtilisation },
            ShowLabel = new[] { false, false },
            Tooltip = $"{d.Day:ddd dd/MM/yyyy}{(d.InProgress ? " (so far)" : "")}\nWhole day {Pct(d.Utilisation)}  ·  {d.BusyHours:0.0} h busy, {d.Parts} parts\nDay shift {Pct(d.DayUtilisation)}  ·  {d.DayParts} parts\nNight shift {Pct(d.NightUtilisation)}  ·  {d.NightParts} parts",
        }).ToList();
        UtilDayChart.SetData("CMM utilisation per day by shift", $"Each day runs {dayH:00}:00 to {dayH:00}:00 the next morning; night shift belongs to the day it started.",
            new[] { "Day shift", "Night shift" }, cats, Pct, max: 1, reference: u.Days.Count > 0 ? ("Whole-day average", u.Utilisation) : null);

        var hourCats = u.Hours
            .OrderBy(h => (h.Hour - dayH + 24) % 24)
            .Select(h => new BarCategory
            {
                Label = $"{h.Hour:00}",
                Values = new[] { h.Utilisation },
                Tooltip = $"{h.Hour:00}:00 to {(h.Hour + 1) % 24:00}:00\nBusy {Pct(h.Utilisation)} of the time\n{h.PartsPerDay:0.0} parts a day on average\n{(DailyAnalyzer.ShiftOf(new DateTime(2000, 1, 1, h.Hour, 0, 0), dayH, nightH) == DailyAnalyzer.Shift.Day ? "Day shift" : "Night shift")}",
            }).ToList();
        UtilHourChart.SetData("Busy time by hour of day", "Average over the selected days, starting at the day shift. Shows when the CMM sits idle.",
            new[] { "Busy" }, hourCats, Pct, max: 1);

        UtilGrid.ItemsSource = u.Days;
        var custom = _settings.CycleTimes.Count(c => c.Minutes > 0);
        UtilNote.Text = $"Estimated: QC-Calc records when each part's results were saved, so each part is counted as {_settings.DefaultCycleMinutes:0.#} min measuring plus {_settings.LoadUnloadMinutes:0.#} min load/unload on the CMM before that time"
            + (custom > 0 ? $" ({custom} program(s) have their own time)" : "")
            + ", never overlapping the part before. Set cycle times in Settings › Programs & CMM. Only the programs shown (Settings › Programs & CMM) are counted.";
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
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Date", Binding = new Binding(nameof(DaySummary.DateText)) });
        DaysGrid.Columns.Add(new DataGridTemplateColumn { Header = "Fixture", CellTemplate = FixturePill() });
        for (var i = 0; i < r.RuleNames.Count; i++)
        {
            var style = FlagStyle($"Rules[{i}].Met", false, "BadBackBrush", "BadBrush");
            style.Setters.Add(new Setter(ToolTipProperty, new Binding($"Rules[{i}].CompactTooltip")));
            DaysGrid.Columns.Add(new DataGridTextColumn
            {
                Header = r.RuleNames[i],
                Binding = new Binding($"Rules[{i}].CompactText"),
                CellStyle = style,
                MinWidth = 70,
            });
        }
        DaysGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Masterpart",
            Binding = new Binding(nameof(DaySummary.MasterpartText)),
            CellStyle = MasterpartStyle(),
        });
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Other parts", Binding = new Binding(nameof(DaySummary.OtherParts)) });

        var statusStyle = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));
        statusStyle.Setters.Add(new Setter(ForegroundProperty, new Binding(nameof(DaySummary.Status)) { Converter = (IValueConverter)FindResource("StatusFore") }));
        statusStyle.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        statusStyle.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(DaySummary.Issues))));
        DaysGrid.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new Binding(nameof(DaySummary.StatusText)), CellStyle = statusStyle, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
    }

    /// <summary>A small neutral tag showing the day's fixture, e.g. "F1".</summary>
    private static DataTemplate FixturePill()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xE8, 0xEC, 0xF2)));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(7, 1, 7, 1));
        border.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        border.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(DaySummary.Fixture)));
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x33, 0x3D, 0x4A)));
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };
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

    private void DaysGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowDay(DaysGrid.SelectedItem as DaySummary);

    private void ShowDay(DaySummary? day)
    {
        if (day is null)
        {
            DetailTitle.Text = "Select a day";
            DetailIssues.Text = "";
            RuleCards.ItemsSource = null;
            OtherProgramsList.ItemsSource = null;
            MasterCards.ItemsSource = null;
            return;
        }
        DetailTitle.Text = $"{day.Day:dddd dd MMMM yyyy}  ·  {day.StatusText}";
        DetailTitle.Foreground = Brushes2.ForStatus(day.Status, false);
        DetailIssues.Text = day.Issues;
        RuleCards.ItemsSource = day.Rules;
        var noParts = _result?.RulesWithNoParts ?? Array.Empty<string>();
        RuleWarning.Visibility = noParts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RuleWarningText.Text = noParts.Count == 0 ? "" :
            $"No parts found for {string.Join(" and ", noParts)} in this date range. Open Settings › Daily samples and press Pick… on that rule to choose its last-op program.";
        OtherProgramsList.ItemsSource = day.OtherPrograms;
        NoOtherProgramsText.Visibility = day.OtherPrograms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var due = _settings.FixtureSchedule.ExpectedFor(day.Day);
        FixtureDueText.Text = due is null ? "Fixture schedule is off" : $"Fixture due on {day.Day:dd/MM}: {due}";
        SwitchFixtureButton.Visibility = _settings.FixtureSchedule.Enabled ? Visibility.Visible : Visibility.Collapsed;
        var downs = _settings.Downtime.Where(d => d.Date == day.Day).ToList();
        DowntimeText.Text = downs.Count == 0 ? "" : "Recorded as down: " + string.Join("; ", downs.Select(d =>
        {
            var rule = _settings.SampleRules.FirstOrDefault(r => string.Equals(r.Name, d.Rule, StringComparison.OrdinalIgnoreCase))?.DisplayTitle ?? "all programs";
            var what = string.IsNullOrWhiteSpace(d.Machine) ? "all machines" : $"{d.Machine} {d.Fixture}".Trim();
            return $"{what} ({rule}{(string.IsNullOrWhiteSpace(d.Reason) ? "" : ", " + d.Reason)})";
        }));
        MasterCards.ItemsSource = day.Masterparts;
        NoMasterText.Visibility = day.MasterpartConfigured ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void SwitchFixture_Click(object sender, RoutedEventArgs e)
    {
        if (DaysGrid.SelectedItem is not DaySummary day) return;
        var schedule = _settings.FixtureSchedule;
        var current = schedule.ExpectedFor(day.Day);
        if (current is null) return;
        var next = schedule.Next(current);
        var answer = MessageBox.Show(this,
            $"The schedule says {current} on {day.Day:ddd dd/MM/yyyy}.\n\nUse {next} from this day instead? It will keep alternating daily after that. You can undo it in Settings › Daily samples.",
            "Change fixture", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        schedule.SetFrom(day.Day, next);
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Settings could not be saved: " + ex.Message, "Change fixture", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        var selected = day.Day;
        await RefreshAsync();
        if (_result?.Days.FirstOrDefault(d => d.Day == selected) is { } again) SelectDay(again);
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
        var picked = _settings.SamplesTabPrograms.Where(p => !string.IsNullOrWhiteSpace(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IEnumerable<SampleRow> rows = _result.Samples.Concat(_result.WrongFixtureSamples);
        if (picked.Count > 0) rows = rows.Concat(_result.OtherPartRows).Where(s => picked.Contains(s.Program));
        rows = SampleSort?.SelectedIndex switch
        {
            1 => rows.OrderByDescending(s => s.MeasureDate ?? DateTime.MinValue),
            2 => rows.OrderBy(s => s.MeasureDate ?? DateTime.MaxValue),
            _ => rows.OrderByDescending(s => s.ProductionDay).ThenBy(s => s.OtherProgram ? 1 : 0).ThenBy(s => s.Rule).ThenBy(s => s.Program).ThenBy(s => s.Machine, NaturalComparer.Instance).ThenBy(s => s.MeasureDate),
        };
        var text = SampleSearch.Text?.Trim();
        if (!string.IsNullOrEmpty(text))
            rows = rows.Where(s => s.SearchText.Contains(text, StringComparison.OrdinalIgnoreCase)
                                   || s.ProductionDay.ToString("dd/MM/yyyy").Contains(text, StringComparison.OrdinalIgnoreCase));
        var list = rows.ToList();
        SamplesGrid.ItemsSource = list;
        SampleCount.Text = $"{list.Count} part(s)" + (picked.Count > 0 ? $" from {picked.Count} program(s)" : " from the daily-sample programs");
    }

    private async void SamplePrograms_Click(object sender, RoutedEventArgs e)
    {
        if (_result is null) return;
        var rulePrograms = _result.Samples.Concat(_result.WrongFixtureSamples).Select(s => s.Program);
        var current = _settings.SamplesTabPrograms.Count > 0 ? _settings.SamplesTabPrograms : rulePrograms.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var picker = new PickListWindow("Programs on the Samples tab",
            "Tick the programs whose parts you want listed. Untick everything to go back to the daily-sample programs only.",
            _result.Programs, current) { Owner = this };
        if (picker.ShowDialog() != true) return;
        _settings.SamplesTabPrograms = picker.Selected;
        SaveViewSettings();
        ApplySampleFilter();
        await Task.CompletedTask;
    }

    private async void SampleColumns_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> fields;
        try
        {
            fields = await CreateSource().GetTraceFieldNamesAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not read the trace fields: " + ex.Message, "Columns", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var picker = new PickListWindow("Trace field columns",
            "Tick the trace fields to show as columns on the Samples tab. They are also added to exports and CSV files.",
            fields, _settings.TraceFields.ExtraClean) { Owner = this };
        if (picker.ShowDialog() != true) return;
        _settings.TraceFields.Extra = picker.Selected;
        SaveViewSettings();
        await RefreshAsync();
    }

    /// <summary>Saves choices made on the dashboard itself (not behind the settings password).</summary>
    private void SaveViewSettings()
    {
        try
        {
            if (!Screenshots.IsRunning) _settings.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Settings could not be saved: " + ex.Message, "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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
        var utilPath = Path.Combine(dir, stem + " - CMM utilisation.csv");
        if (_util is not null) File.WriteAllText(utilPath, CsvExporter.Utilisation(_util), utf8Bom);
        StatusText.Text = $"Exported 4 files to {dir}";
        MessageBox.Show(this, $"Saved:\n{Path.GetFileName(dialog.FileName)}\n{Path.GetFileName(samplesPath)}\n{Path.GetFileName(programsPath)}\n{Path.GetFileName(utilPath)}",
            "Export", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void WeeklyReport_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.DemoMode && !_settings.Connection.IsConfigured)
        {
            MessageBox.Show(this, "Set up the SQL server in Settings first.", "Weekly report", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new WeeklyReportWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var monday = dialog.WeekStart;
        var week = System.Globalization.ISOWeek.GetWeekOfYear(monday.ToDateTime(TimeOnly.MinValue));
        var save = new SaveFileDialog
        {
            Title = "Save weekly report",
            Filter = "Excel workbook (*.xlsx)|*.xlsx",
            FileName = $"DT2 CMM Samples Tracker Week {week} (WC {monday:dd-MM-yyyy}).xlsx",
        };
        if (save.ShowDialog(this) != true) return;

        BusyOverlay.Visibility = Visibility.Visible;
        StatusText.Text = $"Creating the week {week} report…";
        try
        {
            var settings = _settings;
            var sunday = monday.AddDays(6);
            var pad = Math.Max(0, settings.FetchPaddingDays);
            var parts = await CreateSource().GetPartsAsync(monday.AddDays(-pad).ToDateTime(TimeOnly.MinValue), sunday.AddDays(pad + 1).ToDateTime(TimeOnly.MinValue), settings.TraceFieldsToFetch());
            var now = DateTime.Now;
            var today = DateOnly.FromDateTime(now);
            var path = save.FileName;
            await Task.Run(() =>
            {
                var analysis = DailyAnalyzer.Analyze(parts, settings, monday, sunday, today, now);
                var util = UtilisationAnalyzer.Analyze(parts, settings, monday, sunday, now);
                var report = CmmTracker.Core.Reports.WeeklyReport.Build(analysis, util, settings, monday, now);
                CmmTracker.Core.Reports.WeeklyReportExcel.Save(report, path);
            });
            StatusText.Text = $"Weekly report saved: {path}";
            if (dialog.OpenWhenDone)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = "Weekly report failed: " + ex.Message;
            MessageBox.Show(this, ex.Message, "Weekly report", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BusyOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var unlock = new PasswordWindow("Settings", "Enter the settings password.", false,
            pw => SettingsLock.Verify(pw, _settings.SettingsPasswordHash) ? null : "Wrong password.") { Owner = this };
        if (unlock.ShowDialog() != true) return;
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
