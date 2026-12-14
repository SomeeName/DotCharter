using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The show-light, audio-check, song-metadata and synth play-style steps of propose_steps; the song's length is the audio's.

/// <summary>The fields of <see cref="OperationStepOp.GenerateShowlights" /> and its planner.</summary>
internal sealed record GenerateShowlightsStepArg(bool? Overwrite = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GenerateShowlightsStep(c.Chart.AudioLengthMs, Overwrite ?? false);
}

/// <summary>The fields of <see cref="OperationStepOp.AddShowlight" /> and its planner.</summary>
internal sealed record AddShowlightStepArg(string? Light = null, string? At = null, double? Ms = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddShowlightStep(McpStepReads.Need(Light, "light"), McpStepReads.Ms(c.Grid, At, Ms));
}

/// <summary>The fields of <see cref="OperationStepOp.MoveShowlight" /> and its planner.</summary>
internal sealed record MoveShowlightStepArg(int? Showlight = null, string? At = null, double? Ms = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MoveShowlightStep(McpStepReads.Need(Showlight, "showlight"), McpStepReads.Ms(c.Grid, At, Ms));
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveShowlight" /> and its planner.</summary>
internal sealed record RemoveShowlightStepArg(int? Showlight = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveShowlightStep(McpStepReads.Need(Showlight, "showlight"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetAudioCheckSpots" /> and its planner.</summary>
internal sealed record SetAudioCheckSpotsStepArg(ArrangementRef? Arrangement = null, AudioCheckMark? Mark = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetAudioCheckSpotsStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Need(Mark, "mark"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetSongMetadata" /> and its planner.</summary>
internal sealed record SetSongMetadataStepArg(
    string? Title = null,
    string? Artist = null,
    string? Album = null,
    string? Year = null,
    string? PreviewStart = null,
    string? Charter = null,
    string? Genre = null,
    string? Version = null,
    string? JapaneseArtist = null,
    string? JapaneseTitle = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetSongMetadataStep(new SongMetadataChange(Title, Artist, Album, Year,
            PreviewStart, Charter, Genre, Version, JapaneseArtist, JapaneseTitle), c.Chart.AudioLengthMs);
}

/// <summary>The fields of <see cref="OperationStepOp.SetSynthPlayStyle" /> and its planner.</summary>
internal sealed record SetSynthPlayStyleStepArg(
    ArrangementRef? Arrangement = null,
    bool? HandShapesRing = null,
    bool? HoldSingleNoteGaps = null,
    int? SingleNoteGap = null,
    bool? HoldChordGaps = null,
    int? ChordGap = null,
    bool? Reset = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetSynthPlayStyleStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            new SynthPlayStyleChange(HandShapesRing, HoldSingleNoteGaps, SingleNoteGap, HoldChordGaps, ChordGap, Reset ?? false));
}
