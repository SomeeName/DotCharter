using System.Text.Json.Nodes;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>Tones for the proposal fixture: the app's default tone plus a pedal with fields the app does not model.</summary>
internal static class ToneProposalFixture
{
    public static RsGearData Amp { get; } = RsToneAuthoring.GearOptions(RsGearCatalog.Shared, RsGearType.Amp)[0];
    public static RsGearData OtherAmp { get; } = RsToneAuthoring.GearOptions(RsGearCatalog.Shared, RsGearType.Amp)[1];
    public static RsGearData Pedal { get; } = RsToneAuthoring.GearOptions(RsGearCatalog.Shared, RsGearType.Pedal).First(g => g.Knobs?.Count > 1);
    public static RsGearData Rack { get; } = RsToneAuthoring.GearOptions(RsGearCatalog.Shared, RsGearType.Rack)[0];

    /// <summary>Adds a tone with <see cref="Amp" />, the default cabinet, and <see cref="Pedal" /> in PrePedal2 with a skin.</summary>
    public static ToneDefinition AddTone(ChartProject project, string key)
    {
        var tone = RsToneAuthoring.CreateDefaultTone(key, key + " name", RsGearCatalog.Shared) with
        {
            PrePedals = [new RsPedal(RsGearRole.PrePedal, 2, Pedal.Key, RsGearType.Pedal, Pedal.Category, RsToneAuthoring.DefaultKnobValues(Pedal))]
        };
        var body = JsonNode.Parse(RsToneJsonWriter.Write(tone))!.AsObject();
        body["GearList"]!["PrePedal2"]!["Skin"] = "Skin_Über";
        body["GearList"]!["PrePedal2"]!["SkinIndex"] = JsonNode.Parse("2.0");
        body["MacVolume"] = "-7.100";
        var definition = new ToneDefinition { Key = key, Name = key + " name", Json = body.ToJsonString() };
        project.ToneDefinitions.Add(definition);
        return definition;
    }

    /// <summary>An edit request for <paramref name="tone" /> that still needs its changes.</summary>
    public static ChartProposalRequest Edit(ToneDefinition tone) => Of(ChartProposalKind.ToneEdit, tone);

    /// <summary>A request of a kind that quotes the tone as it is now.</summary>
    public static ChartProposalRequest Of(ChartProposalKind kind, ToneDefinition tone) =>
        new(ChartProposalFixture.Client, kind, -1, "", 0) { Tone = new ToneProposalRequest(tone.Key) { Revision = ToneRevisions.Of(tone) } };

    /// <summary>The amp's first knob at the end of its range the tone does not have it at.</summary>
    public static ToneKnobProposal OtherAmpKnob(ToneDefinition tone)
    {
        RsToneJsonParser.TryParse(tone.Json, out var parsed);
        var knob = Amp.Knobs![0];
        return new ToneKnobProposal(knob.Key, parsed!.Amp.KnobValues[knob.Key].Equals(knob.MaxValue) ? knob.MinValue : knob.MaxValue);
    }
}
