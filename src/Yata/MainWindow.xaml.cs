using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Yata.Helpers;
using Yata.Interop;
using Yata.Services;
using Yata.Views;
using Glyphs = Yata.Services.Glyphs;
using MediaState = Yata.Services.MediaState;

namespace Yata;

public partial class MainWindow : Window
{
    // Width of the concave "ears" that blend the notch into the top edge of the screen.
    private const double Ear = 10;

    private enum NotchPage { Media, Agenda, Focus, Water, Tasks, Shelf, Work }

    private static readonly Size CompactIdleWork = new(260, 32);
    private static readonly Size CompactIdleWorkWeather = new(290, 32);
    private static readonly Size CompactIdleWorkNetwork = new(345, 32);
    private static readonly Size CompactIdleWorkWeatherNetwork = new(375, 32);

    private readonly WorkTracker _work;
    private static readonly Size CompactIdle = new(170, 32);
    private static readonly Size CompactIdleTimer = new(250, 32);
    private static readonly Size CompactIdleWeather = new(220, 32);
    private static readonly Size CompactIdleTimerWeather = new(275, 32);
    private static readonly Size CompactIdleNetwork = new(265, 32);
    private static readonly Size CompactIdleTimerNetwork = new(335, 32);
    private static readonly Size CompactIdleTimerWeatherNetwork = new(365, 32);
    private static readonly Size CompactMedia = new(260, 32);
    private static readonly Size CompactLyrics = new(380, 32);
    private static readonly Size CompactEvent = new(300, 32);
    private static readonly Size CompactEventTimer = new(380, 32);
    private const double ExpandedWidth = 520;
    private static readonly Size ExpandedShort = new(ExpandedWidth, 196);
    private static readonly Size ExpandedTall = new(ExpandedWidth, 300);
    private static readonly TimeSpan UpcomingWindow = TimeSpan.FromMinutes(15);
    private static readonly Size CompactAmbient = new(130, 32);
    private const double NewsWidth = 460;
    private const int NewsMaxItems = 4;
    private const double HudMinWidth = 340;
    private const double HudPadding = 22;
    private const double HudHeight = 36;
    private const double CompactRadius = 12;
    private const double ExpandedRadius = 30;
    private const double PeekWidth = 8;
    private const double PeekHeight = 3;
    private const double PrivacyGap = 8;

    private readonly MediaService _media;
    private readonly DispatcherTimer _lyricsTimer = new();
    private readonly DispatcherTimer _hudTimer = new() { Interval = TimeSpan.FromMilliseconds(1800) };
    private readonly AudioWatcher _audio;
    private readonly MicrophoneMute _micMute;
    private readonly BrightnessWatcher _brightness;
    private readonly PowerWatcher _power;
    private readonly NetworkWatcher _network;
    private readonly KeyboardWatcher _keyboard = new();
    private readonly PrivacyWatcher _privacy;
    private readonly UpdateChecker _updates;
    private readonly AppStore _store = AppStore.Load();
    private readonly FocusTimer _focus;
    private readonly FocusLog _focusLog;
    private readonly WaterTracker _water;
    private readonly TaskList _tasks;
    private readonly Shelf _shelf;
    private readonly GoogleAccount _google = new();
    private readonly GoogleCalendar _calendar;
    private readonly GoogleTasks _googleTasks;
    private readonly WeatherService _weather;
    private readonly NetworkSpeedService _networkSpeed = new();
    private readonly PresenceTracker _presence;
    private readonly DispatcherTimer _newsTimer = new() { Interval = TimeSpan.FromSeconds(9) };
    private readonly RavenAnimator _ambientRaven;
    private readonly RavenAnimator _musicRaven;
    private readonly RavenAnimator _newsRaven;
    private readonly RavenAnimator _idleRaven;
    private readonly RavenAnimator _hudRaven;
    private readonly DispatcherTimer _titleReveal = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly SolidColorBrush _accent = new(ColorExtractor.Default);
    private readonly DispatcherTimer _hoverTimer = new();
    private readonly DispatcherTimer _clockTimer = new();
    private readonly DispatcherTimer _edgeHoverTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private readonly Spring _width = new(CompactIdle.Width, 0.1);
    private readonly Spring _height = new(CompactIdle.Height, 0.1);
    private readonly Spring _radius = new(CompactRadius, 0.1);
    private readonly Spring _expand = new(0, 0.002);
    // Blends the overlay (HUD or news) over the compact content.
    private readonly Spring _hud = new(0, 0.002);
    private readonly Spring _ambient = new(0, 0.002);
    // Smart Notch opacity & step-aside vertical offset springs.
    private readonly Spring _smartOpacity = new(1, 0.005);
    private readonly Spring _stepOffset = new(0, 0.05);

    private FullscreenWatcher? _fullscreen;
    private MediaState? _state;
    private bool _expanded;
    private bool _pendingExpand;
    private Point _hoverFrom;
    private const double HoverRestDistance = 8;
    private bool _peeking;
    private bool _animating;
    private bool _markExpandFrame;
    private TimeSpan _lastFrame;
    private bool _seeking;
    private Lyrics? _lyrics;
    private bool _hudActive;

    private NotchPage _page = NotchPage.Media;
    private bool _focusWasActive;
    private string? _upcomingText;
    private bool _keyboardMode;
    private IntPtr _previousForeground;
    private bool _dropHinting;

    private bool _fullscreenApp;
    private bool _maximizedOverlap;
    private bool _edgeRevealed;
    private DateTime _edgeLeaveDeadline = DateTime.MaxValue;
    private bool _isClickThrough;
    private bool _sessionLocked;
    private DateTime _pinnedUntil;
    private SettingsWindow? _settingsWindow;

    private bool _ambientShown;
    private bool _ambientLeaving;
    private bool _newsActive;
    private int _newsCount;
    private bool _overlayIsNews;

