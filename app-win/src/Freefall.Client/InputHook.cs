using System.Runtime.InteropServices;
using Freefall.Client.Win32;
using Freefall.Core;

namespace Freefall.Client;

public enum TalkHotkey
{
    CtrlSpace,
    AltSpace,
    CtrlShiftSpace,
}

public static class TalkHotkeyExtensions
{
    public static string Label(this TalkHotkey hotkey) => hotkey switch
    {
        TalkHotkey.CtrlSpace => "Ctrl+Space",
        TalkHotkey.AltSpace => "Alt+Space",
        TalkHotkey.CtrlShiftSpace => "Ctrl+Shift+Space",
        _ => "Ctrl+Space",
    };

    public static TalkHotkey Parse(string? raw) => raw?.Trim() switch
    {
        "AltSpace" => TalkHotkey.AltSpace,
        "CtrlShiftSpace" => TalkHotkey.CtrlShiftSpace,
        _ => TalkHotkey.CtrlSpace,
    };
}

/// <summary>
/// Global WH_KEYBOARD_LL + WH_MOUSE_LL hook for:
/// 1) Esc x2 emergency kill switch and user-takeover interruption via InputArbiter
/// 2) Configurable push-to-talk hotkey (hold to talk, release to end)
/// 3) Return/Esc handling when a confirmation pill is visible
/// </summary>
public sealed class InputHook : IDisposable
{
    private const int VkSpace = 0x20;
    private const int VkReturn = 0x0D;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12; // Alt
    private const int VkLShift = 0xA0;
    private const int VkRShift = 0xA1;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;

    private readonly SessionClock _clock;
    private InputArbiter _arbiter = new();
    private nint _kbHook;
    private nint _mouseHook;
    private NativeMethods.LowLevelProc? _kbProc;
    private NativeMethods.LowLevelProc? _mouseProc;
    private bool _talkHeld;

    public Func<bool>? IsAgentBusy { get; set; }
    public Func<bool>? IsConfirmActive { get; set; }
    public TalkHotkey Hotkey { get; set; } = TalkHotkey.CtrlSpace;

    public event Action<InputDecision>? OnDecision;
    public event Action? OnTalkDown;
    public event Action? OnTalkUp;
    public event Action<bool>? OnConfirmShortcut;

    public InputHook(SessionClock clock)
    {
        _clock = clock;
    }

    public bool Start()
    {
        if (_kbHook != 0 || _mouseHook != 0) return true;
        _kbProc = KeyboardCallback;
        _mouseProc = MouseCallback;
        var mod = NativeMethods.GetModuleHandleW(null);
        _kbHook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_KEYBOARD_LL, _kbProc, mod, 0);
        _mouseHook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_MOUSE_LL, _mouseProc, mod, 0);
        if (_kbHook == 0 || _mouseHook == 0)
        {
            Stop();
            return false;
        }
        return true;
    }

    public void Stop()
    {
        if (_kbHook != 0)
        {
            NativeMethods.UnhookWindowsHookEx(_kbHook);
            _kbHook = 0;
        }
        if (_mouseHook != 0)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = 0;
        }
        _kbProc = null;
        _mouseProc = null;
        _talkHeld = false;
    }

    public void ResetKillSwitch() => _arbiter.ResetKillSwitch();

    private static bool IsDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    private bool HotkeyModifiersPressed()
    {
        var ctrl = IsDown(VkControl);
        var alt = IsDown(VkMenu);
        var shift = IsDown(VkShift);
        return Hotkey switch
        {
            TalkHotkey.CtrlSpace => ctrl && !alt && !shift,
            TalkHotkey.AltSpace => alt && !ctrl && !shift,
            TalkHotkey.CtrlShiftSpace => ctrl && shift && !alt,
            _ => ctrl && !alt && !shift,
        };
    }

    private static bool IsModifierVk(uint vk) =>
        vk is VkShift or VkLShift or VkRShift or VkControl or VkLControl or VkRControl or VkMenu or VkLMenu or VkRMenu;

    private nint KeyboardCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && lParam != 0)
        {
            var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            if (unchecked((long)kb.dwExtraInfo) != FreefallConstants.EventTag)
            {
                var msg = (int)wParam;
                var isDown = msg is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;
                var isUp = msg is NativeMethods.WM_KEYUP or NativeMethods.WM_SYSKEYUP;

                if (isDown && IsConfirmActive?.Invoke() == true)
                {
                    if (kb.vkCode == VkReturn)
                    {
                        OnConfirmShortcut?.Invoke(true);
                        return 1;
                    }
                    if (kb.vkCode == Freefall.Core.Keys.EscapeVirtualKey)
                    {
                        OnConfirmShortcut?.Invoke(false);
                        return 1;
                    }
                }

                // Push-to-talk hotkey handling
                if (kb.vkCode == VkSpace)
                {
                    if (isDown && (_talkHeld || HotkeyModifiersPressed()))
                    {
                        if (!_talkHeld)
                        {
                            _talkHeld = true;
                            OnTalkDown?.Invoke();
                        }
                        return 1;
                    }
                    if (isUp && _talkHeld)
                    {
                        _talkHeld = false;
                        OnTalkUp?.Invoke();
                        return 1;
                    }
                }
                else if (isUp && _talkHeld && IsModifierVk(kb.vkCode))
                {
                    _talkHeld = false;
                    OnTalkUp?.Invoke();
                }

                if (isDown || isUp)
                {
                    var kind = IsModifierVk(kb.vkCode)
                        ? ObservedInputKind.FlagsChanged
                        : isDown ? ObservedInputKind.KeyDown : ObservedInputKind.KeyUp;
                    var obs = new ObservedInput(
                        kind,
                        checked((ushort)kb.vkCode),
                        unchecked((long)kb.dwExtraInfo),
                        _clock.Now());
                    var decision = _arbiter.Observe(obs, IsAgentBusy?.Invoke() == true);
                    if (decision != InputDecision.Ignore)
                    {
                        OnDecision?.Invoke(decision);
                    }
                }
            }
        }
        return NativeMethods.CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    private nint MouseCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && lParam != 0)
        {
            var ms = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
            if (unchecked((long)ms.dwExtraInfo) != FreefallConstants.EventTag)
            {
                ObservedInputKind? kind = (int)wParam switch
                {
                    NativeMethods.WM_MOUSEMOVE => ObservedInputKind.MouseMove,
                    NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN or NativeMethods.WM_MBUTTONDOWN => ObservedInputKind.MouseDown,
                    NativeMethods.WM_LBUTTONUP or NativeMethods.WM_RBUTTONUP or NativeMethods.WM_MBUTTONUP => ObservedInputKind.MouseUp,
                    NativeMethods.WM_MOUSEWHEEL or NativeMethods.WM_MOUSEHWHEEL => ObservedInputKind.Scroll,
                    _ => null,
                };
                if (kind is ObservedInputKind k)
                {
                    var obs = new ObservedInput(k, null, unchecked((long)ms.dwExtraInfo), _clock.Now());
                    var decision = _arbiter.Observe(obs, IsAgentBusy?.Invoke() == true);
                    if (decision != InputDecision.Ignore)
                    {
                        OnDecision?.Invoke(decision);
                    }
                }
            }
        }
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    public void Dispose() => Stop();
}
