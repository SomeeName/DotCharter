using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Edits a tone's manifest body in place: only the fields a proposal names are written. Everything else keeps its
///     value and its number text, fields the app does not model (a pedal's skin, for one) included. Going through
///     <see cref="RsToneJsonWriter" /> would drop those.
/// </summary>
internal sealed class ToneBodyEdit
{
    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly JsonObject _root;
    private readonly JsonObject _gear;
    private readonly RsTone _tone;

    private ToneBodyEdit(JsonObject root, JsonObject gear, RsTone tone)
    {
        _root = root;
        _gear = gear;
        _tone = tone;
    }

    /// <summary>What was changed, for the review row.</summary>
    public List<ToneProposalChange> Changes { get; } = [];

    /// <summary>Null when the body is not a tone this can edit.</summary>
    public static ToneBodyEdit? Open(string json)
    {
        try
        {
            if (!RsToneJsonParser.TryParse(json, out var tone)) return null;
            var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true }) as JsonObject;
            return root?["GearList"] is JsonObject gear ? new ToneBodyEdit(root, gear, tone!) : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            // A body that repeats a property throws ArgumentException when it is first looked into.
            return null;
        }
    }

    /// <summary>The gear key a slot holds, null when it is empty.</summary>
    public string? GearIn(string slot) =>
        _gear[slot] is JsonObject gear && gear["Key"] is JsonValue key && key.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;

    public void SetName(string before, string name)
    {
        if (string.Equals(before, name, StringComparison.Ordinal)) return;
        _root["Name"] = name;
        Changes.Add(new ToneProposalChange(ToneChangeKind.Name, "", before, name));
    }

    public void SetVolume(float volumeDb)
    {
        if (_tone.VolumeDb.Equals(volumeDb)) return;
        _root["Volume"] = RsToneJsonWriter.FormatVolume(volumeDb);
        Changes.Add(new ToneProposalChange(ToneChangeKind.Volume, "", ToneGearPlan.Number(_tone.VolumeDb), ToneGearPlan.Number(volumeDb)));
    }

    public void SetDescriptors(IReadOnlyList<string> descriptors)
    {
        if (_tone.ToneDescriptors.SequenceEqual(descriptors, StringComparer.Ordinal)) return;
        _root["ToneDescriptors"] = new JsonArray([.. descriptors.Select(d => (JsonNode?)JsonValue.Create(d))]);
        Changes.Add(new ToneProposalChange(ToneChangeKind.Descriptors, "", Names(_tone.ToneDescriptors), Names(descriptors)));
    }

    /// <summary>Writes one planned slot: other gear replaces the whole slot, else only the named knobs change.</summary>
    public void SetSlot(ToneGearPlan.Slot slot, RsGearCatalog catalog)
    {
        if (slot.Replaces)
        {
            var before = GearIn(slot.Name) is not { } key ? "" : catalog.TryGetGear(key, out var old) ? old.Name : key;
            if (slot.Gear is null) _gear.Remove(slot.Name);
            else _gear[slot.Name] = GearNode(slot.Gear, slot.Knobs);
            Changes.Add(new ToneProposalChange(ToneChangeKind.Gear, slot.Name, before, slot.Gear?.Name ?? ""));
            return;
        }

        var node = (JsonObject)_gear[slot.Name]!;
        if (node["KnobValues"] is not JsonObject knobs) node["KnobValues"] = knobs = [];
        foreach (var (key, value) in slot.Knobs) SetKnob(knobs, slot.Gear!, key, value);
    }

    public string ToJson() => _root.ToJsonString(WriteOptions);

    /// <summary>The descriptors' plain names; one the app does not know keeps the game's text.</summary>
    public static string Names(IEnumerable<string> descriptors) =>
        string.Join(", ", descriptors.Select(d => RsToneAuthoring.FindDescriptor(d)?.Name ?? d));

    private void SetKnob(JsonObject knobs, RsGearData gear, string key, float value)
    {
        var knob = gear.Knobs!.First(k => k.Key == key);
        var before = knobs[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? (float)v.GetValue<double>() : (float?)null;
        if (before is { } same && same.Equals(value)) return;
        knobs[key] = value;
        Changes.Add(new ToneProposalChange(ToneChangeKind.Knob, $"{gear.Name} {knob.Name}", before is { } old ? Show(knob, old) : "",
            Show(knob, value)));
    }

    private static JsonObject GearNode(RsGearData gear, IReadOnlyDictionary<string, float> values)
    {
        var knobs = new JsonObject();
        foreach (var (key, value) in values) knobs[key] = value;
        var node = new JsonObject { ["Type"] = gear.Type, ["KnobValues"] = knobs, ["Key"] = gear.Key };
        if (!string.IsNullOrEmpty(gear.Category)) node["Category"] = gear.Category;
        return node;
    }

    private static string Show(RsGearKnob knob, float value)
    {
        var index = (int)MathF.Round(value);
        return knob.UnitType == RsKnobUnit.Enum && knob.EnumValues is { } names && index >= 0 && index < names.Count
            ? names[index]
            : ToneGearPlan.Number(value);
    }
}
