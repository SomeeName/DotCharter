using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     A small 4/4 guitar chart (beats every 500 ms): intro notes on beats 0-7, C5 power chords on
///     8 10 12 under one hand shape, G5 on 14; the verse has C5 on 16 18, notes on 20-23, Em on 24,
///     C5 on 26. Anchors on 0 (fret 5), 8 (3), 16 (3), 24 (1). Phrases "intro" on 0 and "verse" on 16.
/// </summary>
internal sealed class ChartProposalFixture
{
    public const int PowerC = 0;
    public const int PowerG = 1;
    public const int OpenEm = 2;
    public const string Client = "Test client";

    public ChartProposalFixture(Func<DotCharter.Services.Editing.Quality.QualityFinding, string>? findingText = null)
    {
        for (var beat = 0; beat <= 32; beat++)
            Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });

        Arrangement.ChordTemplates.Add(Template(PowerC, "C5", new() { [1] = 3, [2] = 5, [3] = 5 }, new() { [1] = 1, [2] = 3, [3] = 4 }));
        Arrangement.ChordTemplates.Add(Template(PowerG, "G5", new() { [0] = 3, [1] = 5, [2] = 5 }, new() { [0] = 1, [1] = 3, [2] = 4 }));
        Arrangement.ChordTemplates.Add(Template(OpenEm, "Emin",
            new() { [0] = 0, [1] = 2, [2] = 2, [3] = 0, [4] = 0, [5] = 0 }, new() { [1] = 2, [2] = 3 }));
        Arrangement.EventPoints.Add(new EventPoint { Position = At(0), Phrase = "intro" });
        Arrangement.EventPoints.Add(new EventPoint { Position = At(16), Phrase = "verse" });

        for (var beat = 0; beat < 8; beat++)
            Level.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = 2, Fret = beat % 2 == 0 ? 5 : 7 });
        foreach (var beat in new[] { 8, 10, 12 }) Level.Chords.Add(ChordOn(beat, PowerC));
        Level.Chords.Add(ChordOn(14, PowerG));
        foreach (var beat in new[] { 16, 18 }) Level.Chords.Add(ChordOn(beat, PowerC));
        for (var beat = 20; beat < 24; beat++)
            Level.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = 3, Fret = 5 + beat - 20 });
        Level.Chords.Add(ChordOn(24, OpenEm));
        Level.Chords.Add(ChordOn(26, PowerC));

        Level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        Level.Anchors.Add(new FretAnchor(At(8), 3, 4));
        Level.Anchors.Add(new FretAnchor(At(16), 3, 4));
        Level.Anchors.Add(new FretAnchor(At(24), 1, 4));
        Level.HandShapes.Add(new HandShape { Position = At(8), EndPosition = At(13), TemplateId = PowerC });

        Arrangement.Levels.Add(Level);
        Project.Arrangements.Add(Arrangement);
        Host = new ChartProposalHost(Fingering, new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())),
            new FretAnchorGenerationService(), null, findingText);
    }

    public ChartProject Project { get; } = new();
    public Arrangement Arrangement { get; } = new() { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
    public ChartLevel Level { get; } = new();
    public FingeringGenerationService Fingering { get; } = new();
    public ChartProposalHost Host { get; }
    public HistoryService History { get; } = new(new FakeAppLogger());

    public static FractionalPosition At(int beat) => new(beat);

    public ChordTemplate TemplateById(int id) => Arrangement.ChordTemplates.First(t => t.Id == id);

    public Chord ChordAt(int beat) => Level.Chords.First(c => c.Position == At(beat));

    public ChartProposalRequest Request(ChartProposalKind kind) =>
        new(Client, kind, 0, Arrangement.Name, Arrangement.GetRevision());

    /// <summary>A chord as the chart has it, with fingers or a name.</summary>
    public ProposalChord Chord(int beat, IReadOnlyList<int>? fingers = null, string? name = null) =>
        new(At(beat), ChartSoundFacts.FretArray(TemplateById(ChordAt(beat).TemplateId), 6), fingers, name);

    /// <summary>An anchor request over <c>[from, to)</c> that echoes every note and chord there.</summary>
    public ChartProposalRequest Anchors(int from, int to, params ProposalAnchor[] anchors) =>
        Request(ChartProposalKind.Anchors) with
        {
            Start = At(from),
            End = At(to),
            Anchors = anchors,
            Notes = [.. Level.Notes.Where(n => n.Position >= At(from) && n.Position < At(to))
                .Select(n => new ProposalNote(n.Position, n.StringIndex, n.Fret))],
            Chords = [.. Level.Chords.Where(c => c.Position >= At(from) && c.Position < At(to))
                .Select(c => Chord(c.Position.BeatId))]
        };

    /// <summary>Everything an undo must bring back, by value.</summary>
    public string Snapshot() => string.Join("|",
        string.Join(";", Level.Chords.Select(c => $"{c.Position.BeatId}:{c.TemplateId}")),
        string.Join(";", Level.HandShapes.Select(h => $"{h.Position.BeatId}:{h.TemplateId}")),
        string.Join(";", Level.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position.BeatId}:{a.Fret}:{a.Width}")),
        string.Join(";", Arrangement.ChordTemplates.Select(t =>
            $"{t.Id}:{t.Name}:{ChartSoundFacts.Signature(t)}:{string.Join(",", t.Fingers.OrderBy(kv => kv.Key))}")),
        string.Join(";", Arrangement.EventPoints.OrderBy(e => e.Position)
            .Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}")));

    private static ChordTemplate Template(int id, string name, Dictionary<int, int> frets, Dictionary<int, int> fingers)
        => new() { Id = id, Name = name, Frets = frets, Fingers = fingers };

    private Chord ChordOn(int beat, int templateId)
    {
        var chord = new Chord { Position = At(beat), TemplateId = templateId };
        foreach (var (s, f) in TemplateById(templateId).Frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
        return chord;
    }
}
