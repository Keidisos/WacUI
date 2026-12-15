using System.Globalization;
using WacUI.Core.Clock;

namespace WacUI.Core.Tests.Clock;

public sealed class CalendarMonthTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    [Fact]
    public void Grid_HasSixFullWeeks()
    {
        var month = CalendarMonth.ForToday(Today, DayOfWeek.Monday);

        Assert.Equal(42, month.Days.Count);
        Assert.Equal(7, month.WeekDays.Count);
    }

    [Fact]
    public void Grid_StartsOnConfiguredFirstDayOfWeek()
    {
        // 1 Dec 2026 is a Tuesday: a Monday-first grid starts on Monday 30 Nov.
        var monday = CalendarMonth.ForToday(Today, DayOfWeek.Monday);
        Assert.Equal(new DateOnly(2026, 11, 30), monday.Days[0].Date);
        Assert.False(monday.Days[0].IsInDisplayedMonth);
        Assert.Equal(new DateOnly(2026, 12, 1), monday.Days[1].Date);

        // A Sunday-first grid starts on Sunday 29 Nov.
        var sunday = CalendarMonth.ForToday(Today, DayOfWeek.Sunday);
        Assert.Equal(new DateOnly(2026, 11, 29), sunday.Days[0].Date);
        Assert.Equal(DayOfWeek.Sunday, sunday.WeekDays[0]);
    }

    [Fact]
    public void MonthStartingOnFirstDayOfWeek_HasNoLeadingDays()
    {
        // 1 Feb 2027 is a Monday.
        var february = CalendarMonth.Create(2027, 2, Today, DayOfWeek.Monday);

        Assert.Equal(new DateOnly(2027, 2, 1), february.Days[0].Date);
        Assert.Equal(28, february.Days.Count(d => d.IsInDisplayedMonth));
    }

    [Fact]
    public void Today_IsFlaggedOnce_AndOnlyInItsMonth()
    {
        var december = CalendarMonth.ForToday(Today, DayOfWeek.Monday);

        var today = Assert.Single(december.Days, d => d.IsToday);
        Assert.Equal(Today, today.Date);
        Assert.True(december.ContainsToday);
        Assert.False(december.Next().ContainsToday);
    }

    [Fact]
    public void Weekends_AreFlagged()
    {
        var december = CalendarMonth.ForToday(Today, DayOfWeek.Monday);

        Assert.All(december.Days, d =>
            Assert.Equal(d.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday, d.IsWeekend));
    }

    [Fact]
    public void Navigation_CrossesYearBoundaries()
    {
        var december = CalendarMonth.ForToday(Today, DayOfWeek.Monday);

        var january = december.Next();
        Assert.Equal((2027, 1), (january.Year, january.Month));

        var back = january.Previous().Previous();
        Assert.Equal((2026, 11), (back.Year, back.Month));
    }

    [Fact]
    public void Title_AndInitials_AreLocalised()
    {
        var december = CalendarMonth.ForToday(Today, DayOfWeek.Monday);

        Assert.Equal("Décembre 2026", december.GetTitle(French));
        Assert.Equal(new[] { "L", "M", "M", "J", "V", "S", "D" }, december.GetWeekDayInitials(French));
    }
}
