using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Threading;
using Yata.Helpers;

namespace Yata.Services;

public enum MaximizedNotchBehavior
{
    Hide,
    StepAside,
    AlwaysShow
}

public enum NotchExpansionMode
{
    Hover,
    Click,
    Always
}

public enum NotchMouseMode
{
    Interactive,
    ClickThroughWhenIdle
}

public enum NetworkSpeedUnitMode
{
    BytesAuto,
    BitsAuto,
    FixedMBs,
    FixedMbps
}

public sealed class StoreData
{
    public const int CurrentSchema = 1;
    public int SchemaVersion { get; set; } = CurrentSchema;

    public SettingsData Settings { get; set; } = new();
    public WaterData Water { get; set; } = new();
    public FocusData Focus { get; set; } = new();
    public List<TaskData> Tasks { get; set; } = new();
    public List<string> TaskDeletes { get; set; } = new();
    public List<string> Shelf { get; set; } = new();
    public UpdateData Updates { get; set; } = new();

    internal bool Normalize()
    {
        if (SchemaVersion < CurrentSchema)
            SchemaVersion = CurrentSchema;
        string before = JsonSerializer.Serialize(this);
        Settings ??= new SettingsData();
        Water ??= new WaterData();
        Focus ??= new FocusData();
        Updates ??= new UpdateData();
        Tasks = (Tasks ?? new()).Where(t => t != null).ToList();
        foreach (var task in Tasks)
            task.Text ??= "";
        TaskDeletes = (TaskDeletes ?? new()).Where(id => !string.IsNullOrEmpty(id)).ToList();
        Shelf = (Shelf ?? new()).Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
        Water.Days ??= new();
        Focus.Days ??= new();

        var s = Settings;
        s.HoverDelayMs = Math.Clamp(s.HoverDelayMs, 0, 1000);
        s.NotchOpacityPercent = Math.Clamp(s.NotchOpacityPercent, 30, 100);
        if (!Enum.IsDefined(s.MaximizedBehavior))
            s.MaximizedBehavior = MaximizedNotchBehavior.Hide;
        if (!Enum.IsDefined(s.ExpansionMode))
            s.ExpansionMode = NotchExpansionMode.Hover;
        if (!Enum.IsDefined(s.MouseMode))
            s.MouseMode = NotchMouseMode.Interactive;
        if (!Enum.IsDefined(s.NetworkSpeedUnit))
            s.NetworkSpeedUnit = NetworkSpeedUnitMode.BytesAuto;
        s.CalendarReminderMinutes = Math.Clamp(s.CalendarReminderMinutes, 0, 30);
        s.FocusMinutes = Math.Clamp(s.FocusMinutes, 5, 120);
        s.ShortBreakMinutes = Math.Clamp(s.ShortBreakMinutes, 1, 30);
        s.LongBreakMinutes = Math.Clamp(s.LongBreakMinutes, 5, 60);
        s.SessionsPerCycle = Math.Clamp(s.SessionsPerCycle, 2, 8);
        s.FocusGoalMinutes = Math.Clamp(s.FocusGoalMinutes, 15, 600);
        s.CompanionIdleMinutes = Math.Clamp(s.CompanionIdleMinutes, 1, 30);
        s.CompanionSleepMinutes = Math.Clamp(s.CompanionSleepMinutes, 2, 120);
        Water.GoalMl = Math.Clamp(Water.GoalMl, 500, 5000);
        Water.CupMl = Math.Clamp(Water.CupMl, 50, 1000);
        Water.ReminderMinutes = Math.Clamp(Water.ReminderMinutes, 1, 240);

        return JsonSerializer.Serialize(this) != before;
    }
}

public sealed class UpdateData
{
    public DateTime? LastCheck { get; set; }
    public string? Latest { get; set; }
    public string? Announced { get; set; }
}

public sealed class SettingsData
{
    // General
    public string? Language { get; set; }
    public bool HideInFullscreen { get; set; } = true;
    public MaximizedNotchBehavior MaximizedBehavior { get; set; } = MaximizedNotchBehavior.Hide;
    public NotchExpansionMode ExpansionMode { get; set; } = NotchExpansionMode.Hover;
    public int NotchOpacityPercent { get; set; } = 100;
    public NotchMouseMode MouseMode { get; set; } = NotchMouseMode.Interactive;
    public bool HideFromCapture { get; set; } = true;
    public int HoverDelayMs { get; set; } = 140;
    public bool CalmMotion { get; set; }
    public bool UseArtworkAccent { get; set; } = true;
    public string? Monitor { get; set; }
    public bool HotkeyEnabled { get; set; } = true;
    public bool JumpHotkeyEnabled { get; set; }
    public bool MicHotkeyEnabled { get; set; }

    // Network Speed
    public bool ShowNetworkSpeed { get; set; } = true;
    public NetworkSpeedUnitMode NetworkSpeedUnit { get; set; } = NetworkSpeedUnitMode.BytesAuto;

    // Media
    public bool LyricsEnabled { get; set; } = true;

    // Updates
    public bool UpdateCheckEnabled { get; set; }

