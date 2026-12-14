using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Op = DotCharter.Mcp.Tools.OperationStepOp;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     One example payload per step for <c>describe_op</c> and for every malformed step's refusal, made from the field table
///     (<see cref="McpStepCatalog" />) and one sample value per field name. Where a step takes either of two fields, the
///     example shows the first; a test sends every example through <c>propose_steps</c>, so none can drift from the reader.
/// </summary>
internal static partial class McpStepExamples
{
    /// <summary>The words before the example in a refusal; a client can look for them.</summary>
    public const string Marker = "expected shape: ";

    private const string Lead = """{"arrangement":0,"arrangementName":"Lead"}""";

    // One sample per JSON field name, as raw JSON.
    private static readonly Dictionary<string, string> Samples = new(StringComparer.Ordinal)
    {
        ["rows"] = """[{"at":"2.1","name":"verse"},{"at":"3.1","name":"END","phraseOnly":true}]""", ["replace"] = "false",
        ["from"] = Lead, ["to"] = """{"arrangement":1,"arrangementName":"Rhythm"}""", ["offsetMs"] = "100", ["firstMeasureAtMs"] = "1000",
        ["count"] = "2", ["atStart"] = "false", ["fromMeasure"] = "2", ["toMeasure"] = "3", ["bpm"] = "120", ["seconds"] = "2",
        ["runs"] = """[{"arrangement":0,"arrangementName":"Lead","fromMeasure":2,"toMeasure":3}]""", ["arrangements"] = $"[{Lead}]",
        ["group"] = "\"A\"", ["groupId"] = "\"group-id\"", ["name"] = "\"verse\"", ["arrangement"] = Lead, ["groups"] = "\"both\"",
        ["fix"] = "\"autoFix\"", ["level"] = "0", ["big"] = "false", ["code"] = "\"D15\"", ["ms"] = "2000", ["alternative"] = "false",
        ["pair"] = "\"powerChord\"", ["fingering"] = "\"indexRing\"", ["flag"] = "\"split\"", ["on"] = "true", ["unghost"] = "false",
        ["changes"] = "[0]", ["positions"] = "[\"2.1\"]", ["at"] = "\"2.1\"", ["tone"] = "\"lead\"", ["declare"] = "false",
        ["moveTo"] = "\"3.1\"", ["events"] = "[\"B0\"]", ["edits"] = """[{"kind":"add","at":"2.1","string":0,"fret":3}]""",
        ["frets"] = "[-1,3,5,5,-1,-1]", ["fingers"] = "[-1,1,3,4,-1,-1]", ["templateId"] = "0", ["arpeggio"] = "false",
        ["start"] = "\"2.1\"", ["end"] = "\"2.3\"", ["splitAt"] = "\"2.2\"", ["mark"] = "\"first\"", ["title"] = "\"Song\"",
        ["artist"] = "\"Artist\"", ["album"] = "\"Album\"", ["year"] = "\"2024\"", ["previewStart"] = "\"0:30\"", ["charter"] = "\"Charter\"",
        ["genre"] = "\"Rock\"", ["version"] = "\"1\"", ["japaneseArtist"] = "\"Artist\"", ["japaneseTitle"] = "\"Song\"", ["measure"] = "2",
        ["beat"] = "1", ["toMs"] = "2100", ["beatsInMeasure"] = "4", ["noteDenominator"] = "4", ["anchor"] = "true", ["fromLevel"] = "0",
        ["toLevel"] = "1", ["onlyFromTemplateId"] = "1", ["fromTemplateId"] = "1", ["intoTemplateId"] = "0", ["text"] = "\"check the bend\"",
        ["kind"] = "\"note\"", ["annotation"] = "0", ["resolved"] = "true", ["slot"] = "1", ["type"] = "\"lead\"", ["subtype"] = "\"main\"",
        ["capo"] = "0", ["centOffset"] = "0", ["tuning"] = "[0,0,0,0,0,0]", ["section"] = "\"verse\"", ["phrase"] = "\"verse\"",
        ["vocals"] = """{"vocalTrack":0,"vocalTrackName":"Vocals"}""", ["color"] = "\"#FF8800\"",
        ["lines"] = """[[{"at":"2.1","end":"2.2","text":"hel-"},{"at":"2.2","end":"2.3","text":"lo"}]]""", ["handShapesRing"] = "true", ["features"] = "[\"techniques\"]",
        ["holdSingleNoteGaps"] = "true", ["singleNoteGap"] = "16", ["holdChordGaps"] = "true", ["chordGap"] = "16", ["reset"] = "false",
        ["path"] = "\"song.xml\"", ["dlcKey"] = "\"ArtistSong\"", ["artistSort"] = "\"Artist\"", ["titleSort"] = "\"Song\"",
        ["albumSort"] = "\"Album\"", ["cover"] = "\"cover.png\"", ["fromMs"] = "0", ["alignment"] = "\"alignment-id\"", ["sections"] = "[1]",
        ["locked"] = "true", ["shift"] = "\"fretUp\"", ["technique"] = "\"pickSlide\"", ["mode"] = "\"preserve\"", ["riff"] = "\"riff-id\"",
        ["url"] = "\"https://www.youtube.com/watch?v=VIDEO_ID\"", ["tracks"] = "[0]", ["track"] = "0", ["replaceGrid"] = "false", ["keepTab"] = "false",
        ["includeDrums"] = "false", ["fret"] = "5", ["width"] = "4", ["tones"] = "[\"clean\",\"lead\"]", ["default"] = "\"clean\"",
        ["fromTone"] = "\"clean\"", ["templateFrets"] = "\"x-3-5-5-x-x\"", ["onlyFromTemplateFrets"] = "\"x-3-5-5-x-x\"",
        ["fromTemplateFrets"] = "\"x-3-5-5-x-x\"", ["intoTemplateFrets"] = "\"x-3-5-5-x-x\"", ["splitHandShapesAtMarkers"] = "false",
        ["emptyPhrasesNoguitar"] = "false", ["restateAnchors"] = "false", ["fitToTarget"] = "true", ["factor"] = "2", ["keepLaterBeats"] = "false",
        ["progressive"] = "false", ["deleteTempoPoint"] = "true", ["startBpm"] = "100", ["light"] = "\"FOG_BLUE\"", ["showlight"] = "0",
        ["overwrite"] = "true", ["reason"] = "\"intended: the charter's tab has this run\"", ["editedNotesOnly"] = "false", ["link"] = "false"
    };

