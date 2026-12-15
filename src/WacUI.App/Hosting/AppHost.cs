using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using WacUI.Core;
using WacUI.Core.Lifetime;
using WacUI.Core.Taskbar;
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

        // Core
        builder.Services.AddSingleton(paths);
        builder.Services.AddSingleton<ITaskbarGuard, NullTaskbarGuard>();
        builder.Services.AddSingleton(_ => new ShutdownSignal(AppIdentity.ShutdownEventName));

        // UI
        builder.Services.AddTransient<DevBadgeViewModel>();
        builder.Services.AddTransient<DevBadgeWindow>();

        return builder.Build();
    }
}
