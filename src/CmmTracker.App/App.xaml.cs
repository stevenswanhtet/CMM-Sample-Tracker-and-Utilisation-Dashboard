using System.Windows;
using System.Windows.Threading;

namespace CmmTracker.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        // WPF formats dates as US English unless told otherwise; use the PC's regional format (e.g. 15/12/2026).
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentCulture.IetfLanguageTag)));
        base.OnStartup(e);
        if (e.Args.Length >= 2 && e.Args[0].Equals("--screenshots", StringComparison.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await Screenshots.RunAsync(e.Args[1]);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    Shutdown(1);
                }
            });
            return;
        }
        new MainWindow().Show();
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (Screenshots.IsRunning)
        {
            Console.Error.WriteLine(e.Exception);
            e.Handled = true;
            Shutdown(1);
            return;
        }
        MessageBox.Show(e.Exception.Message, "DT2 CMM Sample Tracker", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
