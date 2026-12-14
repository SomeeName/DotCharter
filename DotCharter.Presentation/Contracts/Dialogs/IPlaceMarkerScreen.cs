using System.Windows.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Presentation.Dialogs;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>Which marker the Place dialog names: a Rocksmith section (Shift+S) or a phrase (Shift+P).</summary>
public enum PlaceMarkerKind
{
    Section,
    Phrase
}

/// <summary>
///     Opens <see cref="IPlaceMarkerScreen" /> for a <paramref name="Kind" /> marker at <paramref name="PlayheadMs" />
///     (the playhead for the keys, the clicked spot for the Phrases row's menu) snapped to the editor's grid, of
///     <paramref name="Target" />, the arrangement clicked in; null means the active one.
/// </summary>
public sealed record PlaceMarkerRequest(PlaceMarkerKind Kind, double PlayheadMs, Arrangement? Target = null)
    : IDialogRequest<PlaceMarkerRequest, IPlaceMarkerScreen, bool>;

/// <summary>One name the section list offers, as shown.</summary>
public interface IMarkerNameChoice
{
    string Display { get; }
}

/// <summary>
///     EOF's Place RS Section / Place RS Phrase: a small dialog that names the marker at the playhead, snapped to the
///     editor's grid like a note. Enter places it (or renames the one already at that spot), Esc cancels. Sections pick from the closed
///     Rocksmith list, typing filters it; phrases take free text. <see cref="IDialogScreen{TResult}.Result" /> is true
///     once the chart changed.
/// </summary>
public interface IPlaceMarkerScreen : IDialogScreen<bool>
{
    /// <summary>True for a section (the list shows), false for a phrase (a text field only).</summary>
    bool IsSection { get; }

    /// <summary>"Place section", "Rename section", "Place phrase" or "Rename phrase".</summary>
    string Title { get; }

    /// <summary>Where it goes: the bar, the beat inside it ("M21 beat 2.5") and the arrangement.</summary>
    string Subtitle { get; }

    /// <summary>The name box: the phrase name, or the section text the list is filtered by.</summary>
    string Name { get; set; }

    /// <summary>The section names that match <see cref="Name" />; empty for a phrase.</summary>
    IReadOnlyList<IMarkerNameChoice> Choices { get; }

    /// <summary>The section Enter places; null for a phrase.</summary>
    IMarkerNameChoice? SelectedChoice { get; set; }

    /// <summary>Why Enter cannot place it yet (no matching section, a name Rocksmith refuses); empty when it can.</summary>
    string Problem { get; }

    bool CanPlace { get; }

    /// <summary>"Place" or "Rename".</summary>
    string PlaceLabel { get; }

    ICommand PlaceCommand { get; }

    ICommand CancelCommand { get; }
}
