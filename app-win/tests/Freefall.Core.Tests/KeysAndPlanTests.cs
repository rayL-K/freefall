using Freefall.Core;
using Xunit;

namespace Freefall.Core.Tests;

public class KeysAndPlanTests
{
    [Fact]
    public void Keys_NormalizeAndWinVirtualKeyMapping()
    {
        Assert.Equal("control", Keys.Normalize("CTRL"));
        Assert.Equal("return", Keys.Normalize("Enter"));
        Assert.Equal("escape", Keys.Normalize("esc"));
        Assert.Equal("forwarddelete", Keys.Normalize("del"));
        Assert.Null(Keys.Normalize("nonexistentkey"));

        Assert.Equal(["cmd", "="], Keys.ParseCombo("cmd++"));
        Assert.Equal(["control", "option", "delete"], Keys.ParseCombo("ctrl + alt + bksp"));

        Assert.Equal(0x1B, Keys.ToWinVirtualKey("escape")!.Value.Vk);
        Assert.True(Keys.ToWinVirtualKey("right")!.Value.Extended);
        Assert.False(Keys.ToWinVirtualKey("a")!.Value.Extended);
    }

    [Fact]
    public void Mapping_MultiDisplayNegativeOriginAndScale()
    {
        var secondary = new DisplayGeometry(2, -1920, 0, 1920, 1080, 1.5, IsMain: false);
        var (fw, fh) = Mapping.FrameSize(secondary.WidthPt, secondary.HeightPt, 1.0);
        Assert.Equal((1280, 720), (fw, fh));

        var m = new Mapping(fw, fh, secondary);
        var (gx, gy) = m.ToGlobal(0, 0);
        Assert.True(gx >= -1920 && gx < -1918);
        Assert.True(gy >= 0 && gy < 2);

        var back = m.ToShot(-960, 540);
        Assert.NotNull(back);
        Assert.InRange(back!.Value.X, 639, 641);
        Assert.InRange(back.Value.Y, 359, 361);
        Assert.Null(m.ToShot(100, 100));
    }

    [Fact]
    public void EventPlanner_PlansClickDragUnicodeAndReleasesHeldState()
    {
        var mapping = new Mapping(1280, 720, new DisplayGeometry(1, 0, 0, 1280, 720, 1.0, true));
        var held = new HeldState();

        var clickEvs = EventPlanner.Plan(new Command.Click(100, 200, MouseButton.Left, 2), mapping, held);
        Assert.Equal(5, clickEvs.Count); // move + 2*(down+up)
        Assert.Equal(2, clickEvs[^1].ClickState);

        var dragEvs = EventPlanner.Plan(new Command.Drag(10, 10, 110, 110), mapping, held);
        Assert.Equal(OSEventKind.MouseMove, dragEvs[0].Kind);
        Assert.Equal(OSEventKind.MouseDown, dragEvs[1].Kind);
        Assert.Equal(8, dragEvs.Count(e => e.Kind == OSEventKind.MouseDrag));
        Assert.Equal(OSEventKind.MouseUp, dragEvs[^1].Kind);

        var longText = new string('a', 45);
        var typeEvs = EventPlanner.Plan(new Command.TypeText(longText), mapping, held);
        Assert.Equal(3, typeEvs.Count); // 20 + 20 + 5

        Assert.Single(EventPlanner.Plan(new Command.Hold("shift"), mapping, held));
        Assert.Single(EventPlanner.Plan(new Command.HoldMouse(MouseButton.Left), mapping, held));
        Assert.Equal(["shift", "mouse_left"], held.Names);

        var released = EventPlanner.ReleaseAll(held);
        Assert.Equal(2, released.Count);
        Assert.Equal(OSEventKind.MouseUp, released[0].Kind);
        Assert.Equal(OSEventKind.KeyUp, released[1].Kind);
        Assert.True(held.IsEmpty);
    }
}
