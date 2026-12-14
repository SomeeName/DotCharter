using DotCharter.Services.Editing.Lyrics;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>Finds the vocal track and the syllable a lyric step names, with the refusal when it cannot.</summary>
internal static class LyricStepTargets
{
    public static ChartOperationStepPlan? Track(ChartProject project, VocalTrackTarget target, out VocalTrack track)
    {
        track = target.Resolve(project)!;
        return track is null
            ? ChartOperationStepPlan.Refused(Codes.UnknownVocalTrack, $"there is no vocal track {target.Index} named \"{target.Name}\"; see get_lyrics")
            : null;
    }

    public static ChartOperationStepPlan? Lyric(ChartProject project, VocalTrackTarget target, FractionalPosition at, out VocalTrack track,
        out LyricEvent lyric)
    {
        lyric = null!;
        if (Track(project, target, out track) is { } refused) return refused;
        lyric = track.Phrases.SelectMany(p => p.Lyrics).FirstOrDefault(l => l.Position == at)!;
        return lyric is null
            ? ChartOperationStepPlan.Refused(Codes.UnknownLyric, $"no syllable of \"{target.Name}\" starts there; see get_lyrics")
            : null;
    }

    /// <summary>Every syllable of the track in time order.</summary>
    public static List<LyricEvent> InOrder(VocalTrack track) => [.. track.Phrases.SelectMany(p => p.Lyrics).OrderBy(l => l.Position)];

    public static ChartOperationStepPlan One(IChartAction action) =>
        action.HasEffect ? new ChartOperationStepPlan(action, 1, null) : ChartOperationStepPlan.Refused(Codes.NoChange, "the syllable is already so");

    public static bool HasControl(string text) => text.Any(char.IsControl);
}

/// <summary>The <see cref="AddLyricStep" />: Insert vocal at playhead (<see cref="VocalInsertion" />) at a named place.</summary>
internal sealed class AddLyricStepPlanner : IChartOperationStepPlanner
{
    private const double DefaultLengthMs = 250.0;

    public Type StepType => typeof(AddLyricStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddLyricStep)step;
        if (LyricStepTargets.Track(project, add.Track, out var track) is { } refused) return refused;
        var text = add.Text?.Trim() ?? "+";
        if (text.Length == 0 || LyricStepTargets.HasControl(text))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "text is one syllable with no control characters");
        var end = add.End ?? TimelineMath.PositionFromMs(add.At.GetPositionMs(project.Beats) + DefaultLengthMs, project.Beats);
        if (end <= add.At) return ChartOperationStepPlan.Refused(Codes.Malformed, "end must come after at");
        var lyrics = LyricStepTargets.InOrder(track);
        if (lyrics.Any(l => l.Position == add.At || (l.Position < end && add.At < l.EndPosition)))
            return ChartOperationStepPlan.Refused(Codes.Overlap, "another syllable is sung there; see get_lyrics");
        return new ChartOperationStepPlan(VocalInsertion.Create(track, add.At, end, text), 1, null);
    }
}

/// <summary>The <see cref="MoveLyricStep" />: the lyric drag's <see cref="MoveLyricAction" />, the length kept.</summary>
internal sealed class MoveLyricStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(MoveLyricStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var move = (MoveLyricStep)step;
        if (LyricStepTargets.Lyric(project, move.Track, move.At, out var track, out var lyric) is { } refused) return refused;
        if (move.MoveTo == lyric.Position) return ChartOperationStepPlan.Refused(Codes.NoChange, "the syllable already starts there");
        var end = move.MoveTo + (lyric.EndPosition - lyric.Position);
        var others = LyricStepTargets.InOrder(track).Where(l => !ReferenceEquals(l, lyric)).ToList();
        var previous = others.LastOrDefault(l => l.Position < lyric.Position);
        var next = others.FirstOrDefault(l => l.Position > lyric.Position);
        if ((previous != null && move.MoveTo <= previous.Position) || (next != null && end > next.Position))
            return ChartOperationStepPlan.Refused(Codes.Overlap, "the syllable would pass or run into its neighbour; move that one first");
        return LyricStepTargets.One(new MoveLyricAction(lyric, lyric.Position, lyric.EndPosition, move.MoveTo, end));
    }
}

