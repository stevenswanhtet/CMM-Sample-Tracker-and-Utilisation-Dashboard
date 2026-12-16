using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CmmTracker.App;

/// <summary>One category on a bar chart (a day, an hour, a program), with one value per series.</summary>
public sealed class BarCategory
{
    public string Label { get; init; } = "";
    public double[] Values { get; init; } = Array.Empty<double>();
    public string Tooltip { get; init; } = "";
    public object? Tag { get; init; }

    /// <summary>Optional: which values get a direct label. Labels are kept sparing (shortfalls, extremes).</summary>
    public bool[]? ShowLabel { get; init; }

    /// <summary>Optional status dot under the category (e.g. day OK / missing).</summary>
    public Brush? Marker { get; init; }
}

/// <summary>
/// A small, dependency-free bar chart for WPF following the house chart rules: bars at most 24px thick with a
/// 4px rounded data end and square baseline, 2px gaps between touching bars, hairline solid gridlines, a dashed
/// 1.5px reference line that names its value, a legend for two or more series, selective direct labels,
/// a tooltip and click target on each category, and categorical colours in fixed order.
/// </summary>
public sealed class BarChart : Border
{
    private static readonly Color[] SeriesColors =
    {
        C("#257de0"), C("#f47230"), C("#00b894"), C("#f2a600"), C("#ee7fac"), C("#008a17"), C("#6a4ce2"),
    };

