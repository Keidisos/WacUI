using System.Globalization;
using WacUI.Core.Notifications;

namespace WacUI.Core.Tests.Notifications;

public class NotificationTextTests
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 14, 30, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Split_takes_the_first_text_as_title_and_skips_blank_ones()
    {
        var (title, body) = NotificationText.Split(["  ", "Pilote", "", "Ligne 1", null, " Ligne 2 "]);

        Assert.Equal("Pilote", title);
        Assert.Equal($"Ligne 1{Environment.NewLine}Ligne 2", body);
    }

    [Fact]
    public void Split_without_text_is_empty()
    {
        Assert.Equal((string.Empty, string.Empty), NotificationText.Split([null, " "]));
    }

    [Fact]
    public void Group_puts_the_app_with_the_latest_notification_first_and_sorts_each_group()
    {
        var items = new[]
        {
            Item(1, "Paramètres", "settings", Now.AddDays(-1)),
            Item(2, "OneDrive", "onedrive", Now.AddMinutes(-30)),
            Item(3, "Paramètres", "SETTINGS", Now.AddMinutes(-5)),
        };

        var groups = NotificationText.Group(items);

        Assert.Equal(["Paramètres", "OneDrive"], groups.Select(g => g.AppName));
        Assert.Equal([3u, 1u], groups[0].Items.Select(i => i.Id));
    }

    [Fact]
    public void Group_uses_the_name_when_the_app_id_is_unknown()
    {
        var groups = NotificationText.Group([Item(1, "App", null, Now), Item(2, "App", null, Now.AddMinutes(-1))]);

        Assert.Single(groups);
        Assert.Null(groups[0].AppId);
    }

    [Fact]
    public void HasUnseen_is_true_only_for_notifications_newer_than_the_last_opening()
    {
        var items = new[] { Item(1, "A", "a", Now.AddMinutes(-10)) };

        Assert.True(NotificationText.HasUnseen(items, Now.AddMinutes(-20)));
        Assert.False(NotificationText.HasUnseen(items, Now.AddMinutes(-5)));
        Assert.False(NotificationText.HasUnseen([], DateTimeOffset.MinValue));
    }

    [Theory]
    [InlineData(0, "À l'instant")]
    [InlineData(5, "Il y a 5 min")]
    [InlineData(59, "Il y a 59 min")]
    [InlineData(120, "12:30")]
    [InlineData(60 * 15, "Hier")]
    [InlineData(60 * 24 * 2, "Lundi")]
    [InlineData(60 * 24 * 10, "6 déc.")]
    public void RelativeTime(int minutesAgo, string expected)
    {
        Assert.Equal(expected, NotificationText.RelativeTime(Now.AddMinutes(-minutesAgo), Now, French));
    }

    [Fact]
    public void RelativeTime_compares_days_in_the_local_offset()
    {
        // 23:30 UTC on the 15th is 00:30 on the 16th in UTC+1: the same day.
        var created = new DateTimeOffset(2026, 12, 15, 23, 30, 0, TimeSpan.Zero);

        Assert.Equal("00:30", NotificationText.RelativeTime(created, Now, French));
    }

    private static NotificationItem Item(uint id, string app, string? appId, DateTimeOffset created) =>
        new(id, app, appId, "Titre", "Texte", created);
}
