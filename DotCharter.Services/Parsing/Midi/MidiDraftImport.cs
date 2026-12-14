using DotCharter.Services.Editing;

namespace DotCharter.Services.Parsing.Midi;

/// <summary>
///     The MIDI import's edit of a project and nothing else: the draft becomes a NEW arrangement beside the others (nothing
///     existing is touched) and, when asked and the beat map is not locked, the MIDI's own tempo map replaces the beat map.
///     The editor's import (<c>PowerToolMaintenance.ApplyMidiDraft</c>) runs it on a copy it records as one undo step; the
///     MCP step does the same.
/// </summary>
public static class MidiDraftImport
{
    /// <summary>
    ///     Adds <paramref name="draft" /> to <paramref name="project" /> as a new arrangement named after
    ///     <paramref name="baseName" /> (made unique), copying the instrument settings of <paramref name="template" />.
    ///     Returns the new arrangement and whether the beat map was replaced.
    /// </summary>
    public static (Arrangement Arrangement, bool GridReplaced) Apply(ChartProject project, MidiChartDraft draft, Arrangement? template,
        string baseName, bool replaceBeatGrid)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(draft);

        // Through the one factory: it carries the template's tuning offsets as well as its letters.
        var arrangement = DraftArrangementFactory.FromTemplate(template, UniqueName(project, baseName));
        var level = new ChartLevel();
        foreach (var note in draft.Notes) level.Notes.Add(note.Note.Clone());
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);

        // "Lock beat map" is a promise no verb may break: the draft still applies, the grid stays.
        var replaced = replaceBeatGrid && !project.IsBeatMapLocked && draft.SuggestedBeats.Count > 0;
        if (replaced)
        {
            project.Beats.Clear();
            foreach (var beat in draft.SuggestedBeats) project.Beats.Add(beat.Clone());
            if (project.Beats[0].Bpm > 0) project.Bpm = project.Beats[0].Bpm;
        }

        return (arrangement, replaced);
    }

    /// <summary>The open-string MIDI notes of <paramref name="arrangement" />, which the draft's frets are worked out against.</summary>
    public static IReadOnlyList<int> OpenStrings(Arrangement? arrangement)
    {
        if (arrangement == null) return MidiDraftOptions.StandardGuitarMidi;
        var open = new int[Math.Clamp(arrangement.StringCount, 4, StandardOpenStrings.MaxStringCount)];
        for (var i = 0; i < open.Length; i++) open[i] = SoundingPitch.OpenSoundingMidi(arrangement, i) ?? 0;
        return open;
    }

    private static string UniqueName(ChartProject project, string baseName)
    {
        var name = baseName;
        var i = 2;
        while (project.Arrangements.Any(a => a.Name == name)) name = $"{baseName} {i++}";
        return name;
    }
}
