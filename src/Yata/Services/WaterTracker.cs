using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Yata.Helpers;

namespace Yata.Services;

/// <summary>Daily water intake with periodic reminders while the goal isn't met.</summary>
public sealed class WaterTracker : IDisposable
{
    private const int FirstReminderHour = 8;
    private const int LastReminderHour = 22;
    private const int KeepDays = 60;

    private readonly AppStore _store;
    private readonly Func<DateTime> _clock;
    private readonly object _reminderLock = new();
    private Timer? _reminder;
    // Don't nag right after the app starts.
    private DateTime _lastReminder;

    public event Action? Changed;
    public event Action<HudMessage>? Message;

    /// <param name="clock">Current time; tests pass a fake one.</param>
    public WaterTracker(AppStore store, Func<DateTime>? clock = null)
    {
        _store = store;
        _clock = clock ?? (() => DateTime.Now);
        _lastReminder = _clock();
    }

    private WaterData Data => _store.Data.Water;
    private DateTime Today => _clock().Date;

    public int GoalMl => Data.GoalMl;
    public int CupMl => Data.CupMl;
    public int TodayMl => AmountOn(Today);

    public void Start()
    {
        lock (_reminderLock)
        {
            var poll = DevTestConfig.WaterPollInterval;
            _reminder ??= new Timer(_ => CheckReminder(), null, poll, poll);
            DevTestConfig.Trace("water", $"Started water timer (poll={poll.TotalSeconds:0}s, devTest={DevTestConfig.IsEnabled})");
        }
    }

    public void Stop()
    {
        lock (_reminderLock)
        {
            _reminder?.Dispose();
            _reminder = null;
        }
    }

    /// <summary>Re-check immediately after sleep/resume or system time change.</summary>
    public void Wake() => CheckReminder();

    public void Dispose() => Stop();

    /// <summary>Goal or cup size changed in the settings.</summary>
    public void ApplySettings() => Changed?.Invoke();

    public void Drink() => Add(Data.CupMl);

    public void Undo() => Add(-Data.CupMl);

    /// <summary>Oldest first, ending today.</summary>
    public IReadOnlyList<(DateTime Day, int Ml)> LastDays(int count) =>
        Enumerable.Range(0, count)
            .Select(i => Today.AddDays(i - count + 1))
            .Select(day => (day, AmountOn(day)))
            .ToList();

    private void Add(int ml)
    {
        int before = TodayMl;
        int today = Math.Max(0, before + ml);
        Data.Days[Key(Today)] = today;
        if (ml > 0)
            Data.LastDrink = _clock();
        Prune();
        _store.SaveSoon();
        Changed?.Invoke();

        // Shown once the notch closes, since drinking is logged with it open.
        if (before < GoalMl && today >= GoalMl)
            Message?.Invoke(new HudMessage(Glyphs.Water, Strings.Water_GoalReached, $"{today}/{GoalMl} ml", 1,
                DurationMs: 4000, Important: true, Celebrate: true, Tag: "water"));
    }

    /// <summary>One reminder check, as the minute timer does; for tests.</summary>
    internal void Poll() => CheckReminder();

    private void CheckReminder()
    {
        HudMessage? msg = null;
        lock (_reminderLock)
        {
            var now = _clock();
            bool devTest = DevTestConfig.IsEnabled;
            DevTestConfig.Trace("water", $"Tick at {now:HH:mm:ss} (enabled={Data.RemindersEnabled}, today={TodayMl}/{GoalMl}ml)");

            if (!Data.RemindersEnabled)
            {
                DevTestConfig.Trace("water", "Skipped: reminders disabled in settings.");
                return;
            }
            if (!devTest && (now.Hour < FirstReminderHour || now.Hour >= LastReminderHour))
            {
                DevTestConfig.Trace("water", $"Skipped: outside active hours ({FirstReminderHour}:00-{LastReminderHour}:00).");
                return;
            }
            if (TodayMl >= GoalMl)
            {
                DevTestConfig.Trace("water", "Skipped: daily water goal already reached.");
                return;
            }

            var interval = DevTestConfig.WaterReminderInterval(Data.ReminderMinutes);
            var dayStart = devTest ? DateTime.MinValue : now.Date.AddHours(FirstReminderHour);
            var since = new[] { dayStart, _lastReminder, Data.LastDrink ?? DateTime.MinValue }.Max();
            var elapsed = now - since;
            if (elapsed < interval)
            {
                DevTestConfig.Trace("water", $"Not due yet ({elapsed.TotalSeconds:0}s / {interval.TotalSeconds:0}s).");
                return;
            }

            _lastReminder = now;
            // Durable important reminder: no Expires so it is never silently discarded while waiting.
            // Newer water reminders replace older pending ones via Tag: "water".
            msg = new HudMessage(Glyphs.Water, Strings.Water_Reminder, $"{TodayMl}/{GoalMl} ml",
                (double)TodayMl / GoalMl, DurationMs: 4000, Important: true,
                Tag: "water", Expires: null);
            DevTestConfig.Trace("water", $"Created HUD message: '{msg.Text}' ({msg.Value}) Tag={msg.Tag}");
        }

        Message?.Invoke(msg);
    }

    private int AmountOn(DateTime day) => Data.Days.TryGetValue(Key(day), out int ml) ? ml : 0;

    private void Prune()
    {
        string oldest = Key(Today.AddDays(-KeepDays));
        foreach (var key in Data.Days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList())
            Data.Days.Remove(key);
    }

    private static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}