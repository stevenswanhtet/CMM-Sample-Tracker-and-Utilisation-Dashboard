using System.Windows;
using System.Windows.Controls;

namespace CmmTracker.App;

/// <summary>A small dialog that asks for a password (or a new one, typed twice).</summary>
public sealed class PasswordWindow : Window
{
    private readonly PasswordBox _first = new() { Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(4, 3, 4, 3) };
    private readonly PasswordBox? _second;
    private readonly TextBlock _error = new() { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Func<string, string?> _check;

    public string Password => _first.Password;

    /// <param name="check">Returns an error to show, or null when the entry is accepted.</param>
    public PasswordWindow(string title, string prompt, bool confirm, Func<string, string?> check)
    {
        _check = check;
        Title = title;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_first);
        if (confirm)
        {
            _second = new PasswordBox { Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(4, 3, 4, 3) };
            panel.Children.Add(new TextBlock { Text = "Type it again" });
            panel.Children.Add(_second);
        }
        panel.Children.Add(_error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => Accept();
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 });
        panel.Children.Add(buttons);
        Content = panel;
        Loaded += (_, _) => _first.Focus();
    }

    private void Accept()
    {
        if (_second is not null && _first.Password != _second.Password)
        {
            _error.Text = "The two passwords don't match.";
            return;
        }
        var problem = _check(_first.Password);
        if (problem is not null)
        {
            _error.Text = problem;
            _first.Clear();
            _second?.Clear();
            _first.Focus();
            return;
        }
        DialogResult = true;
    }
}
