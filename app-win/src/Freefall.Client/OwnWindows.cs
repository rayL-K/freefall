using Freefall.Client.Win32;
using Freefall.Core;

namespace Freefall.Client;

/// <summary>
/// Tracks Freefall's own overlay/UI window handles and interactive pill bounds
/// so capture and Drive-mode window occlusion checks handle them accurately.
/// </summary>
public static class OwnWindows
{
    private static readonly object Gate = new();
    private static readonly Dictionary<nint, bool> ClickThrough = [];
    private static List<RectD> _takingClicks = [];

    public static void Register(nint hwnd, bool ignoresMouseEvents)
    {
        if (hwnd == 0) return;
        lock (Gate)
        {
            ClickThrough[hwnd] = ignoresMouseEvents;
        }
    }

    public static void Unregister(nint hwnd)
    {
        if (hwnd == 0) return;
        lock (Gate)
        {
            ClickThrough.Remove(hwnd);
        }
    }

    public static void SetTakingClicks(IEnumerable<RectD> rects)
    {
        lock (Gate)
        {
            _takingClicks = rects.ToList();
        }
    }

    public static void SetCaptureVisible(nint hwnd, bool visibleToCapture)
    {
        if (hwnd == 0) return;
        NativeMethods.SetWindowDisplayAffinity(
            hwnd,
            visibleToCapture ? NativeMethods.WDA_NONE : NativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }

    public static void ConfigureOverlayWindow(nint hwnd, int x, int y, int width, int height)
    {
        if (hwnd == 0) return;
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);

        NativeMethods.SetWindowPos(
            hwnd,
            new nint(-1), // HWND_TOPMOST
            x,
            y,
            width,
            height,
            NativeMethods.SWP_NOACTIVATE);

        Register(hwnd, true);
        SetCaptureVisible(hwnd, false);
    }

    public static void SetClickThrough(nint hwnd, bool clickThrough)
    {
        if (hwnd == 0) return;
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        if (clickThrough)
        {
            exStyle |= NativeMethods.WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
        }
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
        Register(hwnd, clickThrough);
    }

    public static (HashSet<nint> ClickThroughHandles, List<RectD> TakingClicks) Snapshot()
    {
        lock (Gate)
        {
            var ct = new HashSet<nint>();
            foreach (var (hwnd, ig) in ClickThrough)
            {
                if (ig) ct.Add(hwnd);
            }
            return (ct, new List<RectD>(_takingClicks));
        }
    }
}
