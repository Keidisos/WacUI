using Microsoft.Extensions.Logging;
using WacUI.Core.TopBar;

namespace WacUI.Services;

/// <summary>
/// The arrangement of the top bar items, shared by every top bar (topbar.json). Moving an item
/// in one bar arranges them all. UI thread.
/// </summary>
public sealed class TopBarLayoutService(TopBarLayoutStore store, ILogger<TopBarLayoutService> logger)
{
    private TopBarLayout? _layout;

    public TopBarLayout Layout => _layout ??= store.Load();

    public event EventHandler? Changed;

    public bool IsPinned(string id) => Layout.All.Contains(id);

    public void Update(TopBarLayout layout)
    {
        var normalized = TopBarLayouts.Normalize(layout);
        if (normalized.SameAs(Layout))
        {
            return;
        }

        _layout = normalized;
        store.Save(normalized);
        logger.LogInformation("Top bar layout: left [{Left}], center [{Center}], right [{Right}]",
            string.Join(", ", normalized.Left), string.Join(", ", normalized.Center), string.Join(", ", normalized.Right));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Reset() => Update(TopBarItems.Default());
}
