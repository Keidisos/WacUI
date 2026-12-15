using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WacUI.Core.Clock;

namespace WacUI.ViewModels;

public sealed record CalendarDayItem(string Text, bool IsInMonth, bool IsToday, bool IsWeekend, string Tooltip);

/// <summary>Month calendar of the clock popup.</summary>
public sealed partial class CalendarViewModel : ObservableObject
{
    private readonly ClockService _clock;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private CalendarMonth _month;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _todayText = string.Empty;

    [ObservableProperty]
    private bool _isShowingCurrentMonth;

    [ObservableProperty]
    private IReadOnlyList<CalendarDayItem> _days = Array.Empty<CalendarDayItem>();

    public CalendarViewModel(ClockService clock)
    {
        _clock = clock;
        _month = CreateCurrentMonth();
        WeekDayInitials = _month.GetWeekDayInitials(_culture);
        Render();
    }

    public IReadOnlyList<string> WeekDayInitials { get; }

    /// <summary>Back to the current month (called each time the popup opens).</summary>
    [RelayCommand]
    public void ShowToday()
    {
        _month = CreateCurrentMonth();
        Render();
    }

    [RelayCommand]
    private void Previous()
    {
        _month = _month.Previous();
        Render();
    }

    [RelayCommand]
    private void Next()
    {
        _month = _month.Next();
        Render();
    }

    private CalendarMonth CreateCurrentMonth() =>
        CalendarMonth.ForToday(DateOnly.FromDateTime(_clock.Now.DateTime), _culture.DateTimeFormat.FirstDayOfWeek);

    private void Render()
    {
        var today = _clock.Now.DateTime;
        Title = _month.GetTitle(_culture);
        TodayText = Capitalize(today.ToString("D", _culture));
        IsShowingCurrentMonth = _month.ContainsToday;
        Days = _month.Days
            .Select(d => new CalendarDayItem(
                d.Date.Day.ToString(_culture),
                d.IsInDisplayedMonth,
                d.IsToday,
                d.IsWeekend,
                Capitalize(d.Date.ToDateTime(TimeOnly.MinValue).ToString("D", _culture))))
            .ToArray();
    }

    private string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], _culture) + text[1..];
}
