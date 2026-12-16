using Microsoft.Extensions.Logging.Abstractions;
using WacUI.Core.TopBar;

namespace WacUI.Core.Tests.TopBar;

public sealed class TopBarLayoutTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WacUI.Tests", Guid.NewGuid().ToString("N"));

    public TopBarLayoutTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private TopBarLayoutStore Store => new(Path.Combine(_dir, "topbar.json"), NullLogger<TopBarLayoutStore>.Instance);

    [Fact]
    public void Default_has_every_built_in_item_once()
    {
        var layout = TopBarItems.Default();
        var all = layout.All.Concat(layout.Hidden).ToList();

        Assert.Equal(TopBarItems.BuiltIn.OrderBy(i => i), all.OrderBy(i => i));
    }

    [Fact]
    public void Normalize_drops_unknown_ids_and_duplicates()
    {
        var layout = new TopBarLayout
        {
            Left = [TopBarItems.Clock, "nonsense", TopBarItems.Clock],
            Center = [TopBarItems.TrayPin("abc"), TopBarItems.TrayPin("abc"), "tray:"],
        };

        var result = TopBarLayouts.Normalize(layout);

        Assert.Contains(TopBarItems.Clock, result.Left);
        Assert.Single(result.All, id => id == TopBarItems.Clock);
        Assert.Equal([TopBarItems.TrayPin("abc")], result.Center);
        Assert.DoesNotContain("nonsense", result.All);
    }

    [Fact]
    public void Normalize_puts_a_missing_item_back_after_its_default_neighbour()
    {
        // A layout saved before the bell existed.
        var layout = new TopBarLayout
        {
            Left = [TopBarItems.Menu, TopBarItems.AppName],
            Right = [TopBarItems.Tray, TopBarItems.Bluetooth, TopBarItems.Network, TopBarItems.Sound, TopBarItems.Battery, TopBarItems.Clock],
        };

        var result = TopBarLayouts.Normalize(layout);

        Assert.Equal([TopBarItems.Clock, TopBarItems.Notifications, TopBarItems.Power], result.Right[^3..]);
    }

    [Fact]
    public void Normalize_adds_an_item_new_to_an_older_saved_layout()
    {
        // A layout saved before the power button existed, the clock moved to the centre.
        var layout = new TopBarLayout
        {
            Left = [TopBarItems.Menu, TopBarItems.AppName],
            Center = [TopBarItems.Clock],
            Right = [TopBarItems.Tray, TopBarItems.Bluetooth, TopBarItems.Network, TopBarItems.Sound, TopBarItems.Battery, TopBarItems.Notifications],
        };

        var result = TopBarLayouts.Normalize(layout);

        Assert.Equal(TopBarItems.Power, result.Right[^1]);
        Assert.Equal([TopBarItems.Clock], result.Center);
    }

    [Fact]
    public void A_version_1_layout_hands_bluetooth_network_and_sound_to_the_control_center()
    {
        var layout = new TopBarLayout
        {
            Version = 1,
            Left = [TopBarItems.Menu, TopBarItems.Clock],
            Center = [TopBarItems.AppName],
            Right = [TopBarItems.Tray, TopBarItems.Bluetooth, TopBarItems.Network, TopBarItems.Sound, TopBarItems.Battery, TopBarItems.Notifications, TopBarItems.Power],
        };

        var result = TopBarLayouts.Normalize(layout);

        Assert.Equal(TopBarItems.LayoutVersion, result.Version);
        Assert.Equal([TopBarItems.Tray, TopBarItems.Battery, TopBarItems.ControlCenter, TopBarItems.Notifications, TopBarItems.Power], result.Right);
        Assert.Equal([TopBarItems.Bluetooth, TopBarItems.Network, TopBarItems.Sound], result.Hidden);
        Assert.Equal([TopBarItems.Menu, TopBarItems.Clock], result.Left);
    }

    [Fact]
    public void A_current_layout_keeps_the_icons_the_user_shows_again()
    {
        var shown = TopBarLayouts.Show(TopBarItems.Default(), TopBarItems.Network);

        var result = TopBarLayouts.Normalize(shown);

        Assert.Contains(TopBarItems.Network, result.Right);
        Assert.DoesNotContain(TopBarItems.Network, result.Hidden);
    }

    [Fact]
    public void Show_puts_the_item_before_the_control_center()
    {
        var result = TopBarLayouts.Show(TopBarItems.Default(), TopBarItems.Sound);

        var right = result.Right;
        Assert.Equal(right.IndexOf(TopBarItems.ControlCenter) - 1, right.IndexOf(TopBarItems.Sound));
    }

    [Fact]
    public void Hide_moves_an_item_off_the_bar_but_never_the_menu()
    {
        var hidden = TopBarLayouts.Hide(TopBarItems.Default(), TopBarItems.Clock);
        var menu = TopBarLayouts.Hide(TopBarItems.Default(), TopBarItems.Menu);

        Assert.DoesNotContain(TopBarItems.Clock, hidden.All);
        Assert.Equal(TopBarItems.Clock, hidden.Hidden[^1]);
        Assert.Contains(TopBarItems.Menu, menu.Left);
    }

    [Fact]
    public void Normalize_brings_back_a_hidden_menu_and_drops_hidden_pins()
    {
        var layout = new TopBarLayout
        {
            Version = TopBarItems.LayoutVersion,
            Hidden = [TopBarItems.Menu, TopBarItems.TrayPin("abc")],
        };

        var result = TopBarLayouts.Normalize(layout);

        Assert.Contains(TopBarItems.Menu, result.Left);
        Assert.DoesNotContain(TopBarItems.TrayPin("abc"), result.Hidden);
    }

    [Fact]
    public void Normalize_of_nothing_is_the_default()
    {
        Assert.True(TopBarLayouts.Normalize(null).SameAs(TopBarItems.Default()));
    }

    [Fact]
    public void Move_takes_the_item_out_of_its_zone_and_inserts_it()
    {
        var result = TopBarLayouts.Move(TopBarItems.Default(), TopBarItems.Clock, TopBarZone.Center, 0);

        Assert.Equal([TopBarItems.Clock], result.Center);
        Assert.DoesNotContain(TopBarItems.Clock, result.Right);
    }

    [Fact]
    public void Move_within_a_zone_reorders_and_clamps_the_index()
    {
        var result = TopBarLayouts.Move(TopBarItems.Default(), TopBarItems.Menu, TopBarZone.Left, 99);

        Assert.Equal([TopBarItems.AppName, TopBarItems.Menu], result.Left);
    }

    [Fact]
    public void Move_adds_a_new_pin()
    {
        var pin = TopBarItems.TrayPin("onedrive.exe/1");

        var result = TopBarLayouts.Move(TopBarItems.Default(), pin, TopBarZone.Right, 1);

        Assert.Equal(pin, result.Right[1]);
    }

    [Fact]
    public void Unpin_removes_pins_only()
    {
        var pin = TopBarItems.TrayPin("x");
        var layout = TopBarLayouts.Move(TopBarItems.Default(), pin, TopBarZone.Left, 0);

        Assert.DoesNotContain(pin, TopBarLayouts.Unpin(layout, pin).All);
        Assert.Contains(TopBarItems.Clock, TopBarLayouts.Unpin(layout, TopBarItems.Clock).All);
    }

    [Fact]
    public void TrayKey_prefers_the_guid()
    {
        var guid = Guid.NewGuid();

        Assert.Equal(guid.ToString("D"), TopBarItems.TrayKey(guid, "App.exe", 3));
        Assert.Equal("app.exe/3", TopBarItems.TrayKey(null, "App.exe", 3));
    }

    [Fact]
    public void Store_writes_only_the_three_zones()
    {
        Store.Save(TopBarItems.Default());

        var json = File.ReadAllText(Path.Combine(_dir, "topbar.json"));

        Assert.DoesNotContain("\"All\"", json);
        Assert.Contains("\"Right\"", json);
    }

    [Fact]
    public void Store_round_trips_and_defaults_when_missing_or_broken()
    {
        Assert.True(Store.Load().SameAs(TopBarItems.Default()));

        var layout = TopBarLayouts.Move(TopBarItems.Default(), TopBarItems.Clock, TopBarZone.Center, 0);
        Store.Save(layout);
        Assert.True(Store.Load().SameAs(layout));

        File.WriteAllText(Store.FilePath, "{ broken");
        Assert.True(Store.Load().SameAs(TopBarItems.Default()));
    }
}