    public MainWindow()
    {
        StartupTimings.Mark("fields");
        Lang.Apply(_store.Settings.Language);
        Resources["AccentBrush"] = _accent;
        InitializeComponent();
        StartupTimings.Mark("InitializeComponent");

        _media = new MediaService(Dispatcher);
        _media.Changed += OnMediaChanged;
        _media.Changed += UpdatePlayerButtons;
        _media.SourcesChanged += UpdatePlayerButtons;

        _hoverTimer.Tick += OnHoverTimer;
        _edgeHoverTimer.Tick += OnEdgeHoverTick;
        _clockTimer.Tick += (_, _) =>
        {
            UpdateClock();
            RefreshProgress();
            CollapseIfCursorLeft();
            ScheduleClock();
        };
        _lyricsTimer.Tick += (_, _) => { UpdateLyricLine(); UpdateLyricsTimer(); };
        _hudTimer.Tick += (_, _) => HideHud();
        _titleReveal.Tick += (_, _) => { _titleReveal.Stop(); TitleMarquee.Run(); };

        _audio = new AudioWatcher(Dispatcher);
        _brightness = new BrightnessWatcher(Dispatcher);
        _power = new PowerWatcher(Dispatcher);
        _network = new NetworkWatcher(Dispatcher);
        _audio.Message += ShowHud;
        _brightness.Message += ShowHud;
        _power.Message += ShowHud;
        _network.Message += ShowHud;
        _network.Connected += WakeNetworkServices;
        _keyboard.Message += ShowHud;
        _privacy = new PrivacyWatcher(Dispatcher);
        _privacy.Changed += OnPrivacyChanged;
        _micMute = new MicrophoneMute(Dispatcher);
        _micMute.Changed += OnMicrophoneMuteChanged;
        _updates = new UpdateChecker(_store);
        _updates.Message += ShowHud;

        _focus = new FocusTimer(_store.Settings);
        _presence = new PresenceTracker(_store.Settings);
        _store.SettingsChanged += OnSettingsChanged;
        _water = new WaterTracker(_store);
        _tasks = new TaskList(_store);
        _shelf = new Shelf(_store);
        ShelfPage.Attach(_shelf);
        _ = _shelf.LoadAsync();
        _focus.Message += ShowHud;
        _water.Message += ShowHud;
        _tasks.Message += ShowHud;
        _focus.Changed += UpdateCompactTimer;
        _focus.Changed += UpdateHudPersistentInfo;
        _focusLog = new FocusLog(_store, _focus);
        WaterPage.Attach(_water);
        TasksPage.Attach(_tasks);
        _calendar = new GoogleCalendar(_store, _google);
        _googleTasks = new GoogleTasks(_store, _google, _tasks);
        _calendar.Message += ShowHud;
        _calendar.Changed += UpdateClock;
        AgendaPage.Attach(_calendar);
        FocusPage.Attach(_focus, _focusLog, _tasks, _calendar);
        _weather = new WeatherService(_store);
        _weather.Message += ShowHud;
        _weather.Changed += () => Dispatcher.Post("weather", UpdateWeather);
        _networkSpeed.Changed += () => Dispatcher.Post("network-speed", UpdateNetworkSpeed);
        WatchRefreshes();
        StartupTimings.Mark("services");

        // Work tracker: created before the first UpdateTargets() below, which reads _work.IsActive.
        _work = new WorkTracker(_store);
        _work.Message += ShowHud;
        _work.Tick += () => Dispatcher.Post("work-compact", UpdateCompactWork);
        _work.Changed += () => Dispatcher.Post("work-compact", () => { UpdateCompactWork(); UpdateTargets(); });
        WorkPage.Attach(_work);
        WorkPage.KeyboardRequested += EnterKeyboardMode;
        WorkPage.KeyboardReleased += ExitKeyboardMode;

        TasksPage.KeyboardRequested += EnterKeyboardMode;
        TasksPage.KeyboardReleased += ExitKeyboardMode;
        Deactivated += OnDeactivated;

        _ambientRaven = new RavenAnimator(AmbientRaven);
        _musicRaven = new RavenAnimator(MusicRaven);
        _newsRaven = new RavenAnimator(NewsRaven);
        _hudRaven = new RavenAnimator(HudRaven);
        _hudRavenLand.Tick += (_, _) => { _hudRavenLand.Stop(); _hudRaven.Land(); };
        _zzzTimer.Tick += (_, _) => StepZzz();
        BuildEqualizer();
        _idleRaven = new RavenAnimator(IdleRaven);
        _presence.IsSurelyPresent = () => (_fullscreenApp && !IsVisible) || _privacy.Current.Microphone.Count > 0;
        _presence.StateChanged += UpdateCompanion;
        _presence.WentAway += OnWentAway;
        _presence.Returned += OnReturned;
        _newsTimer.Tick += (_, _) => HideNews();

        SourceInitialized += OnSourceInitialized;
        ContentRendered += OnContentRendered;
        Loaded += OnLoaded;
        Closed += OnClosed;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        WatchMotionPreferences();
        DpiChanged += OnDpiChanged;

        CompactView.LayoutUpdated += (_, _) => BalanceCompact();
        UpdateClock();
        UpdateNetworkSpeed();
        if (Settings.ExpansionMode == NotchExpansionMode.Always)
            _expanded = true;
        UpdateTargets();
        ApplyFrame();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExtendedStyle(hwnd, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);

        PositionWindow();
        UpdateHotkey();
        ApplyCaptureExclusion();

        _fullscreen = new FullscreenWatcher(hwnd);
        _fullscreen.Changed += OnFullscreenChanged;
        _fullscreen.MaximizedOverlapChanged += OnMaximizedOverlapChanged;
        _fullscreen.Start();
        UpdateEdgeHoverWatcher();
        ApplyClickThroughState();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        StartupTimings.Mark("Loaded");
        StartService("clock", () => { ScheduleClock(); _clockTimer.Start(); });
        StartService("audio", _audio.Start);
        StartService("microphone-mute", () => { _micMute.Start(); UpdatePrivacy(); });
        StartService("keyboard", _keyboard.Start);
        StartService("presence", _presence.Start);
        _ = Dispatcher.InvokeAsync(StartRestOfServices, DispatcherPriority.ApplicationIdle);
        if (Bench != null)
        {
            StartBench(Bench);
            return;
        }
        try
        {
            await _media.InitializeAsync();
            StartupTimings.Mark("media");
        }
        catch (Exception ex)
        {
            Log.Warn("media", "Sessões de mídia do Windows indisponíveis", ex);
        }
    }

