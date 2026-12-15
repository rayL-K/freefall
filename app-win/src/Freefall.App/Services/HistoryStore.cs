using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Freefall.Client;
using Freefall.Core;

namespace Freefall.App.Services;

public enum StepStatus
{
    Done,
    Active,
    Waiting,
    Todo,
    Failed,
}

public sealed class StepRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("line")]
    public string Line { get; set; } = "";

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("status")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public StepStatus Status { get; set; } = StepStatus.Done;

    [JsonPropertyName("ok")]
    public bool Ok { get; set; } = true;

    [JsonPropertyName("via")]
    public string Via { get; set; } = "";

    [JsonPropertyName("see")]
    public double? See { get; set; }

    [JsonPropertyName("send")]
    public double? Send { get; set; }

    [JsonPropertyName("think")]
    public double? Think { get; set; }

    [JsonPropertyName("act")]
    public double? Act { get; set; }

    [JsonPropertyName("app")]
    public double? App { get; set; }

    [JsonPropertyName("check")]
    public double? Check { get; set; }

    [JsonPropertyName("waited_ms")]
    public double? WaitedMs { get; set; }

    [JsonIgnore]
    public double TotalMs => (See ?? 0) + (Send ?? 0) + (Think ?? 0) + (Act ?? 0) + (App ?? 0) + (Check ?? 0);

    public static string WordsFor(string line)
    {
        var parsed = CommandParser.Parse(line)?.Command;
        return parsed switch
        {
            Command.TypeText(var t) => Loc.F("Step.Typed", t),
            Command.Click => Loc.T("Step.Clicked"),
            Command.DoubleClick => Loc.T("Step.DoubleClicked"),
            Command.Press(var k) => Loc.F("Step.Pressed", string.Join("+", k)),
            Command.Scroll => Loc.T("Step.Scrolled"),
            Command.Drag => Loc.T("Step.Dragged"),
            Command.Move => Loc.T("Step.Moved"),
            Command.Wait(var ms) => Loc.F("Step.Waited", ms),
            Command.Say(var t) => Loc.F("Step.Said", t),
            Command.Done(var t) => string.IsNullOrEmpty(t) ? Loc.T("Step.Done") : t,
            Command.Inspect => Loc.T("Step.Inspected"),
            _ => line,
        };
    }
}

public sealed class TaskRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("state")]
    public string State { get; set; } = "done";

    [JsonPropertyName("started")]
    public DateTime Started { get; set; } = DateTime.Now;

    [JsonPropertyName("ended")]
    public DateTime? Ended { get; set; }

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "dry-run";

    [JsonPropertyName("notes")]
    public List<string> Notes { get; set; } = [];

    [JsonPropertyName("steps")]
    public List<StepRecord> Steps { get; set; } = [];

    [JsonIgnore]
    public double DurationSeconds => ((Ended ?? DateTime.Now) - Started).TotalSeconds;

    [JsonIgnore]
    public bool Landed => State == "done";
}

public static class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    public static string HistoryPath => Path.Combine(BrainProcess.AppDataDirectory, "history.json");

    public static List<TaskRecord> Load()
    {
        try
        {
            if (!File.Exists(HistoryPath)) return [];
            var json = File.ReadAllText(HistoryPath);
            return JsonSerializer.Deserialize<List<TaskRecord>>(json, JsonOpts) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void Save(IEnumerable<TaskRecord> tasks)
    {
        try
        {
            var subset = tasks.Take(200).ToList();
            var tmp = HistoryPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(subset, JsonOpts));
            File.Move(tmp, HistoryPath, overwrite: true);
        }
        catch { }
    }
}
