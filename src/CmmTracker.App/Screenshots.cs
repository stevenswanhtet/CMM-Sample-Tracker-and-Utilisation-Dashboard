using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CmmTracker.Core.Settings;

namespace CmmTracker.App;

/// <summary>
/// "CmmSampleTracker.exe --screenshots &lt;folder&gt;" opens the app with demo data, saves every tab
/// as a PNG and closes. Used to show the app without a QC-Calc connection. Saved settings are not touched.
/// </summary>
public static class Screenshots
{
    public static bool IsRunning { get; private set; }

    public static async Task RunAsync(string folder)
    {
        IsRunning = true;
        Directory.CreateDirectory(folder);
        var settings = AppSettings.CreateFirstRun();
        settings.DemoMode = true;
        settings.AutoRefreshMinutes = 0;

        var main = new MainWindow(settings) { Width = 1500, Height = 920, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        main.Show();
        await main.CaptureScreenshotsAsync(folder);

        var dialog = new SettingsWindow(settings.Clone()) { Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await dialog.CaptureScreenshotsAsync(folder);
        dialog.Close();
        main.Close();
    }

    public static async Task SaveAsync(Window window, string path)
    {
        // Let layout, data binding and charts finish before rendering.
        window.UpdateLayout();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(400);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

        // The window's root element sits at 0,0 and covers the whole client area, margins included.
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        const double scale = 1.5;
        var w = (int)Math.Ceiling(content.ActualWidth * scale);
        var h = (int)Math.Ceiling(content.ActualHeight * scale);
        var bitmap = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        // Draw through a brush so the element's own margin offset doesn't shift it out of the picture.
        var size = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, size);
            dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = size }, null, size);
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        await using var file = File.Create(path);
        encoder.Save(file);
    }
}
