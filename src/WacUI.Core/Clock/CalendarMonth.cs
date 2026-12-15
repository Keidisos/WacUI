using System.Globalization;

namespace WacUI.Core.Clock;

public sealed record CalendarDay(DateOnly Date, bool IsInDisplayedMonth, bool IsToday, bool IsWeekend);

/// <summary>A month laid out as a fixed 6-week grid (42 days), like the macOS calendar.</summary>
public sealed class CalendarMonth
{
    public const int WeekCount = 6;
    public const int DayCount = WeekCount * 7;

    private CalendarMonth(int year, int month, DateOnly today, DayOfWeek firstDayOfWeek)
    {
        Year = year;
        Month = month;
        Today = today;
        FirstDayOfWeek = firstDayOfWeek;

        WeekDays = Enumerable.Range(0, 7)
            .Select(i => (DayOfWeek)(((int)firstDayOfWeek + i) % 7))
            .ToArray();

        var first = new DateOnly(year, month, 1);
        var offset = ((int)first.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
        var start = first.AddDays(-offset);

        Days = Enumerable.Range(0, DayCount)
            .Select(i =>
            {
                var date = start.AddDays(i);
                return new CalendarDay(
                    date,
                    IsInDisplayedMonth: date.Month == month && date.Year == year,
                    IsToday: date == today,
                    IsWeekend: date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
            })
            .ToArray();
    }

    public int Year { get; }
    public int Month { get; }
    public DateOnly Today { get; }
    public DayOfWeek FirstDayOfWeek { get; }

    /// <summary>Column order, starting with <see cref="FirstDayOfWeek"/>.</summary>
    public IReadOnlyList<DayOfWeek> WeekDays { get; }

    public IReadOnlyList<CalendarDay> Days { get; }

    public bool ContainsToday => Today.Year == Year && Today.Month == Month;

    public static CalendarMonth Create(int year, int month, DateOnly today, DayOfWeek firstDayOfWeek) =>
        new(year, month, today, firstDayOfWeek);

    public static CalendarMonth ForToday(DateOnly today, DayOfWeek firstDayOfWeek) =>
        new(today.Year, today.Month, today, firstDayOfWeek);

    public CalendarMonth Previous()
    {
        var d = new DateOnly(Year, Month, 1).AddMonths(-1);
        return new(d.Year, d.Month, Today, FirstDayOfWeek);
    }

    public CalendarMonth Next()
    {
        var d = new DateOnly(Year, Month, 1).AddMonths(1);
        return new(d.Year, d.Month, Today, FirstDayOfWeek);
    }

    /// <summary>"Décembre 2026" (month name capitalised for cultures that write it lower-case).</summary>
    public string GetTitle(CultureInfo culture)
    {
        var name = culture.DateTimeFormat.GetMonthName(Month);
        if (name.Length > 0)
        {
            name = char.ToUpper(name[0], culture) + name[1..];
        }
        return $"{name} {Year}";
    }

    /// <summary>One-letter column headers, e.g. "L M M J V S D" in French.</summary>
    public IReadOnlyList<string> GetWeekDayInitials(CultureInfo culture) =>
        WeekDays
            .Select(d => culture.DateTimeFormat.GetShortestDayName(d))
            .Select(n => n.Length > 0 ? char.ToUpper(n[0], culture).ToString() : n)
            .ToArray();
}
