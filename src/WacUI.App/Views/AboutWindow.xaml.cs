using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using WacUI.Themes;

namespace WacUI.Views;

public partial class AboutWindow : Window
{
    public AboutWindow(ThemeManager theme)
    {
        InitializeComponent();
        VersionText.Text = $"Version {AppInfo.DisplayVersion}";
        DialogChrome.Attach(this, theme);
    }

    private void OnRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
