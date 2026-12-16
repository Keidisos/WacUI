using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using WacUI.Core.Session;
using WacUI.Views;

namespace WacUI.Services;

public sealed class DialogService(IServiceProvider services)
{
    private AboutWindow? _about;
    private SettingsWindow? _settings;

    /// <summary>Opens the settings window, or brings it back to the front.</summary>
    public void ShowSettings(string? section = null)
    {
        if (_settings is { IsLoaded: true })
        {
            _settings.Activate();
            return;
        }
        _settings = services.GetRequiredService<SettingsWindow>();
        if (section is not null)
        {
            _settings.ShowSection(section);
        }

        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
        _settings.Activate();
    }

    public void ShowAbout()
    {
        if (_about is { IsLoaded: true })
        {
            _about.Activate();
            return;
        }
        _about = services.GetRequiredService<AboutWindow>();
        _about.Closed += (_, _) => _about = null;
        _about.Show();
        _about.Activate();
    }

    /// <summary>Asks before an action that ends the session. Returns true to proceed.</summary>
    public bool ConfirmSessionAction(SessionAction action)
    {
        // Same glyphs as the WacUI menu; a colour per action (red: the computer turns off).
        var (glyph, color, title, confirm) = action switch
        {
            SessionAction.Restart => ("", Color.FromRgb(0x4C, 0xA3, 0xFF), "Redémarrer l'ordinateur ?", "Redémarrer"),
            SessionAction.ShutDown => ("", Color.FromRgb(0xFF, 0x5F, 0x63), "Éteindre l'ordinateur ?", "Éteindre"),
            SessionAction.SignOut => ("", Color.FromRgb(0xB3, 0x8B, 0xFF), "Fermer la session ?", "Se déconnecter"),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };

        var dialog = new ConfirmDialog(
            glyph,
            color,
            title,
            "Les applications ouvertes seront fermées. Les documents non enregistrés peuvent être perdus.",
            confirm);
        return dialog.ShowDialog() == true;
    }

    /// <summary>Asks before uninstalling a Store app (Launchpad menu). Returns true to proceed.</summary>
    public bool ConfirmUninstall(string appName) =>
        new ConfirmDialog(
            "", // Delete
            UninstallColor,
            $"Désinstaller « {appName} » ?",
            "L'application et ses données seront supprimées de votre compte.",
            "Désinstaller").ShowDialog() == true;

    /// <summary>A notice with a single OK button.</summary>
    public void ShowError(string title, string message) =>
        new ConfirmDialog("", UninstallColor, title, message, "OK", withCancel: false).ShowDialog(); // Error

    private static readonly Color UninstallColor = Color.FromRgb(0xFF, 0x5F, 0x63);
}