    // Of two fields a step takes either of, the example shows the first.
    private static readonly (string Kept, string Left)[] Either =
    [
        ("offsetMs", "firstMeasureAtMs"), ("at", "ms"), ("factor", "ms"), ("changes", "positions"), ("templateId", "templateFrets"),
        ("onlyFromTemplateId", "onlyFromTemplateFrets"), ("fromTemplateId", "fromTemplateFrets"), ("intoTemplateId", "intoTemplateFrets")
    ];

    // Fields an example leaves out beyond those: a choice the step offers (a run or one spot), or an option that would undo the rest.
    private static readonly Dictionary<Op, string[]> LeftOut = new()
    {
        [Op.ApplyChordTemplate] = ["at", "onlyFromTemplateId"], [Op.SplitChordTemplate] = ["at", "positions"], [Op.ApplyContainingShape] = ["at"],
        [Op.NameChords] = ["at"], [Op.ArpeggioToGrip] = ["at"], [Op.PasteRiff] = ["name"], [Op.SetSynthPlayStyle] = ["reset"],
        [Op.SetBeat] = ["deleteTempoPoint"]
    };

    // Values that differ from the shared sample for one step.
    private static readonly Dictionary<Op, (string Field, string Json)[]> Own = new()
    {
        [Op.ImportGuitarPro] = [("path", "\"song.gp\"")], [Op.ImportMidi] = [("path", "\"song.mid\"")], [Op.AttachAudio] = [("path", "\"song.ogg\"")],
        [Op.AttachTab] = [("path", "\"song.gp\"")],
        [Op.AddMeasures] = [("atStart", "true")], [Op.AddSilence] = [("atStart", "true")]
    };

    /// <summary>The example payload of <paramref name="op" />, with every field it shows.</summary>
    public static JsonObject Example(Op op)
    {
        var fields = McpStepCatalog.Of(op).Fields;
        var left = LeftOut.GetValueOrDefault(op) ?? [];
        var own = Own.GetValueOrDefault(op) ?? [];
        var example = new JsonObject { ["op"] = McpStepCatalog.Spell(op) };
        foreach (var field in fields)
        {
            if (left.Contains(field) || Either.Any(e => e.Left == field && fields.Contains(e.Kept))) continue;
            var json = own.Where(o => o.Field == field).Select(o => o.Json).FirstOrDefault() ??
                       (Samples.TryGetValue(field, out var sample) ? sample : throw new InvalidOperationException($"no sample value for field {field}"));
            example[field] = JsonNode.Parse(json);
        }

        return example;
    }

    /// <summary>The example of <paramref name="op" /> as one line of JSON.</summary>
    public static string Json(Op op) => Example(op).ToJsonString();

    /// <summary>A refusal of one step's shape, with the step's number and its example.</summary>
    public static string Refusal(int number, Op op, string reason) => $"step {number} ({McpStepCatalog.Spell(op)}): {reason}; {Marker}{Json(op)}";

    /// <summary>
    ///     A <c>propose_steps</c> request the strict decode refused: when the fault sits in one step whose op is known, the
    ///     message gains that step's example; otherwise it stays as it was.
    /// </summary>
    public static string ExplainDecode(string arguments, string message)
    {
        var match = StepPath().Match(message);
        if (!match.Success) return message;
        try
        {
            var step = JsonNode.Parse(arguments)?["steps"]?[int.Parse(match.Groups[1].Value)]?["op"]?.GetValue<string>();
            var op = McpStepCatalog.Ops.Cast<Op?>().FirstOrDefault(o => McpStepCatalog.Spell(o!.Value) == step);
            return op is { } known ? $"{message}; step {int.Parse(match.Groups[1].Value) + 1} ({step}) {Marker}{Json(known)}" : message;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException or ArgumentOutOfRangeException or OverflowException)
        {
            return message;
        }
    }

    [GeneratedRegex(@"\$\.steps\[(\d+)\]")]
    private static partial Regex StepPath();
}
