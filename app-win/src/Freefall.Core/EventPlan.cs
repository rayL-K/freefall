using System.Globalization;

namespace Freefall.Core;

public enum OSEventKind
{
    MouseMove,
    MouseDown,
    MouseUp,
    MouseDrag,
    KeyDown,
    KeyUp,
    Scroll,
    Unicode,
    Sleep,
}

public sealed class OSEvent
{
    public OSEventKind Kind { get; init; }
    public double? X { get; init; }
    public double? Y { get; init; }
    public MouseButton Button { get; init; } = MouseButton.Left;
    public int ClickState { get; init; } = 1;
    public ushort? KeyCode { get; init; }
    public string? Key { get; init; }
    public ulong Flags { get; init; }
    public string? Text { get; init; }
    public int Dx { get; init; }
    public int Dy { get; init; }
    public int Ms { get; init; }

    public OSEvent(
        OSEventKind kind,
        double? x = null,
        double? y = null,
        MouseButton button = MouseButton.Left,
        int clickState = 1,
        string? key = null,
        ulong flags = 0,
        string? text = null,
        int dx = 0,
        int dy = 0,
        int ms = 0)
    {
        Kind = kind;
        X = x;
        Y = y;
        Button = button;
        ClickState = clickState;
        Key = key;
        KeyCode = key is not null && Keys.MacCodes.TryGetValue(key, out var code) ? code : null;
        Flags = flags;
        Text = text;
        Dx = dx;
        Dy = dy;
        Ms = ms;
    }

    public string Describe()
    {
        var fl = Flags != 0 ? $" flags=0x{Flags:x}" : "";
        switch (Kind)
        {
            case OSEventKind.MouseMove:
            case OSEventKind.MouseDown:
            case OSEventKind.MouseUp:
            case OSEventKind.MouseDrag:
            {
                var at = X.HasValue && Y.HasValue
                    ? string.Create(CultureInfo.InvariantCulture, $"{X.Value:F1},{Y.Value:F1}")
                    : "cursor";
                var btn = Kind == OSEventKind.MouseMove ? "" : $" {Button.Wire()}";
                var n = (Kind is OSEventKind.MouseDown or OSEventKind.MouseUp) && ClickState > 1 ? $" n={ClickState}" : "";
                var kindName = Kind switch
                {
                    OSEventKind.MouseMove => "mouse_move",
                    OSEventKind.MouseDown => "mouse_down",
                    OSEventKind.MouseUp => "mouse_up",
                    _ => "mouse_drag",
                };
                return $"{kindName}({at}){btn}{n}{fl}";
            }
            case OSEventKind.KeyDown:
            case OSEventKind.KeyUp:
            {
                var kindName = Kind == OSEventKind.KeyDown ? "key_down" : "key_up";
                return $"{kindName}({Key ?? "?"}=0x{KeyCode ?? 0:x2}){fl}";
            }
            case OSEventKind.Scroll:
                return string.Create(CultureInfo.InvariantCulture, $"scroll({X ?? 0:F1},{Y ?? 0:F1} dx={Dx} dy={Dy})");
            case OSEventKind.Unicode:
            {
                var t = Text ?? "";
                var preview = t.Length > 40 ? t[..40] + "..." : t;
                return $"unicode(\"{preview}\")";
            }
            case OSEventKind.Sleep:
                return $"sleep({Ms}ms)";
            default:
                return Kind.ToString();
        }
    }
}

public sealed class HeldState
{
    public List<string> KeysList { get; } = [];
    public MouseButton? Button { get; set; }

    public HeldState Clone()
    {
        var copy = new HeldState { Button = Button };
        copy.KeysList.AddRange(KeysList);
        return copy;
    }

    public IEnumerable<string> Modifiers => KeysList.Where(Keys.IsModifier);
    public ulong Flags => Keys.Flags(Modifiers);
    public bool IsEmpty => KeysList.Count == 0 && Button is null;

    public List<string> Names
    {
        get
        {
            var list = new List<string>(KeysList);
            if (Button is MouseButton b)
            {
                list.Add($"mouse_{b.Wire()}");
            }
            return list;
        }
    }
}

public sealed class NoMappingException : Exception
{
    public NoMappingException() : base("pointer command without a frame mapping") { }
}

public static class EventPlanner
{
    public const int ScrollPxPerLine = 40;
    public const int TypeChunkUtf16Units = 20;

