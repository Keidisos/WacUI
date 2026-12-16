using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WacUI.Interop;
using WacUI.Themes;

namespace WacUI.Views;

/// <summary>
/// Confirmation asked before an action that ends the session: a glass card (the Windows
/// material under it, as for the menus) with the action's icon, centred on the screen.
/// </summary>
public partial class ConfirmDialog : Window
{
    private readonly GlassSurface _glass;

    public ConfirmDialog(string glyph, Color glyphColor, string title, string message, string confirmText)
    {
        InitializeComponent();
        Glyph.Text = glyph;
        Glyph.Foreground = new SolidColorBrush(glyphColor);
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;

        _glass = Glass.Attach(Card, WindowCorners.Round);
        SourceInitialized += (_, _) => ShellWindowStyles.Apply(new System.Windows.Interop.WindowInteropHelper(this).Handle, noActivate: false);
        Loaded += (_, _) =>
        {
            Motion.Grow(Card);
            _glass.Follow(Motion.WindowDuration.TimeSpan + TimeSpan.FromMilliseconds(80)); // the card grows
        };
        Closed += (_, _) => _glass.Dispose();
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
