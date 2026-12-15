using WacUI.Core.Tray;

namespace WacUI.Core.Tests.Tray;

public class TrayMessageTests
{
    private static TrayMessage Sample(NotifyIconCommand command = NotifyIconCommand.Add, Guid? guid = null) => new(
        command,
        Hwnd: 0x1234,
        Id: 7,
        Flags: NotifyIconFlags.Message | NotifyIconFlags.Icon | NotifyIconFlags.Tip | (guid is null ? 0 : NotifyIconFlags.Guid),
        CallbackMessage: 0x8001,
        Icon: 0x5678,
        Tip: "Sync – up to date",
        State: 0,
        StateMask: 0,
        Version: 4,
        Guid: guid);

    [Fact]
    public void TryParse_ReadsWhatToBytesWrote()
    {
        var guid = Guid.NewGuid();
        var sent = Sample(NotifyIconCommand.Modify, guid);

        Assert.True(TrayMessage.TryParse(sent.ToBytes(), out var read));
        Assert.Equal(sent, read);
    }

    [Fact]
    public void TryParse_SignExtendsHandles()
    {
        // 32-bit handles are sign-extended, as between 32- and 64-bit processes.
        var sent = Sample() with { Hwnd = unchecked((int)0x80001234) };

        Assert.True(TrayMessage.TryParse(sent.ToBytes(), out var read));
        Assert.Equal(unchecked((nint)(int)0x80001234), read.Hwnd);
    }

    [Fact]
    public void TryParse_IgnoresTheGuidWithoutItsFlag()
    {
        var bytes = (Sample() with { Guid = Guid.NewGuid() }).ToBytes();

        Assert.True(TrayMessage.TryParse(bytes, out var read));
        Assert.Null(read.Guid);
    }

    [Fact]
    public void TryParse_RejectsOtherData()
    {
        var bytes = Sample().ToBytes();
        Assert.False(TrayMessage.TryParse(bytes.AsSpan(0, 100), out _));

        bytes[0] ^= 0xFF;
        Assert.False(TrayMessage.TryParse(bytes, out _));
    }

    [Fact]
    public void TryParse_StopsTheTipAtTheFirstNull()
    {
        var bytes = (Sample() with { Tip = "OneDrive" }).ToBytes();

        Assert.True(TrayMessage.TryParse(bytes, out var read));
        Assert.Equal("OneDrive", read.Tip);
    }

    [Theory]
    [InlineData(NotifyIconFlags.State, 1u, 1u, true)]
    [InlineData(NotifyIconFlags.State, 0u, 1u, false)]
    [InlineData(NotifyIconFlags.State, 1u, 0u, null)]
    [InlineData(NotifyIconFlags.None, 1u, 1u, null)]
    public void HiddenState_NeedsTheFlagAndTheMask(NotifyIconFlags flags, uint state, uint mask, bool? expected)
    {
        var message = Sample() with { Flags = flags, State = state, StateMask = mask };

        Assert.Equal(expected, message.HiddenState);
    }
}

public class TrayIconStoreTests
{
    private static TrayMessage Message(NotifyIconCommand command, nint hwnd = 0x10, uint id = 1,
        NotifyIconFlags flags = NotifyIconFlags.Message | NotifyIconFlags.Icon | NotifyIconFlags.Tip,
        string tip = "App", Guid? guid = null, uint version = 0, uint state = 0, uint stateMask = 0) =>
        new(command, hwnd, id, flags | (guid is null ? 0 : NotifyIconFlags.Guid), 0x8000, 0x99, tip, state, stateMask, version, guid);

    [Fact]
    public void Add_KeepsTheIconAndReportsIt()
    {
        var store = new TrayIconStore();

        var (success, change) = store.Apply(Message(NotifyIconCommand.Add));

        Assert.True(success);
        Assert.Equal(TrayChangeKind.Added, change!.Kind);
        Assert.True(change.IconChanged);
        var icon = Assert.Single(store.Snapshot());
        Assert.Equal("App", icon.Tip);
        Assert.Equal(0x8000u, icon.CallbackMessage);
    }

    [Fact]
    public void Add_Again_StartsTheIconAfresh()
    {
        var store = new TrayIconStore();
        var first = store.Apply(Message(NotifyIconCommand.Add)).Change!.Icon;
        store.Apply(Message(NotifyIconCommand.SetVersion, version: 4));

        var (success, change) = store.Apply(Message(NotifyIconCommand.Add, tip: "Again"));

        Assert.True(success);
        Assert.Equal(TrayChangeKind.Updated, change!.Kind);
        Assert.Equal(first.Serial, change.Icon.Serial);
        Assert.Equal(0u, change.Icon.Version);
        Assert.Equal("Again", Assert.Single(store.Snapshot()).Tip);
    }

    [Fact]
    public void Modify_ChangesOnlyTheFieldsInItsFlags()
    {
        var store = new TrayIconStore();
        store.Apply(Message(NotifyIconCommand.Add));

        var (success, change) = store.Apply(Message(NotifyIconCommand.Modify, flags: NotifyIconFlags.Icon, tip: "ignored"));

        Assert.True(success);
        Assert.Equal(TrayChangeKind.Updated, change!.Kind);
        Assert.True(change.IconChanged);
        Assert.Equal("App", change.Icon.Tip);
        Assert.Equal(0x8000u, change.Icon.CallbackMessage);
    }

