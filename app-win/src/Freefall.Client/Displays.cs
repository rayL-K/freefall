using System.Runtime.InteropServices;
using Freefall.Client.Win32;
using Freefall.Core;

namespace Freefall.Client;

public static class Displays
{
    private static bool _dpiInitialized;

    public static void EnsureDpiAwareness()
    {
        if (_dpiInitialized)
        {
            return;
        }
        _dpiInitialized = true;
        try
        {
            // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
            NativeMethods.SetProcessDpiAwarenessContext(new nint(-4));
        }
        catch
        {
            try { NativeMethods.SetProcessDpiAwareness(2); } catch { }
        }
    }

    public static List<DisplayGeometry> All()
    {
        EnsureDpiAwareness();
        var list = new List<DisplayGeometry>();
        uint idx = 0;

        bool Callback(nint hMonitor, nint hdc, ref NativeMethods.RECT rect, nint data)
        {
            idx++;
            var info = new NativeMethods.MONITORINFOEXW { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFOEXW>() };
            if (!NativeMethods.GetMonitorInfoW(hMonitor, ref info))
            {
                return true;
            }
            var rc = info.rcMonitor;
            uint dpiX = 96;
            try
            {
                if (NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dx, out _) == 0 && dx > 0)
                {
                    dpiX = dx;
                }
            }
            catch
            {
                dpiX = 96;
            }
            var scale = Math.Max(1.0, dpiX / 96.0);
            var isMain = (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
            list.Add(new DisplayGeometry(
                idx,
                rc.Left,
                rc.Top,
                rc.Width,
                rc.Height,
                scale,
                isMain));
            return true;
        }

        NativeMethods.EnumDisplayMonitors(0, 0, Callback, 0);
        list.Sort((a, b) =>
        {
            var mainCmp = b.IsMain.CompareTo(a.IsMain);
            if (mainCmp != 0) return mainCmp;
            var xCmp = a.X.CompareTo(b.X);
            return xCmp != 0 ? xCmp : a.Y.CompareTo(b.Y);
        });
        return list;
    }

    public static DisplayInfo Info(DisplayGeometry d) =>
        new(d.Id, d.WidthPt, d.HeightPt, d.Scale, [d.X, d.Y]);

    public static PointD Pointer()
    {
        EnsureDpiAwareness();
        return NativeMethods.GetCursorPos(out var pt) ? new PointD(pt.X, pt.Y) : new PointD(0, 0);
    }

    public static DisplayGeometry? Primary() => All().FirstOrDefault(d => d.IsMain) ?? All().FirstOrDefault();

    public static DisplayGeometry? ForPoint(double x, double y)
    {
        var all = All();
        return all.FirstOrDefault(d => d.Contains(x, y)) ?? all.FirstOrDefault();
    }

    public static RectD VirtualBounds()
    {
        EnsureDpiAwareness();
        var x = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        var y = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        var w = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        var h = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        return new RectD(x, y, Math.Max(1, w), Math.Max(1, h));
    }

    public static RectD WorkAreaForPoint(double x, double y)
    {
        EnsureDpiAwareness();
        RectD? match = null;
        RectD? primary = null;

        bool Callback(nint hMonitor, nint hdc, ref NativeMethods.RECT rect, nint data)
        {
            var info = new NativeMethods.MONITORINFOEXW { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFOEXW>() };
            if (!NativeMethods.GetMonitorInfoW(hMonitor, ref info))
            {
                return true;
            }
            var w = info.rcWork;
            var wr = new RectD(w.Left, w.Top, w.Width, w.Height);
            if ((info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0)
            {
                primary = wr;
            }
            var m = info.rcMonitor;
            if (x >= m.Left && x < m.Right && y >= m.Top && y < m.Bottom)
            {
                match = wr;
            }
            return true;
        }

        NativeMethods.EnumDisplayMonitors(0, 0, Callback, 0);
        return match ?? primary ?? new RectD(0, 0, 1280, 720);
    }
}
