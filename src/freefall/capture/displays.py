"""Display enumeration and cursor position via Quartz (macOS) or Win32 (Windows)."""
from __future__ import annotations

import sys

from ..types import DisplayGeometry


def _quartz():
    import Quartz  # noqa: N813

    return Quartz


def _win32_enable_dpi_awareness() -> None:
    import ctypes

    user32 = ctypes.windll.user32
    try:
        # DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
        user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
        return
    except Exception:
        pass
    try:
        # PROCESS_PER_MONITOR_DPI_AWARE = 2
        ctypes.windll.shcore.SetProcessDpiAwareness(2)
    except Exception:
        pass


def _win32_list_displays() -> list[DisplayGeometry]:
    import ctypes
    from ctypes import wintypes

    _win32_enable_dpi_awareness()
    user32 = ctypes.windll.user32
    try:
        shcore = ctypes.windll.shcore
    except Exception:
        shcore = None

    class MONITORINFOEXW(ctypes.Structure):
        _fields_ = [
            ("cbSize", wintypes.DWORD),
            ("rcMonitor", wintypes.RECT),
            ("rcWork", wintypes.RECT),
            ("dwFlags", wintypes.DWORD),
            ("szDevice", wintypes.WCHAR * 32),
        ]

    MONITORENUMPROC = ctypes.WINFUNCTYPE(
        wintypes.BOOL,
        wintypes.HMONITOR,
        wintypes.HDC,
        ctypes.POINTER(wintypes.RECT),
        wintypes.LPARAM,
    )

    out: list[DisplayGeometry] = []
    idx = 0

    def callback(hmon, _hdc, _lprect, _lparam):
        nonlocal idx
        idx += 1
        info = MONITORINFOEXW()
        info.cbSize = ctypes.sizeof(MONITORINFOEXW)
        if not user32.GetMonitorInfoW(hmon, ctypes.byref(info)):
            return True
        rc = info.rcMonitor
        dpi_x = wintypes.UINT(96)
        dpi_y = wintypes.UINT(96)
        if shcore is not None:
            try:
                # MDT_EFFECTIVE_DPI = 0
                if shcore.GetDpiForMonitor(hmon, 0, ctypes.byref(dpi_x), ctypes.byref(dpi_y)) != 0:
                    dpi_x.value = 96
            except Exception:
                dpi_x.value = 96
        scale = max(1.0, float(dpi_x.value) / 96.0)
        is_main = bool(info.dwFlags & 1)  # MONITORINFOF_PRIMARY
        out.append(
            DisplayGeometry(
                display_id=idx,
                x=float(rc.left),
                y=float(rc.top),
                width_pt=float(rc.right - rc.left),
                height_pt=float(rc.bottom - rc.top),
                scale=scale,
                is_main=is_main,
            )
        )
        return True

    user32.EnumDisplayMonitors(None, None, MONITORENUMPROC(callback), 0)
    out.sort(key=lambda d: (not d.is_main, d.x, d.y))
    return out


def _win32_cursor_position() -> tuple[float, float]:
    import ctypes
    from ctypes import wintypes

    _win32_enable_dpi_awareness()
    pt = wintypes.POINT()
    if not ctypes.windll.user32.GetCursorPos(ctypes.byref(pt)):
        return 0.0, 0.0
    return float(pt.x), float(pt.y)


def list_displays() -> list[DisplayGeometry]:
    if sys.platform == "win32":
        return _win32_list_displays()
    Q = _quartz()
    err, ids, count = Q.CGGetActiveDisplayList(16, None, None)
    if err:
        return []
    main = Q.CGMainDisplayID()
    out = []
    for did in list(ids)[:count]:
        b = Q.CGDisplayBounds(did)
        mode = Q.CGDisplayCopyDisplayMode(did)
        scale = 1.0
        if mode is not None and Q.CGDisplayModeGetWidth(mode):
            scale = Q.CGDisplayModeGetPixelWidth(mode) / Q.CGDisplayModeGetWidth(mode)
        out.append(
            DisplayGeometry(
                display_id=int(did),
                x=float(b.origin.x),
                y=float(b.origin.y),
                width_pt=float(b.size.width),
                height_pt=float(b.size.height),
                scale=float(scale),
                is_main=int(did) == int(main),
            )
        )
    out.sort(key=lambda d: (not d.is_main, d.x, d.y))
    return out


def cursor_position() -> tuple[float, float]:
    if sys.platform == "win32":
        return _win32_cursor_position()
    Q = _quartz()
    p = Q.CGEventGetLocation(Q.CGEventCreate(None))
    return float(p.x), float(p.y)


def display_at(x: float, y: float, displays: list[DisplayGeometry] | None = None) -> DisplayGeometry | None:
    for d in displays or list_displays():
        if d.x <= x < d.x + d.width_pt and d.y <= y < d.y + d.height_pt:
            return d
    return None


def pick_display(index: int = 0) -> DisplayGeometry:
    """index 0 = display under the cursor; 1..N = sorted list (main first)."""
    displays = list_displays()
    if not displays:
        raise RuntimeError("no active display: the screen is asleep or locked, wake it and retry")
    if index > 0:
        return displays[min(index, len(displays)) - 1]
    x, y = cursor_position()
    return display_at(x, y, displays) or displays[0]
