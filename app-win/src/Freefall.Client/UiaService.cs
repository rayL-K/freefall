using System.Diagnostics;
using System.Windows.Automation;
using Freefall.Client.Win32;
using Freefall.Core;

namespace Freefall.Client;

public readonly record struct ProcessIdentity(int Pid, DateTime StartTimeUtc)
{
    public static ProcessIdentity? Of(int pid)
    {
        if (pid <= 0) return null;
        try
        {
            using var p = Process.GetProcessById(pid);
            return new ProcessIdentity(pid, p.StartTime.ToUniversalTime());
        }
        catch
        {
            return null;
        }
    }

    public static bool StillBound(ProcessIdentity bound, ProcessIdentity? current) =>
        current is ProcessIdentity c && c.Pid == bound.Pid && Math.Abs((c.StartTimeUtc - bound.StartTimeUtc).TotalSeconds) < 1.0;
}

public sealed record WindowEntry(nint Hwnd, int Pid, string OwnerName, RectD Bounds);

public static class WindowFinder
{
    public static Process? FindProcess(string nameOrExe)
    {
        var q = nameOrExe.Trim().ToLowerInvariant();
        if (q.Length == 0) return null;
        if (q.EndsWith(".exe", StringComparison.Ordinal))
        {
            q = q[..^4];
        }
        var ownPid = Environment.ProcessId;
        Process? titleMatch = null;
        foreach (var p in Process.GetProcesses())
        {
            if (p.Id == ownPid)
            {
                p.Dispose();
                continue;
            }
            try
            {
                var pname = p.ProcessName.ToLowerInvariant();
                if (pname == q)
                {
                    return p;
                }
                if (titleMatch is null && !string.IsNullOrEmpty(p.MainWindowTitle)
                    && p.MainWindowTitle.Contains(nameOrExe, StringComparison.OrdinalIgnoreCase))
                {
                    titleMatch = p;
                    continue;
                }
            }
            catch
            {
                // Access denied or exited
            }
            p.Dispose();
        }
        return titleMatch;
    }

    public static (int Pid, string Name)? FrontmostApp(int excludePid)
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == 0) return null;
        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == excludePid) return null;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return ((int)pid, p.ProcessName);
        }
        catch
        {
            return null;
        }
    }

    public static int? PidAtPoint(double gx, double gy, int excludePid)
    {
        var list = EnumerateVisibleWindows();
        foreach (var w in list)
        {
            if (w.Pid != excludePid && w.Bounds.Contains(gx, gy))
            {
                return w.Pid;
            }
        }
        return null;
    }

    public static RectD? WindowRect(nint hwnd)
    {
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out NativeMethods.RECT dwmRect, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>()) == 0)
        {
            if (dwmRect.Width > 0 && dwmRect.Height > 0)
            {
                return new RectD(dwmRect.Left, dwmRect.Top, dwmRect.Width, dwmRect.Height);
            }
        }
        if (NativeMethods.GetWindowRect(hwnd, out var rc) && rc.Width > 0 && rc.Height > 0)
        {
            return new RectD(rc.Left, rc.Top, rc.Width, rc.Height);
        }
        return null;
    }

    public static bool IsCloaked(nint hwnd)
    {
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0)
        {
            return cloaked != 0;
        }
        return false;
    }

    public static List<WindowEntry> EnumerateVisibleWindows()
    {
        var list = new List<WindowEntry>();
        var pidNames = new Dictionary<int, string>();

        bool Callback(nint hwnd, nint lParam)
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) || IsCloaked(hwnd))
            {
                return true;
            }
            var rect = WindowRect(hwnd);
            if (rect is null || rect.Value.Width <= 1 || rect.Value.Height <= 1)
            {
                return true;
            }
            _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var rawPid);
            var pid = (int)rawPid;
            if (!pidNames.TryGetValue(pid, out var name))
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    name = p.ProcessName;
                }
                catch
                {
                    name = "";
                }
                pidNames[pid] = name;
            }
            list.Add(new WindowEntry(hwnd, pid, name, rect.Value));
            return true;
        }

        NativeMethods.EnumWindows(Callback, 0);
        return list;
    }

    public static List<WindowEntry> WindowsForPid(int pid) =>
        EnumerateVisibleWindows().Where(w => w.Pid == pid).ToList();

    public static nint? FindTargetWindow(int pid, double? gx = null, double? gy = null)
    {
        var wins = WindowsForPid(pid);
        if (wins.Count == 0) return null;
        if (gx.HasValue && gy.HasValue)
        {
            var hit = wins.FirstOrDefault(w => w.Bounds.Contains(gx.Value, gy.Value));
            if (hit is not null) return hit.Hwnd;
        }
        var fg = NativeMethods.GetForegroundWindow();
        if (fg != 0 && wins.Any(w => w.Hwnd == fg))
        {
            return fg;
        }
        return wins[0].Hwnd;
    }
}

