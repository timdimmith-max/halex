using System.Windows;
using Wpf.Ui.Controls;

namespace Halex.App;

/// <summary>Modal Fluent message box (the system one is white in a dark app).</summary>
public partial class DialogWindow : FluentWindow
{
    private DialogWindow(string title, string text, string ok, string? cancel)
    {
        InitializeComponent();
        Bar.Title = title; Body.Text = text; Ok.Content = ok;
        if (cancel is null) No.Visibility = Visibility.Collapsed; else No.Content = cancel;
        Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible);
        if (Owner is null) WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private void OnOk(object s, RoutedEventArgs e) { DialogResult = true; Close(); }
    private void OnNo(object s, RoutedEventArgs e) { DialogResult = false; Close(); }

    /// <returns>true if the primary button was pressed.</returns>
    public static bool Show(string title, string text, string ok, string? cancel) => new DialogWindow(title, text, ok, cancel).ShowDialog() == true;
}
