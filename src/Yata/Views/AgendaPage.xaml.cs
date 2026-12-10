using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Yata.Helpers;
using Yata.Services;

namespace Yata.Views;

/// <summary>One line of the agenda: an event, or a day divider.</summary>
public sealed record AgendaRow(string Time, string Title, string Detail, string? MeetingUrl, bool IsNow, bool IsPast, bool IsHeader = false)
{
    public bool HasMeeting => MeetingUrl != null;
}

public partial class AgendaPage : UserControl
{

    // "Ongoing" and "past" drift with the clock, so the list is rebuilt while it's on screen.
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(30) };
    private GoogleCalendar? _calendar;
    private AppStore? _store;

    // The month grid. _month is the 1st of the month shown; _selected the day listed on the right.
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _selected = DateTime.Today;
    private DateTime _today = DateTime.Today;
    // Months outside the calendar's regular fetch, read when browsed to; dropped when the calendar changes.
    private readonly Dictionary<DateTime, IReadOnlyList<CalendarEvent>> _months = new();
    private readonly HashSet<DateTime> _loading = new();
    // Months that couldn't be read, and when to try again: no retry loop while offline or signed out.
    private readonly Dictionary<DateTime, DateTime> _failed = new();
    private static readonly TimeSpan RetryFailedMonth = TimeSpan.FromMinutes(1);
    // Bumped when the calendar changes, so a fetch started before it can't refill the cache.
    private int _generation;

    public AgendaPage()
    {
        InitializeComponent();
        _refresh.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Refresh();
                _refresh.Start();
            }
            else
            {
                _refresh.Stop();
            }
        };
    }

    public void Attach(GoogleCalendar calendar, AppStore store)
    {
        _calendar = calendar;
        _store = store;
        calendar.Changed += () =>
        {
            _generation++;
            _months.Clear();
            _loading.Clear();
            _failed.Clear();
            Refresh();
        };
        BuildWeekdays();
        Refresh();
    }

    /// <summary>Month grid on the left, or only the list; the last choice is kept in the settings.</summary>
    public bool ShowsMonth => _store?.Settings.AgendaMonthGrid == true;

    /// <summary>The header's grid/list button.</summary>
    public void ToggleView()
    {
        if (_store == null)
            return;
        _store.Settings.AgendaMonthGrid = !_store.Settings.AgendaMonthGrid;
        _store.SaveSoon();
        // Either way, back to today: the list has no selected day.
        _selected = _today;
        _month = FirstOf(_today);
        Refresh();
    }

    private void Refresh()
    {
        if (_calendar == null)
            return;

        var now = DateTime.Now;
        bool connected = _calendar.Status == CalendarStatus.Connected;
        if (now.Date != _today)
        {
            // Past midnight: today moves, and a selection still on "today" follows it.
            if (_selected == _today)
                _selected = now.Date;
            _today = now.Date;
        }

        // Signed out, connecting or list view: no month, and the message centered across the whole page.
        bool grid = connected && ShowsMonth;
        MonthPanel.Visibility = grid ? Visibility.Visible : Visibility.Collapsed;
        MonthColumn.Width = grid ? new GridLength(212) : new GridLength(0);
        GapColumn.Width = grid ? new GridLength(12) : new GridLength(0);
        if (grid)
            BuildMonth();

        List<AgendaRow> rows;
        if (!connected)
            rows = new List<AgendaRow>();
        else if (!grid || _selected == _today)
            rows = BuildRows(_calendar.Events, now); // Today: what's left today, then the days after.
        else
            rows = BuildDayRows(EventsFor(_selected) ?? Array.Empty<CalendarEvent>(), _selected, now);

        List.ItemsSource = rows;
        ListScroll.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (rows.Count == 0)
            ShowEmpty(now);
    }

    // ---- Month grid ---------------------------------------------------------------------

    private static DateTime FirstOf(DateTime day) => new(day.Year, day.Month, 1);

    /// <summary>The events of the month holding the day; null while that month loads.</summary>
    private IReadOnlyList<CalendarEvent>? EventsFor(DateTime day)
    {
        var month = FirstOf(day);
        if (_calendar == null)
            return null;
        if (_calendar.Covers(month))
            return _calendar.Events;
        if (_months.TryGetValue(month, out var events))
            return events;
        if (_failed.TryGetValue(month, out var retryAt) && DateTime.Now < retryAt)
            return null;
        if (_loading.Add(month))
            _ = LoadMonthAsync(month);
        return null;
    }

    /// <summary>The month holding the day couldn't be read and isn't being read again yet.</summary>
    private bool MonthFailed(DateTime day) => _failed.ContainsKey(FirstOf(day)) && !_loading.Contains(FirstOf(day));

    private async Task LoadMonthAsync(DateTime month)
    {
        int generation = _generation;
        // Never finish inside the Refresh that asked for it, even when the answer is immediate.
        await Task.Yield();
        var events = await _calendar!.FetchMonthAsync(month);
        if (generation != _generation)
            return; // The calendar changed meanwhile: this answer is for the old selection.
        _loading.Remove(month);
        if (events != null)
        {
            _months[month] = events;
            _failed.Remove(month);
        }
        else
        {
            _failed[month] = DateTime.Now + RetryFailedMonth;
        }
        // Safe on failure too: the month is now marked failed, so this Refresh doesn't fetch again.
        if (_month == month || FirstOf(_selected) == month)
            Refresh();
    }

    // The week starts where Windows' regional format says, not where the app's language would.
    private static DayOfWeek FirstDayOfWeek => CalendarMonth.FirstDay(CultureInfo.CurrentCulture);

    private void BuildWeekdays()
    {
        WeekdayRow.Children.Clear();
        var names = Lang.Culture.DateTimeFormat.ShortestDayNames;
        for (int i = 0; i < 7; i++)
        {
            string name = names[((int)FirstDayOfWeek + i) % 7];
            WeekdayRow.Children.Add(new TextBlock
            {
                Text = name.Length > 2 ? name[..2] : name,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("TextSecondary"),
            });
        }
    }

    private static readonly Brush SelectedFill = Frozen(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void BuildMonth()
    {
        string title = _month.ToString("MMMM yyyy", Lang.Culture);
        MonthTitle.Text = char.ToUpper(title[0], Lang.Culture) + title[1..];

        var events = EventsFor(_month);
        var busy = events == null ? new HashSet<DateTime>() : CalendarMonth.BusyDays(events);
        var primary = (Brush)FindResource("TextPrimary");
        var secondary = (Brush)FindResource("TextSecondary");
        var notch = (Brush)FindResource("NotchBrush");

        DayGrid.Children.Clear();
        foreach (var day in CalendarMonth.Days(_month, FirstDayOfWeek))
        {
            bool isToday = day == _today;
            bool inMonth = day.Month == _month.Month;
            var text = new TextBlock
            {
                Text = day.Day.ToString(CultureInfo.InvariantCulture),
                FontFamily = (FontFamily)FindResource("UiFont"),
                FontSize = 12,
                FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var content = new Grid { Width = 28, Height = 28 };
            content.Children.Add(text);
            if (busy.Contains(day))
            {
                content.Children.Add(new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Fill = isToday ? notch : primary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, 2),
                });
            }

            var cell = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 28,
                Height = 28,
                Content = content,
                Tag = day,
                Foreground = isToday ? notch : inMonth ? primary : secondary,
                Opacity = inMonth || isToday ? 1 : 0.55,
                Background = isToday ? primary : day == _selected ? SelectedFill : Brushes.Transparent,
                ToolTip = day.ToString("D", Lang.Culture),
            };
            cell.Click += OnDayClick;
            DayGrid.Children.Add(cell);
        }
    }

    private void OnDayClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DateTime day })
        {
            _selected = day;
            _month = FirstOf(day); // A greyed day from the month before or after: go there.
            Refresh();
        }
        e.Handled = true;
    }

    private void ShowMonth(int delta)
    {
        _month = _month.AddMonths(delta);
        Refresh();
    }

    private void OnPreviousMonth(object sender, RoutedEventArgs e)
    {
        ShowMonth(-1);
        e.Handled = true;
    }

    private void OnNextMonth(object sender, RoutedEventArgs e)
    {
        ShowMonth(1);
        e.Handled = true;
    }

    private void OnMonthWheel(object sender, MouseWheelEventArgs e)
    {
        ShowMonth(e.Delta > 0 ? -1 : 1);
        e.Handled = true;
    }

    private void OnMonthTitleClick(object sender, MouseButtonEventArgs e)
    {
        _selected = _today;
        _month = FirstOf(_today);
        Refresh();
        e.Handled = true;
    }

    /// <summary>A day other than today: its date as the header, then its events.</summary>
    internal static List<AgendaRow> BuildDayRows(IEnumerable<CalendarEvent> events, DateTime day, DateTime now)
    {
        var rows = new List<AgendaRow>();
        var list = CalendarMonth.On(events, day);
        if (list.Count == 0)
            return rows;
        rows.Add(new AgendaRow("", day.ToString(Strings.Format_WeekdayDate, Lang.Culture), "", null, false, false, IsHeader: true));
        foreach (var e in list)
        {
            bool past = !e.AllDay && e.End <= now;
            bool ongoing = e.IsOngoing(now);
            string detail = e.AllDay ? Strings.Agenda_AllDay
                          : ongoing ? string.Format(Strings.Agenda_NowUntil, e.End)
                          : past ? string.Format(Strings.Agenda_Ended, e.End)
                          : string.Format(Strings.Agenda_Until, e.End);
            rows.Add(new AgendaRow(e.AllDay ? "—" : e.Start.ToString("HH:mm"), e.Title, detail, e.MeetingUrl, ongoing, past));
        }
        return rows;
    }

    private void ShowEmpty(DateTime now)
    {
        var (text, button, frame) = _calendar!.Status switch
        {
            CalendarStatus.NotConfigured => (Strings.Agenda_NotConfigured, null, RavenFrame.Perch),
            CalendarStatus.Connecting => (Strings.Agenda_Connecting, Strings.Common_Cancel, RavenFrame.Perch),
            CalendarStatus.NeedsReconnect => (_calendar.Error ?? Strings.Agenda_ConnectAgain, Strings.Google_Reconnect, RavenFrame.Perch),
            CalendarStatus.SignedOut => (_calendar.Error ?? Strings.Agenda_SignedOut, Strings.Agenda_Connect, RavenFrame.Perch),
            _ when _calendar.Error != null => (_calendar.Error, null, RavenFrame.Perch),
            // Not "nothing on" while the month is still unknown.
            _ when ShowsMonth && _selected != _today && EventsFor(_selected) == null =>
                MonthFailed(_selected) ? (Strings.Agenda_MonthFailed, (string?)null, RavenFrame.Perch)
                                       : (Strings.Agenda_MonthLoading, (string?)null, RavenFrame.Perch),
            _ when ShowsMonth && _selected != _today => (string.Format(Lang.Culture, Strings.Agenda_NothingOn, _selected), (string?)null, RavenFrame.Sleep),
            _ => (now.Hour >= 18 ? Strings.Agenda_NothingLeft : Strings.Agenda_Free, (string?)null, RavenFrame.Sleep),
        };

        EmptyText.Text = text;
        EmptyRaven.Frame = frame;
        EmptyButton.Content = button;
        EmptyButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Today's events that haven't ended long ago, then each later day under its own divider.</summary>
    internal static List<AgendaRow> BuildRows(IEnumerable<CalendarEvent> events, DateTime now)
    {
        var rows = new List<AgendaRow>();
        var today = now.Date;
        // Keep the last hour's events: "what was that meeting?" right after it ends.
        var visible = events.Where(e => e.AllDay ? e.End > today : e.End > now.AddHours(-1)).ToList();

        // Started earlier and still on (a multi-day event): under today. Otherwise under its own day,
        // all-day ones included (a holiday next week belongs to next week).
        foreach (var group in visible.GroupBy(e => e.Start < today ? today : e.Start.Date).OrderBy(g => g.Key))
        {
            if (group.Key != today)
                rows.Add(new AgendaRow("", group.Key == today.AddDays(1) ? Strings.Agenda_Tomorrow : group.Key.ToString(Strings.Format_WeekdayDate, Lang.Culture), "", null,
                    false, false, IsHeader: true));

            foreach (var e in group.OrderBy(e => !e.AllDay).ThenBy(e => e.Start))
            {
                bool past = !e.AllDay && e.End <= now;
                bool ongoing = e.IsOngoing(now);
                string detail = e.AllDay ? Strings.Agenda_AllDay
                              : ongoing ? string.Format(Strings.Agenda_NowUntil, e.End)
                              : past ? string.Format(Strings.Agenda_Ended, e.End)
                              : e.Start - now <= TimeSpan.FromHours(2) && e.Start.Date == today
                                  ? string.Format(Strings.Agenda_SoonUntil, CalendarReminders.Until(e.Start, now), e.End)
                                  : string.Format(Strings.Agenda_Until, e.End);
                rows.Add(new AgendaRow(e.AllDay ? "—" : e.Start.ToString("HH:mm"), e.Title, detail, e.MeetingUrl, ongoing, past));
            }
        }
        return rows;
    }

    private void OnEmptyButton(object sender, RoutedEventArgs e)
    {
        if (_calendar == null)
            return;
        if (_calendar.Status == CalendarStatus.Connecting)
            _calendar.CancelConnect();
        else
            _ = _calendar.ConnectAsync();
    }

    private void OnJoin(object sender, RoutedEventArgs e)
    {
        // Links were checked when the event was read: https only.
        if (sender is FrameworkElement { DataContext: AgendaRow { MeetingUrl: string url } })
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception)
            {
                // No browser registered; nothing sensible to do from the notch.
            }
        }
    }
}