    [Fact]
    public void ModifyOrDelete_UnknownIconFails()
    {
        var store = new TrayIconStore();

        Assert.False(store.Apply(Message(NotifyIconCommand.Modify)).Success);
        Assert.False(store.Apply(Message(NotifyIconCommand.Delete)).Success);
        Assert.False(store.Apply(Message(NotifyIconCommand.SetVersion)).Success);
    }

    [Fact]
    public void Icons_AreIdentifiedByWindowAndId()
    {
        var store = new TrayIconStore();
        store.Apply(Message(NotifyIconCommand.Add, hwnd: 0x10, id: 1));
        store.Apply(Message(NotifyIconCommand.Add, hwnd: 0x10, id: 2));
        store.Apply(Message(NotifyIconCommand.Add, hwnd: 0x20, id: 1));

        var (success, change) = store.Apply(Message(NotifyIconCommand.Delete, hwnd: 0x10, id: 2));

        Assert.True(success);
        Assert.Equal(TrayChangeKind.Removed, change!.Kind);
        Assert.Equal([(0x10, 1u), (0x20, 1u)], store.Snapshot().Select(i => (i.Hwnd, i.Id)));
    }

    [Fact]
    public void Icons_WithAGuid_AreIdentifiedByIt()
    {
        var store = new TrayIconStore();
        var guid = Guid.NewGuid();
        store.Apply(Message(NotifyIconCommand.Add, hwnd: 0x10, guid: guid));

        // Same GUID from another window: the same icon, now owned by that window.
        var (success, change) = store.Apply(Message(NotifyIconCommand.Modify, hwnd: 0x30, guid: guid, tip: "Moved"));

        Assert.True(success);
        Assert.Equal((nint)0x30, change!.Icon.Hwnd);
        Assert.Equal("Moved", Assert.Single(store.Snapshot()).Tip);
    }

    [Fact]
    public void SetVersion_IsKept()
    {
        var store = new TrayIconStore();
        store.Apply(Message(NotifyIconCommand.Add));

        store.Apply(Message(NotifyIconCommand.SetVersion, version: 4));

        Assert.Equal(4u, Assert.Single(store.Snapshot()).Version);
    }

    [Fact]
    public void State_HidesAndShowsTheIcon()
    {
        var store = new TrayIconStore();
        store.Apply(Message(NotifyIconCommand.Add, flags: NotifyIconFlags.Icon | NotifyIconFlags.State, state: 1, stateMask: 1));
        Assert.True(Assert.Single(store.Snapshot()).IsHidden);

        // A change without NIF_STATE keeps the state.
        store.Apply(Message(NotifyIconCommand.Modify, flags: NotifyIconFlags.Tip));
        Assert.True(Assert.Single(store.Snapshot()).IsHidden);

        store.Apply(Message(NotifyIconCommand.Modify, flags: NotifyIconFlags.State, state: 0, stateMask: 1));
        Assert.False(Assert.Single(store.Snapshot()).IsHidden);
    }

    [Theory]
    [InlineData("7820ae73-23e3-4229-82c1-e41cb67d5b9c", true)]
    [InlineData("7820AE75-23E3-4229-82C1-E41CB67D5B9C", true)]
    [InlineData("7820ae73-23e3-4229-82c1-000000000000", false)]
    [InlineData("12345678-23e3-4229-82c1-e41cb67d5b9c", false)]
    [InlineData(null, false)]
    public void IsShellSystemIcon_RecognisesExplorersGuids(string? guid, bool expected)
    {
        var icon = new TrayIcon(1, 0x10, 1, guid is null ? null : Guid.Parse(guid), 0, 0, string.Empty, false);

        Assert.Equal(expected, icon.IsShellSystemIcon);
    }

    [Fact]
    public void Serials_AreStableAndUnique()
    {
        var store = new TrayIconStore();
        var first = store.Apply(Message(NotifyIconCommand.Add, id: 1)).Change!.Icon.Serial;
        var second = store.Apply(Message(NotifyIconCommand.Add, id: 2)).Change!.Icon.Serial;

        var modified = store.Apply(Message(NotifyIconCommand.Modify, id: 1)).Change!.Icon.Serial;

        Assert.NotEqual(first, second);
        Assert.Equal(first, modified);
    }

    [Fact]
    public void RemoveWhere_ReturnsWhatItRemoved()
    {
        var store = new TrayIconStore();
        store.Apply(Message(NotifyIconCommand.Add, hwnd: 0x10));
        store.Apply(Message(NotifyIconCommand.Add, hwnd: 0x20));
        store.Apply(Message(NotifyIconCommand.Add, hwnd: 0x30));

        var dead = store.RemoveWhere(i => i.Hwnd == 0x20);
        Assert.Equal((nint)0x20, Assert.Single(dead).Hwnd);
        Assert.Equal(2, store.Snapshot().Count);
    }
}