public sealed record UiaOutcome(bool Ok, string Via, Dictionary<string, string> Observed, AutomationElement? FocusedElement = null);

public static class UiaService
{
    private static readonly HashSet<string> ActionableControlTypes = new(StringComparer.Ordinal)
    {
        "Button", "CheckBox", "RadioButton", "MenuItem", "ComboBox", "Hyperlink", "TabItem",
        "Edit", "Document", "Text", "DataItem", "ListItem", "TreeItem", "Image", "SplitButton",
    };

    private static readonly HashSet<string> TextControlTypes = new(StringComparer.Ordinal)
    {
        "Edit", "Document",
    };

    private static readonly HashSet<string> PressControlTypes = new(StringComparer.Ordinal)
    {
        "Button", "CheckBox", "RadioButton", "MenuItem", "ComboBox", "Hyperlink", "TabItem", "SplitButton", "ListItem",
    };

    public static bool IsAvailable => true;

    public static string ControlTypeName(AutomationElement el)
    {
        try
        {
            var ct = el.Current.ControlType;
            if (ct is null) return "Control";
            var progId = ct.ProgrammaticName ?? "";
            return progId.StartsWith("ControlType.", StringComparison.Ordinal) ? progId["ControlType.".Length..] : progId;
        }
        catch
        {
            return "Control";
        }
    }

    public static Dictionary<string, string> Summarize(AutomationElement el)
    {
        var dict = new Dictionary<string, string>();
        try
        {
            var cur = el.Current;
            var role = ControlTypeName(el);
            dict["role"] = role;
            if (!string.IsNullOrEmpty(cur.Name)) dict["title"] = cur.Name.Length > 200 ? cur.Name[..200] : cur.Name;
            if (!string.IsNullOrEmpty(cur.AutomationId)) dict["id"] = cur.AutomationId;
            if (!string.IsNullOrEmpty(cur.HelpText)) dict["label"] = cur.HelpText;
            // Password fields are never read back or reported.
            if (!cur.IsPassword && el.TryGetCurrentPattern(ValuePattern.Pattern, out var vp) && vp is ValuePattern valuePattern)
            {
                var v = valuePattern.Current.Value;
                if (!string.IsNullOrEmpty(v))
                {
                    dict["value"] = v.Length > 200 ? v[..200] : v;
                }
            }
        }
        catch
        {
            // fail-soft
        }
        return dict;
    }