    public static List<OSEvent> Plan(Command cmd, Mapping? mapping, HeldState held)
    {
        var f = held.Flags;
        (double X, double Y) Global(int x, int y)
        {
            if (mapping is null)
            {
                throw new NoMappingException();
            }
            return mapping.ToGlobal(x, y);
        }

        switch (cmd)
        {
            case Command.Move(var x, var y):
            {
                var (gx, gy) = Global(x, y);
                if (held.Button is MouseButton b)
                {
                    return [new OSEvent(OSEventKind.MouseDrag, x: gx, y: gy, button: b, flags: f)];
                }
                return [new OSEvent(OSEventKind.MouseMove, x: gx, y: gy, flags: f)];
            }
            case Command.Click(var x, var y, var button, var count):
            {
                var (gx, gy) = Global(x, y);
                var evs = new List<OSEvent> { new(OSEventKind.MouseMove, x: gx, y: gy, flags: f) };
                for (var n = 1; n <= count; n++)
                {
                    evs.Add(new OSEvent(OSEventKind.MouseDown, x: gx, y: gy, button: button, clickState: n, flags: f));
                    evs.Add(new OSEvent(OSEventKind.MouseUp, x: gx, y: gy, button: button, clickState: n, flags: f));
                }
                return evs;
            }
            case Command.DoubleClick(var x, var y):
                return Plan(new Command.Click(x, y, MouseButton.Left, 2), mapping, held);
            case Command.Drag(var x1, var y1, var x2, var y2):
            {
                var (ax, ay) = Global(x1, y1);
                var (bx, by) = Global(x2, y2);
                var evs = new List<OSEvent>
                {
                    new(OSEventKind.MouseMove, x: ax, y: ay, flags: f),
                    new(OSEventKind.MouseDown, x: ax, y: ay, flags: f),
                    new(OSEventKind.Sleep, ms: 50),
                };
                const int steps = 8;
                for (var i = 1; i <= steps; i++)
                {
                    var t = (double)i / steps;
                    evs.Add(new OSEvent(OSEventKind.MouseDrag, x: ax + (bx - ax) * t, y: ay + (by - ay) * t, flags: f));
                    evs.Add(new OSEvent(OSEventKind.Sleep, ms: 12));
                }
                evs.Add(new OSEvent(OSEventKind.MouseUp, x: bx, y: by, flags: f));
                return evs;
            }
            case Command.Scroll(var x, var y, var dx, var dy):
            {
                var (gx, gy) = Global(x, y);
                static int Lines(int d)
                {
                    if (d == 0)
                    {
                        return 0;
                    }
                    var l = -(int)Math.Round((double)d / ScrollPxPerLine, MidpointRounding.AwayFromZero);
                    return l != 0 ? l : (d > 0 ? -1 : 1);
                }
                return
                [
                    new OSEvent(OSEventKind.MouseMove, x: gx, y: gy, flags: f),
                    new OSEvent(OSEventKind.Scroll, x: gx, y: gy, flags: f, dx: Lines(dx), dy: Lines(dy)),
                ];
            }
            case Command.TypeText(var text):
            {
                var evs = new List<OSEvent>();
                var chunk = new System.Text.StringBuilder();
                var units = 0;
                foreach (var rune in text.EnumerateRunes())
                {
                    var u = rune.Utf16SequenceLength;
                    if (units + u > TypeChunkUtf16Units && chunk.Length > 0)
                    {
                        evs.Add(new OSEvent(OSEventKind.Unicode, flags: f, text: chunk.ToString()));
                        chunk.Clear();
                        units = 0;
                    }
                    chunk.Append(rune.ToString());
                    units += u;
                }
                if (chunk.Length > 0)
                {
                    evs.Add(new OSEvent(OSEventKind.Unicode, flags: f, text: chunk.ToString()));
                }
                return evs;
            }
            case Command.Press(var keys):
            {
                var mods = keys.Where(Keys.IsModifier).ToList();
                var mains = keys.Where(k => !Keys.IsModifier(k)).ToList();
                var all = f | Keys.Flags(mods);
                var evs = new List<OSEvent>();
                var acc = f;
                foreach (var m in mods)
                {
                    acc |= Keys.Flags([m]);
                    evs.Add(new OSEvent(OSEventKind.KeyDown, key: m, flags: acc));
                }
                foreach (var k in mains)
                {
                    evs.Add(new OSEvent(OSEventKind.KeyDown, key: k, flags: all));
                    evs.Add(new OSEvent(OSEventKind.KeyUp, key: k, flags: all));
                }
                for (var i = mods.Count - 1; i >= 0; i--)
                {
                    var m = mods[i];
                    acc = (acc & ~Keys.Flags([m])) | f;
                    evs.Add(new OSEvent(OSEventKind.KeyUp, key: m, flags: acc));
                }
                return evs;
            }
            case Command.HoldMouse(var button):
                if (held.Button is not null)
                {
                    return [];
                }
                held.Button = button;
                return [new OSEvent(OSEventKind.MouseDown, button: button, flags: f)];
            case Command.ReleaseMouse:
                if (held.Button is not MouseButton heldBtn)
                {
                    return [];
                }
                held.Button = null;
                return [new OSEvent(OSEventKind.MouseUp, button: heldBtn, flags: f)];
            case Command.Hold(var key):
                if (held.KeysList.Contains(key))
                {
                    return [];
                }
                held.KeysList.Add(key);
                return [new OSEvent(OSEventKind.KeyDown, key: key, flags: held.Flags)];
            case Command.Release(var key):
                if (key == "all")
                {
                    return ReleaseAll(held);
                }
                if (!held.KeysList.Remove(key))
                {
                    return [];
                }
                return [new OSEvent(OSEventKind.KeyUp, key: key, flags: held.Flags)];
            case Command.Wait(var ms):
                return [new OSEvent(OSEventKind.Sleep, ms: ms)];
            default:
                return [];
        }
    }

    public static List<OSEvent> ReleaseAll(HeldState held)
    {
        var evs = new List<OSEvent>();
        if (held.Button is MouseButton b)
        {
            evs.Add(new OSEvent(OSEventKind.MouseUp, button: b));
            held.Button = null;
        }
        while (held.KeysList.Count > 0)
        {
            var k = held.KeysList[^1];
            held.KeysList.RemoveAt(held.KeysList.Count - 1);
            evs.Add(new OSEvent(OSEventKind.KeyUp, key: k, flags: held.Flags));
        }
        return evs;
    }
}
