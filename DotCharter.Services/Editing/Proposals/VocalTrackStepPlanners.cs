using DotCharter.Services.Editing.Lyrics;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>The <see cref="CloseLyricGapsStep" />: the inspector's Close gaps (<see cref="LyricEdits.CloseGaps" />).</summary>
internal sealed class CloseLyricGapsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(CloseLyricGapsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var close = (CloseLyricGapsStep)step;
        if (LyricStepTargets.Track(project, close.Track, out var track) is { } refused) return refused;
        var action = LyricEdits.CloseGaps(track, project.Beats, close.Config);
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "no line of the track has a gap to close");
    }
}

/// <summary>The <see cref="AddVocalTrackStep" />: New vocal track, one <see cref="AddVocalTrackAction" />.</summary>
internal sealed class AddVocalTrackStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AddVocalTrackStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddVocalTrackStep)step;
        var name = add.TrackName?.Trim() ?? $"Vocals {project.VocalTracks.Count + 1}";
        if (!VocalTrackStyles.TryRead(name, add.Color ?? "#FFFFFF", out var style, out var refusal)) return refusal!;
        var track = new VocalTrack();
        style.ApplyTo(track);
        return new ChartOperationStepPlan(new AddVocalTrackAction(project.VocalTracks, track), 1, null);
    }
}

/// <summary>The <see cref="RemoveVocalTrackStep" />: Delete vocal track on the named one (<see cref="RemoveVocalTrackAction" />).</summary>
internal sealed class RemoveVocalTrackStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveVocalTrackStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var remove = (RemoveVocalTrackStep)step;
        return LyricStepTargets.Track(project, remove.Track, out var track) is { } refused
            ? refused
            : new ChartOperationStepPlan(new RemoveVocalTrackAction(project.VocalTracks, track), 1, null);
    }
}

/// <summary>The <see cref="SetVocalTrackStyleStep" />: the settings dialog's Save (<see cref="SetVocalTrackStyleAction" />).</summary>
internal sealed class SetVocalTrackStyleStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetVocalTrackStyleStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetVocalTrackStyleStep)step;
        if (LyricStepTargets.Track(project, set.Track, out var track) is { } refused) return refused;
        if (set.TrackName is null && set.Color is null) return ChartOperationStepPlan.Refused(Codes.Malformed, "the step sets neither name nor color");
        var before = VocalTrackStyle.From(track);
        if (!VocalTrackStyles.TryRead(set.TrackName?.Trim() ?? before.Name, set.Color ?? before.Hex, out var after, out var refusal)) return refusal!;
        var action = new SetVocalTrackStyleAction(track, before, after);
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the track already has that name and colour");
    }
}

/// <summary>Reads a vocal track name and colour as the settings dialog takes them.</summary>
internal static class VocalTrackStyles
{
    public static bool TryRead(string name, string color, out VocalTrackStyle style, out ChartOperationStepPlan? refusal)
    {
        style = null!;
        refusal = null;
        if (name.Length == 0 || name.Any(char.IsControl))
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, "name is a non-empty text with no control characters");
        else if (!VocalTrackStyle.TryParseHex(color, out var c))
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, "color is #RRGGBB or #AARRGGBB");
        else
            style = new VocalTrackStyle(name, c.R, c.G, c.B, c.A);
        return refusal is null;
    }
}

/// <summary>The <see cref="SetVocalPhrasesStep" />: a lyrics import's phrase replacement (<see cref="SetVocalPhrasesAction" />).</summary>
internal sealed class SetVocalPhrasesStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetVocalPhrasesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetVocalPhrasesStep)step;
        if (LyricStepTargets.Track(project, set.Track, out var track) is { } refused) return refused;
        if (set.Lines.Any(line => line.Count == 0)) return ChartOperationStepPlan.Refused(Codes.Malformed, "a line needs at least one syllable");
        var syllables = set.Lines.SelectMany(line => line).ToList();
        for (var i = 0; i < syllables.Count; i++)
        {
            var s = syllables[i];
            if (LyricEdits.ParseText(s.Text).Text.Length == 0 || LyricStepTargets.HasControl(s.Text) || s.Note is < 0 or > 127 || s.End < s.At)
            {
                return ChartOperationStepPlan.Refused(Codes.Malformed,
                    $"syllable {i + 1}: text is one syllable, pitch 0 to 127, end not before at");
            }

            if (i > 0 && (s.At <= syllables[i - 1].At || s.At < syllables[i - 1].End))
                return ChartOperationStepPlan.Refused(Codes.Overlap, $"syllable {i + 1} starts before the one before it ends");
        }

        var action = new SetVocalPhrasesAction(track.Phrases, set.Lines.Select(Line));
        return action.HasEffect
            ? new ChartOperationStepPlan(action, Math.Max(1, syllables.Count), null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the track has no lines to clear");
    }

    private static LyricPhrase Line(IReadOnlyList<LyricSyllable> syllables)
    {
        var phrase = new LyricPhrase { Position = syllables[0].At, EndPosition = syllables[^1].End };
        for (var i = 0; i < syllables.Count; i++)
        {
            var (text, wordPart) = LyricEdits.ParseText(syllables[i].Text);
            var lyric = new LyricEvent
            {
                Text = text, Position = syllables[i].At, EndPosition = syllables[i].End, Note = syllables[i].Note ?? 255
            };
            LyricLineRule.Apply(lyric, wordPart, i == syllables.Count - 1);
            phrase.Lyrics.Add(lyric);
        }

        return phrase;
    }
}
