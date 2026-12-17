using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WacUI.Services;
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

    /// <summary>
    /// The options of a network, in a glass menu. The panel's popup stays open while the menu
    /// is shown (it would close when the menu takes the mouse), and closes after it if the user
    /// clicked elsewhere.
    /// </summary>
    private void OnOptionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: WifiNetworkItem item } button || DataContext is not NetworkViewModel vm)
        {
            return;
        }

        var menu = ShellMenus.Create(item.Ssid);
        menu.Items.Add(item.IsConnected
            ? ShellMenus.Entry("Se déconnecter", () => vm.DisconnectCommand.Execute(item))
            : ShellMenus.Entry("Se connecter", () => vm.ConnectCommand.Execute(item)));
        if (item.IsKnown)
        {
            menu.Items.Add(ShellMenus.Entry("Oublier ce réseau", () => vm.ForgetCommand.Execute(item)));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(ShellMenus.Entry("Réglages Wi-Fi…", () => vm.OpenSettingsCommand.Execute(SettingsLauncher.Wifi)));

        var acted = false;
        foreach (var entry in menu.Items.OfType<MenuItem>())
        {
            entry.Click += (_, _) => acted = true;
        }

        var popup = FindPopup(this);
        if (popup is not null)
        {
            popup.StaysOpen = true;
        }

        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (popup is null)
            {
                return;
            }

            if (!popup.IsOpen || (!acted && !IsMouseOver))
            {
                // Closed meanwhile (an action, another bar item) or the click was elsewhere.
                // StaysOpen goes back to false first: left true, the next time the panel
                // opened neither its button nor a click elsewhere would close it.
                popup.StaysOpen = false;
                popup.IsOpen = false;
                return;
            }

            // Back to false, the open popup takes the mouse again: a click elsewhere closes it.
            popup.StaysOpen = false;
        });
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static Popup? FindPopup(DependencyObject element)
    {
        for (var current = element; current is not null; current = LogicalTreeHelper.GetParent(current) ?? VisualTreeHelper.GetParent(current))
        {
            if (current is Popup popup)
            {
                return popup;
            }
        }

        return null;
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
