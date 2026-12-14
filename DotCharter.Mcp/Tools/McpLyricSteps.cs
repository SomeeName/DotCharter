using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The lyric and vocal-track steps of propose_steps; positions are grid spellings as get_lyrics shows them.

/// <summary>The fields of <see cref="OperationStepOp.AddLyric" /> and its planner.</summary>
internal sealed record AddLyricStepArg(VocalTrackRef? Vocals = null, string? At = null, string? End = null, string? Text = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddLyricStep(McpStepReads.Vocals(Vocals), McpStepReads.GridAt(c.Grid, At, "at"), McpStepReads.Maybe(c.Grid, End), Text);
}

/// <summary>The fields of <see cref="OperationStepOp.MoveLyric" /> and its planner.</summary>
internal sealed record MoveLyricStepArg(VocalTrackRef? Vocals = null, string? At = null, string? MoveTo = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MoveLyricStep(McpStepReads.Vocals(Vocals), McpStepReads.GridAt(c.Grid, At, "at"), McpStepReads.GridAt(c.Grid, MoveTo, "moveTo"));
}

/// <summary>The fields of <see cref="OperationStepOp.ResizeLyric" /> and its planner.</summary>
internal sealed record ResizeLyricStepArg(VocalTrackRef? Vocals = null, string? At = null, string? End = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ResizeLyricStep(McpStepReads.Vocals(Vocals), McpStepReads.GridAt(c.Grid, At, "at"), McpStepReads.GridAt(c.Grid, End, "end"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetLyricText" /> and its planner.</summary>
internal sealed record SetLyricTextStepArg(VocalTrackRef? Vocals = null, string? At = null, string? Text = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetLyricTextStep(McpStepReads.Vocals(Vocals), McpStepReads.GridAt(c.Grid, At, "at"), McpStepReads.Need(Text, "text"));
}

/// <summary>The fields of <see cref="OperationStepOp.MarkLyricReviewed" /> and its planner.</summary>
internal sealed record MarkLyricReviewedStepArg(VocalTrackRef? Vocals = null, string? At = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MarkLyricReviewedStep(McpStepReads.Vocals(Vocals), McpStepReads.GridAt(c.Grid, At, "at"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetLyricPhraseEnd" /> and its planner.</summary>
internal sealed record SetLyricPhraseEndStepArg(VocalTrackRef? Vocals = null, string? At = null, bool? On = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetLyricPhraseEndStep(McpStepReads.Vocals(Vocals), McpStepReads.GridAt(c.Grid, At, "at"), McpStepReads.Need(On, "on"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetLyricWordPart" /> and its planner.</summary>
internal sealed record SetLyricWordPartStepArg(VocalTrackRef? Vocals = null, string? At = null, bool? On = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetLyricWordPartStep(McpStepReads.Vocals(Vocals), McpStepReads.GridAt(c.Grid, At, "at"), McpStepReads.Need(On, "on"));
}

/// <summary>The fields of <see cref="OperationStepOp.CloseLyricGaps" /> and its planner.</summary>
internal sealed record CloseLyricGapsStepArg(VocalTrackRef? Vocals = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new CloseLyricGapsStep(McpStepReads.Vocals(Vocals), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.AddVocalTrack" /> and its planner.</summary>
internal sealed record AddVocalTrackStepArg(string? Name = null, string? Color = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddVocalTrackStep(Name, Color);
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveVocalTrack" /> and its planner.</summary>
internal sealed record RemoveVocalTrackStepArg(VocalTrackRef? Vocals = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveVocalTrackStep(McpStepReads.Vocals(Vocals));
}

/// <summary>The fields of <see cref="OperationStepOp.SetVocalTrackStyle" /> and its planner.</summary>
internal sealed record SetVocalTrackStyleStepArg(VocalTrackRef? Vocals = null, string? Name = null, string? Color = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetVocalTrackStyleStep(McpStepReads.Vocals(Vocals), Name, Color);
}

/// <summary>The fields of <see cref="OperationStepOp.SetVocalPhrases" /> and its planner.</summary>
internal sealed record SetVocalPhrasesStepArg(VocalTrackRef? Vocals = null, LyricSyllableArg[][]? Lines = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetVocalPhrasesStep(McpStepReads.Vocals(Vocals),
            [.. McpStepReads.Need(Lines, "lines").Select(line => (IReadOnlyList<LyricSyllable>)[.. line.Select(s => McpStepReads.Syllable(c.Grid, s))])]);
}
