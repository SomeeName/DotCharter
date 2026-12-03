using System.Windows.Input;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Session;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>
///     File ▸ New project, audio first: the song's audio is picked before the dialog opens
///     (its tags and cover art fill the form), then confirm the details, Create. There is
///     no project without audio: a chart is timed to its song.
///     <see cref="IDialogScreen{TResult}.Result" /> is the details to create from, or
///     null when cancelled; the folder is picked after the dialog closes.
/// </summary>
public interface INewProjectScreen : IDialogScreen<NewProjectDetails?>, ISongNamesFields
{
    /// <summary>Reading tags and cover art off the picked file.</summary>
    bool IsExtracting { get; }

    bool IsFormStage { get; }

    string Artist { get; set; }

    string Title { get; set; }

    string Album { get; set; }

    string AlbumYear { get; set; }

    string Genre { get; set; }

    /// <summary>The cover tile: click to pick, drop an image, crop, remove.</summary>
    ICoverArtPart Cover { get; }

    /// <summary>MusicBrainz found official Latin-script names; never applied without the user.</summary>
    bool HasNameSuggestion { get; }

    /// <summary>Opens the OS audio picker straight from the form; a picked file re-reads the tags,
    ///     a cancelled picker leaves the form as it was.</summary>
    ICommand ChangeAudioCommand { get; }

    /// <summary>Opens the dialog on audio already picked before it: reads the tags and fills the form.</summary>
    Task UseAudioAsync(string audioFilePath);

    ICommand ApplyNameSuggestionCommand { get; }

    /// <summary>Refused, with a status message, while no audio is picked or the artist or the title is empty.</summary>
    ICommand CreateCommand { get; }

    ICommand CancelCommand { get; }
}
