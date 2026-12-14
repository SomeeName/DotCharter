using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>A vocal track a step names: its index in the project AND its name, as <c>get_lyrics</c> lists them.</summary>
public sealed record VocalTrackTarget(int Index, string Name)
{
    /// <summary>The vocal track of <paramref name="project" /> this names, or null when index and name do not meet.</summary>
    public VocalTrack? Resolve(ChartProject project) =>
        Index >= 0 && Index < project.VocalTracks.Count && string.Equals(project.VocalTracks[Index].Name, Name, StringComparison.Ordinal)
            ? project.VocalTracks[Index]
            : null;
}

/// <summary>
///     One syllable of a <see cref="SetVocalPhrasesStep" />: start, end, text (a trailing <c>-</c> joins it to the next
///     syllable as a word part) and an optional MIDI pitch (none = spoken).
/// </summary>
public sealed record LyricSyllable(FractionalPosition At, FractionalPosition End, string Text, int? Note = null);

/// <summary>Insert vocal at playhead at <see cref="At" />: a syllable in the line around it, or a line of its own.</summary>
[ChartOperation("Add a syllable from at to end (left out: 250 ms long, as Insert vocal at playhead) with its text (left out: the placeholder +), in the line around it or a new one.",
    Codes.UnknownVocalTrack, Codes.Malformed, Codes.Overlap)]
public sealed record AddLyricStep(VocalTrackTarget Track, FractionalPosition At, FractionalPosition? End, string? Text) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-lyric";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>A lyric pill dragged to <see cref="MoveTo" />: it keeps its length and loses its auto-sync review marks.</summary>
[ChartOperation("Move the syllable that starts at at to moveTo, keeping its length, as dragging it does; it may not pass or run into another syllable.",
    Codes.UnknownVocalTrack, Codes.UnknownLyric, Codes.Overlap)]
public sealed record MoveLyricStep(VocalTrackTarget Track, FractionalPosition At, FractionalPosition MoveTo) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "move-lyric";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>A syllable's end set, as stretching it with the wheel does.</summary>
[ChartOperation("Set the end of the syllable that starts at at, as stretching it does; it must end after it starts and not run into the next syllable.",
    Codes.UnknownVocalTrack, Codes.UnknownLyric, Codes.Malformed, Codes.Overlap)]
public sealed record ResizeLyricStep(VocalTrackTarget Track, FractionalPosition At, FractionalPosition End) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "resize-lyric";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The Lyrics inspector's text box committed on one syllable (<see cref="Lyrics.LyricEdits.Rename" />).</summary>
[ChartOperation("Change the text of the syllable that starts at at, as the Lyrics inspector's text box does; a trailing - makes it a word part joined to the next syllable.",
    Codes.UnknownVocalTrack, Codes.UnknownLyric, Codes.Malformed)]
public sealed record SetLyricTextStep(VocalTrackTarget Track, FractionalPosition At, string Text) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-lyric-text";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The Lyrics inspector's "Mark reviewed" on one auto-synced syllable.</summary>
[ChartOperation("Accept the auto-synced syllable that starts at at as it stands, clearing its review marks, as the Lyrics inspector's Mark reviewed does.",
    Codes.UnknownVocalTrack, Codes.UnknownLyric)]
public sealed record MarkLyricReviewedStep(VocalTrackTarget Track, FractionalPosition At) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "mark-lyric-reviewed";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The Lyrics inspector's "Line ends here" on one syllable (<see cref="Lyrics.LyricEdits.PhraseEnd" />).</summary>
[ChartOperation("Set whether a line ends at the syllable that starts at at, as the Lyrics inspector's line-end box does: on splits the line after it, off joins the next line on.",
    Codes.UnknownVocalTrack, Codes.UnknownLyric)]
public sealed record SetLyricPhraseEndStep(VocalTrackTarget Track, FractionalPosition At, bool On) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-lyric-phrase-end";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The Lyrics inspector's "Word part" box on one syllable (<see cref="State.LyricWordPartEdit" />).</summary>
[ChartOperation("Set whether the syllable that starts at at is a word part joined to the next one, as the Lyrics inspector's word-part box does; on a line's last syllable it joins the next line.",
    Codes.UnknownVocalTrack, Codes.UnknownLyric)]
public sealed record SetLyricWordPartStep(VocalTrackTarget Track, FractionalPosition At, bool On) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-lyric-word-part";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The Lyrics inspector's "Close gaps" on one vocal track; <see cref="Config" /> holds the app's spacing settings.</summary>
[ChartOperation("Close the gaps inside every line of a vocal track: each syllable ends where the spacing rule lets it reach the next, as the Lyrics inspector's Close gaps does.",
    Codes.UnknownVocalTrack)]
public sealed record CloseLyricGapsStep(VocalTrackTarget Track, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "close-lyric-gaps";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Vocals > New vocal track: an empty track with a name and colour, at the end of the list.</summary>
[ChartOperation("Add an empty vocal track at the end of the list with a name (left out: Vocals and its number) and a colour #RRGGBB (left out: white), as Vocals > New vocal track does.",
    Codes.Malformed)]
public sealed record AddVocalTrackStep(string? TrackName, string? Color) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-vocal-track";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Vocals > Delete vocal track, on the track the step names.</summary>
[ChartOperation("Delete a vocal track with its lyrics, as Vocals > Delete vocal track does.", Codes.UnknownVocalTrack)]
public sealed record RemoveVocalTrackStep(VocalTrackTarget Track) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-vocal-track";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The Vocal track settings dialog's Save: a new name and / or colour.</summary>
[ChartOperation("Rename a vocal track and / or set its colour (#RRGGBB or #AARRGGBB), as the Vocal track settings dialog does.",
    Codes.UnknownVocalTrack, Codes.Malformed)]
public sealed record SetVocalTrackStyleStep(VocalTrackTarget Track, string? TrackName, string? Color) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-vocal-track-style";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>A lyrics import into one vocal track: its lines replaced by <see cref="Lines" />, one <c>SetVocalPhrasesAction</c>.</summary>
[ChartOperation("Replace every line of a vocal track, as a lyrics import does: each line is its syllables in time order (at, end, text, optional pitch 0 to 127); a line ends after its last syllable.",
    Codes.UnknownVocalTrack, Codes.Malformed, Codes.Overlap)]
public sealed record SetVocalPhrasesStep(VocalTrackTarget Track, IReadOnlyList<IReadOnlyList<LyricSyllable>> Lines) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-vocal-phrases";

    /// <inheritdoc />
    public override string Op => Name;
}
