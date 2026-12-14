using DotCharter.Services.Ai.Generate;
using DotCharter.Services.Export.Preview;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Services.Export.Preview;

/// <summary>
///     The tone export preview: every project tone read the way the game reads it, through the export gate's own
///     checks. A clean tone lists only its mapping; an unmapped pedal, a knob past its stop, a knob the gear does not
///     have and a volume out of range are each listed with what the game does instead.
/// </summary>
public sealed class ToneExportPreviewTests
{
    private static readonly RsGearCatalog Catalog = RsGearCatalog.Shared;
    private static readonly RsGearData Amp = RsToneAuthoring.GearOptions(Catalog, RsGearType.Amp)[0];
    private static readonly RsGearData Pedal = RsToneAuthoring.GearOptions(Catalog, RsGearType.Pedal).First(g => g.Knobs?.Count > 0);
    private const string MissingPedal = "Pedal_NotInTheGame";

    [Fact]
    public void UnmappedPedalAndOutOfRangeKnob_AreBothListed()
    {
        var knob = Amp.Knobs![0];
        var high = Math.Max(knob.MinValue, knob.MaxValue);
        var tone = Default("crunch") with
        {
            Amp = new RsAmp(Amp.Key, Amp.Category, new Dictionary<string, float>(RsToneAuthoring.DefaultKnobValues(Amp)) { [knob.Key] = high + 50 }),
            PrePedals =
            [
                new RsPedal(RsGearRole.PrePedal, 1, MissingPedal, RsGearType.Pedal, "Distortion", new Dictionary<string, float>()),
                new RsPedal(RsGearRole.PrePedal, 2, Pedal.Key, RsGearType.Pedal, Pedal.Category, RsToneAuthoring.DefaultKnobValues(Pedal))
            ]
        };

        var entry = ToneExportPreview.For(Definition(tone), Catalog);

        var unmapped = Assert.Single(entry.Gear, g => !g.IsMapped);
        Assert.Equal(MissingPedal, unmapped.GearKey);
        Assert.Equal(RsToneFaultCodes.UnknownGear, unmapped.UnmappedCode);
        var amp = entry.Gear.Single(g => g.Role == RsGearRole.Amp);
        var clipped = Assert.Single(amp.KnobChanges);
        Assert.Equal(knob.Key, clipped.KnobKey);
        Assert.Equal(ToneKnobChangeKind.Clipped, clipped.Kind);
        Assert.Equal(high + 50, clipped.Value);
        Assert.Equal(high, clipped.GameValue);
        Assert.Equal(2, entry.ProblemCount);
        Assert.Equal(Pedal.Name, entry.Gear.Single(g => g.GearKey == Pedal.Key).GameGearName);
    }

    [Fact]
    public void FullyMappableTone_ListsNoProblems()
    {
        var tone = Default("clean") with
        {
            PrePedals = [new RsPedal(RsGearRole.PrePedal, 1, Pedal.Key, RsGearType.Pedal, Pedal.Category, RsToneAuthoring.DefaultKnobValues(Pedal))]
        };

        var entry = ToneExportPreview.For(Definition(tone), Catalog);

        Assert.True(entry.IsReadable);
        Assert.Equal(0, entry.ProblemCount);
        Assert.False(entry.IsVolumeClipped);
        Assert.Equal(tone.VolumeDb, entry.GameVolumeDb);
        Assert.Equal([RsGearRole.PrePedal, RsGearRole.Amp, RsGearRole.Cabinet], entry.Gear.Select(g => g.Role));
        Assert.All(entry.Gear, g =>
        {
            Assert.True(g.IsMapped);
            Assert.Empty(g.KnobChanges);
            Assert.True(Catalog.TryGetGear(g.GearKey, out var data));
            Assert.Equal(data.Name, g.GameGearName);
        });
        Assert.Null(RsToneCatalogValidation.FirstLoadFault(tone, Catalog));
    }

    [Fact]
    public void UnknownKnobIsDropped_AndVolumeIsHeldInTheGamesRange()
    {
        var tone = Default("loud") with
        {
            VolumeDb = -50f,
            Amp = new RsAmp(Amp.Key, Amp.Category, new Dictionary<string, float>(RsToneAuthoring.DefaultKnobValues(Amp)) { [Amp.Key + "_Nothing"] = 3f })
        };

        var entry = ToneExportPreview.For(Definition(tone), Catalog);

        var dropped = Assert.Single(entry.Gear.Single(g => g.Role == RsGearRole.Amp).KnobChanges);
        Assert.Equal(ToneKnobChangeKind.Dropped, dropped.Kind);
        Assert.Null(dropped.GameValue);
        Assert.True(entry.IsVolumeClipped);
        Assert.Equal(RsToneAuthoring.MinVolumeDb, entry.GameVolumeDb);
        Assert.Equal(2, entry.ProblemCount);
    }

    [Fact]
    public void AnUnreadableBody_IsOneProblem()
    {
        var entry = ToneExportPreview.For(new ToneDefinition { Key = "broken", Name = "Broken", Json = "{ not json" }, Catalog);

        Assert.False(entry.IsReadable);
        Assert.Equal(1, entry.ProblemCount);
    }

    [Fact]
    public void Build_KeepsProjectOrder()
    {
        var entries = ToneExportPreview.Build([Definition(Default("b")), Definition(Default("a"))], Catalog);

        Assert.Equal(["b", "a"], entries.Select(e => e.Key));
    }

    internal static RsTone Default(string key) => RsToneAuthoring.CreateDefaultTone(key, key + " name", Catalog);

    internal static ToneDefinition Definition(RsTone tone) => new() { Key = tone.Key, Name = tone.Name, Json = RsToneJsonWriter.Write(tone) };
}