    // Calendar (Google)
    public int CalendarReminderMinutes { get; set; } = 5;
    public bool CalendarInCompact { get; set; } = true;
    public List<string>? CalendarIds { get; set; }

    // Tasks (Google Tasks, two-way)
    public bool TasksSyncEnabled { get; set; }
    public string? TasksListId { get; set; }
    public string? TasksListName { get; set; }

    // Weather (Open-Meteo)
    public bool WeatherEnabled { get; set; }
    public string? WeatherPlace { get; set; }
    public double? WeatherLatitude { get; set; }
    public double? WeatherLongitude { get; set; }
    public bool WeatherRainAlerts { get; set; } = true;

    // Notices
    public bool SoundsEnabled { get; set; } = true;
    public bool QuietDuringCalls { get; set; } = true;
    public bool HudVolume { get; set; } = true;
    public bool HudBrightness { get; set; } = true;
    public bool HudPower { get; set; } = true;
    public bool HudAudioDevice { get; set; } = true;
    public bool HudCapsLock { get; set; } = true;
    public bool HudKeyboardLayout { get; set; } = true;
    public bool HudNetwork { get; set; } = true;
    public bool HudPrivacy { get; set; } = true;

    // Activities
    public bool ActivitiesEnabled { get; set; } = true;

    // Focus
    public int FocusMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public int SessionsPerCycle { get; set; } = 4;
    public bool PauseFocusWhenAway { get; set; } = true;
    public int FocusGoalMinutes { get; set; } = 120;

    // Yata
    public bool CompanionEnabled { get; set; } = true;
    public int CompanionIdleMinutes { get; set; } = 2;
    public int CompanionSleepMinutes { get; set; } = 10;
    public bool AwaySummaryEnabled { get; set; } = true;

    public bool Shows(HudKind kind) => kind switch
    {
        HudKind.Volume => HudVolume,
        HudKind.Brightness => HudBrightness,
        HudKind.Power => HudPower,
        HudKind.AudioDevice => HudAudioDevice,
        HudKind.CapsLock => HudCapsLock,
        HudKind.KeyboardLayout => HudKeyboardLayout,
        HudKind.Network => HudNetwork,
        HudKind.Privacy => HudPrivacy,
        HudKind.Activity => ActivitiesEnabled,
        _ => true,
    };
}

public sealed class FocusData
{
    public Dictionary<string, int> Days { get; set; } = new();
    public Guid? TaskId { get; set; }
}

public sealed class WaterData
{
    public int GoalMl { get; set; } = 2000;
    public int CupMl { get; set; } = 250;
    public int ReminderMinutes { get; set; } = 60;
    public bool RemindersEnabled { get; set; }
    public DateTime? LastDrink { get; set; }
    public Dictionary<string, int> Days { get; set; } = new();
}

public sealed class TaskData
{
    public Guid Id { get; set; }
    public string Text { get; set; } = "";
    public bool Done { get; set; }
    public DateTime? Due { get; set; }
    public bool DueAllDay { get; set; }
    public bool Reminded { get; set; }
    public string? GoogleId { get; set; }
    public bool Dirty { get; set; }
}

public sealed class AppStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string _path;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _readOnly;
    private bool _saveFailing;

    public StoreData Data { get; }

    public SettingsData Settings => Data.Settings;

    public bool RecoveredFromDamage { get; private init; }

    public bool IsNew { get; private init; }

    public event Action? SettingsChanged;

    public void NotifySettingsChanged()
    {
        SaveSoon();
        SettingsChanged?.Invoke();
    }

    private AppStore(string path, StoreData data)
    {
        _path = path;
        Data = data;
        _saveTimer.Tick += (_, _) => SaveNow();
    }

    public static AppStore Load() => Load(Path.Combine(AppPaths.DataDir, "data.json"));

    internal static AppStore Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new AppStore(path, new StoreData()) { IsNew = true };
            var data = JsonSerializer.Deserialize<StoreData>(File.ReadAllText(path), Options) ?? new StoreData();
            if (data.Normalize())
                Log.Warn("store", "data.json tinha partes faltando ou fora da faixa; corrigidas com os padrões");
            return new AppStore(path, data);
        }
        catch (JsonException ex)
        {
            Log.Error("store", "data.json ilegível; guardado como data.json.bad", ex);
            TryBackup(path);
            return new AppStore(path, new StoreData()) { RecoveredFromDamage = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("store", "data.json inacessível; nada será gravado nesta sessão", ex);
            return new AppStore(path, new StoreData()) { _readOnly = true };
        }
    }

    internal static AppStore InMemory() =>
        new(Path.Combine(Path.GetTempPath(), "yata-tests", "unused.json"), new StoreData());

    public void SaveSoon()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        _saveTimer.Stop();
        if (_readOnly)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, Data, Options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, _path, overwrite: true);
            _saveFailing = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_saveFailing)
                Log.Warn("store", "Falha ao gravar data.json", ex);
            _saveFailing = true;
        }
    }

    private static void TryBackup(string path)
    {
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("store", "Não foi possível guardar a cópia data.json.bad", ex);
        }
    }
}