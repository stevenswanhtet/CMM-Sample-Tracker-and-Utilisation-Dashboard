using System.Globalization;
using System.Windows;
using CmmTracker.Core.Reports;

namespace CmmTracker.App;

public partial class WeeklyReportWindow : Window
{
    public WeeklyReportWindow()
    {
        InitializeComponent();
        WeekPicker.SelectedDate = WeeklyReport.MondayOf(DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
    }

    public DateOnly WeekStart => WeeklyReport.MondayOf(DateOnly.FromDateTime(WeekPicker.SelectedDate ?? DateTime.Today));
    public bool OpenWhenDone => OpenAfter.IsChecked == true;

    private void WeekPicker_Changed(object? sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var start = WeekStart;
        var week = ISOWeek.GetWeekOfYear(start.ToDateTime(TimeOnly.MinValue));
        WeekText.Text = $"Week {week}: Mon {start:dd/MM/yyyy} to Sun {start.AddDays(6):dd/MM/yyyy}";
    }

    private void ThisWeek_Click(object sender, RoutedEventArgs e) =>
        WeekPicker.SelectedDate = WeeklyReport.MondayOf(DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);

    private void LastWeek_Click(object sender, RoutedEventArgs e) =>
        WeekPicker.SelectedDate = WeeklyReport.MondayOf(DateOnly.FromDateTime(DateTime.Today)).AddDays(-7).ToDateTime(TimeOnly.MinValue);

    private void Create_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
