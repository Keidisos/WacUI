using System.Windows;
using WacUI.Themes;

namespace WacUI.Views;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(ThemeManager theme, string title, string message, string confirmText)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        DialogChrome.Attach(this, theme);
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
