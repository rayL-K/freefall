using System.Buffers.Binary;
using System.Text.Json;
using Freefall.Core;
using Xunit;

namespace Freefall.Core.Tests;

public class ProtocolTests
{
    [Fact]
    public void Envelope_RoundTrip_And_PayloadDecode()
    {
        var sc = SessionCreate.Build(
            [new DisplayInfo(1, 1920, 1080, 1.25, [0, 0])],
            InputMode.Background,
            "uia+postmessage",
            driveConsent: false,
            targetApp: "Notepad");

        var env = Envelope.Create(EventType.SessionCreate, 1.25, sc, session: "s_123");
        var json = env.Encode();
        var decoded = Envelope.Decode(json);

        Assert.Equal(EventType.SessionCreate, decoded.Type);
        Assert.Equal("s_123", decoded.Session);
        Assert.Equal(1.25, decoded.Ts);

        var payload = decoded.Payload<SessionCreate>();
        Assert.NotNull(payload);
        Assert.Equal(["dry-run", "background"], payload!.Modes);
        Assert.Equal("background", payload.Mode);
        Assert.Equal("Notepad", payload.TargetApp);
        Assert.Equal(FreefallConstants.Capabilities, payload.Capabilities);
    }

    [Fact]
    public void TaskUpdated_HandlesNumericIdAndSingleOrArrayNotes()
    {
        const string jsonInt = """
            {"type":"task.updated","id":"e1","session":"s1","ts":1.0,"data":{"task_id":42,"state":"done","title":"Test","notes":"single note"}}
            """;
        var t1 = Envelope.Decode(jsonInt).Payload<TaskUpdated>();
        Assert.NotNull(t1);
        Assert.Equal("42", t1!.TaskId);
        Assert.Equal("done", t1.State);
        Assert.Equal(["single note"], t1.Notes);

        const string jsonStr = """
            {"type":"task.updated","id":"e2","session":"s1","ts":2.0,"data":{"task_id":"task_9","state":"active","title":"Run","notes":["a","b"]}}
            """;
        var t2 = Envelope.Decode(jsonStr).Payload<TaskUpdated>();
        Assert.NotNull(t2);
        Assert.Equal("task_9", t2!.TaskId);
        Assert.Equal(["a", "b"], t2.Notes);
    }

    [Fact]
    public void MediaFrame_BigEndianHeader_MatchesPythonPack()
    {
        var payload = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
        var frame = new MediaFrame(MediaKind.Jpeg, 12.5, 0x01020304, payload);
        var wire = frame.Encode();

        Assert.Equal(MediaFrame.HeaderSize + payload.Length, wire.Length);
        Assert.Equal(0x01, wire[0]);
        Assert.Equal(12.5, BinaryPrimitives.ReadDoubleBigEndian(wire.AsSpan(1, 8)));
        Assert.Equal(0x01020304u, BinaryPrimitives.ReadUInt32BigEndian(wire.AsSpan(9, 4)));

        var decoded = MediaFrame.Decode(wire);
        Assert.Equal(MediaKind.Jpeg, decoded.Kind);
        Assert.Equal(12.5, decoded.Ts);
        Assert.Equal(0x01020304u, decoded.Seq);
        Assert.Equal(payload, decoded.Payload);
    }

    [Fact]
    public void MediaFrame_RejectsShortOrUnknownKind()
    {
        Assert.Throws<FormatException>(() => MediaFrame.Decode([1, 2, 3]));
        var bad = new byte[MediaFrame.HeaderSize];
        bad[0] = 99;
        Assert.Throws<FormatException>(() => MediaFrame.Decode(bad));
    }

    [Fact]
    public void LiveProviders_RejectsUntestedOrUnknownVendors()
    {
        Assert.Equal(LiveProviders.AppDefault, LiveProviders.ForApp(null));
        Assert.Equal(LiveProviders.AppDefault, LiveProviders.ForApp("qwen:qwen-omni"));
        Assert.Equal(LiveProviders.AppDefault, LiveProviders.ForApp("fake:fixture"));
        Assert.Equal("openai-realtime:gpt-realtime", LiveProviders.ForApp("openai-realtime:gpt-realtime"));
        Assert.Equal("gemini-live:gemini-4-live", LiveProviders.ForApp("gemini-live:gemini-4-live"));
    }
}
