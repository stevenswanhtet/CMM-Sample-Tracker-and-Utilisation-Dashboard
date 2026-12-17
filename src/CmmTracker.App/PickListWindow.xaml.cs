using System.Windows;

namespace CmmTracker.App;

/// <summary>A searchable tick list for picking programs or trace fields loaded from the database.</summary>
public partial class PickListWindow : Window
{
    private readonly List<ProgramChoice> _items;
    private readonly bool _single;

    public PickListWindow(string title, string help, IEnumerable<string> available, IEnumerable<string> selected, bool single = false)
    {
        InitializeComponent();
        Title = title;
        Help.Text = help;
        _single = single;
        var picked = selected.Where(s => !string.IsNullOrWhiteSpace(s)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = available.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _items = names.Select(n => new ProgramChoice(n, picked.Contains(n), false, "")).ToList();
        // Keep picked names that are not in the database so they are not dropped without notice.
        foreach (var missing in picked.Where(p => !names.Contains(p, StringComparer.OrdinalIgnoreCase)))
            _items.Add(new ProgramChoice(missing, true, false, "(not found in database)"));
        _items = _items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        ApplyFilter();
    }

    public List<string> Selected => _items.Where(i => i.IsSelected).Select(i => i.Name).ToList();

    private void Filter_Changed(object sender, RoutedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (List is null) return;
        IEnumerable<ProgramChoice> list = _items;
        var text = Search?.Text?.Trim();
        if (!string.IsNullOrEmpty(text)) list = list.Where(i => i.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
        if (TickedOnly?.IsChecked == true) list = list.Where(i => i.IsSelected);
        List.ItemsSource = list.ToList();
        UpdateSummary();
    }

    private void Tick_Changed(object sender, RoutedEventArgs e)
    {
        if (_single && sender is FrameworkElement { DataContext: ProgramChoice ticked } && ticked.IsSelected)
            foreach (var other in _items.Where(i => i != ticked && i.IsSelected)) other.IsSelected = false;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var sel = Selected;
        Summary.Text = sel.Count == 0 ? "Nothing ticked" : $"{sel.Count} ticked";
        Summary.ToolTip = sel.Count == 0 ? null : string.Join("\n", sel);
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
