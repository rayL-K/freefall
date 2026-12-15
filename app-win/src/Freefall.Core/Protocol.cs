using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Freefall.Core;

public static class EventType
{
    // client -> brain
    public const string SessionCreate = "session.create";
    public const string InputTextAppend = "input.text.append";
    public const string InputAudioEnd = "input.audio.end";
    public const string CommandResults = "computer.command.results";
    public const string InputNack = "computer.input.nack";
    public const string TaskActivate = "task.activate";
    public const string TaskDismiss = "task.dismiss";
    public const string TaskFinish = "task.finish";
    public const string ConfirmReply = "confirm.reply";
    public const string ClientState = "client.state";
    public const string MediaFrameMeta = "media.frame.meta";
    public const string LiveStart = "live.start";
    public const string LiveStop = "live.stop";
    public const string AxResult = "ax.result";

    // brain -> client
    public const string LiveState = "live.state";
    public const string LiveTranscript = "live.transcript";
    public const string LiveActivity = "live.activity";
    public const string AxQuery = "ax.query";
    public const string SessionCreated = "session.created";
    public const string LabelUpdated = "computer.label.updated";
    public const string Commands = "computer.commands";
    public const string SafetyStarted = "computer.safety.started";
    public const string SafetyFinished = "computer.safety.finished";
    public const string ConfirmRequest = "confirm.request";
    public const string InkDraw = "ink.draw";
    public const string Say = "say";
    public const string TaskUpdated = "task.updated";
    public const string ClockReport = "clock.report";
    public const string Error = "error";
}

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static JsonObject ToObject<T>(T payload)
    {
        var node = JsonSerializer.SerializeToNode(payload, Options);
        return node as JsonObject ?? new JsonObject();
    }
}

public sealed record Envelope(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("session")] string? Session,
    [property: JsonPropertyName("ts")] double Ts,
    [property: JsonPropertyName("data")] JsonObject Data
)
{
    public static string NewId() => "evt_" + Guid.NewGuid().ToString("N")[..20];

    public static Envelope Create(string type, double ts, JsonObject? data = null, string? session = null) =>
        new(type, NewId(), session, ts, data ?? new JsonObject());

    public static Envelope Create<T>(string type, double ts, T payload, string? session = null) =>
        new(type, NewId(), session, ts, ProtocolJson.ToObject(payload));

    public string Encode() => JsonSerializer.Serialize(this, ProtocolJson.Options);

    public static Envelope Decode(string json) =>
        JsonSerializer.Deserialize<Envelope>(json, ProtocolJson.Options)
        ?? throw new JsonException("Invalid protocol envelope");

    public T? Payload<T>() => Data.Deserialize<T>(ProtocolJson.Options);
}

public enum InputMode
{
    DryRun,
    Background,
    Drive,
}

public static class InputModeExtensions
{
    public static string ToWire(this InputMode mode) => mode switch
    {
        InputMode.DryRun => "dry-run",
        InputMode.Background => "background",
        InputMode.Drive => "drive",
        _ => "dry-run",
    };

    public static InputMode ParseWire(string? value, InputMode fallback = InputMode.Background) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "dry-run" => InputMode.DryRun,
            "background" => InputMode.Background,
            "drive" => InputMode.Drive,
            _ => fallback,
        };

    public static string Title(this InputMode mode) => mode switch
    {
        InputMode.DryRun => "Dry-run",
        InputMode.Background => "Background",
        InputMode.Drive => "Drive",
        _ => "Dry-run",
    };

    public static string Note(this InputMode mode) => mode switch
    {
        InputMode.DryRun => "Shows what it would do. Nothing is clicked.",
        InputMode.Background => "Works inside the target app. Your pointer stays put.",
        InputMode.Drive => "Uses your real mouse and keyboard. Move to take over.",
        _ => "",
    };
}

public sealed record DisplayInfo(
    [property: JsonPropertyName("id")] uint Id,
    [property: JsonPropertyName("width_pt")] double WidthPt,
    [property: JsonPropertyName("height_pt")] double HeightPt,
    [property: JsonPropertyName("scale")] double Scale,
    [property: JsonPropertyName("origin")] double[] Origin
);

