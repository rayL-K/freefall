using System.Globalization;
using Freefall.Client;
using Freefall.Core;

namespace Freefall.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        Displays.EnsureDpiAwareness();
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }
        var cmd = args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToArray();
        return cmd switch
        {
            "doctor" => RunDoctor(),
            "connect" => RunConnect(rest),
            "version" or "--version" => PrintVersion(),
            _ => Fail($"Unknown command '{args[0]}'. Use: doctor | connect | version"),
        };
    }

    private static int PrintVersion()
    {
        Console.WriteLine($"freefall-client {FreefallConstants.Version} (Windows)");
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            freefall-client (Windows headless client)

            Usage:
              freefall-client doctor
              freefall-client connect [options]
                --brain <ws-url>            default ws://127.0.0.1:8765/v1/session
                --mode <dry-run|background|drive>
                --drive-consent             allow drive mode
                --target-app <name>         limit capture & input to one app
                --text <prompt>             run one task and exit when done
                --live                      start live session
                --live-provider <spec>      live provider spec
                --confirm <approve|deny>    policy for confirm.request (headless)
                --fps <n>                   capture FPS (default 4)
                --no-capture                disable screen capture
                --timeout <seconds>         timeout in seconds (default 30)
            """);
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine($"error: {message}");
        return 2;
    }

    private static int RunDoctor()
    {
        Console.WriteLine($"freefall-client {FreefallConstants.Version} doctor (Windows {Environment.OSVersion.Version})");
        static void Line(string name, bool ok, string note = "")
        {
            var suffix = string.IsNullOrEmpty(note) ? "" : $"  ({note})";
            Console.WriteLine($"{(ok ? "ok  " : "MISS")} {name}{suffix}");
        }

        Line("Screen Capture", true, "Win32 GDI BitBlt");
        Line("UI Automation", UiaService.IsAvailable, "System.Windows.Automation");
        Line("SendInput / PostMessage", true, "Drive & Background modes");
        Line("Microphone", MicStreamer.HasMicrophone, MicStreamer.HasMicrophone ? "24 kHz PCM16 via winmm" : "no input device detected");

        foreach (var d in Displays.All())
        {
            var (sw, sh) = Mapping.FrameSize(d.WidthPt, d.HeightPt, 1.0);
            var main = d.IsMain ? " main" : "";
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"     display {d.Id}{main}: {d.WidthPt:F0}x{d.HeightPt:F0} px @{d.Scale:0.##}x origin {d.X:F0},{d.Y:F0} -> frames {sw}x{sh}"));
        }
        var ptr = Displays.Pointer();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"     pointer: ({ptr.X:F0},{ptr.Y:F0})"));
        var brainUp = BrainProcess.IsListening("127.0.0.1", 8765);
        Console.WriteLine($"     brain 127.0.0.1:8765: {(brainUp ? "running" : "not running")}");
        return 0;
    }

    private static int RunConnect(string[] args)
    {
        var cfg = new SessionConfig
        {
            Mode = InputMode.DryRun,
            InstallInputHook = false,
            FlyBeforeActing = false,
        };

        string? text = null;
        string? liveProvider = null;
        var startLive = false;
        var timeoutSec = 30.0;

        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            string NextVal()
            {
                if (i + 1 >= args.Length) throw new ArgumentException($"Missing value for {a}");
                return args[++i];
            }
            try
            {
                switch (a)
                {
                    case "--brain":
                    {
                        var b = NextVal();
                        var urlStr = b.Contains("/v1/", StringComparison.Ordinal) ? b : b.TrimEnd('/') + "/v1/session";
                        cfg.BrainUrl = new Uri(urlStr);
                        break;
                    }
                    case "--mode":
                        cfg.Mode = InputModeExtensions.ParseWire(NextVal(), InputMode.DryRun);
                        break;
                    case "--drive-consent":
                        cfg.DriveConsent = true;
                        break;
                    case "--target-app":
                        cfg.TargetApp = NextVal();
                        break;
                    case "--text":
                        text = NextVal();
                        break;
                    case "--live":
                        startLive = true;
                        break;
                    case "--live-provider":
                        liveProvider = NextVal();
                        startLive = true;
                        break;
                    case "--confirm":
                    {
                        var v = NextVal().Trim().ToLowerInvariant();
                        cfg.AutoConfirm = v is "approve" or "yes" or "true" or "1";
                        break;
                    }
                    case "--fps":
                        if (double.TryParse(NextVal(), CultureInfo.InvariantCulture, out var fps))
                        {
                            cfg.Capture.Fps = fps;
                        }
                        break;
                    case "--no-capture":
                        cfg.CaptureEnabled = false;
                        break;
                    case "--timeout":
                        if (double.TryParse(NextVal(), CultureInfo.InvariantCulture, out var ts))
                        {
                            timeoutSec = Math.Max(1.0, ts);
                        }
                        break;
                    default:
                        return Fail($"Unknown option: {a}");
                }
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
        }

        if (cfg.Mode == InputMode.Drive && !cfg.DriveConsent)
        {
            return Fail("drive mode needs --drive-consent (it moves your real pointer)");
        }

        using var session = new ClientSession(cfg);
        var doneTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t0 = DateTime.UtcNow;
        var frameCount = 0;
        var taskSent = false;
        string? activeTaskId = null;

        void Log(string msg)
        {
            var elapsed = (DateTime.UtcNow - t0).TotalSeconds;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[{elapsed,6:F2}] {msg}"));
        }

        session.Events.Log = Log;
        session.Events.Connected = c =>
        {
            Log($"session.created {c.Session} brain={c.Brain ?? "?"} provider={c.Provider ?? "?"} decider={c.Decider ?? "?"}");
            if (startLive)
            {
                Log($"live.start {liveProvider ?? "(brain default)"}");
                session.StartLive(liveProvider);
            }
            if (text is not null && !cfg.CaptureEnabled)
            {
                taskSent = true;
                Log($"input.text.append \"{text}\"");
                session.SendText(text);
            }
        };
        session.Events.Frame = f =>
        {
            frameCount++;
            if (frameCount == 1 || frameCount % 20 == 0)
            {
                Log($"frame seq={f.Seq} {f.Meta.Width}x{f.Meta.Height} {f.Jpeg.Length / 1024} KB");
            }
            if (text is not null && !taskSent)
            {
                taskSent = true;
                Log($"input.text.append \"{text}\"");
                session.SendText(text);
            }
        };
        session.Events.Label = l => Log($"label {l.Label}{(l.Detail is null ? "" : $" ({l.Detail})")}");
        session.Events.Say = s => Log($"say \"{s}\"");
        session.Events.Error = e => Log($"error {e.Code}: {e.Message}");
        session.Events.Safety = (s, finished) =>
        {
            if (finished)
            {
                Log($"safety {s.CmdId} {s.Outcome ?? "?"}{(s.Reason is null ? "" : $": {s.Reason}")}");
            }
        };
        session.Events.CommandDone = (c, o) =>
        {
            var obs = o.Observed is null ? "" : string.Join(" ", o.Observed.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"));
            Log($"cmd {c.CmdId} {(o.Ok ? "ok" : "FAIL")} {c.Line} via={o.Via}{(o.Error is null ? "" : $" error={o.Error}")} {obs}");
        };
        session.Events.Clock = c =>
        {
            static string F(double? v) => v.HasValue ? string.Create(CultureInfo.InvariantCulture, $"{v.Value:F0}") : "-";
            Log($"clock {c.CmdId} obs={F(c.Obs)} net={F(c.Net)} inf={F(c.Inf)} disp={F(c.Disp)} app={F(c.App)} fb={F(c.Fb)}");
        };
        session.Events.Task = t =>
        {
            Log($"task {t.TaskId} {t.State} \"{t.Title}\"");
            if (activeTaskId is null && t.State == "active")
            {
                activeTaskId = t.TaskId;
            }
            if (text is not null && (activeTaskId is null || t.TaskId == activeTaskId))
            {
                if (t.State == "done")
                {
                    doneTcs.TrySetResult(0);
                }
                else if (t.State == "stopped")
                {
                    doneTcs.TrySetResult(1);
                }
            }
        };
        session.Events.Disconnected = why =>
        {
            Log($"disconnected: {why}");
            doneTcs.TrySetResult(why.Contains("1000", StringComparison.Ordinal) ? 0 : 3);
        };

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            doneTcs.TrySetResult(0);
        };

        session.Start();

        var completed = doneTcs.Task.Wait(TimeSpan.FromSeconds(timeoutSec));
        session.Close();
        if (!completed)
        {
            if (text is null)
            {
                Log($"done after {timeoutSec:F1} s");
                return 0;
            }
            Log($"timeout after {timeoutSec:F1} s");
            return 4;
        }
        return doneTcs.Task.Result;
    }
}
