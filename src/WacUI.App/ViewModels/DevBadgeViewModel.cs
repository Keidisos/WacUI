using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WacUI.Core;

namespace WacUI.ViewModels;

/// <summary>Phase 0 placeholder surface: proves the launch → log → screenshot loop.</summary>
public sealed partial class DevBadgeViewModel(AppPaths paths) : ObservableObject
{
    public string Title { get; } = "WacUI · Phase 0";

    public string Details { get; } =
        $"WacUI {AppInfo.DisplayVersion} — PID {Environment.ProcessId}{Environment.NewLine}Logs : {paths.LogsDirectory}";

    [RelayCommand]
    private void OpenLogs() =>
        Process.Start(new ProcessStartInfo(paths.LogsDirectory) { UseShellExecute = true });

    [RelayCommand]
    private void Quit() => Application.Current.Shutdown();
}
