using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Yata.Interop;

namespace Yata;

// Clicks on the shadow go to the window underneath.
public partial class MainWindow
{
    // How often the cursor is checked while it sits on the shadow, to give the clicks back once it
    // reaches the notch. Only runs then, so it costs nothing the rest of the time.
    private static readonly TimeSpan ClickThroughCheck = TimeSpan.FromMilliseconds(25);

    private readonly DispatcherTimer _clickThroughTimer = new() { Interval = ClickThroughCheck };
    private bool _clickThrough;

    /// <summary>
    /// The window is layered, and Windows sends a click to any pixel of it that isn't fully
    /// transparent. The shadows fade out over ~30 px below the notch, so that faint, almost invisible
    /// strip took clicks meant for the tabs and title bars under it. On the shadow the window turns
    /// click-through (WS_EX_TRANSPARENT); once the cursor reaches the notch, the bubble or the
    /// activities panel, or leaves the window, it takes clicks again.
    /// </summary>
    private void OnWindowMouseMove()
    {
        // Not while dragging the seek bar or a slider: the drag can wander over the shadow.
        if (_clickThrough || Mouse.Captured != null || IsCursorOnContent())
            return;
        SetClickThrough(true);
    }

    private void OnClickThroughTimer(object? sender, EventArgs e)
    {
        if (!IsCursorInWindow() || IsCursorOnContent())
            SetClickThrough(false);
    }

    private void SetClickThrough(bool on)
    {
        if (_clickThrough == on)
            return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        _clickThrough = on;
        if (on)
        {
            NativeMethods.AddExtendedStyle(hwnd, NativeMethods.WS_EX_TRANSPARENT);
            _clickThroughTimer.Start();
        }
        else
        {
            _clickThroughTimer.Stop();
            NativeMethods.RemoveExtendedStyle(hwnd, NativeMethods.WS_EX_TRANSPARENT);
            // The cursor may already be resting on the notch: let WPF see it there without waiting for a move.
            Mouse.Synchronize();
        }
    }

    private bool IsCursorInWindow()
    {
        if (!IsVisible || !NativeMethods.GetCursorPos(out var cursor))
            return false;
        var local = Root.PointFromScreen(new Point(cursor.X, cursor.Y));
        return local.X >= 0 && local.Y >= 0 && local.X < Root.ActualWidth && local.Y < Root.ActualHeight;
    }

    /// <summary>
    /// Whether the cursor is over something drawn: the notch shape and its content, the bubble, the
    /// activities panel. The shadows aren't hit-testable, and the root grid has no background.
    /// </summary>
    private bool IsCursorOnContent()
    {
        if (!IsVisible || !NativeMethods.GetCursorPos(out var cursor))
            return false;
        var local = Root.PointFromScreen(new Point(cursor.X, cursor.Y));
        // InputHitTest, not VisualTreeHelper.HitTest: only the former skips elements with IsHitTestVisible off.
        return Root.InputHitTest(local) != null;
    }
}