public sealed record SessionCreate(
    [property: JsonPropertyName("client")] string Client,
    [property: JsonPropertyName("displays")] List<DisplayInfo> Displays,
    [property: JsonPropertyName("modes")] List<string> Modes,
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("input_backend")] string InputBackend,
    [property: JsonPropertyName("target_app")] string? TargetApp,
    [property: JsonPropertyName("capabilities")] string[]? Capabilities,
    [property: JsonPropertyName("drive_consent")] bool DriveConsent
)
{
    public static SessionCreate Build(
        List<DisplayInfo> displays,
        InputMode mode,
        string inputBackend,
        bool driveConsent,
        string? targetApp = null)
    {
        var modes = mode == InputMode.DryRun
            ? new List<string> { "dry-run" }
            : new List<string> { "dry-run", mode.ToWire() };
        return new SessionCreate(
            FreefallConstants.ClientName,
            displays,
            modes,
            mode.ToWire(),
            inputBackend,
            string.IsNullOrWhiteSpace(targetApp) ? null : targetApp,
            FreefallConstants.Capabilities,
            driveConsent);
    }
}

public static class LiveProviders
{
    public const string AppDefault = "gemini-live:gemini-4-live";
    public static readonly HashSet<string> AppVendors = new(StringComparer.OrdinalIgnoreCase)
    {
        "gemini-live", "gemini", "openai-realtime", "realtime", "openai",
    };

    public static string ForApp(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            return AppDefault;
        }
        var idx = spec.IndexOf(':');
        var vendor = idx > 0 ? spec[..idx] : spec;
        return AppVendors.Contains(vendor.Trim()) ? spec.Trim() : AppDefault;
    }
}

public sealed record LiveStart([property: JsonPropertyName("provider")] string? Provider);

public sealed record LiveState(
    [property: JsonPropertyName("on")] bool On,
    [property: JsonPropertyName("provider")] string? Provider,
    [property: JsonPropertyName("fps")] double? Fps,
    [property: JsonPropertyName("error")] string? Error
);

public sealed record LiveTranscript(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("final")] bool? Final
);

public sealed record LiveActivity(
    [property: JsonPropertyName("who")] string Who,
    [property: JsonPropertyName("active")] bool Active,
    [property: JsonPropertyName("interrupted")] bool? Interrupted
);

public sealed record AxQuery(
    [property: JsonPropertyName("query_id")] string QueryId,
    [property: JsonPropertyName("app")] string? App
);

public sealed record AxElementInfo(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("placeholder")] string? Placeholder,
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("value")] string? Value,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H
);

public sealed record AxResult(
    [property: JsonPropertyName("query_id")] string QueryId,
    [property: JsonPropertyName("app")] string? App,
    [property: JsonPropertyName("elements")] List<AxElementInfo> Elements,
    [property: JsonPropertyName("windows")] List<int[]>? Windows = null,
    [property: JsonPropertyName("frame")] int[]? Frame = null
);

public sealed record CommandResult(
    [property: JsonPropertyName("cmd_id")] string CmdId,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("at")] double At,
    [property: JsonPropertyName("error")] string? Error = null,
    [property: JsonPropertyName("observed")] JsonObject? Observed = null
);

public sealed record CommandResults(
    [property: JsonPropertyName("results")] List<CommandResult> Results
);

public static class NackScope
{
    public const string UserInput = "user-input";
    public const string Escape = "escape";
    public const string Permission = "permission";
}

public sealed record InputNack(
    [property: JsonPropertyName("scope")] string Scope,
    [property: JsonPropertyName("cmd_ids")] List<string> CmdIds,
    [property: JsonPropertyName("released")] List<string> Released
);

public sealed record ConfirmReply(
    [property: JsonPropertyName("confirm_id")] string ConfirmId,
    [property: JsonPropertyName("approved")] bool Approved
);

public sealed record ClientPoint(
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y
);

public sealed record ClientFocus(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("title")] string Title
);

public sealed record ClientState(
    [property: JsonPropertyName("held")] List<string> Held,
    [property: JsonPropertyName("frontmost_app")] string? FrontmostApp,
    [property: JsonPropertyName("pointer")] ClientPoint Pointer,
    [property: JsonPropertyName("ax_focus")] ClientFocus? AxFocus = null,
    [property: JsonPropertyName("drive_consent")] bool? DriveConsent = null
);

public sealed record FrameMeta(
    [property: JsonPropertyName("seq")] uint Seq,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("display")] uint Display,
    [property: JsonPropertyName("scale")] double Scale,
    [property: JsonPropertyName("changed_rect")] int[]? ChangedRect,
    [property: JsonPropertyName("region")] double[]? Region = null,
    [property: JsonPropertyName("windows")] int? Windows = null
);

