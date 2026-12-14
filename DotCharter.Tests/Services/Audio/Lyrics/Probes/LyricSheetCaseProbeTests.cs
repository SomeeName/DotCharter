using System.Globalization;
using System.Text;
using DotCharter.Services.Audio.Lyrics;

namespace DotCharter.Tests.Services.Audio.Lyrics.Probes;

/// <summary>
///     Runs lyric auto-sync on ONE local case — a lyric sheet and its vocal stem — and
///     writes every syllable's time, confidence and review flags, plus a per-line
///     summary, so a bad run can be measured instead of guessed at. Skips
///     unless <see cref="TextVariable" /> and <see cref="StemVariable" /> are set.
///     The report goes to <see cref="LyricProbeCorpus.ReportVariable" /> when that is set.
/// </summary>
public sealed class LyricSheetCaseProbeTests(ITestOutputHelper output)
{
    /// <summary>Path of a UTF-8 lyric sheet in the paste format.</summary>
    public const string TextVariable = "DOTCHARTER_LYRIC_CASE_TEXT";

    /// <summary>Path of the vocal stem the sheet is sung on.</summary>
    public const string StemVariable = "DOTCHARTER_LYRIC_CASE_STEM";

    /// <summary>Optional model choice: <c>auto</c> (default), <c>english</c>, <c>multilingual</c>; a <c>-solo</c> suffix runs one head.</summary>
    public const string ModeVariable = "DOTCHARTER_LYRIC_CASE_MODE";

    [Fact]
    public void MeasureCase()
    {
        var textPath = LyricProbeCorpus.Variable(TextVariable);
        var stemPath = LyricProbeCorpus.Variable(StemVariable);
        Assert.SkipWhen(textPath == null || stemPath == null, $"Set {TextVariable} and {StemVariable}.");

        float[]? cached = null;
        var models = LyricProbeCorpus.Variable(LyricProbeCorpus.ModelsVariable);
        var service = new LyricAutoSyncService(FakeLocalization.English(), new FakeAppLogger(),
            vocalStemLocator: _ => null,
            audioLoader: (path, warnings) => cached ??= LyricAudioSource.LoadMono16k(path, warnings),
            modelRoots: models == null ? null : [models]);
        Assert.SkipUnless(service.IsModelInstalled, "No lyric model installed.");

        var text = File.ReadAllText(textPath);
        var ct = TestContext.Current.CancellationToken;
        var report = new StringBuilder();
        var mode = LyricProbeCorpus.Variable(ModeVariable) ?? "auto";
        var options = new LyricSyncOptions
        {
            VocalStemPath = stemPath,
            ForceEnglishModel = mode.StartsWith("english", StringComparison.Ordinal) ? true
                : mode.StartsWith("multilingual", StringComparison.Ordinal) ? false : null,
            AllowEnsemble = !mode.EndsWith("-solo", StringComparison.Ordinal),
        };
        var result = service.Align(text, stemPath, options, null, ct);
        Assert.True(result.Ran, result.Error);
        report.AppendLine(Summary(result));
        report.AppendLine("line\tindex\ttext\tstart\tend\tconfidence\treview");
        foreach (var s in result.Syllables)
        {
            report.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{s.LineIndex}\t{s.Index}\t{s.Text}\t{s.StartSeconds:0.000}\t{s.EndSeconds:0.000}\t{s.Confidence:0.0000}\t{s.ReviewReasons}"));
        }

        var body = report.ToString();
        output.WriteLine(body);
        if (LyricProbeCorpus.Variable(LyricProbeCorpus.ReportVariable) is { } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, $"lyric-case-probe-{mode}.tsv"), body);
        }
    }

    private static string Summary(LyricSyncResult result)
    {
        var low = result.Syllables.Count(s => s.Confidence < 0.05);
        var veryLow = result.Syllables.Count(s => s.Confidence < 0.01);
        var flagged = result.Syllables.Count(s => s.ReviewReasons != 0);
        return string.Create(CultureInfo.InvariantCulture,
            $"# model {result.Model}, bias {result.OnsetBiasSeconds * 1000:0} ms, {result.Syllables.Count} syllables, low {result.LowConfidenceCount} (<0.05: {low}, <0.01: {veryLow}), flagged {flagged}, interpolated {result.InterpolatedCount}");
    }
}
