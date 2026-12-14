using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.UI.Controls;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     The inspector's issue feed: the 150 ms debounce in front of the Issues tab's
///     validation pass, and the CURRENT SELECTION's findings read off its result.
///     <para>
///         <c>ArrangementIssue</c> has always carried the back-references (Note,
///         Chord, HandShape, Anchor, StringIndex); these project the selection's
///         issues onto the Sound tab, so a finding is a marker on the field that
///         causes it rather than only a row in another tab (0.36,
///         04-inspector-redesign.md §9).
///     </para>
/// </summary>
public sealed class SelectionIssuesFeed : IDisposable
{
    private readonly IDebounceTimer _timer;
    private readonly Action _recompute;
    private readonly Func<IReadOnlyList<ArrangementIssue>> _issues;
    private readonly IReadOnlyList<GuitarNote> _notes;
    private readonly IReadOnlyList<Chord> _chords;
    private readonly IReadOnlyList<HandShape> _handShapes;
    private readonly Func<IReadOnlyList<string>?> _tuningNames;
    private readonly ILocalizationService _localization;
    private readonly SelectionIssueHits _hits = new();

    // Keyed to the memoized list's IDENTITY, so whichever path drops that memo
    // drops this with it — no second clear site to forget.
    private IReadOnlyList<ArrangementIssue>? _foldedFrom;
    private IReadOnlyList<InspectorFieldIssue> _folded = [];

    /// <param name="timer">The debounce in front of <paramref name="recompute" />.</param>
    /// <param name="recompute">The validation pass a refresh runs.</param>
    /// <param name="issues">The latest validation result.</param>
    /// <param name="notes">The selected notes.</param>
    /// <param name="chords">The selected chords.</param>
    /// <param name="handShapes">The selected hand shapes (an issue can back-reference one).</param>
    /// <param name="tuningNames">The open arrangement's string names, for the folded rows.</param>
    /// <param name="localization">The row and string texts.</param>
    public SelectionIssuesFeed(IDebounceTimer timer, Action recompute, Func<IReadOnlyList<ArrangementIssue>> issues,
        IReadOnlyList<GuitarNote> notes, IReadOnlyList<Chord> chords, IReadOnlyList<HandShape> handShapes,
        Func<IReadOnlyList<string>?> tuningNames, ILocalizationService localization)
    {
        _timer = timer;
        _recompute = recompute;
        _issues = issues;
        _notes = notes;
        _chords = chords;
        _handShapes = handShapes;
        _tuningNames = tuningNames;
        _localization = localization;
        _timer.Elapsed += OnElapsed;
    }

    /// <summary>Queues a validation pass, restarting the debounce.</summary>
    public void ScheduleRefresh() => _timer.Restart();

    /// <summary>Runs a pass queued on the debounce now, so a test can wait for it
    /// instead of for the timer. Does nothing when none is queued.</summary>
    public void Flush()
    {
        if (!_timer.IsPending) return;
        _timer.Stop();
        _recompute();
    }

    /// <summary>The selection or the issue list moved: the next read recomputes.</summary>
    public void Invalidate() => _hits.Invalidate();

    /// <summary>Issues that back-reference something in the current selection; see <see cref="SelectionIssueHits" />.</summary>
    public IReadOnlyList<ArrangementIssue> Issues() => _hits.Read(_notes, _chords, _handShapes, _issues());

    /// <summary>PROBLEM count for the selection only — it counts the folded rows the
    /// tab prints, not lint findings: a three-note chord outside its anchor is ONE problem.</summary>
    public int Count => FieldIssues.Count;

    public bool HasIssues => Issues().Count > 0;

    /// <summary>True while at least one of the selection's issues would make the
    /// export REFUSE the package.</summary>
    public bool BlocksExport => Issues().Any(i => InspectorIssueFieldMap.BlocksExport(i.Type));

    /// <summary>One line per PROBLEM on the selection; findings that repeat across a
    /// chord's notes are folded into one row naming their strings
    /// (<see cref="InspectorFieldIssue.Fold" />).</summary>
    public IReadOnlyList<InspectorFieldIssue> FieldIssues
    {
        get
        {
            var issues = Issues();
            if (!ReferenceEquals(_foldedFrom, issues))
            {
                var tuning = _tuningNames();
                var format = _localization["Inspector_StringLabelFmt"];
                _folded = InspectorFieldIssue.Fold(issues,
                    strings => GuitarStringLabel.List(strings, tuning?.Count ?? 6, tuning, format),
                    _localization);
                _foldedFrom = issues;
            }

            return _folded;
        }
    }

    /// <summary>Strings of the selected chord that carry a finding — the chord
    /// box's rail pips. A fresh array every time, as its StyledProperty
    /// contract requires.</summary>
    public IReadOnlyList<ChordBoxIssuePip> Pips =>
        Issues()
            .Where(i => i.StringIndex.HasValue)
            .Select(i => new ChordBoxIssuePip(i.StringIndex!.Value,
                InspectorIssueFieldMap.BlocksExport(i.Type)))
            .Distinct()
            .ToArray();

    public void Dispose()
    {
        _timer.Stop();
        _timer.Elapsed -= OnElapsed;
    }

    private void OnElapsed() =>
        DotCharter.Services.Diagnostics.UiWorkTiming.Measure("Inspector validation snapshot", _recompute);
}
