using DotCharter.Analysis.Lyrics;
using DotCharter.Core.Domain.Vocals;

namespace DotCharter.Tests.Analysis.Lyrics;

/// <summary>
///     A lyric sheet that does not match the singing (#1455): wordless singing the sheet leaves
///     out, a sheet line not sung where the sheet puts it, a backing line written after the line it
///     is sung inside. A forced path keeps the sheet's order, so without the line skip the chorus
///     slides into the wordless part; with it the line is left out of the path, its neighbours
///     stay on their singing and the line is flagged.
/// </summary>
public sealed class LyricMisplacedLineTests
{
    private const double SecondsPerFrame = 0.02;
    private const string Letters = "abcdefghijklmnopqrstuvwxyz";
    private const string Sheet = "hello world\nshine on me\ncarry me home\nxylophone quartz\nshine on me\ncarry me home\ngoodbye now";
    private static readonly LyricVocabulary Vocabulary = LyricVocabulary.FromTokens(["<blank>", .. Letters.Select(c => c.ToString())]);

    /// <summary>Where each sung line starts, in frames; the "xylophone quartz" line is not among them.</summary>
    private static readonly (string Text, int Frame, double Probability)[] Sung =
    [
        ("helloworld", 20, 0.9), ("shineonme", 450, 0.3), ("carrymehome", 550, 0.3),
        ("shineonme", 650, 0.3), ("carrymehome", 750, 0.3), ("goodbyenow", 900, 0.9),
    ];

    [Fact]
    public void WordlessSingingTheSheetLeavesOutDoesNotPullTheChorusIntoIt()
    {
        var result = Align(Sheet, Emissions(Sung));

        Assert.DoesNotContain(result.Syllables, s => s.StartSeconds is > 1.9 and < 8.0);
        Assert.Equal(9.0, result.Syllables[2].StartSeconds, 0.05);
    }

    [Fact]
    public void ASheetLineSungNowhereIsFlaggedAndDoesNotDragItsNeighbours()
    {
        var sheet = LyricSheetParser.Parse(Sheet);
        var result = Align(Sheet, Emissions(Sung));

        var line = Enumerable.Range(0, sheet.Syllables.Count).Where(i => sheet.Syllables[i].LineIndex == 3).ToList();
        Assert.All(line, i => Assert.True(result.Syllables[i].ReviewReasons.HasFlag(LyricReviewReason.Unplaced)));
        Assert.Equal(11.0, result.Syllables[line[0] - 3].StartSeconds, 0.05);
        Assert.InRange(result.Syllables[line[0]].StartSeconds, result.Syllables[line[0] - 1].StartSeconds, 13.0);
    }

    [Fact]
    public void ABackingLineWrittenAfterTheLineItIsSungInsideKeepsItsNeighboursOnTheirSinging()
    {
        // The backing words are sung, barely heard, between the letters of the repeat after them.
        var result = Align(Sheet, Emissions([.. Sung, ("xylophonequartz", 651, 0.04)]));

        // The first chorus stays on its singing. The backing line keeps the sheet's order, so it
        // goes where it is first sung and the repeat it is sung inside starts a little late; the
        // line after that is back on its singing.
        Assert.Equal(9.0, result.Syllables[2].StartSeconds, 0.05);
        Assert.Equal(11.0, result.Syllables[5].StartSeconds, 0.05);
        Assert.InRange(result.Syllables[8].StartSeconds, 12.9, 13.1);
        Assert.InRange(result.Syllables[10].StartSeconds, 13.0, 13.5);
        Assert.Equal(15.0, result.Syllables[13].StartSeconds, 0.05);
    }

    [Fact]
    public void AfterTheMismatchEveryOtherLineLocksBackOntoItsSinging()
    {
        var sheet = LyricSheetParser.Parse(Sheet);
        var result = Align(Sheet, Emissions(Sung));

        int[] lineStarts = [20, 450, 550, -1, 650, 750, 900];
        for (var i = 0; i < sheet.Syllables.Count; i++)
        {
            var line = sheet.Syllables[i].LineIndex;
            if (lineStarts[line] < 0 || (i > 0 && sheet.Syllables[i - 1].LineIndex == line)) continue;
            Assert.Equal(lineStarts[line] * SecondsPerFrame, result.Syllables[i].StartSeconds, 0.05);
        }
    }

    [Fact]
    public void WithOneHeadNoLineIsLeftOut()
    {
        var emissions = Emissions(Sung) with { Pooled = null };

        var result = Align(Sheet, emissions);

        Assert.DoesNotContain(result.Syllables, s => s.ReviewReasons.HasFlag(LyricReviewReason.Unplaced) && s.StartSeconds is > 11.0 and < 13.0);
    }

    [Fact]
    public void TheTrellisLeavesOutALineOnlyWhenTheJumpIsCheaper()
    {
        // star a b star c d star; only "c d" is heard.
        var emissions = Emissions([("cd", 10, 0.9)]);
        int[] tokens = [Vocabulary.StarId, Id('a'), Id('b'), Vocabulary.StarId, Id('c'), Id('d'), Vocabulary.StarId];
        CtcLineSkip[] skip = [new(0, 3, -1.0)];

        var jumped = CtcForcedAligner.Align(emissions.LogProbs, 40, emissions.Width, tokens, Vocabulary.BlankId, Vocabulary.StarId, 0.0,
            TestContext.Current.CancellationToken, skip);
        var dear = CtcForcedAligner.Align(emissions.LogProbs, 40, emissions.Width, tokens, Vocabulary.BlankId, Vocabulary.StarId, 0.0,
            TestContext.Current.CancellationToken, [new(0, 3, -100.0)]);

        Assert.True(jumped.Tokens[1].IsSkipped && jumped.Tokens[2].IsSkipped);
        Assert.Equal(10, jumped.Tokens[4].StartFrame);
        Assert.False(dear.Tokens[1].IsSkipped);
    }

    private static int Id(char c)
    {
        Vocabulary.TryGetId(c, out var id);
        return id;
    }

    private static LyricAlignmentResult Align(string text, CtcEmissions emissions)
    {
        var result = LyricAligner.Align(LyricSheetParser.Parse(text), Vocabulary, emissions, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.Failure);
        return result;
    }

    /// <summary>
    ///     1,100 frames of near-certain blank; each sung letter on its own frame two frames apart;
    ///     wordless singing over frames 100-400 that holds every letter a little. The pooled head
    ///     hears the same.
    /// </summary>
    private static CtcEmissions Emissions((string Text, int Frame, double Probability)[] sung)
    {
        const int frames = 1100;
        var width = Vocabulary.SymbolCount;
        var probabilities = new double[frames * width];
        for (var f = 0; f < frames; f++) Fill(probabilities, f, width, 0, f is >= 100 and < 400 ? 0.45 : 0.98);
        foreach (var (text, start, probability) in sung)
        {
            for (var i = 0; i < text.Length; i++)
            {
                Vocabulary.TryGetId(text[i], out var id);
                Fill(probabilities, start + 2 * i, width, id, probability);
            }
        }

        float[] LogProbs() => [.. probabilities.Select(p => (float)Math.Log(p))];
        return new CtcEmissions(LogProbs(), frames, width, SecondsPerFrame) { Pooled = new CtcEmissions(LogProbs(), frames, width, SecondsPerFrame) };
    }

    private static void Fill(double[] probabilities, int frame, int width, int id, double probability)
    {
        for (var k = 0; k < width; k++) probabilities[frame * width + k] = (1 - probability) / (width - 1);
        probabilities[frame * width + id] = probability;
    }
}
