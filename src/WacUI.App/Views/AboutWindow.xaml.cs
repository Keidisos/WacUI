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
        // Web links only: anything else would be started as a program or file.
        if (e.Uri.IsAbsoluteUri && e.Uri.Scheme == Uri.UriSchemeHttps)
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }

        e.Handled = true;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
