using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Yata.Helpers;
using Yata.Interop;

namespace Yata.Services;

/// <summary>
/// Watches for full-screen apps and maximized windows overlapping the notch's top-center region
/// on the notch's monitor using WinEvent hooks plus a 1-second fallback tick.
/// </summary>
public sealed class FullscreenWatcher : IDisposable
{
    private readonly IntPtr _ownWindow;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _debounce;
    private readonly NativeMethods.WinEventDelegate _winEventProc;
    private IntPtr _foregroundHook;
    private IntPtr _moveSizeHook;
    private IntPtr _locationHook;
    private bool _isFullscreen;
    private bool _isMaximizedOverlapping;
    private bool? _pendingMaximizedOverlap;

    public bool IsFullscreen => _isFullscreen;
    public bool IsMaximizedOverlapping => _isMaximizedOverlapping;

    public event Action<bool>? Changed;
    public event Action<bool>? MaximizedOverlapChanged;

    public FullscreenWatcher(IntPtr ownWindow)
    {
        _ownWindow = ownWindow;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;

        // Short stability window (120ms) avoids flicker during rapid Alt+Tab or transient popups.
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _debounce.Tick += OnDebounceTick;

        _winEventProc = OnWinEvent;
    }

    public void Start()
    {
        _timer.Start();
        InstallHooks();
        EvaluateNow(immediate: true);
    }

    public void Dispose()
    {
        _timer.Stop();
        _debounce.Stop();
        UninstallHooks();
    }

