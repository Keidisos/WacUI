using Microsoft.Extensions.Logging.Abstractions;
using WacUI.Core.Taskbar;

namespace WacUI.Core.Tests.Taskbar;

public class TaskbarGuardTests
{
    private sealed class FakeControl : ITaskbarControl
    {
        public bool? AutoHide { get; set; } = false;

        public bool Visible { get; private set; } = true;

        public bool? GetAutoHide() => AutoHide;

        public bool SetAutoHide(bool autoHide)
        {
            if (AutoHide is null)
            {
                return false;
            }

            AutoHide = autoHide;
            return true;
        }

        public int SetVisible(bool visible)
        {
            if (AutoHide is null)
            {
                return 0;
            }

            Visible = visible;
            return 1;
        }
    }

    private sealed class FakeStore : ITaskbarStateStore
    {
        public bool? Value { get; set; }

        public bool? LoadInitialAutoHide() => Value;

        public void SaveInitialAutoHide(bool autoHide) => Value = autoHide;

        public void Clear() => Value = null;
    }

    private static TaskbarGuard Guard(FakeControl control, FakeStore store) =>
        new(control, store, NullLogger<TaskbarGuard>.Instance);

    [Fact]
    public void Hide_SavesUserSettingThenHides()
    {
        var control = new FakeControl { AutoHide = false };
        var store = new FakeStore();

        Assert.True(Guard(control, store).Hide());

        Assert.False(store.Value);
        Assert.True(control.AutoHide);
        Assert.False(control.Visible);
    }

    [Fact]
    public void Restore_PutsUserSettingBackAndForgetsIt()
    {
        var control = new FakeControl { AutoHide = false };
        var store = new FakeStore();
        var guard = Guard(control, store);
        guard.Hide();

        guard.Restore();

        Assert.False(control.AutoHide);
        Assert.True(control.Visible);
        Assert.Null(store.Value);
        Assert.False(guard.IsHidden);
    }

    [Fact]
    public void Hide_AfterCrash_KeepsTheOriginalSetting()
    {
        // A previous run hid the taskbar (auto-hide now on) and crashed before restoring.
        var control = new FakeControl { AutoHide = true };
        var store = new FakeStore { Value = false };
        var guard = Guard(control, store);

        guard.Hide();
        guard.Restore();

        Assert.False(control.AutoHide);
    }

    [Fact]
    public void Restore_KeepsAnAutoHideTheUserHadChosen()
    {
        var control = new FakeControl { AutoHide = true };
        var store = new FakeStore();
        var guard = Guard(control, store);
        guard.Hide();

        guard.Restore();

        Assert.True(control.AutoHide);
        Assert.True(control.Visible);
    }

    [Fact]
    public void Restore_WithoutChanges_LeavesTheSettingAlone()
    {
        var control = new FakeControl { AutoHide = true };
        var store = new FakeStore();

        Guard(control, store).Restore();

        Assert.True(control.AutoHide);
        Assert.Null(store.Value);
    }

    [Fact]
    public void Hide_WithoutExplorer_DoesNothing()
    {
        var control = new FakeControl { AutoHide = null };
        var store = new FakeStore();
        var guard = Guard(control, store);

        Assert.False(guard.Hide());
        Assert.False(guard.IsHidden);
        Assert.Null(store.Value);
    }

    [Fact]
    public void Restore_NeverThrows()
    {
        var guard = new TaskbarGuard(new ThrowingControl(), new FakeStore { Value = false }, NullLogger<TaskbarGuard>.Instance);

        guard.Restore();
    }

    private sealed class ThrowingControl : ITaskbarControl
    {
        public bool? GetAutoHide() => throw new InvalidOperationException();

        public bool SetAutoHide(bool autoHide) => throw new InvalidOperationException();

        public int SetVisible(bool visible) => throw new InvalidOperationException();
    }
}
