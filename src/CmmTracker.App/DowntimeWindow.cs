using System.Windows;
using System.Windows.Controls;
using CmmTracker.Core.Settings;

namespace CmmTracker.App;

/// <summary>Records machines, fixtures or whole lines that were down on one day.</summary>
public sealed class DowntimeWindow : Window
{
    private const string All = "All";
    private const string Both = "Both";
    private readonly DateOnly _day;
    private readonly AppSettings _settings;
    private readonly List<DowntimeEntry> _entries;
    private readonly ListBox _list = new() { Height = 130, Margin = new Thickness(0, 4, 0, 6) };
    private readonly ComboBox _rule = new() { MinWidth = 150, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _machine = new() { MinWidth = 90, IsEditable = true, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _fixture = new() { MinWidth = 70, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _reason = new() { MinWidth = 160, Padding = new Thickness(4, 3, 4, 3) };

    /// <summary>The day's entries after editing; the other days' entries are untouched.</summary>
    public List<DowntimeEntry> Entries => _entries;

    public DowntimeWindow(DateOnly day, AppSettings settings)
    {
        _day = day;
        _settings = settings;
        _entries = settings.Downtime.Where(d => d.Date == day)
            .Select(d => new DowntimeEntry { Date = d.Date, Rule = d.Rule, Machine = d.Machine, Fixture = d.Fixture, Reason = d.Reason }).ToList();

        Title = $"Machines down on {day:ddd dd/MM/yyyy}";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "A machine or fixture recorded as down is not required that day. It shows as down in the app and NA in the weekly report, " +
                   "and its days down don't count towards the not-measured warning.",
        });
        panel.Children.Add(new TextBlock { Text = "Recorded for this day", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) });
        panel.Children.Add(_list);
        var remove = new Button { Content = "Remove selected", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
        remove.Click += (_, _) =>
        {
            if (_list.SelectedItem is ListBoxItem { Tag: DowntimeEntry e }) _entries.Remove(e);
            RefreshList();
        };
        panel.Children.Add(remove);

        panel.Children.Add(new TextBlock { Text = "Add", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        var labels = new Grid();
        foreach (var w in new[] { 158, 98, 78, 170 }) labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        var names = new[] { "Program", "Machine", "Fixture", "Reason (optional)" };
        for (var i = 0; i < names.Length; i++)
        {
            var t = new TextBlock { Text = names[i], Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("MutedBrush"), FontSize = 12 };
            Grid.SetColumn(t, i);
            labels.Children.Add(t);
        }
        panel.Children.Add(labels);

        var rules = settings.SampleRules.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Name)).ToList();
        _rule.Items.Add(All);
        foreach (var r in rules) _rule.Items.Add(r.DisplayTitle);
        _rule.SelectedIndex = 0;
        _rule.SelectionChanged += (_, _) => FillMachines(rules);
        FillMachines(rules);
        _fixture.Items.Add(Both);
        foreach (var f in settings.FixtureSchedule.Fixtures.Where(f => !string.IsNullOrWhiteSpace(f))) _fixture.Items.Add(f.Trim().ToUpperInvariant());
        var due = settings.FixtureSchedule.ExpectedFor(day);
        _fixture.SelectedItem = due is not null && _fixture.Items.Contains(due) ? due : Both;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_rule);
        row.Children.Add(_machine);
        row.Children.Add(_fixture);
        row.Children.Add(_reason);
        var add = new Button { Content = "Add", Margin = new Thickness(8, 0, 0, 0) };
        add.Click += (_, _) => Add(rules);
        row.Children.Add(add);
        panel.Children.Add(row);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "Save", IsDefault = true, MinWidth = 80, Style = (Style)Application.Current.FindResource("PrimaryButton") };
        save.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(save);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 });
        panel.Children.Add(buttons);
        Content = panel;
        RefreshList();
    }

    private void FillMachines(List<SampleRule> rules)
    {
        var text = _machine.Text;
        _machine.Items.Clear();
        _machine.Items.Add(All);
        var rule = _rule.SelectedIndex > 0 ? rules[_rule.SelectedIndex - 1] : null;
        var machines = (rule is null ? rules.SelectMany(r => r.MachineList) : rule.MachineList)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m, Core.Analysis.NaturalComparer.Instance);
        foreach (var m in machines) _machine.Items.Add(m);
        _machine.Text = string.IsNullOrWhiteSpace(text) ? All : text;
    }

    private void Add(List<SampleRule> rules)
    {
        var machine = (_machine.Text ?? "").Trim();
        var entry = new DowntimeEntry
        {
            Date = _day,
            Rule = _rule.SelectedIndex > 0 ? rules[_rule.SelectedIndex - 1].Name : "",
            Machine = machine == All ? "" : machine,
            Fixture = _fixture.SelectedItem as string is { } f && f != Both ? f : "",
            Reason = _reason.Text.Trim(),
        };
        _entries.Add(entry);
        _reason.Clear();
        RefreshList();
    }

    private void RefreshList()
    {
        _list.Items.Clear();
        foreach (var e in _entries) _list.Items.Add(new ListBoxItem { Content = Describe(e), Tag = e });
        if (_entries.Count == 0) _list.Items.Add(new ListBoxItem { Content = "Nothing recorded", IsEnabled = false });
    }

    private string Describe(DowntimeEntry e)
    {
        var rule = _settings.SampleRules.FirstOrDefault(r => string.Equals(r.Name, e.Rule, StringComparison.OrdinalIgnoreCase));
        var program = rule?.DisplayTitle ?? "All programs";
        var what = string.IsNullOrWhiteSpace(e.Machine) ? "all machines" : e.Machine;
        var fixture = string.IsNullOrWhiteSpace(e.Fixture) ? "both fixtures" : e.Fixture;
        var reason = string.IsNullOrWhiteSpace(e.Reason) ? "" : $"  ({e.Reason})";
        return $"{program}: {what}, {fixture}{reason}";
    }
}
