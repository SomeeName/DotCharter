using DotCharter.Analysis.Lyrics;
using DotCharter.Core.Domain.Vocals;

namespace DotCharter.Tests.Analysis.Lyrics;

/// <summary>
///     A line the sheet holds but the audio does not sing where the sheet says (a backing
///     line written out of order, a wordless part left out) cannot be placed, only guessed. The
///     run of barely heard syllables it leaves must be flagged as a stretch, apart from the single
///     doubtful syllables every song has.
/// </summary>
public sealed class LyricUnplacedStretchTests
{
    private const double SecondsPerFrame = 0.02;
    private const string Letters = "abcdefghijklmnopqrstuvwxyz";
    private static readonly LyricVocabulary Vocabulary = LyricVocabulary.FromTokens(["<blank>", .. Letters.Select(c => c.ToString())]);

    [Fact]
    public void ALineTheAudioNeverSingsIsFlaggedAsAnUnplacedStretch()
    {
        var sheet = LyricSheetParser.Parse("hello there\nmum ble some words\nfinal chorus");
        var heard = Head(400, ("hellothere", 20), ("finalchorus", 300));

        var result = LyricAligner.Align(sheet, Vocabulary, heard, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Failure);
        Assert.Equal(
            [false, false, true, true, true, true, false, false],
            result.Syllables.Select(s => s.ReviewReasons.HasFlag(LyricReviewReason.Unplaced)));
    }

    [Theory]
    [InlineData(4, 0.01, true)]
    [InlineData(3, 0.01, false)]
    [InlineData(4, 0.03, false)]
    public void OnlyARunOfBarelyHeardSyllablesIsAStretch(int run, double confidence, bool flagged)
    {
        var placed = Enumerable.Range(0, 8)
            .Select(i => new AlignedSyllable(i, i, i + 0.5, i >= 2 && i < 2 + run ? confidence : 0.5, false))
            .ToList();

        var marked = LyricUnplacedStretch.Mark(placed);

        Assert.Equal(
            Enumerable.Range(0, 8).Select(i => flagged && i >= 2 && i < 2 + run),
            marked.Select(s => s.ReviewReasons.HasFlag(LyricReviewReason.Unplaced)));
    }

    /// <summary>Blank at 0.9, each sung letter on its own frame two frames apart at 0.9.</summary>
    private static CtcEmissions Head(int frames, params (string Text, int Frame)[] sung)
    {
        var width = Vocabulary.SymbolCount;
        var probabilities = new double[frames * width];
        for (var f = 0; f < frames; f++) Fill(probabilities, f, width, 0, 0.9);
        foreach (var (text, start) in sung)
        {
            for (var i = 0; i < text.Length; i++)
            {
                Vocabulary.TryGetId(text[i], out var id);
                Fill(probabilities, start + 2 * i, width, id, 0.9);
            }
        }

        return new CtcEmissions([.. probabilities.Select(p => (float)Math.Log(p))], frames, width, SecondsPerFrame);
    }

    private static void Fill(double[] probabilities, int frame, int width, int id, double probability)
    {
        for (var k = 0; k < width; k++) probabilities[frame * width + k] = (1 - probability) / (width - 1);
        probabilities[frame * width + id] = probability;
    }
}
