using DotCharter.Analysis.Form;

namespace DotCharter.Services.Audio.SongForm;

/// <summary>A passage that plays again: 0-based measures <c>First</c> to <c>First + Length - 1</c> sound like the run from <c>SameAs</c>.</summary>
public sealed record SongFormRun(int First, int SameAs, int Length);

/// <summary>One stem read: its name, its loudness in dB per measure and how many onsets start in each measure.</summary>
public sealed record SongFormStem(string Name, double[] Db, int[] Onsets);

/// <summary>A suggested section start (0-based measure), its score from 0 to 1, the biggest stem loudness jump there and whether a long repeat starts or ends there.</summary>
public sealed record SongFormStart(int Measure, double Score, double LoudnessChangeDb, bool RepeatEdge);

/// <summary>
///     The song form of one chart: the stems read (name, dB and onset count per measure, in the project's order), the stems left out
///     and why, one pattern number per measure (0 = nothing played; equal numbers play the same in every arrangement),
///     the repeated passages and the suggested section starts.
/// </summary>
public sealed record SongFormReading(IReadOnlyList<SongFormStem> Stems, IReadOnlyList<StemSkipped> Skipped,
    int[] Patterns, IReadOnlyList<SongFormRun> Repeats, IReadOnlyList<SongFormStart> Starts)
{
    /// <summary>
    ///     Reads the form from <paramref name="content" /> (per arrangement, one number per measure for what it plays,
    ///     0 for nothing) and the loudness of the project's stems on disk over the measure spans (ms).
    /// </summary>
    public static SongFormReading Read(StemLoudnessReader reader, IReadOnlyList<int[]> content,
        IReadOnlyList<(double StartMs, double EndMs)> measures, IReadOnlyList<Stem> declared, string? projectPath, string? audioFile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var patterns = SongFormAnalyzer.Patterns(content, measures.Count);
        var (found, skipped) = StemLoudnessReader.Locate(declared, projectPath, audioFile);
        var read = new List<SongFormStem>();
        var left = new List<StemSkipped>(skipped);
        foreach (var stem in found)
        {
            try
            {
                var frames = reader.Read(stem.Path, cancellationToken);
                read.Add(new SongFormStem(stem.Name, [.. measures.Select(s => Math.Round(frames.Db(s.StartMs, s.EndMs), 1))],
                    [.. measures.Select(s => frames.Onsets(s.StartMs, s.EndMs))]));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
            {
                left.Add(new StemSkipped(stem.Name, "it could not be decoded: " + e.Message));
            }
        }

        var repeats = SongFormAnalyzer.Repeats(patterns);
        var starts = SongFormAnalyzer.Boundaries([.. read.Select(r => r.Db)], measures.Count, repeats);
        return new SongFormReading(read, left, patterns,
            [.. repeats.Select(r => new SongFormRun(r.First, r.SameAs, r.Length))],
            [.. starts.Select(b => new SongFormStart(b.Measure, b.Score, b.LoudnessChangeDb, b.RepeatEdge))]);
    }
}
