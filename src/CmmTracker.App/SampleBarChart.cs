using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using CmmTracker.Core.Models;

namespace CmmTracker.App;

/// <summary>
/// Grouped bar chart: one group per day (oldest on the left), one bar per daily-sample rule
/// (e.g. TMH and CLH) showing samples measured, with a dashed line at the required count.
/// </summary>
public sealed class SampleBarChart : Border
{
    // Categorical slots in fixed order (validated default palette: blue, orange, aqua, yellow…).
    private static readonly Color[] SeriesColors =
    {
        (Color)ColorConverter.ConvertFromString("#257de0"),
        (Color)ColorConverter.ConvertFromString("#f47230"),
        (Color)ColorConverter.ConvertFromString("#00b894"),
        (Color)ColorConverter.ConvertFromString("#f2a600"),
        (Color)ColorConverter.ConvertFromString("#ee7fac"),
        (Color)ColorConverter.ConvertFromString("#008a17"),
        (Color)ColorConverter.ConvertFromString("#6a4ce2"),
    };

    private static readonly Brush TextPrimary = Freeze(new SolidColorBrush(Color.FromRgb(0x19, 0x19, 0x19)));
    private static readonly Brush TextSecondary = Freeze(new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)));
    private static readonly Brush GridBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1)));
    private static readonly Brush AxisBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC4, 0xC9, 0xD0)));

    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
    private IReadOnlyList<DaySummary> _days = Array.Empty<DaySummary>();
    private IReadOnlyList<string> _rules = Array.Empty<string>();

    /// <summary>Raised when a bar is clicked, so the window can select that day.</summary>
    public event Action<DaySummary>? DayClicked;

    public SampleBarChart()
    {
        var panel = new DockPanel();
        DockPanel.SetDock(_legend, Dock.Top);
        panel.Children.Add(_legend);
        panel.Children.Add(_canvas);
        Child = panel;
        _canvas.SizeChanged += (_, _) => Draw();
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }

    public static Color ColorFor(int index) => SeriesColors[index % SeriesColors.Length];

    public void SetData(IReadOnlyList<DaySummary> daysNewestFirst, IReadOnlyList<string> rules)
    {
        _days = daysNewestFirst.Reverse().ToList();
        _rules = rules;
        BuildLegend();
        Draw();
    }

    private void BuildLegend()
    {
        _legend.Children.Clear();
        _legend.Children.Add(new TextBlock { Text = "Daily samples measured", FontWeight = FontWeights.SemiBold, Foreground = TextPrimary, Margin = new Thickness(0, 0, 16, 0) });
        for (var i = 0; i < _rules.Count; i++)
        {
            _legend.Children.Add(new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(ColorFor(i)), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            _legend.Children.Add(new TextBlock { Text = _rules[i], Foreground = TextPrimary, Margin = new Thickness(0, 0, 14, 0) });
        }
        _legend.Children.Add(new Line { X1 = 0, X2 = 16, Y1 = 0, Y2 = 0, Stroke = TextSecondary, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 2 }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        _legend.Children.Add(new TextBlock { Text = "Required", Foreground = TextSecondary });
    }

    private void Draw()
    {
        _canvas.Children.Clear();
        var width = _canvas.ActualWidth;
        var height = _canvas.ActualHeight;
        if (width < 50 || height < 40 || _days.Count == 0 || _rules.Count == 0)
        {
            if (_rules.Count == 0 && width > 0)
                Add(new TextBlock { Text = "No daily sample rules set up.", Foreground = TextSecondary }, 8, 8);
            return;
        }

        const double left = 28, bottom = 34, top = 6, right = 6;
        var plotW = width - left - right;
        var plotH = height - top - bottom;
        var required = _days.SelectMany(d => d.Rules).Select(r => r.Required).DefaultIfEmpty(0).Max();
        var maxValue = Math.Max(required, _days.SelectMany(d => d.Rules).Select(r => r.Measured).DefaultIfEmpty(0).Max());
        maxValue = Math.Max(1, maxValue);
        double Y(double v) => top + plotH - v / maxValue * plotH;

        // Recessive grid: a line every step, labels on the left.
        var step = maxValue <= 8 ? 2 : maxValue <= 20 ? 5 : 10;
        for (var v = 0; v <= maxValue; v += step)
        {
            Add(new Line { X1 = left, X2 = width - right, Y1 = Y(v), Y2 = Y(v), Stroke = v == 0 ? AxisBrush : GridBrush, StrokeThickness = 1 }, 0, 0);
            Add(new TextBlock { Text = v.ToString(), Foreground = TextSecondary, FontSize = 11, Width = left - 6, TextAlignment = TextAlignment.Right }, 0, Y(v) - 8);
        }

        var groupW = plotW / _days.Count;
        var gap = 2.0;
        var barW = Math.Clamp((groupW * 0.72 - gap * (_rules.Count - 1)) / _rules.Count, 2, 28);
        var groupInner = barW * _rules.Count + gap * (_rules.Count - 1);
        var labelEvery = Math.Max(1, (int)Math.Ceiling(46 / groupW));

        for (var d = 0; d < _days.Count; d++)
        {
            var day = _days[d];
            var gx = left + d * groupW;
            var x0 = gx + (groupW - groupInner) / 2;

            // Hit target covering the whole day column, with the tooltip for the day.
            var hit = new Rectangle { Width = groupW, Height = plotH + bottom, Fill = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = Tooltip(day) };
            hit.MouseEnter += (_, _) => hit.Fill = new SolidColorBrush(Color.FromArgb(0x14, 0x1F, 0x3A, 0x5F));
            hit.MouseLeave += (_, _) => hit.Fill = Brushes.Transparent;
            hit.MouseLeftButtonUp += (_, _) => DayClicked?.Invoke(day);
            Add(hit, gx, top);

            for (var i = 0; i < _rules.Count && i < day.Rules.Count; i++)
            {
                var r = day.Rules[i];
                var h = Math.Max(0, Y(0) - Y(r.Measured));
                var x = x0 + i * (barW + gap);
                if (h > 0)
                {
                    var bar = new Border
                    {
                        Width = barW,
                        Height = h,
                        Background = new SolidColorBrush(ColorFor(i)),
                        CornerRadius = new CornerRadius(Math.Min(4, barW / 2), Math.Min(4, barW / 2), 0, 0),
                        IsHitTestVisible = false,
                    };
                    Add(bar, x, Y(r.Measured));
                }
                // Selective label: only on bars short of the requirement, so gaps stand out.
                if (!r.Met && day.Status != DayStatus.InProgress && barW >= 10)
                    Add(new TextBlock { Text = r.Measured.ToString(), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = TextPrimary, Width = barW + 8, TextAlignment = TextAlignment.Center, IsHitTestVisible = false }, x - 4, Y(r.Measured) - 14);

                // Required line for this bar.
                Add(new Line { X1 = x - 1, X2 = x + barW + 1, Y1 = Y(r.Required), Y2 = Y(r.Required), Stroke = TextSecondary, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 2 }, IsHitTestVisible = false }, 0, 0);
            }

            // Status marker under each day so missing days are visible without hovering.
            var status = new Ellipse { Width = 6, Height = 6, Fill = Brushes2.ForStatus(day.Status, false), IsHitTestVisible = false };
            Add(status, gx + groupW / 2 - 3, Y(0) + 4);
            if (d % labelEvery == 0 || d == _days.Count - 1)
                Add(new TextBlock { Text = day.Day.ToString("dd/MM"), FontSize = 11, Foreground = TextSecondary, Width = 46, TextAlignment = TextAlignment.Center, IsHitTestVisible = false }, gx + groupW / 2 - 23, Y(0) + 13);
        }
    }

    private static string Tooltip(DaySummary day)
    {
        var lines = new List<string> { $"{day.Day:ddd dd/MM/yyyy}  ·  {day.StatusText}" };
        foreach (var r in day.Rules)
        {
            var missing = r.MissingMachines.Count > 0 ? $"  (missing {string.Join(", ", r.MissingMachines)})" : "";
            lines.Add($"{r.Rule}: {r.Measured} of {r.Required}{missing}  ·  fixture {r.FixtureText}");
        }
        if (day.MasterpartConfigured) lines.Add($"Masterpart: {day.MasterpartText}");
        return string.Join("\n", lines);
    }

    private void Add(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        _canvas.Children.Add(e);
    }
}
