using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Freefall.Core;

public enum MouseButton
{
    Left,
    Right,
    Middle,
}

public static class MouseButtonExtensions
{
    public static string Wire(this MouseButton b) => b switch
    {
        MouseButton.Left => "left",
        MouseButton.Right => "right",
        MouseButton.Middle => "middle",
        _ => "left",
    };

    public static bool TryParseWire(string value, out MouseButton button)
    {
        switch (value.ToLowerInvariant())
        {
            case "left": button = MouseButton.Left; return true;
            case "right": button = MouseButton.Right; return true;
            case "middle": button = MouseButton.Middle; return true;
            default: button = MouseButton.Left; return false;
        }
    }
}

public abstract record Command
{
    public abstract string Verb { get; }
    public virtual bool IsMutating => Verb is "click" or "double" or "drag" or "type" or "press" or "hold" or "scroll";
    public virtual (int X, int Y)? Point => null;

    public sealed record Move(int X, int Y) : Command
    {
        public override string Verb => "move";
        public override (int X, int Y)? Point => (X, Y);
    }

    public sealed record Click(int X, int Y, MouseButton Button, int Count) : Command
    {
        public override string Verb => "click";
        public override (int X, int Y)? Point => (X, Y);
    }

    public sealed record DoubleClick(int X, int Y) : Command
    {
        public override string Verb => "double";
        public override (int X, int Y)? Point => (X, Y);
    }

    public sealed record Drag(int X1, int Y1, int X2, int Y2) : Command
    {
        public override string Verb => "drag";
        public override (int X, int Y)? Point => (X1, Y1);
    }

    public sealed record Scroll(int X, int Y, int Dx, int Dy) : Command
    {
        public override string Verb => "scroll";
        public override (int X, int Y)? Point => (X, Y);
    }

    public sealed record TypeText(string Text) : Command
    {
        public override string Verb => "type";
    }

    public sealed record Press(IReadOnlyList<string> Keys) : Command
    {
        public override string Verb => "press";
    }

    public sealed record Hold(string Key) : Command
    {
        public override string Verb => "hold";
    }

    public sealed record Release(string Key) : Command
    {
        public override string Verb => "release";
    }

    public sealed record HoldMouse(MouseButton Button) : Command
    {
        public override string Verb => "hold";
    }

    public sealed record ReleaseMouse() : Command
    {
        public override string Verb => "release";
    }

    public sealed record Wait(int Ms) : Command
    {
        public override string Verb => "wait";
    }

    public sealed record Inspect(int X, int Y, int W, int H) : Command
    {
        public override string Verb => "inspect";
        public override (int X, int Y)? Point => (X + W / 2, Y + H / 2);
    }

    public sealed record Say(string Text) : Command
    {
        public override string Verb => "say";
    }

    public sealed record Done(string Text) : Command
    {
        public override string Verb => "done";
    }

    public sealed record Note(string Text) : Command
    {
        public override string Verb => "note";
    }

    public sealed record TaskAdd(string Text) : Command
    {
        public override string Verb => "task";
    }

    public sealed record TaskActivate(int Id) : Command
    {
        public override string Verb => "task";
    }

    public sealed record TaskDone(int Id) : Command
    {
        public override string Verb => "task";
    }
}

public sealed record ParsedLine(string Raw, int Index, Command? Command, string? RejectedReason)
{
    public bool IsRejected => RejectedReason is not null;
}

public static partial class CommandParser
{
    public const int MaxWaitMs = 10_000;
    public const int MaxTypeChars = 2_000;

    private static readonly HashSet<string> Verbs = new(StringComparer.Ordinal)
    {
        "move", "click", "double", "drag", "scroll", "type", "press", "hold", "release",
        "wait", "inspect", "say", "done", "task", "note",
    };

    private static readonly Dictionary<string, string> VerbAliases = new(StringComparer.Ordinal)
    {
        ["doubleclick"] = "double",
        ["double_click"] = "double",
        ["dblclick"] = "double",
        ["rightclick"] = "click",
        ["right_click"] = "click",
        ["mouse_move"] = "move",
        ["hover"] = "move",
        ["key"] = "press",
        ["hotkey"] = "press",
        ["keypress"] = "press",
        ["sleep"] = "wait",
        ["finish"] = "done",
        ["write"] = "type",
    };

