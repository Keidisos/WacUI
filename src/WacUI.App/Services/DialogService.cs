using Microsoft.Extensions.DependencyInjection;
using WacUI.Core.Session;
using WacUI.Themes;
using WacUI.Views;

namespace WacUI.Services;

public sealed class DialogService(IServiceProvider services, ThemeManager theme)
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
        var (title, confirm) = action switch
        {
            SessionAction.Restart => ("Voulez-vous vraiment redémarrer l'ordinateur maintenant ?", "Redémarrer"),
            SessionAction.ShutDown => ("Voulez-vous vraiment éteindre l'ordinateur maintenant ?", "Éteindre"),
            SessionAction.SignOut => ("Voulez-vous vraiment fermer la session maintenant ?", "Se déconnecter"),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };

        var dialog = new ConfirmDialog(
            theme,
            title,
            "Les applications ouvertes seront fermées. Les documents non enregistrés peuvent être perdus.",
            confirm);
        return dialog.ShowDialog() == true;
    }
}
