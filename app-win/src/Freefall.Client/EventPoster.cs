using System.Runtime.InteropServices;
using Freefall.Client.Win32;
using Freefall.Core;
using CoreKeys = Freefall.Core.Keys;

namespace Freefall.Client;

public abstract record PostTarget
{
    public sealed record SystemTarget : PostTarget;
    public sealed record ProcessTarget(int Pid) : PostTarget;
    public static readonly SystemTarget System = new();
    public static ProcessTarget Process(int pid) => new(pid);
}

public interface IEventPoster
{
    void Post(OSEvent ev, PostTarget target);
}

public sealed class DryRunPoster : IEventPoster
{
    public List<OSEvent> Recorded { get; } = [];

    public void Post(OSEvent ev, PostTarget target) => Recorded.Add(ev);
}

/// <summary>
/// Posts OS input on Windows:
/// - System target (Drive mode): SendInput with FreefallConstants.EventTag in dwExtraInfo.
/// - Process target (Background fallback): PostMessageW to the target process's window without moving the real cursor.
/// </summary>
public sealed class Win32EventPoster : IEventPoster
{
    private const int WheelDelta = 120;

    public void Post(OSEvent ev, PostTarget target)
    {
        if (ev.Kind == OSEventKind.Sleep)
        {
            if (ev.Ms > 0) Thread.Sleep(ev.Ms);
            return;
        }
        switch (target)
        {
            case PostTarget.SystemTarget:
                PostSystem(ev);
                break;
            case PostTarget.ProcessTarget(var pid):
                PostToProcess(ev, pid);
                break;
        }
    }

    private static (int Nx, int Ny) ToAbsoluteVirtualDesktop(double gx, double gy)
    {
        var vb = Displays.VirtualBounds();
        var nx = (int)Math.Clamp(Math.Round((gx - vb.X + 0.5) * 65535.0 / vb.Width), 0, 65535);
        var ny = (int)Math.Clamp(Math.Round((gy - vb.Y + 0.5) * 65535.0 / vb.Height), 0, 65535);
        return (nx, ny);
    }

