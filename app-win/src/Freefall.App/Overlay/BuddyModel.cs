using System.Diagnostics;
using Freefall.App.Services;
using Freefall.Client;
using Freefall.Core;

namespace Freefall.App.Overlay;

public enum BuddyState
{
    Idle,
    Listening,
    Thinking,
    Working,
    Waiting,
    Paused,
    Error,
    Done,
}

public static class BuddyStateExtensions
{
    public static BuddyState FromLabel(string? label) => label switch
    {
        "Listening" => BuddyState.Listening,
        "Thinking" => BuddyState.Thinking,
        "Working" => BuddyState.Working,
        "Paused" => BuddyState.Paused,
        "Waiting for you" => BuddyState.Waiting,
        "Done" => BuddyState.Done,
        "Error" => BuddyState.Error,
        _ => BuddyState.Idle,
    };

    public static string Word(this BuddyState s) => s switch
    {
        BuddyState.Idle => "",
        BuddyState.Listening => Loc.T("Buddy.Listening"),
        BuddyState.Thinking => Loc.T("Buddy.Thinking"),
        BuddyState.Working => Loc.T("Buddy.Working"),
        BuddyState.Waiting => Loc.T("Buddy.Waiting"),
        BuddyState.Paused => Loc.T("Buddy.Paused"),
        BuddyState.Error => Loc.T("Buddy.Error"),
        BuddyState.Done => Loc.T("Buddy.Done"),
        _ => "",
    };

    public static bool UsesCanopy(this BuddyState s) =>
        s is not (BuddyState.Waiting or BuddyState.Paused or BuddyState.Error);
}

public sealed class BuddyPose
{
    public PointD Tip { get; set; }
    public double Tilt { get; set; }
    public double Scale { get; set; } = 1.0;
    public double Breath { get; set; }
    public List<TrailSample> Trail { get; set; } = [];
    public double Shake { get; set; }
    public double Time { get; set; }
}

public sealed class BuddyBubble
{
    public enum BubbleStyle { Transcript, Say }
    public string Text { get; init; } = "";
    public BubbleStyle Style { get; init; }
    public double Start { get; init; }

    public int VisibleChars(double time)
    {
        if (Style != BubbleStyle.Say) return Text.Length;
        var per = Math.Min(0.022, 0.9 / Math.Max(1, Text.Length));
        return Math.Clamp((int)((time - Start) / per), 0, Text.Length);
    }

    public bool Expired(double time)
    {
        if (Style != BubbleStyle.Say) return false;
        var typed = Math.Min(0.9, 0.022 * Text.Length);
        var words = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        return time > Start + typed + 3.0 + 0.04 * words + 0.40;
    }

    public double Opacity(double time)
    {
        if (Style != BubbleStyle.Say) return 1.0;
        var typed = Math.Min(0.9, 0.022 * Text.Length);
        var words = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var fadeStart = Start + typed + 3.0 + 0.04 * words;
        return time < fadeStart ? 1.0 : Math.Max(0.0, 1.0 - (time - fadeStart) / 0.40);
    }
}

public sealed class BuddyConfirm
{
    public string Id { get; init; } = "";
    public string Summary { get; init; } = "";
    public double Total { get; init; }
    public double Start { get; init; }
    public double PausedFor { get; set; }
    public double? HoverStart { get; set; }

    public double Remaining(double time)
    {
        var paused = PausedFor + (HoverStart.HasValue ? time - HoverStart.Value : 0.0);
        return Math.Max(0.0, Total - (time - Start - paused));
    }
}

public sealed record BuddyInk(Guid Id, string Shape, RectD Rect, double Until, string? Text);

/// <summary>
/// 60 Hz animation and state model for the on-screen Drop companion, speech bubble,
/// label pill, confirmation pill, and visual ink. Coordinates are global screen pixels.
/// </summary>
public sealed class BuddyModel
{
    private static readonly long BootTicks = Stopwatch.GetTimestamp();
    public static double Now => (Stopwatch.GetTimestamp() - BootTicks) / (double)Stopwatch.Frequency;

