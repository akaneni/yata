using System.Globalization;
using System.Linq;
using Yata.Services;
using Yata.Views;

namespace Yata.Tests;

/// <summary>The Agenda's month grid.</summary>
public class CalendarMonthTests
{
    [Fact]
    public void December_2026_starts_on_monday_30_november()
    {
        var days = CalendarMonth.Days(new DateTime(2026, 12, 1), DayOfWeek.Monday);
        Assert.Equal(42, days.Length);
        Assert.Equal(new DateTime(2026, 11, 30), days[0]);
        Assert.Equal(new DateTime(2027, 1, 10), days[^1]);
    }

    [Fact]
    public void Sunday_first_weeks_shift_by_one()
    {
        var days = CalendarMonth.Days(new DateTime(2026, 12, 1), DayOfWeek.Sunday);
        Assert.Equal(new DateTime(2026, 11, 29), days[0]);
    }

    [Theory]
    [InlineData("en-US", DayOfWeek.Sunday)]
    [InlineData("pt-BR", DayOfWeek.Sunday)]
    [InlineData("en-GB", DayOfWeek.Monday)]
    [InlineData("de-DE", DayOfWeek.Monday)]
    public void Week_starts_on_the_culture_first_day(string name, DayOfWeek first)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        Assert.Equal(first, CalendarMonth.FirstDay(culture));
        Assert.Equal(first, CalendarMonth.Days(new DateTime(2026, 12, 1), culture)[0].DayOfWeek);
    }

    [Fact]
    public void Sunday_first_culture_starts_december_2026_on_29_november()
    {
        var days = CalendarMonth.Days(new DateTime(2026, 12, 1), CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(new DateTime(2026, 11, 29), days[0]);
        Assert.Equal(new DateTime(2027, 1, 9), days[^1]);
    }

    [Fact]
    public void Monday_first_culture_starts_december_2026_on_30_november()
    {
        var days = CalendarMonth.Days(new DateTime(2026, 12, 1), CultureInfo.GetCultureInfo("de-DE"));
        Assert.Equal(new DateTime(2026, 11, 30), days[0]);
    }

    [Fact]
    public void Culture_follows_a_custom_first_day()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.DateTimeFormat.FirstDayOfWeek = DayOfWeek.Saturday;
        Assert.Equal(new DateTime(2026, 11, 28), CalendarMonth.Days(new DateTime(2026, 12, 1), culture)[0]);
    }

    [Fact]
    public void Month_starting_on_first_weekday_begins_on_the_1st()
    {
        // 1 February 2027 is a Monday.
        Assert.Equal(new DateTime(2027, 2, 1), CalendarMonth.Days(new DateTime(2027, 2, 1), DayOfWeek.Monday)[0]);
    }

    [Fact]
    public void Month_grid_is_off_by_default_and_survives_a_save()
    {
        Assert.False(new SettingsData().AgendaMonthGrid); // The plain list stays for whoever had it.
        var data = new StoreData();
        data.Settings.AgendaMonthGrid = true;
        var back = System.Text.Json.JsonSerializer.Deserialize<StoreData>(System.Text.Json.JsonSerializer.Serialize(data))!;
        Assert.True(back.Settings.AgendaMonthGrid);
    }

    [Fact]
    public void Busy_days_cover_all_day_spans_but_not_the_exclusive_end()
    {
        var busy = CalendarMonth.BusyDays(new[]
        {
            new CalendarEvent("gp", "GP", new DateTime(2026, 12, 4), new DateTime(2026, 12, 7), true, null),
            new CalendarEvent("m", "Late", new DateTime(2026, 12, 10, 22, 0, 0), new DateTime(2026, 12, 11), false, null),
        });
        Assert.Equal(new[] { 4, 5, 6, 10 }, busy.Select(d => d.Day).OrderBy(d => d));
    }

    [Fact]
    public void Events_on_a_day_list_all_day_first()
    {
        var day = new DateTime(2026, 12, 5);
        var list = CalendarMonth.On(new[]
        {
            new CalendarEvent("r", "Race", day.AddHours(14), day.AddHours(16), false, null),
            new CalendarEvent("gp", "GP weekend", day.AddDays(-1), day.AddDays(2), true, null),
            new CalendarEvent("x", "Next day", day.AddDays(1).AddHours(9), day.AddDays(1).AddHours(10), false, null),
        }, day);
        Assert.Equal(new[] { "GP weekend", "Race" }, list.Select(e => e.Title));
    }

    [Fact]
    public void Day_rows_start_with_the_date_header()
    {
        var day = new DateTime(2026, 12, 5);
        var rows = AgendaPage.BuildDayRows(new[]
        {
            new CalendarEvent("r", "Race", day.AddHours(14), day.AddHours(16), false, null),
        }, day, new DateTime(2026, 12, 2, 9, 0, 0));
        Assert.True(rows[0].IsHeader);
        Assert.Equal("Race", rows[1].Title);
        Assert.Equal("14:00", rows[1].Time);
        Assert.Empty(AgendaPage.BuildDayRows(System.Array.Empty<CalendarEvent>(), day, day));
    }
}
