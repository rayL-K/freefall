using Freefall.Core;
using Xunit;

namespace Freefall.Core.Tests;

public class SafetyAndCoreTests
{
    [Fact]
    public void KillSwitch_And_InputArbiter_FollowUserPriorityRules()
    {
        var arbiter = new InputArbiter();
        // Tagged agent events are ignored even when busy
        Assert.Equal(
            InputDecision.Ignore,
            arbiter.Observe(new ObservedInput(ObservedInputKind.MouseDown, UserData: FreefallConstants.EventTag, Time: 1.0), agentBusy: true));

        // 2 mouse moves < threshold 3 -> ignore
        Assert.Equal(InputDecision.Ignore, arbiter.Observe(new ObservedInput(ObservedInputKind.MouseMove, Time: 1.05), true));
        Assert.Equal(InputDecision.Ignore, arbiter.Observe(new ObservedInput(ObservedInputKind.MouseMove, Time: 1.10), true));
        Assert.Equal(InputDecision.Interrupt, arbiter.Observe(new ObservedInput(ObservedInputKind.MouseMove, Time: 1.15), true));

        // Single Esc while idle is ignored; second Esc within 1 s triggers KillAll
        Assert.Equal(InputDecision.Ignore, arbiter.Observe(new ObservedInput(ObservedInputKind.KeyDown, Keys.EscapeVirtualKey, Time: 2.0), false));
        Assert.Equal(InputDecision.KillAll, arbiter.Observe(new ObservedInput(ObservedInputKind.KeyDown, Keys.EscapeVirtualKey, Time: 2.5), false));
        Assert.True(arbiter.Killed);

        arbiter.ResetKillSwitch();
        Assert.False(arbiter.Killed);
    }

    [Fact]
    public void FrameHistory_DetectsLocalStalenessOnly()
    {
        var hist = new FrameHistory(staleMs: 1500);
        hist.Record(1, 1.0, [0, 0, 1280, 720]);
        hist.Record(2, 2.0, []); // heartbeat: no change
        Assert.False(hist.IsStale(1, 3.0, (100, 100)));

        hist.Record(3, 2.5, [500, 500, 40, 40]); // changed far away from (100, 100)
        Assert.False(hist.IsStale(1, 3.0, (100, 100)));
        Assert.True(hist.IsStale(1, 3.0, (510, 510)));
    }

    [Fact]
    public void FrameGate_DetectsChangedBoundingRect()
    {
        var gate = new FrameGate(threshold: 6);
        const int w = 256, h = 160;
        var bgra1 = new byte[w * h * 4];
        var grid1 = FrameGate.SampleGridBgra(bgra1, w, h, w * 4);
        var first = gate.Feed(grid1, w, h);
        Assert.NotNull(first);
        Assert.Equal([0, 0, w, h], first!);

        // Identical second frame -> null
        Assert.Null(gate.Feed(grid1, w, h));

        // Paint a bright pixel block around (128, 80)
        var bgra2 = new byte[w * h * 4];
        for (var y = 78; y < 84; y++)
        {
            for (var x = 126; x < 134; x++)
            {
                var idx = (y * w + x) * 4;
                bgra2[idx] = 255;
                bgra2[idx + 1] = 255;
                bgra2[idx + 2] = 255;
                bgra2[idx + 3] = 255;
            }
        }
        var grid2 = FrameGate.SampleGridBgra(bgra2, w, h, w * 4);
        var changed = gate.Feed(grid2, w, h);
        Assert.NotNull(changed);
        Assert.InRange(changed![0], 124, 128);
        Assert.InRange(changed[1], 76, 80);
    }

    [Fact]
    public void Flight_ArcsUpwardAndGeneratesTrail()
    {
        var f = Flight.Plan(new PointD(100, 500), new PointD(800, 500), time: 10.0);
        Assert.True(f.Control.Y < 500);
        var mid = f.Pose(10.0 + f.Duration / 2.0);
        Assert.True(mid.Point.Y < 500);
        Assert.InRange(mid.Tilt, -BuddyMetrics.MaxTilt, BuddyMetrics.MaxTilt);
        Assert.NotEmpty(f.Trail(10.0 + f.Duration * 0.5));
        Assert.Empty(f.Trail(10.0 + f.Duration + 0.1));
    }

    [Fact]
    public void BrainLaunch_ResolvesCommandAndExplainsErrors()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\repo\pyproject.toml",
            @"C:\repo\.venv\Scripts\python.exe",
        };
        var cmd = BrainLaunch.ResolveCommand(
            new BrainLaunch.InstallInfo(@"C:\repo\.venv\Scripts\python.exe", @"C:\repo"),
            @"C:\repo\app-win\build",
            [],
            "127.0.0.1",
            8765,
            "fake:demo",
            existing.Contains);

        Assert.Equal(@"C:\repo\.venv\Scripts\python.exe", cmd.Executable);
        Assert.Contains("8765", cmd.Arguments);
        Assert.Contains("fake:demo", cmd.Arguments);

        Assert.Contains("Port 8765 is taken", BrainLaunch.ExplainLogTail("OSError: [WinError 10048] Only one usage of each socket address", 8765));
        Assert.Equal(InputMode.DryRun, BrainLaunch.EffectiveMode(InputMode.Drive, "Demo", driveConsent: true));
        Assert.Equal(InputMode.Background, BrainLaunch.EffectiveMode(InputMode.Drive, "OpenAI", driveConsent: false));
    }
}
