using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CaptMate.App;

public static class S63HardwareIdPrompt
{
    public static string? Show(Window owner)
    {
        var window = new Window
        {
            Title = "S-63 hardware ID",
            Width = 430,
            Height = 190,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner,
            Background = Brushes.White
        };
        var input = new PasswordBox { MaxLength = 10, Margin = new Thickness(0, 8, 0, 12), Height = 30 };
        var confirm = new Button { Content = "Continue", Width = 90, IsDefault = true, Padding = new Thickness(8, 5, 8, 5) };
        var cancel = new Button { Content = "Cancel", Width = 90, IsCancel = true, Padding = new Thickness(8, 5, 8, 5) };
        confirm.Click += (_, _) =>
        {
            if (input.Password.Length != 10 || !input.Password.All(Uri.IsHexDigit))
            {
                MessageBox.Show(window, "Enter the five-byte HW_ID as ten hexadecimal characters.",
                    "Invalid hardware ID", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            window.DialogResult = true;
        };

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = "Enter the OEM-issued five-byte HW_ID in hexadecimal. It is used only for this load and is not saved.",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        panel.Children.Add(buttons);
        window.Content = panel;
        return window.ShowDialog() == true ? input.Password : null;
    }
}