    public static AxResult QueryElements(string? targetApp, ProcessIdentity? bound, Mapping? mapping, string queryId, int limit = 300, int maxNodes = 4000)
    {
        var ownPid = Environment.ProcessId;
        int? targetPid = null;
        string? appName = null;

        if (!string.IsNullOrWhiteSpace(targetApp))
        {
            if (bound is ProcessIdentity b)
            {
                if (!ProcessIdentity.StillBound(b, ProcessIdentity.Of(b.Pid)))
                {
                    return new AxResult(queryId, null, []);
                }
                targetPid = b.Pid;
                try { using var p = Process.GetProcessById(b.Pid); appName = p.ProcessName; } catch { }
            }
            else
            {
                using var p = WindowFinder.FindProcess(targetApp);
                if (p is not null)
                {
                    targetPid = p.Id;
                    appName = p.ProcessName;
                }
            }
        }
        else
        {
            var fg = WindowFinder.FrontmostApp(ownPid);
            if (fg is not null)
            {
                targetPid = fg.Value.Pid;
                appName = fg.Value.Name;
            }
        }

        if (targetPid is not int pid || mapping is null)
        {
            return new AxResult(queryId, appName, []);
        }

        var winEntries = WindowFinder.WindowsForPid(pid);
        var windowRects = MaskRects(winEntries.Select(w => w.Bounds), mapping);
        var elements = new List<AxElementInfo>();

        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var stack = new Stack<AutomationElement>();
            foreach (var w in winEntries)
            {
                try
                {
                    stack.Push(AutomationElement.FromHandle(w.Hwnd));
                }
                catch
                {
                    // window closed meanwhile
                }
            }

            var seen = 0;
            while (stack.Count > 0 && seen < maxNodes && elements.Count < limit)
            {
                var node = stack.Pop();
                seen++;
                AutomationElement.AutomationElementInformation cur;
                try
                {
                    cur = node.Current;
                }
                catch
                {
                    continue;
                }

                // Never list password fields or anything beneath them.
                if (cur.IsPassword)
                {
                    continue;
                }

                var role = ControlTypeName(node);
                if (ActionableControlTypes.Contains(role))
                {
                    var rect = cur.BoundingRectangle;
                    if (!rect.IsEmpty && rect.Width > 1 && rect.Height > 1)
                    {
                        var p0 = mapping.ToShot(rect.Left, rect.Top);
                        var p1 = mapping.ToShot(
                            Math.Min(rect.Right, mapping.Display.X + mapping.Display.WidthPt - 0.5),
                            Math.Min(rect.Bottom, mapping.Display.Y + mapping.Display.HeightPt - 0.5));
                        if (p0 is not null && p1 is not null)
                        {
                            var title = string.IsNullOrWhiteSpace(cur.Name) ? null : cur.Name;
                            var label = string.IsNullOrWhiteSpace(cur.HelpText) ? null : cur.HelpText;
                            var id = string.IsNullOrWhiteSpace(cur.AutomationId) ? null : cur.AutomationId;
                            string? val = null;
                            if (node.TryGetCurrentPattern(ValuePattern.Pattern, out var vp) && vp is ValuePattern valuePattern)
                            {
                                var rawVal = valuePattern.Current.Value;
                                if (!string.IsNullOrEmpty(rawVal))
                                {
                                    val = rawVal.Length > 120 ? rawVal[..120] : rawVal;
                                }
                            }
                            if (title is not null || label is not null || id is not null || val is not null)
                            {
                                elements.Add(new AxElementInfo(
                                    role, title, label, null, id, val,
                                    p0.Value.X, p0.Value.Y,
                                    Math.Max(1, p1.Value.X - p0.Value.X),
                                    Math.Max(1, p1.Value.Y - p0.Value.Y)));
                            }
                        }
                    }
                }

                if (!TextControlTypes.Contains(role))
                {
                    try
                    {
                        var children = new List<AutomationElement>();
                        var child = walker.GetFirstChild(node);
                        while (child is not null && children.Count < 256)
                        {
                            children.Add(child);
                            child = walker.GetNextSibling(child);
                        }
                        for (var i = children.Count - 1; i >= 0; i--)
                        {
                            stack.Push(children[i]);
                        }
                    }
                    catch
                    {
                        // ignore transient tree errors
                    }
                }
            }
        }
        catch
        {
            // fail-soft
        }

