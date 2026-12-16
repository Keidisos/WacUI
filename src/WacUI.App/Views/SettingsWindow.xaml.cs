using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// The settings window, in the style of the macOS System Settings: sections on the left,
/// changes applied as they are made. A normal window (Alt+Tab), not topmost.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) => Motion.Grow(Card);
    }

    /// <summary>Selects a page by its key (general, menubar, clock, dock, about).</summary>
    public void ShowSection(string key)
    {
        if (_viewModel.Sections.FirstOrDefault(s => s.Key == key) is { } section)
        {
            _viewModel.SelectedSection = section;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // A change made just before closing is not lost.
        _viewModel.Flush();
        _viewModel.Detach();
        base.OnClosing(e);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase)
        {
            DragMove();
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