    private static void SendSingle(NativeMethods.INPUT input)
    {
        var arr = new[] { input };
        var sent = NativeMethods.SendInput(1, arr, Marshal.SizeOf<NativeMethods.INPUT>());
        if (sent == 0)
        {
            var err = Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"SendInput failed (Win32 error {err}). An elevated window may be blocking input.");
        }
    }

    private static void PostSystem(OSEvent ev)
    {
        var extra = unchecked((nuint)FreefallConstants.EventTag);
        switch (ev.Kind)
        {
            case OSEventKind.MouseMove:
            case OSEventKind.MouseDrag:
            {
                var p = ev.X.HasValue && ev.Y.HasValue ? new PointD(ev.X.Value, ev.Y.Value) : Displays.Pointer();
                var (nx, ny) = ToAbsoluteVirtualDesktop(p.X, p.Y);
                SendSingle(new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_MOUSE,
                    u = new NativeMethods.INPUTUNION
                    {
                        mi = new NativeMethods.MOUSEINPUT
                        {
                            dx = nx,
                            dy = ny,
                            dwFlags = NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK,
                            dwExtraInfo = extra,
                        },
                    },
                });
                break;
            }
            case OSEventKind.MouseDown:
            case OSEventKind.MouseUp:
            {
                var down = ev.Kind == OSEventKind.MouseDown;
                var flag = (ev.Button, down) switch
                {
                    (MouseButton.Left, true) => NativeMethods.MOUSEEVENTF_LEFTDOWN,
                    (MouseButton.Left, false) => NativeMethods.MOUSEEVENTF_LEFTUP,
                    (MouseButton.Right, true) => NativeMethods.MOUSEEVENTF_RIGHTDOWN,
                    (MouseButton.Right, false) => NativeMethods.MOUSEEVENTF_RIGHTUP,
                    (MouseButton.Middle, true) => NativeMethods.MOUSEEVENTF_MIDDLEDOWN,
                    (MouseButton.Middle, false) => NativeMethods.MOUSEEVENTF_MIDDLEUP,
                    _ => NativeMethods.MOUSEEVENTF_LEFTDOWN,
                };
                var mi = new NativeMethods.MOUSEINPUT { dwFlags = flag, dwExtraInfo = extra };
                if (ev.X.HasValue && ev.Y.HasValue)
                {
                    var (nx, ny) = ToAbsoluteVirtualDesktop(ev.X.Value, ev.Y.Value);
                    mi.dx = nx;
                    mi.dy = ny;
                    mi.dwFlags |= NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK;
                }
                SendSingle(new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_MOUSE,
                    u = new NativeMethods.INPUTUNION { mi = mi },
                });
                break;
            }
            case OSEventKind.Scroll:
            {
                var p = ev.X.HasValue && ev.Y.HasValue ? new PointD(ev.X.Value, ev.Y.Value) : Displays.Pointer();
                var (nx, ny) = ToAbsoluteVirtualDesktop(p.X, p.Y);
                if (ev.Dy != 0)
                {
                    SendSingle(new NativeMethods.INPUT
                    {
                        type = NativeMethods.INPUT_MOUSE,
                        u = new NativeMethods.INPUTUNION
                        {
                            mi = new NativeMethods.MOUSEINPUT
                            {
                                dx = nx,
                                dy = ny,
                                mouseData = unchecked((uint)(ev.Dy * WheelDelta)),
                                dwFlags = NativeMethods.MOUSEEVENTF_WHEEL | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK,
                                dwExtraInfo = extra,
                            },
                        },
                    });
                }
                if (ev.Dx != 0)
                {
                    SendSingle(new NativeMethods.INPUT
                    {
                        type = NativeMethods.INPUT_MOUSE,
                        u = new NativeMethods.INPUTUNION
                        {
                            mi = new NativeMethods.MOUSEINPUT
                            {
                                dx = nx,
                                dy = ny,
                                mouseData = unchecked((uint)(ev.Dx * WheelDelta)),
                                dwFlags = NativeMethods.MOUSEEVENTF_HWHEEL | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK,
                                dwExtraInfo = extra,
                            },
                        },
                    });
                }
                break;
            }
            case OSEventKind.KeyDown:
            case OSEventKind.KeyUp:
            {
                if (ev.Key is null || CoreKeys.ToWinVirtualKey(ev.Key) is not WinKeyInfo vk || vk.Vk == 0)
                {
                    throw new InvalidOperationException($"Unsupported key '{ev.Key}' on Windows");
                }
                var flags = (ev.Kind == OSEventKind.KeyUp ? NativeMethods.KEYEVENTF_KEYUP : 0u)
                    | (vk.Extended ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0u);
                SendSingle(new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_KEYBOARD,
                    u = new NativeMethods.INPUTUNION
                    {
                        ki = new NativeMethods.KEYBDINPUT
                        {
                            wVk = vk.Vk,
                            dwFlags = flags,
                            dwExtraInfo = extra,
                        },
                    },
                });
                break;
            }
            case OSEventKind.Unicode:
            {
                var text = ev.Text ?? "";
                if (text.Length == 0) return;
                var inputs = new List<NativeMethods.INPUT>(text.Length * 2);
                foreach (var ch in text)
                {
                    inputs.Add(new NativeMethods.INPUT
                    {
                        type = NativeMethods.INPUT_KEYBOARD,
                        u = new NativeMethods.INPUTUNION
                        {
                            ki = new NativeMethods.KEYBDINPUT
                            {
                                wVk = 0,
                                wScan = ch,
                                dwFlags = NativeMethods.KEYEVENTF_UNICODE,
                                dwExtraInfo = extra,
                            },
                        },
                    });
                    inputs.Add(new NativeMethods.INPUT
                    {
                        type = NativeMethods.INPUT_KEYBOARD,
                        u = new NativeMethods.INPUTUNION
                        {
                            ki = new NativeMethods.KEYBDINPUT
                            {
                                wVk = 0,
                                wScan = ch,
                                dwFlags = NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP,
                                dwExtraInfo = extra,
                            },
                        },
                    });
                }
                var sent = NativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<NativeMethods.INPUT>());
                if (sent == 0)
                {
                    throw new InvalidOperationException($"SendInput unicode failed (Win32 error {Marshal.GetLastWin32Error()})");
                }
                Thread.Sleep(4);
                break;
            }
        }
    }

    private static void PostToProcess(OSEvent ev, int pid)
    {
        var hwndOpt = WindowFinder.FindTargetWindow(pid, ev.X, ev.Y);
        if (hwndOpt is not nint hwnd || hwnd == 0)
        {
            throw new InvalidOperationException("no_target_app");
        }

        static nint MakeLParam(int x, int y) => unchecked((nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF)));

        switch (ev.Kind)
        {
            case OSEventKind.MouseMove:
            case OSEventKind.MouseDrag:
            case OSEventKind.MouseDown:
            case OSEventKind.MouseUp:
            {
                var pt = new NativeMethods.POINT
                {
                    X = (int)Math.Round(ev.X ?? 0),
                    Y = (int)Math.Round(ev.Y ?? 0),
                };
                NativeMethods.ScreenToClient(hwnd, ref pt);
                var lParam = MakeLParam(pt.X, pt.Y);
                if (ev.Kind is OSEventKind.MouseMove or OSEventKind.MouseDrag)
                {
                    NativeMethods.PostMessageW(hwnd, NativeMethods.WM_MOUSEMOVE, 0, lParam);
                }
                else
                {
                    var down = ev.Kind == OSEventKind.MouseDown;
                    uint msg = (ev.Button, down) switch
                    {
                        (MouseButton.Left, true) => NativeMethods.WM_LBUTTONDOWN,
                        (MouseButton.Left, false) => NativeMethods.WM_LBUTTONUP,
                        (MouseButton.Right, true) => NativeMethods.WM_RBUTTONDOWN,
                        (MouseButton.Right, false) => NativeMethods.WM_RBUTTONUP,
                        (MouseButton.Middle, true) => NativeMethods.WM_MBUTTONDOWN,
                        (MouseButton.Middle, false) => NativeMethods.WM_MBUTTONUP,
                        _ => NativeMethods.WM_LBUTTONDOWN,
                    };
                    nint wParam = down ? (ev.Button == MouseButton.Left ? 1 : ev.Button == MouseButton.Right ? 2 : 16) : 0;
                    NativeMethods.PostMessageW(hwnd, msg, wParam, lParam);
                }
                break;
            }
            case OSEventKind.Scroll:
            {
                var pt = new NativeMethods.POINT
                {
                    X = (int)Math.Round(ev.X ?? 0),
                    Y = (int)Math.Round(ev.Y ?? 0),
                };
                var lParam = MakeLParam(pt.X, pt.Y); // WM_MOUSEWHEEL expects screen coords
                if (ev.Dy != 0)
                {
                    var wParam = unchecked((nint)((ev.Dy * WheelDelta) << 16));
                    NativeMethods.PostMessageW(hwnd, NativeMethods.WM_MOUSEWHEEL, wParam, lParam);
                }
                if (ev.Dx != 0)
                {
                    var wParam = unchecked((nint)((ev.Dx * WheelDelta) << 16));
                    NativeMethods.PostMessageW(hwnd, NativeMethods.WM_MOUSEHWHEEL, wParam, lParam);
                }
                break;
            }
            case OSEventKind.KeyDown:
            case OSEventKind.KeyUp:
            {
                if (ev.Key is null || CoreKeys.ToWinVirtualKey(ev.Key) is not WinKeyInfo vk || vk.Vk == 0) return;
                uint msg = ev.Kind == OSEventKind.KeyDown ? (uint)NativeMethods.WM_KEYDOWN : (uint)NativeMethods.WM_KEYUP;
                nint lParam = ev.Kind == OSEventKind.KeyUp ? unchecked((nint)0xC0000001) : 1;
                NativeMethods.PostMessageW(hwnd, msg, vk.Vk, lParam);
                break;
            }
            case OSEventKind.Unicode:
            {
                foreach (var ch in ev.Text ?? "")
                {
                    NativeMethods.PostMessageW(hwnd, NativeMethods.WM_CHAR, ch, 1);
                }
                break;
            }
        }
    }
}
