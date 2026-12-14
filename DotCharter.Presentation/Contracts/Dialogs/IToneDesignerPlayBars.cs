using System.ComponentModel;
using System.Windows.Input;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>
///     The Tone designer's "Play bars" control: plays a range of measures of the open arrangement through the
///     live rig, so a tone is heard on the song's own part. Greyed, with its reason, when nothing can play.
/// </summary>
public interface IToneDesignerPlayBars : INotifyPropertyChanged
{
    /// <summary>First measure to play, counted from 1.</summary>
    int FromMeasure { get; set; }

    /// <summary>Last measure to play, counted from 1; never before <see cref="FromMeasure" />.</summary>
    int ToMeasure { get; set; }

    bool IsPlaying { get; }

    bool CanPlay { get; }

    /// <summary>Why the control is greyed; empty while it is live.</summary>
    string UnavailableReason { get; }

    bool HasUnavailableReason { get; }

    /// <summary>Plays the range, or stops it while it plays.</summary>
    ICommand PlayCommand { get; }

    /// <summary>"Play bars" while stopped, "Stop" while playing.</summary>
    string PlayLabel { get; }
}