    public BuddyState State { get; private set; } = BuddyState.Idle;
    public string LabelText { get; private set; } = "";
    public BuddyPose Pose { get; } = new();
    public BuddyBubble? Bubble { get; private set; }
    public BuddyConfirm? Confirm { get; private set; }
    public double MicLevel { get; private set; }
    public PointD DockPoint { get; private set; }
    public List<BuddyInk> Ink { get; } = [];
    public bool Visible { get; set; } = true;
    public bool FollowPointer { get; set; } = false;
    public double? BurstStart { get; private set; }
    public (PointD Point, double Time)? Ripple { get; private set; }
    public RectD? PillRect { get; set; }

    public Action? OnStop { get; set; }
    public Action<string, bool>? OnConfirm { get; set; }

    private Flight? _flight;
    private readonly List<(double Due, Action Callback)> _landing = [];
    private double _vx, _vy;
    private double _lastAdvance;
    private double _lastStateChange;
    private double? _errorStart;
    private double? _stateReset;
    private double _rawLevel;
    private bool _usesDefaultWord;

    public BuddyModel()
    {
        DockPoint = ComputeDockPoint();
        Pose.Tip = DockPoint;
    }

    public static PointD ComputeDockPoint()
    {
        var primary = Displays.Primary();
        var work = primary is not null
            ? Displays.WorkAreaForPoint(primary.X + 1, primary.Y + 1)
            : Displays.WorkAreaForPoint(0, 0);
        var scale = primary?.Scale ?? 1.0;
        return new PointD(work.MaxX - 52 * scale, work.MaxY - 52 * scale);
    }

    public void RefreshDockPoint() => DockPoint = ComputeDockPoint();

    public void SnapToDock()
    {
        RefreshDockPoint();
        Pose.Tip = DockPoint;
        _vx = 0;
        _vy = 0;
    }

    public void SetLabel(string label, string? detail = null)
    {
        var s = BuddyStateExtensions.FromLabel(label);
        if (s == BuddyState.Working && !string.IsNullOrEmpty(detail))
        {
            var text = detail.Length > 28 ? detail[..28] : detail;
            SetState(s, text);
        }
        else if (s == BuddyState.Idle)
        {
            SetState(s, "");
        }
        else
        {
            SetState(s, null);
        }
    }

    public void SetState(BuddyState s, string? text = null)
    {
        var changed = s != State;
        State = s;
        if (text is null)
        {
            _usesDefaultWord = true;
            LabelText = s.Word();
        }
        else
        {
            _usesDefaultWord = false;
            LabelText = TranslateKnownLabel(text);
        }
        if (changed)
        {
            _lastStateChange = Now;
        }
        _errorStart = s == BuddyState.Error ? Now : null;
        if (s == BuddyState.Done) BurstStart = Now;
        _stateReset = (s is BuddyState.Error or BuddyState.Done) ? Now + 4.0 : null;
        if (s != BuddyState.Waiting) Confirm = null;
    }

    public void RefreshLocalization()
    {
        if (_usesDefaultWord)
        {
            LabelText = State.Word();
        }
        else if (!string.IsNullOrEmpty(LabelText))
        {
            LabelText = TranslateKnownLabel(LabelText);
        }
    }

    private static string TranslateKnownLabel(string text) => text switch
    {
        "Stopped" => Loc.T("Buddy.Stopped"),
        "Waiting for you" => Loc.T("Buddy.Waiting"),
        "Blocked by another app" => Loc.T("Error.BlockedByApp"),
        "Microphone unavailable" => Loc.T("Error.MicUnavailable"),
        _ => text,
    };

    public void ShowError(string text)
    {
        var localized = TranslateKnownLabel(text);
        var trimmed = localized.Length > 40 ? localized[..40] : localized;
        SetState(BuddyState.Error, trimmed);
    }

    public void Say(string text) => Bubble = new BuddyBubble { Text = text, Style = BuddyBubble.BubbleStyle.Say, Start = Now };
    public void Transcript(string text) => Bubble = new BuddyBubble { Text = text, Style = BuddyBubble.BubbleStyle.Transcript, Start = Now };

    public void RequestConfirm(string id, string summary, double countdown)
    {
        Confirm = new BuddyConfirm { Id = id, Summary = summary, Total = Math.Max(1.0, countdown), Start = Now };
        SetState(BuddyState.Waiting, null);
    }

