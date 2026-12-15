using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// Network panel. The Wi-Fi password goes from the PasswordBox straight to the view model call,
/// never through a binding or a property, and the box is cleared right after.
/// </summary>
public partial class NetworkPanel : UserControl
{
    public NetworkPanel()
    {
        InitializeComponent();
    }

    private void OnConnectClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PasswordBox box })
        {
            _ = SubmitAsync(box);
        }
    }

    private void OnPasswordKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is PasswordBox box)
        {
            e.Handled = true;
            _ = SubmitAsync(box);
        }
    }

    private void OnPasswordVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is PasswordBox box)
        {
            Dispatcher.BeginInvoke(() => Keyboard.Focus(box), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private async Task SubmitAsync(PasswordBox box)
    {
        if (DataContext is not NetworkViewModel vm || box.DataContext is not WifiNetworkItem item || box.Password.Length == 0)
        {
            return;
        }

        var password = box.Password;
        box.Clear();
        await vm.ConnectWithPasswordAsync(item, password);
    }
}
