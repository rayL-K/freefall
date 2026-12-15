using Freefall.Core;
using Xunit;

namespace Freefall.Core.Tests;

public class ParserTests
{
    [Fact]
    public void CommandParser_ParsesAllCoreVerbsAndLenientSyntax()
    {
        var p1 = CommandParser.Parse("1. `click(100, 200, right, x2)`", width: 1280, height: 720);
        Assert.NotNull(p1?.Command);
        var click = Assert.IsType<Command.Click>(p1!.Command);
        Assert.Equal((100, 200, MouseButton.Right, 2), (click.X, click.Y, click.Button, click.Count));

        var p2 = CommandParser.Parse("• type “hello world”");
        var type = Assert.IsType<Command.TypeText>(p2?.Command);
        Assert.Equal("hello world", type.Text);

        var p3 = CommandParser.Parse("press ctrl+shift+t");
        var press = Assert.IsType<Command.Press>(p3?.Command);
        Assert.Equal(["control", "shift", "t"], press.Keys);

        var p4 = CommandParser.Parse("drag 10 20 300 400", width: 1280, height: 720);
        var drag = Assert.IsType<Command.Drag>(p4?.Command);
        Assert.Equal((10, 20, 300, 400), (drag.X1, drag.Y1, drag.X2, drag.Y2));

        var p5 = CommandParser.Parse("scroll 50 60 0 -120", width: 1280, height: 720);
        var scroll = Assert.IsType<Command.Scroll>(p5?.Command);
        Assert.Equal((50, 60, 0, -120), (scroll.X, scroll.Y, scroll.Dx, scroll.Dy));

        var p6 = CommandParser.Parse("task add \"Check inbox\"");
        Assert.IsType<Command.TaskAdd>(p6?.Command);
        var p7 = CommandParser.Parse("task done 7");
        Assert.Equal(7, Assert.IsType<Command.TaskDone>(p7?.Command).Id);
    }

    [Fact]
    public void CommandParser_RejectsOutOfBoundsAndIgnoresProse()
    {
        Assert.Null(CommandParser.Parse("Type your query into the box"));
        Assert.Null(CommandParser.Parse("# comment"));
        Assert.Null(CommandParser.Parse("Move the mouse slowly"));

        var oob = CommandParser.Parse("click 2000 500", width: 1280, height: 720);
        Assert.True(oob?.IsRejected);

        var badWait = CommandParser.Parse("wait 99999");
        Assert.True(badWait?.IsRejected);
    }

    [Fact]
    public void LineParser_StreamsChunksAndHandlesFences()
    {
        var parser = new LineParser(width: 1280, height: 720);
        var a = parser.Feed("```text\nmov");
        Assert.Empty(a);

        var b = parser.Feed("e 10 20\nThinking aloud...\nclick 30 ");
        Assert.Single(b);
        Assert.IsType<Command.Move>(b[0].Command);
        Assert.Contains("Thinking aloud...", parser.Prose);

        var c = parser.Feed("40\n```\n");
        Assert.Single(c);
        Assert.IsType<Command.Click>(c[0].Command);

        Assert.Empty(parser.Flush());
    }
}
