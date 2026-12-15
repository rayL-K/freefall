namespace Freefall.Core;

public readonly record struct WinKeyInfo(ushort Vk, bool Extended = false);

/// <summary>
/// Canonical key names, aliases, macOS modifier flag masks (for cross-platform EventPlan compatibility),
/// and Win32 virtual-key mappings. Mirrors FreefallCore/Keys.swift and act/keys.py.
/// </summary>
public static class Keys
{
    public const int EscapeVirtualKey = 0x1B;

    public static readonly IReadOnlyDictionary<string, ushort> MacCodes = new Dictionary<string, ushort>(StringComparer.Ordinal)
    {
        // letters
        ["a"] = 0, ["s"] = 1, ["d"] = 2, ["f"] = 3, ["h"] = 4, ["g"] = 5, ["z"] = 6, ["x"] = 7, ["c"] = 8, ["v"] = 9,
        ["b"] = 11, ["q"] = 12, ["w"] = 13, ["e"] = 14, ["r"] = 15, ["y"] = 16, ["t"] = 17, ["o"] = 31, ["u"] = 32,
        ["i"] = 34, ["p"] = 35, ["l"] = 37, ["j"] = 38, ["k"] = 40, ["n"] = 45, ["m"] = 46,
        // digits
        ["1"] = 18, ["2"] = 19, ["3"] = 20, ["4"] = 21, ["6"] = 22, ["5"] = 23, ["9"] = 25, ["7"] = 26, ["8"] = 28, ["0"] = 29,
        // punctuation
        ["="] = 24, ["-"] = 27, ["]"] = 30, ["["] = 33, ["'"] = 39, [";"] = 41, ["\\"] = 42, [","] = 43, ["/"] = 44,
        ["."] = 47, ["`"] = 50,
        // named keys
        ["return"] = 36, ["tab"] = 48, ["space"] = 49, ["delete"] = 51, ["escape"] = 53,
        ["forwarddelete"] = 117, ["home"] = 115, ["end"] = 119, ["pageup"] = 116, ["pagedown"] = 121,
        ["left"] = 123, ["right"] = 124, ["down"] = 125, ["up"] = 126, ["help"] = 114, ["capslock"] = 57,
        ["f1"] = 122, ["f2"] = 120, ["f3"] = 99, ["f4"] = 118, ["f5"] = 96, ["f6"] = 97, ["f7"] = 98, ["f8"] = 100,
        ["f9"] = 101, ["f10"] = 109, ["f11"] = 103, ["f12"] = 111,
        ["volumeup"] = 72, ["volumedown"] = 73, ["mute"] = 74,
        // modifiers
        ["cmd"] = 55, ["shift"] = 56, ["option"] = 58, ["control"] = 59, ["fn"] = 63,
        ["rightcmd"] = 54, ["rightshift"] = 60, ["rightoption"] = 61, ["rightcontrol"] = 62,
    };

    public static readonly IReadOnlyDictionary<string, WinKeyInfo> WinVirtualKeys = new Dictionary<string, WinKeyInfo>(StringComparer.Ordinal)
    {
        // letters (VK_A..VK_Z)
        ["a"] = new(0x41), ["b"] = new(0x42), ["c"] = new(0x43), ["d"] = new(0x44), ["e"] = new(0x45),
        ["f"] = new(0x46), ["g"] = new(0x47), ["h"] = new(0x48), ["i"] = new(0x49), ["j"] = new(0x4A),
        ["k"] = new(0x4B), ["l"] = new(0x4C), ["m"] = new(0x4D), ["n"] = new(0x4E), ["o"] = new(0x4F),
        ["p"] = new(0x50), ["q"] = new(0x51), ["r"] = new(0x52), ["s"] = new(0x53), ["t"] = new(0x54),
        ["u"] = new(0x55), ["v"] = new(0x56), ["w"] = new(0x57), ["x"] = new(0x58), ["y"] = new(0x59),
        ["z"] = new(0x5A),
        // digits ('0'..'9')
        ["0"] = new(0x30), ["1"] = new(0x31), ["2"] = new(0x32), ["3"] = new(0x33), ["4"] = new(0x34),
        ["5"] = new(0x35), ["6"] = new(0x36), ["7"] = new(0x37), ["8"] = new(0x38), ["9"] = new(0x39),
        // US OEM punctuation
        ["="] = new(0xBB), ["-"] = new(0xBD), ["]"] = new(0xDD), ["["] = new(0xDB), ["'"] = new(0xDE),
        [";"] = new(0xBA), ["\\"] = new(0xDC), [","] = new(0xBC), ["/"] = new(0xBF), ["."] = new(0xBE),
        ["`"] = new(0xC0),
        // named keys
        ["return"] = new(0x0D), ["tab"] = new(0x09), ["space"] = new(0x20), ["delete"] = new(0x08),
        ["escape"] = new(0x1B), ["forwarddelete"] = new(0x2E, true),
        ["home"] = new(0x24, true), ["end"] = new(0x23, true), ["pageup"] = new(0x21, true), ["pagedown"] = new(0x22, true),
        ["left"] = new(0x25, true), ["up"] = new(0x26, true), ["right"] = new(0x27, true), ["down"] = new(0x28, true),
        ["help"] = new(0x2F), ["capslock"] = new(0x14),
        ["f1"] = new(0x70), ["f2"] = new(0x71), ["f3"] = new(0x72), ["f4"] = new(0x73),
        ["f5"] = new(0x74), ["f6"] = new(0x75), ["f7"] = new(0x76), ["f8"] = new(0x77),
        ["f9"] = new(0x78), ["f10"] = new(0x79), ["f11"] = new(0x7A), ["f12"] = new(0x7B),
        ["volumeup"] = new(0xAF, true), ["volumedown"] = new(0xAE, true), ["mute"] = new(0xAD, true),
        // modifiers (cmd maps to Windows key LWIN/RWIN; option -> MENU; control -> CONTROL)
        ["cmd"] = new(0x5B, true), ["rightcmd"] = new(0x5C, true),
        ["shift"] = new(0xA0), ["rightshift"] = new(0xA1),
        ["option"] = new(0xA4), ["rightoption"] = new(0xA5, true),
        ["control"] = new(0xA2), ["rightcontrol"] = new(0xA3, true),
        ["fn"] = new(0x00),
    };