        return new AxResult(
            queryId,
            appName,
            elements,
            windowRects,
            [mapping.SafeShotW, mapping.SafeShotH]);
    }

    public static List<int[]> MaskRects(IEnumerable<RectD> windows, Mapping mapping)
    {
        var rects = new List<int[]>();
        foreach (var w in windows)
        {
            var x0 = Math.Max(0, (int)Math.Floor((w.MinX - mapping.Display.X) * mapping.SafeShotW / mapping.Display.WidthPt));
            var y0 = Math.Max(0, (int)Math.Floor((w.MinY - mapping.Display.Y) * mapping.SafeShotH / mapping.Display.HeightPt));
            var x1 = Math.Min(mapping.SafeShotW, (int)Math.Ceiling((w.MaxX - mapping.Display.X) * mapping.SafeShotW / mapping.Display.WidthPt));
            var y1 = Math.Min(mapping.SafeShotH, (int)Math.Ceiling((w.MaxY - mapping.Display.Y) * mapping.SafeShotH / mapping.Display.HeightPt));
            if (x1 > x0 && y1 > y0)
            {
                rects.Add([x0, y0, x1 - x0, y1 - y0]);
            }
        }
        return rects;
    }

    public static Dictionary<string, string> InspectAt(int pid, double gx, double gy)
    {
        try
        {
            var el = ElementAtForPid(pid, gx, gy);
            return el is not null ? Summarize(el) : [];
        }
        catch
        {
            return [];
        }
    }

    public static AutomationElement? ElementAtForPid(int pid, double gx, double gy)
    {
        try
        {
            var hit = AutomationElement.FromPoint(new System.Windows.Point(gx, gy));
            if (hit is not null && hit.Current.ProcessId == pid)
            {
                return hit;
            }
        }
        catch
        {
            // fallback to walking windows
        }

        var wins = WindowFinder.WindowsForPid(pid);
        AutomationElement? best = null;
        var bestArea = double.MaxValue;
        var walker = TreeWalker.ControlViewWalker;
        var stack = new Stack<AutomationElement>();
        foreach (var w in wins)
        {
            if (w.Bounds.Contains(gx, gy))
            {
                try { stack.Push(AutomationElement.FromHandle(w.Hwnd)); } catch { }
            }
        }

        var seen = 0;
        while (stack.Count > 0 && seen < 3000)
        {
            var n = stack.Pop();
            seen++;
            try
            {
                var r = n.Current.BoundingRectangle;
                if (r.IsEmpty || gx < r.Left || gx >= r.Right || gy < r.Top || gy >= r.Bottom) continue;
                var area = r.Width * r.Height;
                if (area <= bestArea)
                {
                    best = n;
                    bestArea = area;
                }
                var c = walker.GetFirstChild(n);
                while (c is not null)
                {
                    stack.Push(c);
                    c = walker.GetNextSibling(c);
                }
            }
            catch
            {
                // skip stale element
            }
        }
        return best;
    }

    public static UiaOutcome? TryClick(int pid, double gx, double gy)
    {
        var hit = ElementAtForPid(pid, gx, gy);
        if (hit is null) return null;

        var walker = TreeWalker.ControlViewWalker;
        AutomationElement? node = hit;
        for (var depth = 0; depth < 4 && node is not null; depth++)
        {
            try
            {
                var role = ControlTypeName(node);
                if (TextControlTypes.Contains(role))
                {
                    node.SetFocus();
                    return new UiaOutcome(true, "ax-focus", Summarize(node), node);
                }
                if (PressControlTypes.Contains(role))
                {
                    if (node.TryGetCurrentPattern(InvokePattern.Pattern, out var ip) && ip is InvokePattern invoke)
                    {
                        invoke.Invoke();
                        return new UiaOutcome(true, "ax-press", Summarize(node));
                    }
                    if (node.TryGetCurrentPattern(TogglePattern.Pattern, out var tp) && tp is TogglePattern toggle)
                    {
                        toggle.Toggle();
                        return new UiaOutcome(true, "ax-press", Summarize(node));
                    }
                    if (node.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var sp) && sp is SelectionItemPattern sel)
                    {
                        sel.Select();
                        return new UiaOutcome(true, "ax-press", Summarize(node));
                    }
                }
                node = walker.GetParent(node);
            }
            catch
            {
                return null;
            }
        }
        return null;
    }

    public static UiaOutcome? TryType(int pid, string text, AutomationElement? lastFocused)
    {
        AutomationElement? target = null;
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is not null && focused.Current.ProcessId == pid && TextControlTypes.Contains(ControlTypeName(focused)))
            {
                target = focused;
            }
        }
        catch { }

        if (target is null && lastFocused is not null)
        {
            try
            {
                if (lastFocused.Current.ProcessId == pid && TextControlTypes.Contains(ControlTypeName(lastFocused)))
                {
                    target = lastFocused;
                }
            }
            catch { }
        }
        if (target is null) return null;

        try
        {
            if (target.Current.IsPassword)
            {
                return null; // fallback to pid-events so we never read or replace password value via UIA
            }
            if (target.TryGetCurrentPattern(ValuePattern.Pattern, out var vp) && vp is ValuePattern valuePattern && !valuePattern.Current.IsReadOnly)
            {
                var before = valuePattern.Current.Value ?? "";
                valuePattern.SetValue(before + text);
                var obs = Summarize(target);
                return new UiaOutcome(true, "ax-value", obs, target);
            }
        }
        catch
        {
            return null;
        }
        return null;
    }

    public static UiaOutcome? TryPress(int pid, string key)
    {
        if (key != "return") return null;
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is null || focused.Current.ProcessId != pid) return null;
            if (focused.TryGetCurrentPattern(InvokePattern.Pattern, out var ip) && ip is InvokePattern invoke)
            {
                invoke.Invoke();
                return new UiaOutcome(true, "ax-confirm", Summarize(focused));
            }
        }
        catch { }
        return null;
    }

    public static ClientFocus? CurrentFocus(int excludePid)
    {
        try
        {
            var el = AutomationElement.FocusedElement;
            if (el is null) return null;
            var cur = el.Current;
            if (cur.ProcessId == excludePid) return null;
            var role = ControlTypeName(el);
            var title = cur.IsPassword ? "" : (cur.Name ?? "");
            return new ClientFocus(role, title.Length > 80 ? title[..80] : title);
        }
        catch
        {
            return null;
        }
    }
}