    private static readonly Brush TextPrimary = F(new SolidColorBrush(C("#191919")));
    private static readonly Brush TextSecondary = F(new SolidColorBrush(C("#666666")));
    private static readonly Brush GridBrush = F(new SolidColorBrush(C("#e7e7e7")));
    private static readonly Brush AxisBrush = F(new SolidColorBrush(C("#c2c2c2")));
    private static readonly Brush HoverBrush = F(new SolidColorBrush(Color.FromArgb(0x12, 0x1F, 0x3A, 0x5F)));

    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly StackPanel _header = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly WrapPanel _legend = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 15, FontFamily = new FontFamily("Bahnschrift, Segoe UI") };
    private readonly TextBlock _subtitle = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };

    private IReadOnlyList<string> _series = Array.Empty<string>();
    private IReadOnlyList<BarCategory> _categories = Array.Empty<BarCategory>();
    private double? _max;
    private (string Name, double Value)? _reference;
    private Func<double, string> _format = v => v.ToString("0.#");
    private string _empty = "No data in this range.";

    public bool Horizontal { get; set; }

    /// <summary>Row height for horizontal charts (the bar is capped at 24px inside it).</summary>
    public double RowHeight { get; set; } = 28;

    public event Action<object>? CategoryClicked;

    public BarChart()
    {
        _title.Foreground = TextPrimary;
        _subtitle.Foreground = TextSecondary;
        _header.Children.Add(_title);
        _header.Children.Add(_subtitle);
        _header.Children.Add(_legend);
        var panel = new DockPanel();
        DockPanel.SetDock(_header, Dock.Top);
        panel.Children.Add(_header);
        panel.Children.Add(_canvas);
        Child = panel;
        _canvas.SizeChanged += (_, _) => Draw();
    }

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Brush F(Brush b)
    {
        b.Freeze();
        return b;
    }

    public static Color SeriesColor(int index) => SeriesColors[index % SeriesColors.Length];

    public void SetData(string title, string? subtitle, IReadOnlyList<string> series, IReadOnlyList<BarCategory> categories,
        Func<double, string>? format = null, double? max = null, (string Name, double Value)? reference = null, string? emptyText = null)
    {
        _title.Text = title;
        _subtitle.Text = subtitle ?? "";
        _subtitle.Visibility = string.IsNullOrEmpty(subtitle) ? Visibility.Collapsed : Visibility.Visible;
        _series = series;
        _categories = categories;
        _format = format ?? (v => v.ToString("0.#"));
        _max = max;
        _reference = reference;
        _empty = emptyText ?? "No data in this range.";
        BuildLegend();
        if (Horizontal)
            _canvas.Height = Math.Max(40, categories.Count * RowHeight + 8);
        Draw();
    }

    private void BuildLegend()
    {
        _legend.Children.Clear();
        // A single series needs no legend: the title says what is plotted.
        if (_series.Count < 2 && _reference is null)
        {
            _legend.Visibility = Visibility.Collapsed;
            return;
        }
        _legend.Visibility = Visibility.Visible;
        _legend.Margin = new Thickness(0, 4, 0, 0);
        for (var i = 0; i < _series.Count && _series.Count >= 2; i++)
        {
            _legend.Children.Add(new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(SeriesColor(i)), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            _legend.Children.Add(new TextBlock { Text = _series[i], Foreground = TextPrimary, Margin = new Thickness(0, 0, 14, 0), FontSize = 12 });
        }
        if (_reference is { } r)
        {
            _legend.Children.Add(new Line { X1 = 0, X2 = 18, Stroke = TextSecondary, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 2.67 }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            _legend.Children.Add(new TextBlock { Text = $"{r.Name} {_format(r.Value)}", Foreground = TextSecondary, FontSize = 12 });
        }
    }

    private void Draw()
    {
        _canvas.Children.Clear();
        var w = _canvas.ActualWidth;
        var h = _canvas.ActualHeight;
        if (w < 60 || h < 30) return;
        if (_categories.Count == 0 || _series.Count == 0)
        {
            Add(new TextBlock { Text = _empty, Foreground = TextSecondary }, 4, 4);
            return;
        }
        if (Horizontal) DrawHorizontal(w); else DrawVertical(w, h);
    }

    private double MaxValue()
    {
        var m = _categories.SelectMany(c => c.Values).DefaultIfEmpty(0).Max();
        if (_reference is { } r) m = Math.Max(m, r.Value);
        if (_max is { } fixedMax) m = Math.Max(m, fixedMax);
        return m <= 0 ? 1 : m;
    }

    /// <summary>Counts get whole-number gridlines (0, 1, 2), never 0.5 steps that would show as repeated labels.</summary>
    private bool WholeNumbers() =>
        _categories.SelectMany(c => c.Values).All(v => Math.Abs(v - Math.Round(v)) < 1e-9)
        && (_reference is not { } r || Math.Abs(r.Value - Math.Round(r.Value)) < 1e-9);

    private double NiceStep(double max)
    {
        var step = RawNiceStep(max);
        return WholeNumbers() ? Math.Max(1, Math.Ceiling(step)) : step;
    }

    private static double RawNiceStep(double max)
    {
        var raw = max / 4;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var n = raw / mag;
        var step = n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10;
        return Math.Max(step * mag, 1e-9);
    }

    private void DrawVertical(double w, double h)
    {
        const double left = 40, bottom = 28, top = 14, right = 8;
        var plotW = w - left - right;
        var plotH = h - top - bottom;
        var step = NiceStep(MaxValue());
        var max = Math.Ceiling(MaxValue() / step) * step;
        double Y(double v) => top + plotH - Math.Clamp(v / max, 0, 1) * plotH;

        for (var v = 0.0; v <= max + 1e-9; v += step)
        {
            Add(new Line { X1 = left, X2 = w - right, Y1 = Y(v), Y2 = Y(v), Stroke = v == 0 ? AxisBrush : GridBrush, StrokeThickness = 1, SnapsToDevicePixels = true }, 0, 0);
            Add(new TextBlock { Text = _format(v), Foreground = TextSecondary, FontSize = 11, Width = left - 6, TextAlignment = TextAlignment.Right }, 0, Y(v) - 8);
        }

        var n = _categories.Count;
        var groupW = plotW / n;
        const double gap = 2;
        var barW = Math.Clamp((groupW * 0.7 - gap * (_series.Count - 1)) / _series.Count, 1.5, 24);
        var inner = barW * _series.Count + gap * (_series.Count - 1);
        var labelEvery = Math.Max(1, (int)Math.Ceiling(44 / groupW));

        for (var c = 0; c < n; c++)
        {
            var cat = _categories[c];
            var gx = left + c * groupW;
            var x0 = gx + (groupW - inner) / 2;
            AddHitTarget(cat, gx, top, groupW, plotH + bottom);

            for (var s = 0; s < _series.Count && s < cat.Values.Length; s++)
            {
                var v = cat.Values[s];
                var x = x0 + s * (barW + gap);
                var barH = Y(0) - Y(v);
                if (barH > 0.5) AddBar(x, Y(v), barW, barH, s, vertical: true);
                if (cat.ShowLabel is { } show && s < show.Length && show[s])
                    Add(new TextBlock { Text = _format(v), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = TextPrimary, Width = 40, TextAlignment = TextAlignment.Center, IsHitTestVisible = false }, x + barW / 2 - 20, Y(v) - 15);
            }

            if (cat.Marker is { } marker)
                Add(new Ellipse { Width = 6, Height = 6, Fill = marker, IsHitTestVisible = false }, gx + groupW / 2 - 3, Y(0) + 3);
            if (c % labelEvery == 0 || c == n - 1)
                Add(new TextBlock { Text = cat.Label, FontSize = 11, Foreground = TextSecondary, Width = 56, TextAlignment = TextAlignment.Center, IsHitTestVisible = false }, gx + groupW / 2 - 28, Y(0) + 11);
        }

        if (_reference is { } r)
        {
            // Over the bars, full width, named at its end.
            Add(new Line { X1 = left, X2 = w - right, Y1 = Y(r.Value), Y2 = Y(r.Value), Stroke = TextSecondary, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 2.67 }, IsHitTestVisible = false }, 0, 0);
            var label = new TextBlock { Text = $"{r.Name} {_format(r.Value)}", FontSize = 10.5, Foreground = TextSecondary, Background = Brushes.White, Padding = new Thickness(3, 0, 0, 0), IsHitTestVisible = false };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Add(label, w - right - label.DesiredSize.Width, Y(r.Value) - label.DesiredSize.Height - 1);
        }
    }

    private void DrawHorizontal(double w)
    {
        var labelW = Math.Min(w * 0.4, Math.Max(80, _categories.Max(c => c.Label.Length) * 7.0 + 8));
        const double valueW = 54;
        var plotW = Math.Max(20, w - labelW - valueW);
        var max = MaxValue();
        const double gap = 2;
        var barH = Math.Clamp((RowHeight * 0.75 - gap * (_series.Count - 1)) / _series.Count, 3, 24);

        Add(new Line { X1 = labelW, X2 = labelW, Y1 = 0, Y2 = _categories.Count * RowHeight, Stroke = AxisBrush, StrokeThickness = 1 }, 0, 0);
        for (var c = 0; c < _categories.Count; c++)
        {
            var cat = _categories[c];
            var y0 = c * RowHeight;
            AddHitTarget(cat, 0, y0, w, RowHeight);
            Add(new TextBlock { Text = cat.Label, Foreground = TextPrimary, FontSize = 12, Width = labelW - 8, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false }, 0, y0 + (RowHeight - 16) / 2);
            var inner = barH * _series.Count + gap * (_series.Count - 1);
            for (var s = 0; s < _series.Count && s < cat.Values.Length; s++)
            {
                var v = cat.Values[s];
                var len = Math.Clamp(v / max, 0, 1) * plotW;
                var y = y0 + (RowHeight - inner) / 2 + s * (barH + gap);
                if (len > 0.5) AddBar(labelW + 1, y, len, barH, s, vertical: false);
                if (cat.ShowLabel is null || (s < cat.ShowLabel.Length && cat.ShowLabel[s]))
                    Add(new TextBlock { Text = _format(v), FontSize = 11, Foreground = TextPrimary, IsHitTestVisible = false }, labelW + len + 6, y + barH / 2 - 8);
            }
        }
    }

    private void AddBar(double x, double y, double width, double height, int series, bool vertical)
    {
        // 4px rounded data end, square at the baseline.
        var r = Math.Min(4, Math.Min(width, height) / 2);
        var bar = new Border
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(SeriesColor(series)),
            CornerRadius = vertical ? new CornerRadius(r, r, 0, 0) : new CornerRadius(0, r, r, 0),
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        Add(bar, x, y);
    }

    private void AddHitTarget(BarCategory cat, double x, double y, double width, double height)
    {
        var hit = new Rectangle { Width = width, Height = height, Fill = Brushes.Transparent, ToolTip = string.IsNullOrEmpty(cat.Tooltip) ? null : cat.Tooltip };
        ToolTipService.SetInitialShowDelay(hit, 150);
        if (cat.Tag is not null)
        {
            hit.Cursor = Cursors.Hand;
            hit.MouseLeftButtonUp += (_, _) => CategoryClicked?.Invoke(cat.Tag);
        }
        hit.MouseEnter += (_, _) => hit.Fill = HoverBrush;
        hit.MouseLeave += (_, _) => hit.Fill = Brushes.Transparent;
        Add(hit, x, y);
    }

    private void Add(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        _canvas.Children.Add(e);
    }
}
