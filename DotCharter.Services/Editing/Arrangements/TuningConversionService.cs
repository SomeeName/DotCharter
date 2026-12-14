using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Refret;

namespace DotCharter.Services.Editing.Arrangements;

/// <summary>Copies an arrangement into another tuning or string count. Pure: the project is never changed.</summary>
public interface ITuningConversionService
{
    /// <summary>
    ///     A new arrangement with <paramref name="source" />'s content in <paramref name="target" />'s tuning, not yet
    ///     in the project, and the report of what had to move. Throws <see cref="ArgumentException" /> for a target that
    ///     is not <see cref="TuningConversionTarget.IsValid" />.
    /// </summary>
    TuningConversionResult Convert(ChartProject project, Arrangement source, TuningConversionTarget target);
}

/// <summary>
///     The tuning conversion. Every note sounds the pitch it sounded before (or that pitch an octave away, see
///     <see cref="TuningConversionRun" />). A note keeps its string and fret where the string sounds the same; the rest
///     get a first place near the hand (<see cref="TuningPlacement" />) and every run of moved sounds is then fingered
///     by the refret engine (<see cref="IRefretService.RefretRange" />), the sounds around it fixed, and its FHP
///     anchors made again. Chords that move get new templates; hand shapes follow them.
/// </summary>
public sealed class TuningConversionService : ITuningConversionService
{
    private readonly IFretAnchorGenerationService _anchors;
    private readonly IFingeringGenerationService _fingering;
    private readonly IRefretService _refret;

    public TuningConversionService(IRefretService refret, IFretAnchorGenerationService anchors, IFingeringGenerationService fingering)
    {
        _refret = refret;
        _anchors = anchors;
        _fingering = fingering;
    }

    public TuningConversionResult Convert(ChartProject project, Arrangement source, TuningConversionTarget target)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (!target.IsValid) throw new ArgumentException("A tuning needs 1 to 9 strings and one offset per string.", nameof(target));

        var copy = NewCopy(source, target);
        var songStyle = ArrangementFingeringStyle.OfOtherArrangements(project.Arrangements, source);
        var run = new TuningConversionRun(project.Beats, source, copy, _fingering, songStyle);
        run.Place();

        var options = new RefretOptions { SongStyle = songStyle };
        foreach (var level in copy.Levels)
        {
            var hadAnchors = level.Anchors.Count > 0;
            foreach (var (start, end) in run.MovedSpans(level))
            {
                _refret.RefretRange(copy, level, project.Beats, start, end, options);
                if (hadAnchors) RegenerateAnchors(copy, level, start, end);
            }

            run.ReportCrossings(level);
        }

        return new TuningConversionResult(copy, run.Report);
    }

    /// <summary>The name a copy gets when the target names none: the source's, and the new open strings.</summary>
    public static string CopyName(Arrangement source, IReadOnlyList<string> openStrings) =>
        $"{source.Name} ({string.Join(" ", openStrings)})";

    private static Arrangement NewCopy(Arrangement source, TuningConversionTarget target)
    {
        var copy = ChartProjectCloner.CloneArrangement(source, retainIdentities: true);
        copy.Id = "";
        // Notation voices carry the old tuning's strings and frets; the sheet would show them wrong.
        copy.NotationVoices.Clear();
        var bass = copy.ArrangementType == ArrangementType.Bass;
        var fields = ArrangementSettingsEdit.Fields(copy) with
        {
            Strings = target.StringCount,
            TuningSteps = [.. target.Offsets],
            TuningPresetTouched = true,
            TuningPreset = ArrangementSettingsEdit.PresetFromOffsets(target.Offsets, bass)
        };
        ArrangementSettingsEdit.Apply(copy, fields);
        copy.Name = string.IsNullOrWhiteSpace(target.Name) ? CopyName(source, copy.Tuning) : target.Name.Trim();
        return copy;
    }

    private void RegenerateAnchors(Arrangement arrangement, ChartLevel level, FractionalPosition start, FractionalPosition end)
    {
        var generated = _anchors.GenerateAnchors(level, start, end, arrangement.ChordTemplates, arrangement.Capo,
            ArrangementInstrument.IsBassPart(arrangement), tuning: arrangement).ToList();
        if (generated.Count == 0) return;
        foreach (var stale in level.Anchors.Where(a => a.Position >= start && a.Position <= end).ToList()) level.Anchors.Remove(stale);
        foreach (var anchor in generated)
        {
            var index = 0;
            while (index < level.Anchors.Count && level.Anchors[index].Position < anchor.Position) index++;
            level.Anchors.Insert(index, anchor);
        }
    }
}