/// <summary>The <see cref="ResizeLyricStep" />: the wheel's <see cref="ResizeLyricAction" />, one node.</summary>
internal sealed class ResizeLyricStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ResizeLyricStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var resize = (ResizeLyricStep)step;
        if (LyricStepTargets.Lyric(project, resize.Track, resize.At, out var track, out var lyric) is { } refused) return refused;
        if (resize.End <= lyric.Position) return ChartOperationStepPlan.Refused(Codes.Malformed, "end must come after the syllable's start");
        var next = LyricStepTargets.InOrder(track).FirstOrDefault(l => l.Position > lyric.Position);
        if (next != null && resize.End > next.Position)
            return ChartOperationStepPlan.Refused(Codes.Overlap, "the syllable would run into the next one");
        return LyricStepTargets.One(new ResizeLyricAction(lyric, lyric.EndPosition, resize.End));
    }
}

/// <summary>The <see cref="SetLyricTextStep" />: the inspector's text commit (<see cref="LyricEdits.Rename" />).</summary>
internal sealed class SetLyricTextStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetLyricTextStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetLyricTextStep)step;
        if (LyricStepTargets.Lyric(project, set.Track, set.At, out _, out var lyric) is { } refused) return refused;
        if (LyricEdits.ParseText(set.Text).Text.Length == 0 || LyricStepTargets.HasControl(set.Text))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "text is one syllable with no control characters");
        return LyricEdits.Rename(project.VocalTracks.Select(t => t.Phrases), lyric, set.Text) is { } action
            ? LyricStepTargets.One(action)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the syllable already has that text");
    }
}

/// <summary>The <see cref="MarkLyricReviewedStep" />: the inspector's <see cref="MarkLyricReviewedAction" />.</summary>
internal sealed class MarkLyricReviewedStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(MarkLyricReviewedStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var mark = (MarkLyricReviewedStep)step;
        return LyricStepTargets.Lyric(project, mark.Track, mark.At, out _, out var lyric) is { } refused
            ? refused
            : LyricStepTargets.One(new MarkLyricReviewedAction(lyric));
    }
}

/// <summary>The <see cref="SetLyricPhraseEndStep" />: the inspector's line-end box (<see cref="LyricEdits.PhraseEnd" />).</summary>
internal sealed class SetLyricPhraseEndStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetLyricPhraseEndStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetLyricPhraseEndStep)step;
        if (LyricStepTargets.Lyric(project, set.Track, set.At, out _, out var lyric) is { } refused) return refused;
        if (lyric.IsPhraseEnd == set.On) return ChartOperationStepPlan.Refused(Codes.NoChange, "the syllable already is so");
        var action = LyricEdits.PhraseEnd(project.VocalTracks.Select(t => t.Phrases), lyric, set.On);
        return action is { HasEffect: true }
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the track's last line has no next line to join");
    }
}

/// <summary>The <see cref="SetLyricWordPartStep" />: the inspector's word-part box (<see cref="LyricWordPartEdit" />).</summary>
internal sealed class SetLyricWordPartStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetLyricWordPartStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetLyricWordPartStep)step;
        if (LyricStepTargets.Lyric(project, set.Track, set.At, out _, out var lyric) is { } refused) return refused;
        return lyric.IsWordPart == set.On
            ? ChartOperationStepPlan.Refused(Codes.NoChange, "the syllable already is so")
            : LyricStepTargets.One(LyricWordPartEdit.Create(project.VocalTracks.Select(t => t.Phrases), lyric, set.On));
    }
}
