using System.Windows.Input;
using DotCharter.Core.Domain.Events;
using DotCharter.Presentation.Dialogs;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>Opens <see cref="IBeatScreen" /> on <paramref name="Beat" />, the grid's beat at <paramref name="Index" />.</summary>
public sealed record BeatRequest(BeatMarker Beat, int Index) : IDialogRequest<BeatRequest, IBeatScreen, bool>;

/// <summary>
///     One beat of the grid: its tempo, its time signature (which runs on to
///     the next signature change), whether it is a tempo anchor, a fermata
///     that holds it longer (the beat's right-click opens this dialog), and the
///     tempo point's settings the timeline's tempo lane opens it for: how the
///     tempo goes on to the next point, whether later beats keep their times,
///     and deleting the point.
///     <see cref="IDialogScreen{TResult}.Result" /> is true once saved.
/// </summary>
public interface IBeatScreen : IDialogScreen<bool>
{
    /// <summary>1–999.</summary>
    double Bpm { get; set; }

    int BeatsInMeasure { get; set; }

    int NoteDenominator { get; set; }

    bool IsAnchor { get; set; }

    /// <summary>True: the tempo glides into the next tempo point's tempo; false: it holds to the next point.</summary>
    bool IsProgressive { get; set; }

    /// <summary>The next tempo point and every beat after it keep their times; only the beats in between are re-spaced.</summary>
    bool KeepLaterBeats { get; set; }

    /// <summary>"Held by anchor at M37" when an anchor after the beat holds the beats a tempo change moves; else empty.</summary>
    string HeldByAnchor { get; }

    /// <summary>The beat is a tempo point other than the first beat, so it can be deleted.</summary>
    bool CanDeletePoint { get; }

    /// <summary>Removes the tempo point: its stretch takes the tempo before it. Closes the dialog.</summary>
    ICommand DeletePointCommand { get; }
    /// <summary>Save also holds the beat longer by <see cref="FermataAmount" /> and marks it with a fermata sign.</summary>
    bool HoldFermata { get; set; }

    /// <summary>How much longer: a factor of the beat (1.5 = half as long again), or extra milliseconds with <see cref="FermataInMs" />.</summary>
    double FermataAmount { get; set; }

    bool FermataInMs { get; set; }

    /// <summary>The beats from the next anchor (or bar line) on stay where they are; only the beats before it close up.</summary>
    bool KeepLaterBeatsInPlace { get; set; }

    ICommand SaveCommand { get; }

    ICommand CancelCommand { get; }
}