    private static readonly HashSet<string> StringVerbs = new(StringComparer.Ordinal)
    {
        "type", "say", "done", "note",
    };

    [GeneratedRegex(@"^(?:[-*•>]+\s*|\d+[.)]\s+|`+)")]
    private static partial Regex PrefixRegex();

    [GeneratedRegex(@"^([A-Za-z_]+)\((.*)\)\s*;?$")]
    private static partial Regex CallSyntaxRegex();

    [GeneratedRegex(@"^[A-Za-z_]+")]
    private static partial Regex VerbRegex();

    [GeneratedRegex(@"^-?\d+(?:\.\d+)?$")]
    private static partial Regex NumRegex();

    [GeneratedRegex(@"^x\d+$")]
    private static partial Regex RepeatCountRegex();

    internal static bool IsFenceTag(string rest) => Regex.IsMatch(rest, @"^[A-Za-z0-9_-]+$");
    internal static bool ContainsVerb(string word) => Verbs.Contains(word.ToLowerInvariant());

    internal static string Unquote(string text)
    {
        var s = text.Trim();
        if (s.Length < 2 || (s[0] != '"' && s[0] != '\'') || s[^1] != s[0])
        {
            return s;
        }
        var sb = new StringBuilder(s.Length - 2);
        for (var i = 1; i < s.Length - 1; i++)
        {
            var ch = s[i];
            if (ch == '\\' && i + 1 < s.Length - 1)
            {
                var next = s[i + 1];
                switch (next)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case '"':
                    case '\'':
                    case '\\':
                        sb.Append(next);
                        break;
                    default:
                        sb.Append('\\');
                        sb.Append(next);
                        break;
                }
                i++;
                continue;
            }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    internal static string Clean(string line)
    {
        var s = line
            .Replace('\u201C', '"')
            .Replace('\u201D', '"')
            .Replace('\u201E', '"')
            .Replace('\u2018', '\'')
            .Replace('\u2019', '\'')
            .Trim();
        s = PrefixRegex().Replace(s, "", 1);
        s = s.Trim('`', ' ');
        var m = CallSyntaxRegex().Match(s);
        if (m.Success)
        {
            s = $"{m.Groups[1].Value} {m.Groups[2].Value}";
        }
        return s;
    }

    private static int[]? ParseNums(IReadOnlyList<string> tokens, int count)
    {
        if (tokens.Count < count)
        {
            return null;
        }
        var outNums = new int[count];
        for (var i = 0; i < count; i++)
        {
            var t = tokens[i];
            if (!NumRegex().IsMatch(t))
            {
                return null;
            }
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                || d < int.MinValue || d > int.MaxValue)
            {
                return null;
            }
            outNums[i] = (int)Math.Round(d, MidpointRounding.ToEven);
        }
        return outNums;
    }

