using System;
using System.Collections.Generic;
using System.Globalization;

namespace Yata.Services;

/// <summary>The Agenda month grid's arithmetic, apart from the view so it can be tested.</summary>
public static class CalendarMonth
{
    public const int Cells = 42; // Six weeks: every month fits, and the grid never changes height.

    /// <summary>The week's first day as the culture has it (Sunday in en-US and pt-BR, Monday in most of Europe).</summary>
    public static DayOfWeek FirstDay(CultureInfo culture) => culture.DateTimeFormat.FirstDayOfWeek;

    /// <summary>The 42 days shown for a month, starting on the culture's first day of the week.</summary>
    public static DateTime[] Days(DateTime month, CultureInfo culture) => Days(month, FirstDay(culture));

    /// <summary>The 42 days shown for a month, starting on the week's first day.</summary>
    public static DateTime[] Days(DateTime month, DayOfWeek firstDay)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        int back = ((int)first.DayOfWeek - (int)firstDay + 7) % 7;
        var start = first.AddDays(-back);
        var days = new DateTime[Cells];
        for (int i = 0; i < Cells; i++)
            days[i] = start.AddDays(i);
        return days;
    }

    /// <summary>
    /// Every day something is on. All-day events end at midnight of the day after (Google's exclusive
    /// end); a timed event ending exactly at midnight doesn't mark the next day.
    /// </summary>
    public static HashSet<DateTime> BusyDays(IEnumerable<CalendarEvent> events)
    {
        var days = new HashSet<DateTime>();
        foreach (var e in events)
        {
            var last = e.AllDay ? e.End.Date.AddDays(-1) : (e.End > e.Start ? e.End.AddTicks(-1) : e.Start).Date;
            int span = 0;
            for (var d = e.Start.Date; d <= last && span < 62; d = d.AddDays(1), span++)
                days.Add(d);
        }
        return days;
    }

    /// <summary>The events on one day, all-day ones first.</summary>
    public static List<CalendarEvent> On(IEnumerable<CalendarEvent> events, DateTime day)
    {
        var list = new List<CalendarEvent>();
        var next = day.Date.AddDays(1);
        foreach (var e in events)
        {
            if (e.Start < next && (e.End > day.Date || e.Start >= day.Date))
                list.Add(e);
        }
        list.Sort((a, b) => a.AllDay != b.AllDay ? (a.AllDay ? -1 : 1) : a.Start.CompareTo(b.Start));
        return list;
    }
}
