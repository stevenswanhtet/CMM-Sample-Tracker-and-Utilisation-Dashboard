using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using CmmTracker.Core.Models;

namespace CmmTracker.App;

internal static class Brushes2
{
    public static Brush Get(string key) => (Brush)Application.Current.Resources[key];

    public static Brush ForStatus(DayStatus status, bool background) => status switch
    {
        DayStatus.Ok => Get(background ? "OkBackBrush" : "OkBrush"),
        DayStatus.Warning => Get(background ? "WarnBackBrush" : "WarnBrush"),
        DayStatus.Missing => Get(background ? "BadBackBrush" : "BadBrush"),
        DayStatus.InProgress => Get(background ? "InfoBackBrush" : "InfoBrush"),
        _ => background ? Brushes.Transparent : Get("MutedBrush"),
    };
}

public sealed class StatusToBrushConverter : IValueConverter
{
    public bool Background { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is DayStatus s ? Brushes2.ForStatus(s, Background) : Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>true = green (OK), false = red.</summary>
public sealed class BoolToBrushConverter : IValueConverter
{
    public bool Background { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Brushes2.ForStatus(value is true ? DayStatus.Ok : DayStatus.Missing, Background);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
