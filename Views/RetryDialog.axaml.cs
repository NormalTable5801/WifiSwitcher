using Avalonia.Controls;
using Avalonia.Interactivity;

namespace WifiSwitcher.Views;

public partial class RetryDialog : Window
{
    public RetryDialog()
    {
        InitializeComponent();
    }

    public RetryDialog(string message) : this()
    {
        MessageText.Text = message;
        Opened += (_, _) => RetryButton.Focus();
    }

    private void OnRetryClick(object? sender, RoutedEventArgs e)
    {
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}