public sealed record SessionCreated(
    [property: JsonPropertyName("session")] string Session,
    [property: JsonPropertyName("brain")] string? Brain,
    [property: JsonPropertyName("provider")] string? Provider,
    [property: JsonPropertyName("decider")] string? Decider
);

public enum AgentLabel
{
    Idle,
    Listening,
    Thinking,
    Working,
    Paused,
    Waiting,
}

public sealed record LabelUpdated(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("detail")] string? Detail = null
)
{
    public AgentLabel Known => Label switch
    {
        "Listening" => AgentLabel.Listening,
        "Thinking" => AgentLabel.Thinking,
        "Working" => AgentLabel.Working,
        "Paused" => AgentLabel.Paused,
        "Waiting for you" => AgentLabel.Waiting,
        "Idle" => AgentLabel.Idle,
        _ => AgentLabel.Working,
    };
}

public sealed record WireTarget(
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y,
    [property: JsonPropertyName("display")] uint? Display
);

public sealed record WireCommand(
    [property: JsonPropertyName("cmd_id")] string CmdId,
    [property: JsonPropertyName("line")] string Line,
    [property: JsonPropertyName("target")] WireTarget? Target = null,
    [property: JsonPropertyName("mode")] string? Mode = null,
    [property: JsonPropertyName("frame_seq")] uint? FrameSeq = null
);

public sealed record CommandsEvent(
    [property: JsonPropertyName("cmds")] List<WireCommand> Cmds,
    [property: JsonPropertyName("turn")] string? Turn = null,
    [property: JsonPropertyName("frame_seq")] uint? FrameSeq = null
);

public sealed record SafetyEvent(
    [property: JsonPropertyName("cmd_id")] string CmdId,
    [property: JsonPropertyName("risk")] double? Risk = null,
    [property: JsonPropertyName("outcome")] string? Outcome = null,
    [property: JsonPropertyName("reason")] string? Reason = null
);

public sealed record ConfirmRequest(
    [property: JsonPropertyName("confirm_id")] string ConfirmId,
    [property: JsonPropertyName("cmd_id")] string? CmdId,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("countdown_s")] double CountdownS
);

public sealed record InkDraw(
    [property: JsonPropertyName("shape")] string Shape,
    [property: JsonPropertyName("params")] JsonObject Params,
    [property: JsonPropertyName("color")] string? Color = null,
    [property: JsonPropertyName("ttl_ms")] int? TtlMs = null
);

public sealed record SayEvent([property: JsonPropertyName("text")] string Text);

public sealed class TaskUpdated
{
    [JsonPropertyName("task_id")]
    [JsonConverter(typeof(FlexStringConverter))]
    public string TaskId { get; set; } = "";

    [JsonPropertyName("state")]
    public string State { get; set; } = "";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("notes")]
    [JsonConverter(typeof(FlexNotesConverter))]
    public List<string>? Notes { get; set; }
}

public sealed record ClockReport(
    [property: JsonPropertyName("cmd_id")] string CmdId,
    [property: JsonPropertyName("obs")] double? Obs = null,
    [property: JsonPropertyName("net")] double? Net = null,
    [property: JsonPropertyName("inf")] double? Inf = null,
    [property: JsonPropertyName("line")] double? Line = null,
    [property: JsonPropertyName("disp")] double? Disp = null,
    [property: JsonPropertyName("app")] double? App = null,
    [property: JsonPropertyName("fb")] double? Fb = null
);

public sealed record ErrorEvent(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message
);

internal sealed class FlexStringConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString() ?? "",
            JsonTokenType.Number => reader.TryGetInt64(out var i) ? i.ToString() : reader.GetDouble().ToString(),
            _ => throw new JsonException($"Unexpected token {reader.TokenType} for task_id"),
        };
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

internal sealed class FlexNotesConverter : JsonConverter<List<string>?>
{
    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }
        if (reader.TokenType == JsonTokenType.String)
        {
            var s = reader.GetString();
            return s is null ? null : new List<string> { s };
        }
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            var list = new List<string>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    return list;
                }
                if (reader.TokenType == JsonTokenType.String)
                {
                    list.Add(reader.GetString() ?? "");
                }
            }
        }
        throw new JsonException($"Unexpected token {reader.TokenType} for notes");
    }

    public override void Write(Utf8JsonWriter writer, List<string>? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStartArray();
        foreach (var item in value)
        {
            writer.WriteStringValue(item);
        }
        writer.WriteEndArray();
    }
}
