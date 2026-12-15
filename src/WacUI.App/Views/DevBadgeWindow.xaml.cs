using System.Windows;
using System.Windows.Interop;
using WacUI.Interop;
using WacUI.ViewModels;

namespace WacUI.Views;

public partial class DevBadgeWindow : Window
{
    private const double TopMargin = 4;

    public DevBadgeWindow(DevBadgeViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        SourceInitialized += (_, _) =>
            ShellWindowStyles.Apply(new WindowInteropHelper(this).Handle, noActivate: true);
        SizeChanged += (_, _) => PositionTopCenter();
    }

    private void PositionTopCenter()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Top + TopMargin;
    }
}