    public static readonly IReadOnlyDictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["command"] = "cmd", ["meta"] = "cmd", ["super"] = "cmd", ["win"] = "cmd", ["⌘"] = "cmd",
        ["alt"] = "option", ["opt"] = "option", ["⌥"] = "option",
        ["ctrl"] = "control", ["ctl"] = "control", ["⌃"] = "control",
        ["⇧"] = "shift",
        ["enter"] = "return", ["ret"] = "return", ["↩"] = "return",
        ["esc"] = "escape",
        ["backspace"] = "delete", ["bksp"] = "delete", ["del"] = "forwarddelete",
        ["pgup"] = "pageup", ["pgdn"] = "pagedown", ["page_up"] = "pageup", ["page_down"] = "pagedown",
        ["arrowleft"] = "left", ["arrowright"] = "right", ["arrowup"] = "up", ["arrowdown"] = "down",
        ["spacebar"] = "space", ["minus"] = "-", ["equal"] = "=", ["equals"] = "=", ["comma"] = ",",
        ["period"] = ".", ["slash"] = "/", ["backslash"] = "\\", ["semicolon"] = ";", ["quote"] = "'",
        ["backtick"] = "`", ["grave"] = "`", ["plus"] = "=",
    };

    public static readonly IReadOnlyDictionary<string, ulong> ModifierFlags = new Dictionary<string, ulong>(StringComparer.Ordinal)
    {
        ["shift"] = 0x0002_0000,
        ["control"] = 0x0004_0000,
        ["option"] = 0x0008_0000,
        ["cmd"] = 0x0010_0000,
        ["fn"] = 0x0080_0000,
        ["rightshift"] = 0x0002_0000,
        ["rightcontrol"] = 0x0004_0000,
        ["rightoption"] = 0x0008_0000,
        ["rightcmd"] = 0x0010_0000,
    };

    public static bool IsModifier(string key) => ModifierFlags.ContainsKey(key);

    public static string? Normalize(string name)
    {
        var k = name.Trim().ToLowerInvariant();
        if (k.Length == 0)
        {
            return null;
        }
        if (k.Length == 1 && MacCodes.ContainsKey(k))
        {
            return k;
        }
        var canonical = Aliases.TryGetValue(k, out var alias) ? alias : k;
        return MacCodes.ContainsKey(canonical) ? canonical : null;
    }

    public static List<string>? ParseCombo(string combo)
    {
        var text = combo.Trim();
        if (text == "+")
        {
            return null;
        }
        var parts = text.Replace(" ", "").Split('+').ToList();
        if (parts.Count >= 2 && parts[^1] == "" && text.EndsWith("++", StringComparison.Ordinal))
        {
            parts = parts.Take(parts.Count - 2).Append("=").ToList();
        }
        var keys = new List<string>(parts.Count);
        foreach (var p in parts)
        {
            if (p.Length == 0)
            {
                return null;
            }
            var n = Normalize(p);
            if (n is null)
            {
                return null;
            }
            keys.Add(n);
        }
        return keys.Count == 0 ? null : keys;
    }

    public static ulong Flags(IEnumerable<string> keys)
    {
        ulong f = 0;
        foreach (var k in keys)
        {
            if (ModifierFlags.TryGetValue(k, out var m))
            {
                f |= m;
            }
        }
        return f;
    }

    public static WinKeyInfo? ToWinVirtualKey(string canonicalKey) =>
        WinVirtualKeys.TryGetValue(canonicalKey, out var info) ? info : null;
}