    public static ParsedLine? Parse(string line, int? width = null, int? height = null, int index = 0)
    {
        var s = Clean(line);
        if (s.Length == 0 || s.StartsWith('#') || s.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }
        var vm = VerbRegex().Match(s);
        if (!vm.Success)
        {
            return null;
        }
        var verbWord = vm.Value;
        var tailAfterVerb = s[vm.Length..];
        if (tailAfterVerb.Length > 0 && char.IsDigit(tailAfterVerb[0]))
        {
            return null;
        }
        var rest = tailAfterVerb.Trim();
        var verbRaw = verbWord.ToLowerInvariant();
        var verb = VerbAliases.TryGetValue(verbRaw, out var aliased) ? aliased : verbRaw;
        if (!Verbs.Contains(verb))
        {
            return null;
        }

        ParsedLine Ok(Command cmd) => new(s, index, cmd, null);
        ParsedLine Bad(string reason) => new(s, index, null, reason);
        bool InBounds(int x, int y) => width is int w && height is int h
            ? x >= 0 && x < w && y >= 0 && y < h
            : x >= 0 && y >= 0;

        if (StringVerbs.Contains(verb))
        {
            var r = rest;
            var quoted = r.Length >= 2 && (r[0] == '"' || r[0] == '\'') && r[^1] == r[0];
            if (!quoted && char.IsUpper(verbWord[0]))
            {
                return null;
            }
            if (r.StartsWith(':'))
            {
                r = r[1..].Trim();
            }
            var text = Unquote(r);
            return verb switch
            {
                "type" when text.Length == 0 => Bad("type needs text"),
                "type" when text.Length > MaxTypeChars => Bad($"type text longer than {MaxTypeChars} chars"),
                "type" => Ok(new Command.TypeText(text)),
                "say" => Ok(new Command.Say(text)),
                "done" => Ok(new Command.Done(text)),
                _ => Ok(new Command.Note(text)),
            };
        }

        var tokens = rest.Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var firstIsNum = tokens.Length > 0 && (char.IsDigit(tokens[0][0]) || (tokens[0][0] == '-' && tokens[0].Length > 1 && char.IsDigit(tokens[0][1])));

        switch (verb)
        {
            case "move":
            case "double":
            {
                var xy = ParseNums(tokens, 2);
                if (xy is null)
                {
                    return firstIsNum ? Bad($"{verb} needs X Y") : null;
                }
                if (!InBounds(xy[0], xy[1]))
                {
                    return Bad($"point {xy[0]},{xy[1]} outside screenshot");
                }
                return Ok(verb == "move" ? new Command.Move(xy[0], xy[1]) : new Command.DoubleClick(xy[0], xy[1]));
            }
            case "click":
            {
                var xy = ParseNums(tokens, 2);
                if (xy is null)
                {
                    return firstIsNum ? Bad("click needs X Y") : null;
                }
                if (!InBounds(xy[0], xy[1]))
                {
                    return Bad($"point {xy[0]},{xy[1]} outside screenshot");
                }
                var button = verbRaw is "rightclick" or "right_click" ? MouseButton.Right : MouseButton.Left;
                var count = 1;
                foreach (var t in tokens.Skip(2))
                {
                    var tl = t.ToLowerInvariant();
                    if (MouseButtonExtensions.TryParseWire(tl, out var b))
                    {
                        button = b;
                    }
                    else if (RepeatCountRegex().IsMatch(tl) && int.TryParse(tl[1..], out var n))
                    {
                        count = n;
                    }
                    else
                    {
                        return Bad($"unknown click option '{t}'");
                    }
                }
                if (count is < 1 or > 3)
                {
                    return Bad("click count must be 1-3");
                }
                return Ok(new Command.Click(xy[0], xy[1], button, count));
            }
            case "drag":
            {
                var v = ParseNums(tokens, 4);
                if (v is null)
                {
                    return Bad("drag needs X1 Y1 X2 Y2");
                }
                if (!InBounds(v[0], v[1]) || !InBounds(v[2], v[3]))
                {
                    return Bad("drag point outside screenshot");
                }
                return Ok(new Command.Drag(v[0], v[1], v[2], v[3]));
            }
            case "scroll":
            {
                var v = ParseNums(tokens, 4);
                if (v is null)
                {
                    return Bad("scroll needs X Y DX DY");
                }
                if (!InBounds(v[0], v[1]))
                {
                    return Bad("scroll point outside screenshot");
                }
                return Ok(new Command.Scroll(v[0], v[1], v[2], v[3]));
            }
            case "inspect":
            {
                var v = ParseNums(tokens, 4);
                if (v is null)
                {
                    return Bad("inspect needs X Y W H");
                }
                if (v[2] <= 0 || v[3] <= 0)
                {
                    return Bad("inspect needs positive W H");
                }
                return Ok(new Command.Inspect(v[0], v[1], v[2], v[3]));
            }
            case "press":
            {
                if (tokens.Length == 0)
                {
                    return Bad("press needs KEY[+KEY]");
                }
                var combo = rest.Contains('+') ? Keys.ParseCombo(rest.Replace(" ", "")) : Keys.ParseCombo(tokens[0]);
                if (combo is null)
                {
                    return Bad($"unknown key in '{rest}'");
                }
                return Ok(new Command.Press(combo));
            }
            case "hold":
            case "release":
            {
                if (tokens.Length == 0)
                {
                    return Bad($"{verb} needs KEY");
                }
                var first = tokens[0];
                if (first.Equals("mouse", StringComparison.OrdinalIgnoreCase))
                {
                    if (verb == "release")
                    {
                        return Ok(new Command.ReleaseMouse());
                    }
                    var bStr = tokens.Length > 1 ? tokens[1] : "left";
                    if (!MouseButtonExtensions.TryParseWire(bStr, out var button))
                    {
                        return Bad($"unknown mouse button '{tokens[1]}'");
                    }
                    return Ok(new Command.HoldMouse(button));
                }
                if (verb == "release" && first.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    return Ok(new Command.Release("all"));
                }
                var key = Keys.Normalize(first);
                if (key is null)
                {
                    return Bad($"unknown key '{first}'");
                }
                return Ok(verb == "hold" ? new Command.Hold(key) : new Command.Release(key));
            }
            case "wait":
            {
                var v = ParseNums(tokens, 1);
                if (v is null)
                {
                    return Bad("wait needs MS");
                }
                if (v[0] is < 0 or > MaxWaitMs)
                {
                    return Bad($"wait must be 0-{MaxWaitMs} ms");
                }
                return Ok(new Command.Wait(v[0]));
            }
            case "task":
            {
                var sp = rest.IndexOf(' ');
                var sub = (sp >= 0 ? rest[..sp] : rest).ToLowerInvariant();
                var tail = sp >= 0 ? rest[(sp + 1)..] : "";
                switch (sub)
                {
                    case "add":
                    {
                        var text = Unquote(tail);
                        if (text.Length == 0)
                        {
                            return Bad("task add needs text");
                        }
                        return Ok(new Command.TaskAdd(text));
                    }
                    case "activate":
                    case "done":
                    {
                        var tid = tail.Trim().Trim('"');
                        if (!int.TryParse(tid, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 0)
                        {
                            return Bad($"task {sub} needs a numeric ID");
                        }
                        return Ok(sub == "activate" ? new Command.TaskActivate(id) : new Command.TaskDone(id));
                    }
                    default:
                        return Bad("task needs add|activate|done");
                }
            }
            default:
                return null;
        }
    }
}

public sealed class LineParser
{
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string Buffer { get; private set; } = "";
    public int Count { get; private set; }
    public List<string> Prose { get; } = [];
    private bool _inFence;