    private void InstallHooks()
    {
        try
        {
            const uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;
            _foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _winEventProc, 0, 0, flags);
            _moveSizeHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_MOVESIZEEND, NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
                IntPtr.Zero, _winEventProc, 0, 0, flags);
            _locationHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
                IntPtr.Zero, _winEventProc, 0, 0, flags);
        }
        catch (Exception ex)
        {
            Log.Warn("smart-notch", "Não foi possível instalar WinEventHooks; usando verificação periódica", ex);
        }
    }

    private void UninstallHooks()
    {
        if (_foregroundHook != IntPtr.Zero) { NativeMethods.UnhookWinEvent(_foregroundHook); _foregroundHook = IntPtr.Zero; }
        if (_moveSizeHook != IntPtr.Zero) { NativeMethods.UnhookWinEvent(_moveSizeHook); _moveSizeHook = IntPtr.Zero; }
        if (_locationHook != IntPtr.Zero) { NativeMethods.UnhookWinEvent(_locationHook); _locationHook = IntPtr.Zero; }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (idObject != NativeMethods.OBJID_WINDOW || hwnd == IntPtr.Zero || hwnd == _ownWindow)
            return;
        if (eventType == NativeMethods.EVENT_OBJECT_LOCATIONCHANGE && hwnd != NativeMethods.GetForegroundWindow())
            return;

        EvaluateNow(immediate: false);
    }

    private void OnTick(object? sender, EventArgs e) => EvaluateNow(immediate: true);

    private void EvaluateNow(bool immediate)
    {
        try
        {
            bool fullscreen = DetectFullscreen();
            if (fullscreen != _isFullscreen)
            {
                _isFullscreen = fullscreen;
                Changed?.Invoke(fullscreen);
            }

            if (!fullscreen)
                NativeMethods.KeepTopmost(_ownWindow);

            bool maximizedOverlap = !fullscreen && DetectMaximizedOverlap();
            if (immediate)
            {
                _debounce.Stop();
                _pendingMaximizedOverlap = null;
                CommitMaximizedOverlap(maximizedOverlap);
            }
            else if (maximizedOverlap != _isMaximizedOverlapping)
            {
                _pendingMaximizedOverlap = maximizedOverlap;
                _debounce.Stop();
                _debounce.Start();
            }
            else
            {
                _debounce.Stop();
                _pendingMaximizedOverlap = null;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("smart-notch", "Erro ao verificar janelas maximizadas", ex);
        }
    }

    private void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounce.Stop();
        if (_pendingMaximizedOverlap is bool next)
        {
            _pendingMaximizedOverlap = null;
            CommitMaximizedOverlap(next);
        }
    }

    private void CommitMaximizedOverlap(bool overlap)
    {
        if (overlap == _isMaximizedOverlapping)
            return;
        _isMaximizedOverlapping = overlap;
        Log.Info("smart-notch", overlap
            ? "Janela maximizada detectada sobre a área do notch"
            : "Área superior livre novamente");
        MaximizedOverlapChanged?.Invoke(overlap);
    }

    /// <summary>
    /// Windows says the user is busy or in quiet time ("Do not disturb" and the like): reminders come
    /// without the chime.
    /// </summary>
    public static bool WindowsWantsQuiet() =>
        NativeMethods.SHQueryUserNotificationState(out int state) == 0 &&
        state is NativeMethods.QUNS_BUSY or NativeMethods.QUNS_QUIET_TIME;

    private bool DetectFullscreen()
    {
        if (NativeMethods.SHQueryUserNotificationState(out int state) == 0 &&
            (state == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN || state == NativeMethods.QUNS_PRESENTATION_MODE))
            return true;

        IntPtr foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == _ownWindow ||
            foreground == NativeMethods.GetShellWindow() || foreground == NativeMethods.GetDesktopWindow())
            return false;

        // A normal maximized window overhangs the screen edges, so it can look full screen with an
        // auto-hidden taskbar. Borderless "maximized" windows (many players and games) are real full screen.
        if (NativeMethods.IsZoomed(foreground) && NativeMethods.HasCaption(foreground))
            return false;

        string className = NativeMethods.GetClassName(foreground);
        if (IsShellOrTransientClass(className))
            return false;

        IntPtr monitor = NativeMethods.MonitorFromWindow(foreground, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor != NativeMethods.MonitorFromWindow(_ownWindow, NativeMethods.MONITOR_DEFAULTTONEAREST))
            return false;

        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info) || !NativeMethods.GetWindowRect(foreground, out var rect))
            return false;

        var screen = info.rcMonitor;
        return rect.Left <= screen.Left && rect.Top <= screen.Top &&
               rect.Right >= screen.Right && rect.Bottom >= screen.Bottom;
    }

    /// <summary>
    /// Detects a maximized or top-docked window on the notch's monitor whose top edge overlaps
    /// the top-center region where browser tabs and title bars live.
    /// </summary>
    private bool DetectMaximizedOverlap()
    {
        IntPtr foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == _ownWindow ||
            foreground == NativeMethods.GetShellWindow() || foreground == NativeMethods.GetDesktopWindow())
            return false;

        if (!NativeMethods.IsWindowVisible(foreground))
            return false;

        string className = NativeMethods.GetClassName(foreground);
        if (IsShellOrTransientClass(className))
            return false;

        long style = NativeMethods.GetWindowLongPtr(foreground, NativeMethods.GWL_STYLE).ToInt64();
        if ((style & NativeMethods.WS_CHILD) != 0)
            return false;

        IntPtr monitor = NativeMethods.MonitorFromWindow(foreground, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor != NativeMethods.MonitorFromWindow(_ownWindow, NativeMethods.MONITOR_DEFAULTTONEAREST))
            return false;

        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info) || !NativeMethods.GetWindowRect(foreground, out var rect))
            return false;

        var work = info.rcWork;
        int monitorWidth = work.Right - work.Left;
        int windowWidth = rect.Right - rect.Left;
        int centerX = work.Left + monitorWidth / 2;

        // Check whether the window is maximized (IsZoomed) or snapped wide across the top edge.
        bool zoomed = NativeMethods.IsZoomed(foreground);
        bool topSnapped = !zoomed &&
                          (style & NativeMethods.WS_POPUP) == 0 &&
                          windowWidth >= monitorWidth * 0.65 &&
                          rect.Top <= work.Top + 6;

        if (!zoomed && !topSnapped)
            return false;

        // Confirm horizontal and vertical intersection with the top-center notch zone.
        bool overlapsHorizontal = rect.Left <= centerX + 140 && rect.Right >= centerX - 140;
        bool overlapsTopRegion = rect.Top <= work.Top + 36 && rect.Bottom > work.Top + 24;
        return overlapsHorizontal && overlapsTopRegion;
    }

    private static bool IsShellOrTransientClass(string className) =>
        className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "NotifyIconOverflowWindow" or "Windows.UI.Core.CoreWindow"
            or "XamlExplorerHostIslandWindow" or "TaskListThumbnailWnd" or "MultitaskingViewFrame";
}