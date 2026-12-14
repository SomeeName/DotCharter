using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Highway;

/// <summary>
///     Routes one edit of the selected sounds into ONE undo step: to the selected
///     notes, to the selected chords, or — when the chord panel's "Apply to" ladder
///     reaches past the selection — to every chord on the ladder's lit rung.
/// </summary>
public sealed class SelectionMutationDispatcher
{
    private readonly IChartEditorSurface _editor;
    private readonly IReadOnlyList<GuitarNote> _selectedNotes;
    private readonly IReadOnlyList<Chord> _selectedChords;
    private readonly IHighwayEditingService _highwayEditing;
    private readonly IHistoryService _history;
    private readonly ProjectState _projectState;
    private readonly Func<IReadOnlyList<Chord>?> _ladderChords;
    private readonly Func<IReadOnlyList<Chord>, string> _describeLadder;

    /// <param name="editor">The open chart's placed sounds and levels.</param>
    /// <param name="selectedNotes">The selected notes.</param>
    /// <param name="selectedChords">The selected chords.</param>
    /// <param name="highwayEditing">The link-next and level-spacing updaters every write runs.</param>
    /// <param name="history">Where the undo step goes.</param>
    /// <param name="projectState">The status rail the ladder's reach is reported on.</param>
    /// <param name="ladderChords">The chords the lit ladder rung reaches, or null when the rung IS the selection
    /// (or no ladder sits over the edit).</param>
    /// <param name="describeLadder">The status line for a ladder edit ("Technique applied to 14 chords on 3 shapes").</param>
    public SelectionMutationDispatcher(IChartEditorSurface editor, IReadOnlyList<GuitarNote> selectedNotes,
        IReadOnlyList<Chord> selectedChords, IHighwayEditingService highwayEditing, IHistoryService history,
        ProjectState projectState, Func<IReadOnlyList<Chord>?> ladderChords, Func<IReadOnlyList<Chord>, string> describeLadder)
    {
        _editor = editor;
        _selectedNotes = selectedNotes;
        _selectedChords = selectedChords;
        _highwayEditing = highwayEditing;
        _history = history;
        _projectState = projectState;
        _ladderChords = ladderChords;
        _describeLadder = describeLadder;
    }

    /// <summary>What a chord edit will write: the ladder's chords, or the selection.</summary>
    public IReadOnlyList<Chord> ChordTargets() => _ladderChords() ?? _selectedChords;

    /// <summary>One undo step that runs <paramref name="mutation" /> on every selected note.</summary>
    public void ApplyToNotes(Action<GuitarNote> mutation)
    {
        if (_selectedNotes.Count == 0) return;
        var action = new MutateNotesAction(_editor.PlacedNotes, _selectedNotes, mutation,
            _highwayEditing.GetLinkNextUpdater());
        _history.Do(action);
    }

    /// <summary>One undo step that runs <paramref name="mutation" /> on every selected chord, or on
    /// every chord of the ladder's rung (then the status rail says how far it went).</summary>
    public void ApplyToChords(Action<Chord> mutation)
    {
        if (_selectedChords.Count == 0) return;
        if (_ladderChords() is { } ladder)
        {
            ApplyOnLadder(ladder, mutation);
            return;
        }

        var oldStates = _selectedChords.Select(c => c.Clone()).ToList();
        var newStates = _selectedChords.Select(c =>
        {
            var clone = c.Clone();
            mutation(clone);
            return clone;
        }).ToList();

        var action = new MutateChordsAction(_editor.PlacedChords, _selectedChords, oldStates, newStates,
            _highwayEditing.GetLinkNextUpdater());
        _history.Do(action);
    }

    /// <summary>One history node over every level the rung covers.</summary>
    private void ApplyOnLadder(IReadOnlyList<Chord> ladder, Action<Chord> mutation)
    {
        var action = ChordTechniqueEdit.Build(_editor.ActiveArrangement?.Levels ?? [], _editor.PlacedChords,
            ladder, mutation, _highwayEditing.GetLinkNextUpdater(),
            _highwayEditing.GetLevelSpacingUpdater);
        if (action == null) return;
        _history.Do(action);
        _projectState.SetMessage(_describeLadder(ladder));
    }
}