    public LineParser(int? width = null, int? height = null)
    {
        Width = width;
        Height = height;
    }

    public List<ParsedLine> Feed(string chunk)
    {
        Buffer += chunk;
        var outList = new List<ParsedLine>();
        while (true)
        {
            var nl = Buffer.IndexOf('\n');
            if (nl < 0)
            {
                break;
            }
            var line = Buffer[..nl].TrimEnd('\r');
            Buffer = Buffer[(nl + 1)..];
            outList.AddRange(HandleLine(line));
        }
        return outList;
    }

    public List<ParsedLine> Flush()
    {
        var line = Buffer;
        Buffer = "";
        return string.IsNullOrWhiteSpace(line) ? [] : HandleLine(line);
    }

    private List<ParsedLine> HandleLine(string rawLine)
    {
        var line = rawLine;
        var stripped = line.Trim();
        if (stripped.StartsWith("```", StringComparison.Ordinal))
        {
            _inFence = !_inFence;
            var rest = stripped.TrimStart('`').Trim();
            if (rest.Length == 0 || (CommandParser.IsFenceTag(rest) && !CommandParser.ContainsVerb(rest)))
            {
                return [];
            }
            line = rest;
        }
        var parsed = CommandParser.Parse(line, Width, Height, Count);
        if (parsed is null)
        {
            if (stripped.Length > 0)
            {
                Prose.Add(stripped);
            }
            return [];
        }
        Count++;
        return [parsed];
    }
}
