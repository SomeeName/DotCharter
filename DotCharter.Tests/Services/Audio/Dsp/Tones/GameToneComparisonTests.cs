using DotCharter.Services.Audio.Dsp.Tones;
using static DotCharter.Tests.Services.Audio.Dsp.Tones.GameToneClips;

namespace DotCharter.Tests.Services.Audio.Dsp.Tones;

/// <summary>
///     The game-tone measures and the DotCharter-versus-game comparison (#1600, #1601) on clips made in code: a level
///     difference reads as level and not as EQ, a duller game reads as an EQ difference in the top bands, a driven clip
///     reads as drive, and when DotCharter's render differs from the game's by one gear piece the report names that piece.
/// </summary>
public sealed class GameToneComparisonTests
{
    private static readonly float[] Di = Plucks();

    [Fact]
    public void A_quieter_game_reads_as_a_level_difference_and_not_as_an_eq_one()
    {
        var rig = Measure(Di);
        var game = Measure(Scale(Di, 0.5f));

        var report = GameToneComparison.Compare(rig, game, []);

        Assert.Equal(6.02, report.LevelDb, 1);
        Assert.Equal(6.02, report.PeakDb, 1);
        Assert.All(report.Eq, b => Assert.InRange(b.Db, -0.1, 0.1));
        Assert.InRange(report.Drive, -0.02, 0.02);
        Assert.Equal(5, report.Eq.Count);
    }

    [Fact]
    public void A_duller_game_reads_as_more_top_end_in_DotCharter_and_a_lower_centroid_in_the_game()
    {
        var report = GameToneComparison.Compare(Measure(Di), Measure(LowPass(Di)), []);

        var eq = report.Eq.ToDictionary(b => b.Name, b => b.Db);
        Assert.True(eq["mid"] > 6, $"mid {eq["mid"]}");
        Assert.True(eq["highMid"] > 10, $"highMid {eq["highMid"]}");
        Assert.True(eq["low"] < 0, $"low {eq["low"]}");
        Assert.True(report.CentroidHz > 100, $"centroid {report.CentroidHz}");
    }

    [Fact]
    public void A_driven_clip_measures_more_drive_than_the_clean_one()
    {
        var clean = Measure(Di);
        var driven = Measure(Drive(Di));

        Assert.True(driven.Drive - clean.Drive > 0.2, $"clean {clean.Drive}, driven {driven.Drive}");
    }

    [Fact]
    public void When_DotCharter_has_one_piece_the_game_lacks_the_report_points_at_that_piece()
    {
        // DotCharter: low-pass then drive. The game: the low-pass only.
        var game = Measure(LowPass(Di));
        var rig = Measure(Drive(LowPass(Di)));
        ToneGearPieceFit[] without = [new("PrePedal 1: lowpass", Measure(Drive(Di))), new("PrePedal 2: drive", Measure(LowPass(Di)))];

        var report = GameToneComparison.Compare(rig, game, without);

        Assert.Equal("PrePedal 2: drive", report.Suspect);
        Assert.True(report.Drive > 0.2, $"drive {report.Drive}");
        var drive = report.Pieces.Single(p => p.Piece == "PrePedal 2: drive");
        Assert.True(drive.Explains > 0.9, $"explains {drive.Explains}");
        Assert.True(report.Pieces.Single(p => p.Piece == "PrePedal 1: lowpass").Explains < GameToneComparison.SuspectShare);
    }

    [Fact]
    public void The_same_sound_on_both_sides_names_no_piece()
    {
        var both = Measure(Drive(Di));

        var report = GameToneComparison.Compare(both, both, [new ToneGearPieceFit("PrePedal 1: drive", Measure(Di))]);

        Assert.Null(report.Suspect);
        Assert.Equal(0, report.Distance);
    }

    private static ToneSoundMeasures Measure(float[] mono) => ToneSoundMeasures.Measure(mono, mono, Rate, Di);
}