    private static readonly TimeSpan OnlineDelayAtLogon = TimeSpan.FromSeconds(15);

    internal bool StartedWithWindows { get; init; }

    private void StartRestOfServices()
    {
        StartService("brightness", _brightness.Start);
        StartService("power", _power.Start);
        StartService("network", _network.Start);
        StartService("network-speed", _networkSpeed.Start);
        StartService("privacy", _privacy.Start);
        StartService("water", _water.Start);
        StartService("tasks", _tasks.Start);
        StartService("work", _work.StartService);
        StartService("activities", StartActivities);

        if (!StartedWithWindows)
        {
            StartOnlineServices();
            return;
        }
        var wait = new DispatcherTimer { Interval = OnlineDelayAtLogon };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            StartOnlineServices();
        };
        wait.Start();
    }

    private void StartOnlineServices()
    {
        StartService("updates", _updates.Start);
        StartService("calendar", _calendar.Start);
        StartService("google-tasks", _googleTasks.Start);
        StartService("weather", _weather.Start);
    }

    private static void StartService(string name, Action start)
    {
        try
        {
            start();
        }
        catch (Exception ex)
        {
            Log.Error(name, "Não iniciou; o resto do Yata segue sem ele", ex);
        }
        StartupTimings.Mark(name);
    }

    private void OnContentRendered(object? sender, EventArgs e)
    {
        StartupTimings.Mark("first-frame");
        Log.Info("app", string.Create(CultureInfo.InvariantCulture,
            $"Yata {UpdateChecker.Current} aberto em {StartupTimings.SinceProcessStart:F0} ms ({Environment.OSVersion.Version})"));
        if (_store.RecoveredFromDamage)
            ShowHud(new HudMessage(Glyphs.Bell, Strings.Hud_DataUnreadable, Warning: true, DurationMs: 6000,
                Important: true));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.TimeChanged -= OnTimeChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        UnwatchMotionPreferences();
        _fullscreen?.Dispose();
        _clockTimer.Stop();
        _hoverTimer.Stop();
        _edgeHoverTimer.Stop();
        _lyricsTimer.Stop();
        _lyricsCts?.Cancel();
        _hudTimer.Stop();
        _hudRavenLand.Stop();
        _titleReveal.Stop();
        _audio.Dispose();
        _micMute.Dispose();
        _brightness.Dispose();
        _power.Dispose();
        _network.Dispose();
        _networkSpeed.Dispose();
        _keyboard.Dispose();
        _privacy.Dispose();
        _updates.Stop();
        _water.Dispose();
        _tasks.Stop();
        _work.Dispose();
        _calendar.Stop();
        _googleTasks.Stop();
        _weather.Dispose();
        _presence.Stop();
        _newsTimer.Stop();
        StopActivities();
        _store.SaveNow();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE && !_keyboardMode)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() is HotkeyId or JumpHotkeyId or MicHotkeyId)
        {
            handled = true;
            OnHotkey(wParam.ToInt32());
        }
        return IntPtr.Zero;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.Post("app", PositionWindow);

    private void PositionWindow()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = 0;
            return;
        }

        var display = Monitors.Resolve(Settings.Monitor);
        double scale = NativeMethods.ScaleAt(display.X + display.Width / 2, display.Y);
        int width = (int)Math.Round(Width * scale);
        NativeMethods.MoveWindow(hwnd, display.X + (display.Width - width) / 2, display.Y);
    }

    private void OnDpiChanged(object sender, DpiChangedEventArgs e) => Dispatcher.InvokeAsync(PositionWindow);

    private void OnFullscreenChanged(bool fullscreen)
    {
        _fullscreenApp = fullscreen;
        UpdateShown();
    }

    private void OnMaximizedOverlapChanged(bool overlap)
    {
        if (_maximizedOverlap == overlap)
            return;
        _maximizedOverlap = overlap;
        if (!overlap)
        {
            _edgeRevealed = false;
            _edgeLeaveDeadline = DateTime.MaxValue;
        }
        UpdateEdgeHoverWatcher();
        UpdateTargets();
    }

    private void OnTimeChanged(object? sender, EventArgs e) => Dispatcher.Post("app", () =>
    {
        TimeZoneInfo.ClearCachedData();
        Log.Info("app", "Relógio ou fuso horário mudou");
        UpdateClock();
        _calendar.Wake();
        _water.Wake();
        _weather.Wake();
    });

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            Dispatcher.Post("app", WakeNetworkServices);
    }

    private void WakeNetworkServices()
    {
        _calendar.Wake();
        _googleTasks.Wake();
        _weather.Wake();
        _water.Wake();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        bool? locked = e.Reason switch
        {
            SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect => true,
            SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect => false,
            _ => null,
        };
        if (locked is not { } value || value == _sessionLocked)
            return;
        _sessionLocked = value;
        Log.Info("app", value ? "Sessão bloqueada: notch em pausa" : "Sessão desbloqueada");
        UpdateShown();
    }

    private void UpdateShown()
    {
        if (_sessionLocked || _hiddenByUser || (_fullscreenApp && Settings.HideInFullscreen))
        {
            _hoverTimer.Stop();
            _edgeHoverTimer.Stop();
            SetExpanded(false);
            InterruptHud();
            Hide();
            SetEqualizer(false);
        }
        else if (!IsVisible)
        {
            Show();
            if (Settings.ExpansionMode == NotchExpansionMode.Always)
                SetExpanded(true);
            UpdateEdgeHoverWatcher();
            UpdateEqualizer();
            ShowNextHud();
        }
        UpdateLyricsTimer();
    }

    // ---- Smart Notch Visibility & Top-Edge Reveal -----------------------------------

    private bool HasTemporaryHold =>
        _expanded || _edgeRevealed || _newsActive || HasImportantHudActive || _keyboardMode || _dropHinting;

    private bool IsSmartHidden =>
        !_fullscreenApp &&
        _maximizedOverlap &&
        Settings.MaximizedBehavior == MaximizedNotchBehavior.Hide &&
        !HasTemporaryHold;

    private bool IsSmartSteppedAside =>
        !_fullscreenApp &&
        _maximizedOverlap &&
        Settings.MaximizedBehavior == MaximizedNotchBehavior.StepAside &&
        !HasTemporaryHold;

    private bool ShouldClickThrough =>
        IsSmartHidden ||
        (Settings.MouseMode == NotchMouseMode.ClickThroughWhenIdle &&
         !_expanded && !_edgeRevealed && !_newsActive && !HasImportantHudActive && !_keyboardMode && !_dropHinting);

    private void ApplyClickThroughState()
    {
        bool target = ShouldClickThrough;
        if (target == _isClickThrough)
            return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;
        _isClickThrough = target;
        NativeMethods.SetClickThrough(hwnd, target);
        Log.Info("smart-notch", target ? "Modo click-through ativo" : "Modo interativo ativo");
    }

    private void UpdateEdgeHoverWatcher()
    {
        bool needed = IsVisible &&
                      ((_maximizedOverlap && Settings.MaximizedBehavior != MaximizedNotchBehavior.AlwaysShow) ||
                       Settings.MouseMode == NotchMouseMode.ClickThroughWhenIdle);
        if (needed && !_edgeHoverTimer.IsEnabled)
            _edgeHoverTimer.Start();
        else if (!needed && _edgeHoverTimer.IsEnabled)
            _edgeHoverTimer.Stop();
    }

    private void OnEdgeHoverTick(object? sender, EventArgs e)
    {
        if (!IsVisible || !NativeMethods.GetCursorPos(out var cursor))
            return;

        var display = Monitors.Resolve(Settings.Monitor);
        double scale = NativeMethods.ScaleAt(display.X + display.Width / 2, display.Y);
        int centerX = display.X + display.Width / 2;
        int halfWidth = (int)Math.Ceiling((Math.Max(_width.Value, CompactIdle.Width) / 2.0 + 18) * scale);
        int triggerBottomY = display.Y + (int)Math.Ceiling(8 * scale);
        int activeBottomY = display.Y + (int)Math.Ceiling((Math.Max(_height.Value, 36) + 14) * scale);

        bool inHorizontalBand = cursor.X >= centerX - halfWidth && cursor.X <= centerX + halfWidth;
        bool atTopEdge = inHorizontalBand && cursor.Y >= display.Y && cursor.Y <= triggerBottomY;
        bool insideRevealedZone = (inHorizontalBand && cursor.Y >= display.Y && cursor.Y <= activeBottomY) || IsCursorOverNotch();

        if (!_edgeRevealed)
        {
            if (atTopEdge)
            {
                _edgeRevealed = true;
                _edgeLeaveDeadline = DateTime.MaxValue;
                Log.Info("smart-notch", "Notch revelado via borda superior");
                UpdateTargets();
            }
            return;
        }

        if (insideRevealedZone || _expanded || _dropHinting || _keyboardMode)
        {
            _edgeLeaveDeadline = DateTime.MaxValue;
            return;
        }

        if (_edgeLeaveDeadline == DateTime.MaxValue)
        {
            _edgeLeaveDeadline = DateTime.Now.AddMilliseconds(350);
            return;
        }

        if (DateTime.Now >= _edgeLeaveDeadline)
        {
            _edgeRevealed = false;
            _edgeLeaveDeadline = DateTime.MaxValue;
            UpdateTargets();
        }
    }

    // ---- Settings -------------------------------------------------------------------

    private SettingsData Settings => _store.Settings;

    public void OpenSettings()
    {
        if (Settings.ExpansionMode != NotchExpansionMode.Always)
            SetExpanded(false);
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(_store, _google, _calendar, _googleTasks, _updates, _weather);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        if (_settingsWindow.WindowState == WindowState.Minimized)
            _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

    public void WelcomeIfNew()
    {
        if (!_store.IsNew || Bench != null)
            return;
        _store.SaveNow();
        OpenSettings();
        _settingsWindow?.ShowWelcome();
    }

    private void OnSettingsChanged()
    {
        _focus.ApplySettings();
        _focusLog.ApplySettings();
        _water.ApplySettings();
        _weather.ApplySettings();
        ApplyActivitySettings();

        if (!Settings.LyricsEnabled && _lyrics != null)
        {
            _lyricsCts?.Cancel();
            SetLyrics(null);
        }
        else if (Settings.LyricsEnabled && _lyrics == null && _state != null)
        {
            LoadLyrics(_state);
        }

        if (Settings.ExpansionMode == NotchExpansionMode.Always && !_expanded)
            SetExpanded(true);
        else if (Settings.ExpansionMode != NotchExpansionMode.Always && _expanded && !IsCursorOverNotch() && DateTime.Now >= _pinnedUntil)
            ScheduleExpanded(false, 250);

        ApplyAccent();
        UpdateClock();
        UpdateNetworkSpeed();
        PositionWindow();
        UpdateHotkey();
        ApplyCaptureExclusion();
        _ = _updates.CheckIfDueAsync();
        UpdateEdgeHoverWatcher();
        UpdateShown();
        UpdateTargets();
        UpdatePrivacy();
        UpdateCompanion();
    }

    // ---- Keyboard (task input) ------------------------------------------------------

    private void EnterKeyboardMode()
    {
        if (_keyboardMode)
            return;

        _keyboardMode = true;
        ApplyClickThroughState();
        _previousForeground = NativeMethods.GetForegroundWindow();
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.RemoveExtendedStyle(hwnd, NativeMethods.WS_EX_NOACTIVATE);
        Activate();
    }

    private void ExitKeyboardMode()
    {
        if (!_keyboardMode)
            return;

        _keyboardMode = false;
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExtendedStyle(hwnd, NativeMethods.WS_EX_NOACTIVATE);

        if (IsActive && _previousForeground != IntPtr.Zero)
            NativeMethods.SetForegroundWindow(_previousForeground);
        _previousForeground = IntPtr.Zero;
        ApplyClickThroughState();
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        TasksPage.EndTyping();
        WorkPage.EndTyping();
        ExitKeyboardMode();
        if (!NotchHost.IsMouseOver && !TasksPage.HasDraft && !WorkPage.HasDraft &&
            Settings.ExpansionMode != NotchExpansionMode.Always)
            ScheduleExpanded(false, 350);
    }

    // ---- Hover / expand -------------------------------------------------------------

    private void OnNotchMouseEnter(object sender, MouseEventArgs e)
    {
        _pinnedUntil = DateTime.MinValue;
        if (AnnouncedWithWindow() != null)
        {
            _hoverTimer.Stop();
            return;
        }
        SetPeeking(true);
        if (Settings.ExpansionMode == NotchExpansionMode.Hover)
            ScheduleExpanded(true, Settings.HoverDelayMs);
    }

    private void SetPeeking(bool peeking)
    {
        if (_peeking == peeking)
            return;
        _peeking = peeking;
        UpdateTargets();
    }

    public void ShowPage(string page, int seconds = 20)
    {
        var tab = page.ToLowerInvariant() switch
        {
            "agenda" or "calendar" => TabAgenda,
            "foco" or "focus" => TabFocus,
            "agua" or "água" or "water" => TabWater,
            "tarefas" or "tasks" => TabTasks,
            "prateleira" or "shelf" => TabShelf,
            "trabalho" or "work" => TabWork,
            _ => TabMedia,
        };
        tab.IsChecked = true;
        _capturable = true;
        ApplyCaptureExclusion();
        _pinnedUntil = DateTime.Now.AddSeconds(Math.Clamp(seconds, 1, 300));
        _hoverTimer.Stop();
        SetExpanded(true);
    }

    private void OnNotchMouseLeave(object sender, MouseEventArgs e)
    {
        SetPeeking(false);
        if (Settings.ExpansionMode == NotchExpansionMode.Always)
            return;
        if (!_seeking && !TasksPage.HasDraft && !WorkPage.HasDraft)
            ScheduleExpanded(false, 350);
    }

    private void CollapseIfCursorLeft()
    {
        if (!_expanded || Settings.ExpansionMode == NotchExpansionMode.Always ||
            _dropHinting || _seeking || _hoverTimer.IsEnabled || DateTime.Now < _pinnedUntil ||
            TasksPage.HasDraft || WorkPage.HasDraft || ShelfPage.IsDraggingOut || IsCursorOverNotch())
            return;
        ScheduleExpanded(false, 350);
    }

    private bool IsCursorOverNotch()
    {
        if (!IsVisible || !NativeMethods.GetCursorPos(out var cursor))
            return false;
        var local = NotchHost.PointFromScreen(new Point(cursor.X, cursor.Y));
        return (local.X >= 0 && local.Y >= 0 && local.X <= NotchHost.ActualWidth && local.Y <= NotchHost.ActualHeight) ||
               (ActivityPanel.IsVisible && ActivityPanel.IsMouseOver);
    }

    private void OnNotchClick(object sender, MouseButtonEventArgs e)
    {
        if (!_expanded)
        {
            _hoverTimer.Stop();
            if (!GoToActivityWindow())
                SetExpanded(true);
        }
    }

    private void ScheduleExpanded(bool expanded, int delayMs)
    {
        if (!expanded && Settings.ExpansionMode == NotchExpansionMode.Always)
            return;
        _pendingExpand = expanded;
        _hoverFrom = Mouse.GetPosition(this);
        _hoverTimer.Stop();
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _hoverTimer.Start();
    }

    private void OnHoverTimer(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        if (_pendingExpand)
        {
            if (Bubble.IsMouseOver)
                return;
            var now = Mouse.GetPosition(this);
            if ((now - _hoverFrom).Length > HoverRestDistance)
            {
                _hoverFrom = now;
                _hoverTimer.Start();
                return;
            }
        }
        else if (DragKeepsOpen())
        {
            _hoverTimer.Start();
            return;
        }
        SetExpanded(_pendingExpand);
    }

    private bool DragKeepsOpen() => ShelfPage.IsDraggingOut || (_dropHinting && IsCursorOverNotch());

    private void SetExpanded(bool expanded)
    {
        if (!expanded && Settings.ExpansionMode == NotchExpansionMode.Always && IsVisible &&
            !_sessionLocked && !_hiddenByUser && !(_fullscreenApp && Settings.HideInFullscreen))
            return;

        if (_expanded == expanded)
            return;

        _expanded = expanded;
        _peeking = false;
        if (expanded)
        {
            StartupTimings.Mark("expand");
            _markExpandFrame = true;
            InterruptHud();
            HideNews();
            _titleReveal.Stop();
            _titleReveal.Start();
        }
        else
        {
            _titleReveal.Stop();
            TitleMarquee.Stop();
            TasksPage.EndTyping();
            EndDropHint();
        }
        ScheduleClock();
        UpdateTargets();
        UpdateTasksShown();
        RefreshProgress();
        if (!expanded)
            ShowNextHud();
        UpdateEqualizer();
    }

    // ---- Animation ------------------------------------------------------------------

    private void UpdateTargets()
    {
        bool hasMedia = _state != null;
        bool hasLyrics = hasMedia && _lyrics != null;
        bool ambient = _ambientShown && _state?.IsPlaying != true;
        var weather = _weather.Current;
        bool compactWork = _work.IsActive && !hasMedia && !_ambientShown && _upcomingText == null;
        bool compactNetwork = Settings.ShowNetworkSpeed && !hasMedia && !_ambientShown && _upcomingText == null;
        bool compactWeather = weather != null && !hasMedia && _upcomingText == null;
        bool weatherOnLeft = compactWeather && (_focus.IsActive || compactNetwork || compactWork);
        Grid.SetColumn(CompactWeather, weatherOnLeft ? 0 : 2);
        CompactWork.Margin = new Thickness(_focus.IsActive && compactWork ? 8 : 0, 0, 0, 0);
        CompactNetwork.Margin = new Thickness((_focus.IsActive || compactWork) && compactNetwork ? 8 : 0, 0, 0, 0);

        Size compact = hasLyrics ? CompactLyrics
                     : hasMedia ? CompactMedia
                     : ambient ? CompactAmbient
                     : _upcomingText != null ? EventCompact()
                     : (compactWork && compactWeather && compactNetwork) ? CompactIdleWorkWeatherNetwork
                     : (compactWork && compactNetwork) ? CompactIdleWorkNetwork
                     : (compactWork && compactWeather) ? CompactIdleWorkWeather
                     : compactWork ? CompactIdleWork
                     : (_focus.IsActive && compactWeather && compactNetwork) ? CompactIdleTimerWeatherNetwork
                     : (_focus.IsActive && compactNetwork) ? CompactIdleTimerNetwork
                     : (_focus.IsActive && compactWeather) ? CompactIdleTimerWeather
                     : _focus.IsActive ? CompactIdleTimer
                     : compactNetwork ? CompactIdleNetwork
                     : compactWeather ? CompactIdleWeather
                     : CompactIdle;
        int dots = !PrivacyShown ? 0 : (_privacy.Current.Camera.Count > 0 ? 1 : 0) + (_privacy.Current.Microphone.Count > 0 ? 1 : 0);
        double privacyRoom = dots == 0 ? 0 : dots * 6 + (dots - 1) * 3 + PrivacyGap;
        compact = new Size(compact.Width + 2 * privacyRoom, compact.Height);
        CompactView.Margin = new Thickness(12 + privacyRoom, 0, 12 + privacyRoom, 0);
        Size expanded = _page switch
        {
            NotchPage.Agenda or NotchPage.Tasks or NotchPage.Shelf or NotchPage.Work => ExpandedTall,
            NotchPage.Media when hasLyrics => ExpandedTall,
            _ => ExpandedShort,
        };
        LayoutActivityPanel(expanded.Width);
        bool showNews = _newsActive && !_expanded;
        bool showHud = !showNews && _hudActive && !_expanded;
        if (showNews || showHud)
            _overlayIsNews = showNews;

        Size target = _expanded ? expanded
                    : showNews ? new Size(NewsWidth, 50 + 22 * _newsCount)
                    : showHud ? new Size(Math.Max(compact.Width, Math.Max(HudMinWidth, _hudWidth)), HudHeight)
                    : _peeking ? new Size(compact.Width + PeekWidth, compact.Height + PeekHeight)
                    : compact;

        // Smart Notch opacity & step-aside targets
        double configuredIdleOpacity = Math.Clamp(Settings.NotchOpacityPercent, 30, 100) / 100.0;
        double targetSmartOpacity = IsSmartHidden ? 0.0
            : (_expanded || _peeking || _edgeRevealed || showNews || HasImportantHudActive) ? 1.0
            : configuredIdleOpacity;
        double targetStepOffset = IsSmartSteppedAside ? -(target.Height - 5.0) : 0.0;

        ShapeMotion();
        _width.Target = target.Width;
        _height.Target = target.Height;
        _radius.Target = _expanded ? ExpandedRadius : showNews ? 22 : CompactRadius;
        _expand.Target = _expanded ? 1 : 0;
        _hud.Target = showHud || showNews ? 1 : 0;
        _ambient.Target = ambient ? 1 : 0;
        _bubble.Target = BubbleShown && !IsSmartHidden && !IsSmartSteppedAside ? 1 : 0;
        _smartOpacity.Target = targetSmartOpacity;
        _stepOffset.Target = targetStepOffset;
        ApplyClickThroughState();
        UpdateRefreshButton();

        ExpandedView.Width = expanded.Width;
        ExpandedView.Height = expanded.Height;
        CompactWeather.Visibility = compactWeather ? Visibility.Visible : Visibility.Collapsed;
        CompactWork.Visibility = compactWork ? Visibility.Visible : Visibility.Collapsed;
        CompactNetwork.Visibility = compactNetwork ? Visibility.Visible : Visibility.Collapsed;
        IdleWeather.Visibility = weather != null ? Visibility.Visible : Visibility.Collapsed;
        MediaPanel.Visibility = hasMedia ? Visibility.Visible : Visibility.Collapsed;
        IdlePanel.Visibility = hasMedia ? Visibility.Collapsed : Visibility.Visible;
        LyricsPanel.Visibility = hasLyrics ? Visibility.Visible : Visibility.Collapsed;
        LyricsDivider.Visibility = LyricsPanel.Visibility;

        MediaPage.Visibility = _page == NotchPage.Media ? Visibility.Visible : Visibility.Hidden;
        AgendaPage.Visibility = _page == NotchPage.Agenda ? Visibility.Visible : Visibility.Hidden;
        FocusPage.Visibility = _page == NotchPage.Focus ? Visibility.Visible : Visibility.Hidden;
        WaterPage.Visibility = _page == NotchPage.Water ? Visibility.Visible : Visibility.Hidden;
        TasksPage.Visibility = _page == NotchPage.Tasks ? Visibility.Visible : Visibility.Hidden;
        ShelfPage.Visibility = _page == NotchPage.Shelf ? Visibility.Visible : Visibility.Hidden;
        WorkPage.Visibility = _page == NotchPage.Work ? Visibility.Visible : Visibility.Hidden;

        if (_expanded && _page == NotchPage.Media && !hasMedia)
            _idleRaven.Perch();
        else
            _idleRaven.Stop();

        FitWindow(allowShrink: false);
        StartAnimation();
    }

    private void ShapeMotion()
    {
        var (stiffness, damping) = (_expanded, Settings.CalmMotion) switch
        {
            (true, false) => (380.0, 0.72),
            (true, true) => (420.0, 1.0),
            (false, false) => (520.0, 0.86),
            (false, true) => (600.0, 1.0),
        };
        foreach (var spring in new[] { _width, _height, _radius, _expand, _smartOpacity, _stepOffset })
        {
            spring.Stiffness = stiffness;
            spring.DampingRatio = damping;
        }
    }

    private void BalanceCompact()
    {
        double left = CompactArt.Visibility == Visibility.Visible ? CompactArt.Width : 0;
        if (CompactWeather.Visibility == Visibility.Visible && Grid.GetColumn(CompactWeather) == 0)
            left = Math.Max(left, CompactWeather.DesiredSize.Width + CompactWeather.Margin.Left + CompactWeather.Margin.Right);

        double right = 0;
        if (CompactWeather.Visibility == Visibility.Visible && Grid.GetColumn(CompactWeather) == 2)
            right = Math.Max(right, CompactWeather.DesiredSize.Width + CompactWeather.Margin.Left + CompactWeather.Margin.Right);
        if (CompactRight.Visibility == Visibility.Visible && CompactRight.DesiredSize.Width > 0)
            right = Math.Max(right, CompactRight.DesiredSize.Width + CompactRight.Margin.Left + CompactRight.Margin.Right);

        double side = Math.Max(left, right);
        var columns = CompactView.ColumnDefinitions;
        if (columns[0].MinWidth != side)
            columns[0].MinWidth = side;
        if (columns[2].MinWidth != side)
            columns[2].MinWidth = side;
        var margin = new Thickness(side > 0 ? 8 : 0, 0, side > 0 ? 8 : 0, 0);
        if (CompactMarquee.Margin != margin)
            CompactMarquee.Margin = margin;
    }

    private Size EventCompact()
    {
        double timer = 0;
        if (_focus.IsActive)
        {
            foreach (var part in new FrameworkElement[] { CompactTimerGlyph, CompactTimerText })
            {
                part.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                timer += part.DesiredSize.Width + part.Margin.Left + part.Margin.Right;
            }
            timer += 8;
        }
        var text = new FormattedText(_upcomingText ?? "", Lang.Culture, FlowDirection.LeftToRight,
            new Typeface(CompactText.FontFamily, CompactText.FontStyle, CompactText.FontWeight, CompactText.FontStretch),
            CompactText.FontSize, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double width = Math.Ceiling(24 + text.WidthIncludingTrailingWhitespace + 2 * timer);
        return _focus.IsActive
            ? new Size(Math.Clamp(width, CompactIdleTimer.Width, CompactEventTimer.Width), CompactEvent.Height)
            : new Size(Math.Clamp(width, CompactIdle.Width, CompactEvent.Width), CompactEvent.Height);
    }

    private void FitWindow(bool allowShrink)
    {
        const double sideRoom = 40;
        const double bottomRoom = 48;
        const double overshoot = 1.06;
        double bubbleRoom = BubbleShown || _bubble.Value > 0.001 ? 2 * (BubbleGap + BubbleWidth + Ear) : 0;
        var panel = ActivityPanelRoom;

        double width = Math.Max(_width.Value, _width.Target) * overshoot + 2 * Ear + 2 * sideRoom + Math.Max(bubbleRoom, panel.Width);
        double height = Math.Max(Math.Max(_height.Value, _height.Target) * overshoot, Math.Max(_height.Value, _height.Target) + panel.Height) + bottomRoom;
        width = Math.Ceiling(width / 2) * 2;
        height = Math.Ceiling(height);

        if (!allowShrink)
        {
            width = Math.Max(width, Width);
            height = Math.Max(height, Height);
        }
        if (width == Width && height == Height)
            return;

        Width = width;
        Height = height;
        PositionWindow();
    }

    private void StartAnimation()
    {
        if (_animating)
            return;

        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
        FrameTimings.Moving();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_markExpandFrame)
        {
            _markExpandFrame = false;
            StartupTimings.Mark("expand-frame");
        }
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_lastFrame == TimeSpan.Zero)
        {
            _lastFrame = now;
            return;
        }

        double dt = Math.Min((now - _lastFrame).TotalSeconds, 0.05);
        if (dt <= 0)
            return;
        _lastFrame = now;
        long workStart = FrameTimings.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        if (Motion.Reduced)
        {
            _width.Snap();
            _height.Snap();
            _radius.Snap();
            _expand.Snap();
            _hud.Snap();
            _ambient.Snap();
            _bubble.Snap();
            _smartOpacity.Snap();
            _stepOffset.Snap();
        }
        bool moving = _width.Step(dt) | _height.Step(dt) | _radius.Step(dt) | _expand.Step(dt) | _hud.Step(dt) |
                      _ambient.Step(dt) | _bubble.Step(dt) | _smartOpacity.Step(dt) | _stepOffset.Step(dt);
        ApplyFrame();
        if (FrameTimings.Enabled)
        {
            UpdateLayout();
            FrameTimings.Work(System.Diagnostics.Stopwatch.GetElapsedTime(workStart).TotalMilliseconds);
        }

        if (!moving)
        {
            CompositionTarget.Rendering -= OnRendering;
            _animating = false;
            FitWindow(allowShrink: true);
            FrameTimings.Settled();
        }
    }

    private void ApplyFrame()
    {
        double width = Math.Max(_width.Value, 40);
        double height = Math.Max(_height.Value, 16);
        double radius = Math.Clamp(_radius.Value, 0, Math.Min(width, height) / 2);

        double smartOpacity = Math.Clamp(_smartOpacity.Value, 0, 1);
        NotchHost.Opacity = smartOpacity;
        NotchHost.Visibility = smartOpacity > 0.005 ? Visibility.Visible : Visibility.Collapsed;
        NotchStepShift.Y = _stepOffset.Value;

        NotchShape.Data = BuildNotchGeometry(width, height, radius);
        NotchShadow.Width = width;
        NotchShadow.Height = height;
        ContentHost.Width = width;
        ContentHost.Height = height;

        double progress = _expand.Value;
        double compactOpacity = Math.Clamp(1 - progress * 3, 0, 1);
        double expandedOpacity = Math.Clamp((progress - 0.25) / 0.6, 0, 1);
        double overlay = Math.Clamp(_hud.Value, 0, 1);
        double ambient = Math.Clamp(_ambient.Value, 0, 1);
        double underOverlay = compactOpacity * (1 - overlay);

        CompactView.Opacity = underOverlay * (1 - ambient);
        AmbientView.Opacity = underOverlay * ambient;
        PrivacyDots.Opacity = compactOpacity * (_overlayIsNews ? 1 - overlay : 1);
        HudView.Opacity = _overlayIsNews ? 0 : compactOpacity * overlay;
        NewsView.Opacity = _overlayIsNews ? compactOpacity * overlay : 0;
        foreach (var view in new UIElement[] { CompactView, AmbientView, HudView, NewsView })
            view.Visibility = view.Opacity > 0.001 ? Visibility.Visible : Visibility.Collapsed;
        ExpandedView.Opacity = expandedOpacity;
        ExpandedView.Visibility = expandedOpacity > 0.001 ? Visibility.Visible : Visibility.Hidden;
        ExpandedView.IsHitTestVisible = progress > 0.7;
        ApplyBubbleFrame(width, compactOpacity * smartOpacity);
        ApplyActivityPanelFrame(width, height, progress);
    }

    private static Geometry BuildNotchGeometry(double width, double height, double radius)
    {
        const double e = Ear;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(0, 0), true, true);
            ctx.LineTo(new Point(width + 2 * e, 0), false, false);
            ctx.ArcTo(new Point(width + e, e), new Size(e, e), 0, false, SweepDirection.Counterclockwise, false, false);
            ctx.LineTo(new Point(width + e, height - radius), false, false);
            ctx.ArcTo(new Point(width + e - radius, height), new Size(radius, radius), 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(e + radius, height), false, false);
            ctx.ArcTo(new Point(e, height - radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(e, e), false, false);
            ctx.ArcTo(new Point(0, 0), new Size(e, e), 0, false, SweepDirection.Counterclockwise, false, false);
        }
        geometry.Freeze();
        return geometry;
    }

    // ---- Network Speed --------------------------------------------------------------

    private void UpdateNetworkSpeed()
    {
        var speed = _networkSpeed.Current;
        var unit = Settings.NetworkSpeedUnit;
        CompactNetDownText.Text = speed.FormatDownload(unit);
        CompactNetUpText.Text = speed.FormatUpload(unit);
        string adapters = speed.ActiveAdapters.Count > 0
            ? string.Join(", ", speed.ActiveAdapters)
            : "No active adapters";
        CompactNetwork.ToolTip = $"{adapters}\n{CompactNetDownText.Text}  {CompactNetUpText.Text}";
    }

    private void OnNetworkSpeedClick(object sender, MouseButtonEventArgs e)
    {
        var modes = Enum.GetValues<NetworkSpeedUnitMode>();
        int nextIndex = (Array.IndexOf(modes, Settings.NetworkSpeedUnit) + 1) % modes.Length;
        Settings.NetworkSpeedUnit = modes[nextIndex];
        _store.NotifySettingsChanged();
        e.Handled = true;
    }

    // ---- Weather --------------------------------------------------------------------

    private void UpdateWeather()
    {
        if (_weather.Current is WeatherReport report)
        {
            CompactWeatherIcon.Icon = report.Icon;
            CompactWeatherText.Text = report.TemperatureText;
            HudWeatherIcon.Icon = report.Icon;
            HudWeatherText.Text = report.TemperatureText;
            IdleWeatherIcon.Icon = report.Icon;

            string line = $"{report.TemperatureText} · {report.Description}";
            if (report.High is double high && report.Low is double low)
                line += $" · {Weather.Degrees(high)} / {Weather.Degrees(low)}";
            if (report.RainAt is DateTime rain && !Weather.IsWet(report.Code))
                line += " · " + string.Format(Lang.Culture, Strings.Weather_RainAround, rain);
            if (_weather.LastRefreshFailed)
                line += " · !";
            IdleWeatherText.Text = line;
        }
        UpdateHudPersistentInfo();
        UpdateTargets();
    }

    // ---- Clock ----------------------------------------------------------------------

    private void ScheduleClock() =>
        _clockTimer.Interval = _expanded ? TimeSpan.FromMilliseconds(250) : UntilNextMinute(DateTime.Now);

    internal static TimeSpan UntilNextMinute(DateTime now) =>
        TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(now.Ticks % TimeSpan.TicksPerMinute) + TimeSpan.FromMilliseconds(20);

    private void UpdateClock()
    {
        var now = DateTime.Now;
        string time = now.ToString("HH:mm", Lang.Culture);

        _upcomingEvent = Settings.CalendarInCompact ? CalendarReminders.NextWithin(_calendar.Events, now, UpcomingWindow) : null;
        string? upcoming = null;
        if (_state == null && _upcomingEvent is CalendarEvent next)
            upcoming = $"{next.Title} {CalendarReminders.Until(next.Start, now)}";
        if (upcoming != _upcomingText)
        {
            _upcomingText = upcoming;
            UpdateTargets();
        }
        _upcomingText = upcoming;

        if (_state == null)
            SetCompactText(upcoming ?? time);

        IdleClock.Text = time;
        string date = now.ToString(Strings.Format_LongDate, Lang.Culture);
        HeaderDate.Text = char.ToUpper(date[0], Lang.Culture) + date[1..];
        UpdateBubble();
    }

    // ---- Work (compact pill) --------------------------------------------------------

    private void UpdateCompactWork()
    {
        if (!_work.IsActive)
            return;

        CompactWorkText.Text = WorkTracker.FormatStopwatch(_work.Elapsed);
        if (_work.SelectedProject is { } proj)
        {
            try
            {
                CompactWorkDot.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(proj.ColorHex)!;
            }
            catch
            {
                // Bad color hex from stored data: leave the dot's current fill.
            }
            CompactWork.ToolTip = $"{proj.DisplayName} · {CompactWorkText.Text}";
        }
    }

    private void OnWorkPillClick(object sender, MouseButtonEventArgs e)
    {
        TabWork.IsChecked = true;
        SetExpanded(true);
        e.Handled = true;
    }
}