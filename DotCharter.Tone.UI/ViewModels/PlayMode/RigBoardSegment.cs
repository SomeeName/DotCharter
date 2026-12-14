// The Amp & FX board's renderable segments: a serial run, the split region, and one lane of it (folded by RigBoardFold).

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>
///     One renderable stretch of the board: a <see cref="RigSerialSegment" />
///     (cards in a horizontal run) or a <see cref="RigSplitSegment" /> (the
///     parallel region). The board ItemsControl binds
///     <see cref="AmpFxRigViewModel.BoardSegments" /> and picks a template by
///     type — the same shape the retired rack's <c>BoardColumnViewModel</c>
///     used, folded one level further so the junction pair IS the region visual.
/// </summary>
public abstract class RigBoardSegment : ObservableObject
{
}

/// <summary>A serial run of units — cards with connectors between them, exactly
/// the flat board's one row, now bounded by the next junction.</summary>
public sealed class RigSerialSegment : RigBoardSegment
{
    /// <summary>The run's units, in signal order. Reconciled in place.</summary>
    public ObservableCollection<PedalNodeViewModel> Items { get; } = [];
}

/// <summary>
///     The live split region: the opening splitter, N stacked lanes, and the
///     closing merger (null while the region auto-merges at the chain end).
///     The splitter/merger NODES render as this segment's frame rather than as
///     cards — the region visual is the junction pair.
/// </summary>
public sealed partial class RigSplitSegment : RigBoardSegment
{
    /// <summary>Creates the segment for one region.</summary>
    /// <param name="splitter">The region-opening splitter node — the segment's
    /// reuse identity across refolds.</param>
    public RigSplitSegment(PedalNodeViewModel splitter) => Splitter = splitter;

    /// <summary>The region-opening splitter node.</summary>
    public PedalNodeViewModel Splitter { get; }

    /// <summary>The stacked lanes, top (branch 1 = A) to bottom. Reconciled in
    /// place; a 2↔3 re-width adds/removes the LAST lane only.</summary>
    public ObservableCollection<RigBoardLane> Lanes { get; } = [];

    /// <summary>The region-closing merger, or null while the region runs to the
    /// chain end and the engine unity-averages the branches
    /// (<see cref="HasAutoMerge" />).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAutoMerge))]
    private PedalNodeViewModel? _merger;

    /// <summary>True when the region has no closing merger — surfaced as the
    /// board's "auto-merge at end" tag.</summary>
    public bool HasAutoMerge => Merger is null;
}

/// <summary>One lane of the split region: its branch, its letter, its colour
/// token and its units in signal order.</summary>
public sealed class RigBoardLane : ObservableObject
{
    private readonly ILocalizationService _loc;

    /// <summary>Creates the lane for one branch.</summary>
    /// <param name="branch">1-based branch index (= the native branch tag).</param>
    /// <param name="localization">The words of its chip and mixer labels.</param>
    public RigBoardLane(int branch, ILocalizationService localization)
    {
        Branch = branch;
        _loc = localization;
        Mixer = new RigLaneMixerViewModel(branch);
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>True while the lane has no units — what swaps the lane's run
    /// for the full-size drop zone ("drag a pedal here"). A bare trailing dot
    /// was not an honest target for an empty lane.</summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>1-based branch index this lane renders (= native branch tag).</summary>
    public int Branch { get; }

    public RigLaneMixerViewModel Mixer { get; }

    /// <summary>"Lane A": the tone-rig design's lane chip on the graph.</summary>
    public string ChipLabel => _loc.Format("Rig_Editor_LaneLabel", Label);

    /// <summary>"Mixer A": the compact mixer node at the lane's end.</summary>
    public string MixerLabel => _loc.Format("Rig_Editor_MixerLabel", Label);

    /// <summary>The lane letter (branch 1 = A) — the mockup's lane badge.</summary>
    public string Label => LetterFor(Branch);

    /// <summary>A lane's letter for <paramref name="branch" /> — a lane is "B" to a
    /// player, never "2". The add-to picker prints the same fold.</summary>
    public static string LetterFor(int branch) => branch switch
    {
        1 => "A",
        2 => "B",
        3 => "C",
        _ => branch.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };

    /// <summary>The resource key of the lane's identity colour
    /// (<c>FireLaneA</c>/<c>B</c>/<c>C</c> — the mockup's fixed path colours).</summary>
    public string TokenKey => Branch switch
    {
        1 => "FireLaneA",
        2 => "FireLaneB",
        _ => "FireLaneC"
    };

    /// <summary>The lane's units, in signal order. Reconciled in place.</summary>
    public ObservableCollection<PedalNodeViewModel> Items { get; } = [];
}