    public void AnswerConfirm(bool approved)
    {
        if (Confirm is not { } c) return;
        Confirm = null;
        OnConfirm?.Invoke(c.Id, approved);
        SetState(approved ? BuddyState.Working : BuddyState.Idle);
    }

    public void HoverConfirm(bool inside)
    {
        if (Confirm is not { } c) return;
        var t = Now;
        if (inside && c.HoverStart is null)
        {
            c.HoverStart = t;
        }
        else if (!inside && c.HoverStart is double hs)
        {
            c.PausedFor += t - hs;
            c.HoverStart = null;
        }
    }

    public void SetMicLevel(double level) => _rawLevel = Math.Clamp(level, 0.0, 1.0);
    public void AddInk(BuddyInk ink) => Ink.Add(ink);

    public void Fly(PointD target, Action? then = null)
    {
        var t = Now;
        _flight = Flight.Plan(Pose.Tip, target, t);
        if (then is not null)
        {
            _landing.Add((_flight.StartTime + _flight.Duration + 0.05, then));
        }
    }

    public void Advance(PointD pointer, double? nowOverride = null)
    {
        var t = nowOverride ?? Now;
        var dt = _lastAdvance == 0 ? 1.0 / 60.0 : Math.Min(0.05, Math.Max(0.001, t - _lastAdvance));
        _lastAdvance = t;
        Pose.Time = t;

        var tau = _rawLevel > MicLevel ? 0.04 : 0.18;
        var lv = MicLevel + (_rawLevel - MicLevel) * (1.0 - Math.Exp(-dt / tau));
        if (Math.Abs(lv - MicLevel) > 0.002) MicLevel = lv;

        if (_flight is { } f)
        {
            var pz = f.Pose(t);
            Pose.Tip = pz.Point;
            Pose.Tilt = pz.Tilt;
            Pose.Scale = pz.Scale;
            Pose.Trail = f.Trail(t);
            if (f.Finished(t))
            {
                _flight = null;
                Pose.Trail = [];
                Pose.Tilt = 0;
                Pose.Scale = 1.0;
                Ripple = (f.End, t);
            }
        }
        else if (State is not (BuddyState.Working or BuddyState.Waiting))
        {
            var target = FollowPointer
                ? new PointD(pointer.X + BuddyMetrics.RestOffsetX, pointer.Y + BuddyMetrics.RestOffsetY)
                : DockPoint;
            var tx = target.X;
            var ty = target.Y;
            const double k = 120.0;
            var damp = 2.0 * Math.Sqrt(k) * 0.72;
            var ax = k * (tx - Pose.Tip.X) - damp * _vx;
            var ay = k * (ty - Pose.Tip.Y) - damp * _vy;
            _vx += ax * dt;
            _vy += ay * dt;
            Pose.Tip = new PointD(Pose.Tip.X + _vx * dt, Pose.Tip.Y + _vy * dt);
            Pose.Trail = [];
        }

        if (_landing.Count > 0)
        {
            var due = _landing.Where(x => x.Due <= t).ToList();
            if (due.Count > 0)
            {
                _landing.RemoveAll(x => x.Due <= t);
                foreach (var item in due) item.Callback();
            }
        }

        if (_flight is null && t - _lastStateChange > 2.0)
        {
            Pose.Breath = (1.0 - Math.Cos(2.0 * Math.PI * (t - _lastStateChange - 2.0) / BuddyMetrics.BreathPeriod)) / 2.0;
        }
        else
        {
            Pose.Breath = 0;
        }

        if (_errorStart is double es && t - es < 0.4)
        {
            Pose.Shake = 6.0 * Math.Sin((t - es) / 0.4 * 3.0 * 2.0 * Math.PI) * (1.0 - (t - es) / 0.4);
        }
        else
        {
            Pose.Shake = 0;
        }

        if (_stateReset is double sr && t > sr)
        {
            _stateReset = null;
            SetState(BuddyState.Idle, "");
        }
        if (Bubble is { } b && b.Expired(t)) Bubble = null;
        if (Confirm is { } c && c.Remaining(t) <= 0) AnswerConfirm(false);
        Ink.RemoveAll(i => i.Until < t);
        if (Ripple is { } r && t - r.Time > 0.6) Ripple = null;
        if (BurstStart is double bs && t - bs > 0.7) BurstStart = null;
    }
}
