using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using WacUI.Core;
using WacUI.Core.Apps;
using WacUI.Core.Audio;
using WacUI.Core.Clock;
using WacUI.Core.Display;
using WacUI.Core.Dock;
using WacUI.Core.Lifetime;
using WacUI.Core.Media;
using WacUI.Core.Network;
using WacUI.Core.Notifications;
using WacUI.Core.Power;
using WacUI.Core.Session;
using WacUI.Core.Settings;
using WacUI.Core.Taskbar;
using WacUI.Core.Theme;
using WacUI.Core.TopBar;
using WacUI.Services;
using WacUI.Themes;
using WacUI.ViewModels;
using WacUI.Views;

namespace WacUI.Hosting;

internal static class AppHost
{
    public static IHost Build(string[] args, AppPaths paths)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Logging.ClearProviders();
        builder.Services.AddSerilog();

        var services = builder.Services;

        // Core
        services.AddSingleton(paths);
        var dev = DevOptions.Parse(args);
        services.AddSingleton(dev);
        // Windows taskbar (phase 4): restored on exit, crash and session end through ITaskbarGuard.
        services.AddSingleton<ITaskbarControl, TaskbarControl>();
        services.AddSingleton<ITaskbarStateStore, RegistryTaskbarStateStore>();
        services.AddSingleton<TaskbarGuard>();
        services.AddSingleton<ITaskbarGuard>(sp => sp.GetRequiredService<TaskbarGuard>());
        services.AddSingleton(_ => new ShutdownSignal(AppIdentity.ShutdownEventName));
        services.AddSingleton(sp => new SettingsStore(paths.SettingsFile, sp.GetRequiredService<ILogger<SettingsStore>>()));
        services.AddSingleton(sp => sp.GetRequiredService<SettingsStore>().Load());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ClockService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<IThemeService>(sp => sp.GetRequiredService<ThemeService>());
        services.AddSingleton<AppNameResolver>();

        // System indicators (phase 2); --fake-providers swaps in simulated battery,
        // radios, brightness and media.
        services.AddSingleton<IAudioService, AudioService>();
        services.AddSingleton<IPowerModeService, PowerModeService>();
        if (dev.FakeProviders)
        {
            services.AddSingleton<IBatteryService, FakeBatteryService>();
            services.AddSingleton<FakeWifiService>();
            services.AddSingleton<IWifiService>(sp => sp.GetRequiredService<FakeWifiService>());
            services.AddSingleton<INetworkService, FakeNetworkService>();
            services.AddSingleton<IBluetoothService, FakeBluetoothService>();
            services.AddSingleton<IBrightnessService, FakeBrightnessService>();
            services.AddSingleton<IMediaService, FakeMediaService>();
        }
        else
        {
            services.AddSingleton<IBatteryService, BatteryService>();
            services.AddSingleton<IWifiService, WifiService>();
            services.AddSingleton<INetworkService, NetworkService>();
            services.AddSingleton<IBluetoothService, BluetoothService>();
            services.AddSingleton<IBrightnessService, BrightnessService>();
            services.AddSingleton<IMediaService, MediaService>();
        }

        // App services
        services.AddSingleton<ThemeManager>();
        services.AddSingleton<ForegroundAppService>();
        services.AddSingleton<ISessionActions, SessionActions>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<SettingsLauncher>();
        services.AddSingleton<TaskbarButtonsService>();
        services.AddSingleton<ToastWatcher>();
        services.AddSingleton<NotificationAreaService>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<IDoNotDisturbService, DoNotDisturbService>();
        services.AddSingleton<AppLifetime>();
        services.AddSingleton<AutoStartService>();
        services.AddSingleton<SettingsService>();

        // Dock (phase 3)
        // One WinEvent hook for the running apps and the auto-hiding bars. Window moves and cursor
        // moves are only tracked when a bar uses overlap mode.
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<AppSettings>();
            return new WacUI.Interop.WindowEventsHook(trackLayout: settings.TopBar.AutoHide || settings.Dock.AutoHide);
        });
        services.AddSingleton<OverlapWatcher>();
        services.AddSingleton<TaskbarHider>();
        services.AddSingleton(sp => new DockStore(paths.DockFile, sp.GetRequiredService<ILogger<DockStore>>()));
        services.AddSingleton(sp => new TopBarLayoutStore(paths.TopBarFile, sp.GetRequiredService<ILogger<TopBarLayoutStore>>()));
        services.AddSingleton<TopBarLayoutService>();
        services.AddSingleton<RunningAppsService>();
        services.AddSingleton<ShellIconProvider>();
        services.AddSingleton<AppLauncher>();
        services.AddSingleton<RecycleBinService>();

        // UI
        // One DI scope per bar and monitor (top bar or Dock), see ShellBarsManager.
        services.AddSingleton<ShellBarsManager>();
        services.AddScoped<BarTarget>();
        services.AddScoped<CalendarViewModel>();
        services.AddScoped<NetworkViewModel>();
        services.AddScoped<BluetoothViewModel>();
        services.AddScoped<SoundViewModel>();
        services.AddScoped<BatteryViewModel>();
        services.AddScoped<NotificationsViewModel>();
        services.AddScoped<ControlCenterViewModel>();
        services.AddScoped<TopBarViewModel>();
        services.AddScoped<TopBarWindow>();
        services.AddSingleton<DockViewModel>();
        services.AddScoped<DockWindow>();
        services.AddSingleton<LaunchpadCatalogService>();
        services.AddSingleton<LaunchpadViewModel>();
        services.AddSingleton<LaunchpadWindow>();
        services.AddTransient<AboutWindow>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<SettingsWindow>();

        return builder.Build();
    }
}
