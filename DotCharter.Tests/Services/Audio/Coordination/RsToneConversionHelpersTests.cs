using DotCharter.Services.Audio.Coordination;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Parsing.Psarc;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>The pure collaborators of <see cref="RsTonePlaybackCoordinator" /> (#1763): the
/// arrangement's tones, the tone JSON conversion, the song-edit overlay, the glide plan
/// and the per-song tone choice.</summary>
public sealed class RsToneConversionHelpersTests
{
    private const string CleanJson =
        """{"Key":"clean","Name":"clean","GearList":{"Amp":{"Type":"Amps","Key":"Amp_TwinReverb","KnobValues":{}}}}""";

    private static DcRigPreset Rig(params (string Module, float? GainDb)[] modules) =>
        new(modules.Select(m => Module(m.Module, m.GainDb)).ToList());

    private static DcRigModule Module(string type, float? gainDb)
    {
        Dictionary<string, float> values = [];
        if (gainDb is { } g) values["gainDb"] = g;
        return new DcRigModule(type, values);
    }

    // ---- RsToneArrangementTones

    [Fact]
    public void TheScheduleStartsOnTheFirstNamedBaseToneAndSwitchesOnTheBeatMap()
    {
        var arr = new Arrangement { StartingTone = " ", ToneBase = "clean", ToneA = "other" };
        arr.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(2), ToneName = "heavy" });
        var beats = Enumerable.Range(0, 4).Select(i => new BeatMarker { Time = i * 500 }).ToList();

        var schedule = RsToneArrangementTones.BuildSchedule(arr, beats);

        Assert.Equal("clean", schedule.BaseToneKey);
        Assert.False(schedule.IsEmpty);
        var scanner = new RsToneScanner(schedule);
        scanner.TryAdvance(1100, out var key);
        Assert.Equal("heavy", key);
    }

    [Fact]
    public void ReferencedKeysAreDistinctIgnoringCaseAndDiagnosticsAreCapped()
    {
        var arr = new Arrangement { ToneBase = "Clean", ToneA = "clean", ToneB = "lead" };
        arr.ToneChanges.Add(new ToneChange { ToneName = "LEAD" });
        Assert.Equal(["Clean", "lead"], RsToneArrangementTones.ReferencedToneKeys(arr));

        var many = Enumerable.Range(0, 30).ToDictionary(i => $"t{i}", _ => Rig(), StringComparer.OrdinalIgnoreCase);
        Assert.EndsWith(", … +6 more", RsToneArrangementTones.DescribeKeys(many));
        Assert.Equal("t0, t1", RsToneArrangementTones.DescribeKeys(many.Take(2).ToDictionary()));
    }

    // ---- RsToneDefinitionConverter

    [Fact]
    public void ConversionKeysByTrimmedKeyAndName()
    {
        var presets = new Dictionary<string, DcRigPreset>(StringComparer.OrdinalIgnoreCase);
        var reports = new Dictionary<string, ConversionReport>(StringComparer.OrdinalIgnoreCase);
        var volumes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        new RsToneDefinitionConverter(logger: null).ConvertInto(
            [new PsarcToneDefinition(" clean ", "Clean Tone", CleanJson)],
            presets, reports, volumes);

        Assert.Equal(2, presets.Count);
        Assert.Same(presets["clean"], presets["clean tone"]);
        Assert.True(reports.ContainsKey("CLEAN"));
        Assert.True(volumes.ContainsKey("Clean Tone"));
    }

    // ---- RsToneSongEditOverlay

    [Fact]
    public void ASavedEditReplacesTheToneUnderItsKeyAndEveryAliasOfIt()
    {
        var clean = Rig(("amp", null));
        var lead = Rig(("delay", null));
        var overlay = new RsToneSongEditOverlay(logger: null);
        overlay.SetBase(
            new(StringComparer.OrdinalIgnoreCase) { ["clean"] = clean, ["Clean Tone"] = clean, ["lead"] = lead },
            new(StringComparer.OrdinalIgnoreCase) { ["clean"] = new(), ["Clean Tone"] = new(), ["lead"] = new() },
            [new PsarcToneDefinition("clean", "Clean Tone", ""), new PsarcToneDefinition("lead", "lead", "")]);
        var edit = Rig(("reverb", null));

        var (presets, _) = overlay.Overlay("lib:song", new Dictionary<string, DcRigPreset> { ["clean"] = edit, ["gone"] = edit });

        Assert.Same(edit, presets["clean"]);
        Assert.Same(edit, presets["Clean Tone"]);
        Assert.Same(lead, presets["lead"]);
        Assert.Same(clean, overlay.BasePresets["clean"]); // the cache is never edited
        Assert.Equal("clean", overlay.ResolvePackageToneKey(" clean tone "));
        Assert.Null(overlay.ResolvePackageToneKey("gone"));

        var summary = overlay.WithSongEdits(
            new RsToneConversionSummary(true, true, 2, 0, 0, []) { ToneNames = ["Clean Tone", "lead"] }, "lib:song");
        Assert.Equal(["Clean Tone"], summary.EditedToneNames);
        Assert.True(summary.CanSaveToneEdits);
    }

    // ---- RsToneGlidePlan

    [Fact]
    public void AGlideStepsAtMostTheStepSizeAndEndsOnTheTargetItself()
    {
        var target = Rig(("amp", null), (DcRigTargetCatalog.Gain, -3f));

        var plan = RsToneGlidePlan.For(target, appliedGainDb: 0f, appliedAmpLevelDb: null, stepDb: 0.5f)!.Value;

        Assert.Equal(6, plan.Steps);
        Assert.Equal(-0.5f, plan.GainAt(1), 3);
        Assert.Equal(-3f, plan.GainAt(6));
        Assert.Equal(-0.5f, RsToneLevelling.TrailingGainDb(plan.PresetAt(target, 1))!.Value, 3);
        Assert.Same(target, plan.PresetAt(target, 6));
    }

    [Fact]
    public void NoGlideWithoutAGainOrForATinyMoveAndNeverMoreThan96Steps()
    {
        var target = Rig((DcRigTargetCatalog.Gain, 20f));

        Assert.Null(RsToneGlidePlan.For(Rig(("amp", null)), 0f, null, 0.5f));
        Assert.Null(RsToneGlidePlan.For(target, null, null, 0.5f));
        Assert.Null(RsToneGlidePlan.For(target, 19.99f, null, 0.5f));
        Assert.Equal(96, RsToneGlidePlan.For(target, -40f, null, 0.5f)!.Value.Steps);
    }

    // ---- RsToneSongPreference

    [Fact]
    public void OnlyAKnownPerSongModeOverridesTheGlobalToggle()
    {
        var config = new FakeConfigurationService();
        config.AppConfig.SongTonePreferences["lib:a"] = new SongTonePreference { Mode = SongTonePreference.InGameMode };
        config.AppConfig.SongTonePreferences["lib:b"] = new SongTonePreference { Mode = "something-else" };
        var pref = new RsToneSongPreference(config, tonePresets: null, logger: null);

        Assert.Equal(SongTonePreference.InGameMode, pref.Resolve("lib:a")?.Mode);
        Assert.Null(pref.Resolve("lib:b"));
        Assert.Null(pref.Resolve(" "));
        pref.ApplyMyTone("any"); // no preset service: keeps the rig, never throws
    }
}
