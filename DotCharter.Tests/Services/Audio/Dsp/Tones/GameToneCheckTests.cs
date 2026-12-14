using DotCharter.Services.Audio.Dsp.Tones;
using DotCharter.Tests.Ai.Generate;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Audio.Tonelab;
using static DotCharter.Tests.Services.Audio.Dsp.Tones.GameToneClips;

namespace DotCharter.Tests.Services.Audio.Dsp.Tones;

/// <summary>
///     <see cref="GameToneCheck" /> over a fake game and a fake offline rig: the take is measured, a game that cannot play
///     is a refusal with nothing sent, and the rig comparison renders the tone whole and with each pedal left out, so a
///     pedal DotCharter's rig plays and the game does not is named.
/// </summary>
public sealed class GameToneCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_games_take_is_measured_after_connecting()
    {
        var game = new FakeGameToneRenderer { Play = x => Drive(x) };
        var tone = GenerateFakes.MakeTone(GenerateFakes.AmpA, 10);

        var take = await new GameToneCheck(game).RecordAsync(tone, Source(), Ct);

        Assert.Null(take.Refusal);
        Assert.Equal(1, game.Connects);
        Assert.Same(tone, Assert.Single(game.Rendered));
        Assert.Equal(Source().Mono.Length + Rate / 4, take.Samples!.Length);
        Assert.True(take.Measures!.Drive > 0.3, $"drive {take.Measures.Drive}");
        Assert.Equal(5, take.Measures.Bands.Count);
    }

    [Fact]
    public async Task A_failed_tone_load_rides_out_the_games_restart_and_plays_the_clip_again()
    {
        var game = new FakeGameToneRenderer { Play = x => Drive(x) };
        game.RenderRefusals.Enqueue(GameRenderRefusals.ToneNotLoaded);
        var tone = GenerateFakes.MakeTone(GenerateFakes.AmpA, 10);

        var take = await new GameToneCheck(game).RecordAsync(tone, Source(), Ct);

        Assert.Null(take.Refusal);
        Assert.Equal(1, game.Waits);
        Assert.Equal(2, game.Rendered.Count);
        Assert.NotNull(take.Measures);
    }

    [Fact]
    public async Task A_tone_the_game_never_confirms_is_refused_after_one_more_try()
    {
        var game = new FakeGameToneRenderer();
        game.RenderRefusals.Enqueue(GameRenderRefusals.ToneNotLoaded);
        game.RenderRefusals.Enqueue(GameRenderRefusals.ToneNotLoaded);

        var take = await new GameToneCheck(game).RecordAsync(GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), Source(), Ct);

        Assert.Equal(GameRenderRefusals.ToneNotLoaded, take.Refusal);
        Assert.Null(take.Measures);
        Assert.Equal(2, game.Rendered.Count);
    }

    [Fact]
    public async Task A_game_that_is_restarting_when_the_call_comes_is_waited_for()
    {
        var game = new FakeGameToneRenderer { Refusal = GameRenderRefusals.NotReady };

        var take = await new GameToneCheck(game).RecordAsync(GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), Source(), Ct);

        Assert.Null(take.Refusal);
        Assert.Equal(1, game.Waits);
        Assert.Single(game.Rendered);
    }

    [Fact]
    public async Task A_game_that_is_not_running_is_a_refusal_and_nothing_is_sent()
    {
        var game = new FakeGameToneRenderer { Refusal = GameRenderRefusals.NotReady, RefusalAfterWait = GameRenderRefusals.NotReady };

        var take = await new GameToneCheck(game).RecordAsync(GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), Source(), Ct);

        Assert.Equal(GameRenderRefusals.NotReady, take.Refusal);
        Assert.Null(take.Samples);
        Assert.Empty(game.Rendered);
    }

    [Fact]
    public async Task A_take_that_plays_the_quiet_path_first_is_measured_only_after_the_switch()
    {
        // As the real game did when the clip went in while the tone was still loading: 2.5 s of the quiet path, then the tone.
        var switchAt = Rate * 5 / 2;
        var game = new FakeGameToneRenderer { Play = x => [.. QuietPath(x[..switchAt]), .. Drive(x[switchAt..])] };
        var source = Source(4);

        var take = await new GameToneCheck(game).RecordAsync(GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), source, Ct);

        Assert.Null(take.Refusal);
        Assert.Equal(switchAt + (int)(GameToneSwitch.WindowSeconds * Rate), take.MeasuredFrom);
        // Measured over the whole take, the quiet stretch would pull the level down.
        var whole = ToneSoundMeasures.Measure(take.Samples, take.Samples, Rate, source.Mono);
        Assert.True(take.Measures!.RmsDb > whole.RmsDb + 1, $"measured {take.Measures.RmsDb} dB, whole take {whole.RmsDb} dB");
        Assert.True(take.Measures.Drive > 0.3, $"drive {take.Measures.Drive}");
    }

    [Fact]
    public async Task A_take_that_never_leaves_the_quiet_path_is_refused()
    {
        var game = new FakeGameToneRenderer { Play = QuietPath };

        var take = await new GameToneCheck(game).RecordAsync(GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), Source(4), Ct);

        Assert.Equal(GameRenderRefusals.ToneNotHeard, take.Refusal);
        Assert.Null(take.Measures);
        Assert.Contains("quiet path", take.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tone_that_switches_in_with_less_than_a_second_left_is_refused()
    {
        var switchAt = Rate * 7 / 2;
        var game = new FakeGameToneRenderer { Play = x => [.. QuietPath(x[..switchAt]), .. Drive(x[switchAt..])] };

        var take = await new GameToneCheck(game).RecordAsync(GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), Source(4), Ct);

        Assert.Equal(GameRenderRefusals.ToneHeardTooLate, take.Refusal);
        Assert.Null(take.Measures);
    }

    [Fact]
    public async Task A_pedal_DotCharter_plays_and_the_game_does_not_is_named()
    {
        var tone = WithPedal(GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), out var pedalKey);
        var full = new RsToneConverter().ConvertFilled(tone, out _).Modules.Count;
        // DotCharter's rig drives only with every module in; the game plays the clip clean.
        var host = new FuncRigHost((rig, x) => rig.Modules.Count == full ? Drive(x) : x);
        var take = await new GameToneCheck(new FakeGameToneRenderer()).RecordAsync(tone, Source(), Ct);

        var report = GameToneCheck.CompareWithRig(new ToneClipRenderer(host), tone, Source(), take);

        Assert.Equal($"PrePedal 1: {pedalKey}", report.Suspect);
        Assert.Equal(2, host.Rigs.Count);
        Assert.True(report.Drive > 0.2, $"drive {report.Drive}");
    }

    [Fact]
    public void Each_pedal_and_rack_is_left_out_once_and_the_amp_and_cabinet_never()
    {
        var tone = WithPedal(GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), out _);

        var pieces = GameToneCheck.PiecesLeftOut(tone).ToList();

        var (piece, without) = Assert.Single(pieces);
        Assert.StartsWith("PrePedal 1:", piece, StringComparison.Ordinal);
        Assert.Empty(without.PrePedals);
        Assert.Equal(tone.Amp, without.Amp);
    }

    private static ToneClipSource Source(double seconds = 2) => new(ToneClipSourceKind.Stock, Plucks(seconds), Rate, "test plucks");

    // The game's quiet path before a tone switches in: the clip turned down, a little darker, nothing else.
    private static float[] QuietPath(float[] x) => Scale(LowPass(x, 6000), (float)Math.Pow(10, GameToneSwitch.QuietPathGainDb / 20));

    // The first pedal that adds a module to DotCharter's rig, so the fake rig can tell the tone with it from the tone without.
    private static RsTone WithPedal(RsTone tone, out string key)
    {
        var converter = new RsToneConverter();
        var bare = converter.ConvertFilled(tone, out _).Modules.Count;
        foreach (var pedal in RsToneAuthoring.GearOptions(RsGearCatalog.Shared, RsGearType.Pedal))
        {
            var with = tone with
            {
                PrePedals = [new RsPedal(RsGearRole.PrePedal, 1, pedal.Key, RsGearType.Pedal, pedal.Category, new Dictionary<string, float>(StringComparer.Ordinal))]
            };
            if (converter.ConvertFilled(with, out _).Modules.Count <= bare) continue;
            key = pedal.Key;
            return with;
        }

        throw new InvalidOperationException("no pedal adds a module to the rig");
    }
}
