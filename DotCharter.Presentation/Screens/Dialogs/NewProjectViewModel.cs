using System.Diagnostics;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Online.MusicBrainz;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.Tone.Logging;
using DotCharter.Services.Session;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>The stages of the audio-first New project flow. There is no in-dialog chooser: the audio is
///     picked before the dialog opens, and Change audio opens the OS picker straight from the form.</summary>
public enum NewProjectStage
{
    Extracting,
    Form
}

/// <summary>
///     File ▸ New project. One instance per open: the audio pick and its tag read happen
///     here; Create answers <see cref="NewProjectDetails" /> and
///     <see cref="NewProjectCreator" /> builds the project after the dialog closes.
/// </summary>
public sealed partial class NewProjectViewModel : DialogViewModel<NewProjectDetails?>, INewProjectScreen
{
    private readonly IFileStorageService _storage;
    private readonly IConfigurationService _config;
    private readonly INewProjectSources _sources;
    private readonly ProjectState _state;
    private readonly ILocalizationService _localization;
    private readonly IAppLogger _logger;
    private readonly IUiDispatcher _ui;

    // The dialog opens on audio already picked, so it starts on the tag read.
    private NewProjectStage _stage = NewProjectStage.Extracting;
    private bool _readingTags;
    private string? _audioFilePath;
    private string _artist = "";
    private string _title = "";
    private string _japaneseArtist = "";
    private string _japaneseTitle = "";
    private string _album = "";
    private string _albumYear = "";
    private string _releaseDate = "";
    private string _genre = "";
    private string _suggestedArtist = "";
    private string _suggestedTitle = "";
    private string _suggestedAlbum = "";

    public NewProjectViewModel(IFileStorageService storage, IConfigurationService config, INewProjectSources sources,
        ProjectState state, ILocalizationService localization, IAppLogger logger, IUiDispatcher ui)
    {
        _storage = storage;
        _config = config;
        _sources = sources;
        _state = state;
        _localization = localization;
        _logger = logger;
        _ui = ui;
        Cover = new CoverArtPart(sources.CoverImages, localization, logger);
        Cover.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CoverArtPart.Png)) return;
            OnPropertyChanged(nameof(CoverArtPng));
            OnPropertyChanged(nameof(HasCoverArt));
        };
        ChangeAudioCommand = new AsyncRelayCommand(ChangeAudioAsync);
        ApplyNameSuggestionCommand = new RelayCommand(ApplyNameSuggestion);
        CreateCommand = new RelayCommand(Create, () => HasAudio);
        CancelCommand = new RelayCommand(() =>
        {
            _logger.Info(AppLogCategory.Project, "New project dialog canceled.");
            Close(null);
        });
        _charter = config.LoadAppConfig().DefaultCharterName;
        logger.Info(AppLogCategory.Project, "New project dialog opened.");
    }

    public NewProjectStage Stage
    {
        get => _stage;
        private set
        {
            if (!SetProperty(ref _stage, value)) return;
            OnPropertyChanged(nameof(IsExtracting));
            OnPropertyChanged(nameof(IsFormStage));
        }
    }

    /// <summary>A new chart is always timed to its song: nothing is created without an audio file.</summary>
    public bool HasAudio => !string.IsNullOrEmpty(_audioFilePath);

    public bool IsExtracting => Stage == NewProjectStage.Extracting;
    public bool IsFormStage => Stage == NewProjectStage.Form;

    public string Artist { get => _artist; set { if (SetProperty(ref _artist, value)) NamesChanged(); } }
    public string Title { get => _title; set { if (SetProperty(ref _title, value)) NamesChanged(); } }

    public string JapaneseArtist
    {
        get => _japaneseArtist;
        set { if (SetProperty(ref _japaneseArtist, value) && value.Length > 0) ShowJapaneseFields = true; }
    }

    public string JapaneseTitle
    {
        get => _japaneseTitle;
        set { if (SetProperty(ref _japaneseTitle, value) && value.Length > 0) ShowJapaneseFields = true; }
    }

    public string Album { get => _album; set { if (SetProperty(ref _album, value)) NamesChanged(); } }
    public string AlbumYear { get => _albumYear; set => SetProperty(ref _albumYear, value); }
    public string Genre { get => _genre; set => SetProperty(ref _genre, value); }

    /// <summary>The cover tile. It starts on the audio's own cover; a pick, a drop or Remove replaces it.</summary>
    public CoverArtPart Cover { get; }

    ICoverArtPart INewProjectScreen.Cover => Cover;

    public byte[]? CoverArtPng => Cover.Png;

    public bool HasCoverArt => Cover.HasCover;

    public bool HasNameSuggestion =>
        SuggestedArtist.Length > 0 || SuggestedTitle.Length > 0 || SuggestedAlbum.Length > 0;

    internal string SuggestedArtist { get => _suggestedArtist; set => SetSuggestion(ref _suggestedArtist, value); }
    internal string SuggestedTitle { get => _suggestedTitle; set => SetSuggestion(ref _suggestedTitle, value); }
    internal string SuggestedAlbum { get => _suggestedAlbum; set => SetSuggestion(ref _suggestedAlbum, value); }

    public ICommand ChangeAudioCommand { get; }
    public ICommand ApplyNameSuggestionCommand { get; }
    public ICommand CreateCommand { get; }
    public ICommand CancelCommand { get; }

    /// <summary>Opens the OS audio picker straight from the form; a picked file re-reads the tags.
    ///     Cancelling the picker leaves the form exactly as it was.</summary>
    private async Task ChangeAudioAsync()
    {
        if (_readingTags) return;

        var path = await NewProjectLauncher.PickAudioAsync(_storage, _config, _localization);
        if (string.IsNullOrEmpty(path))
        {
            _logger.Info(AppLogCategory.Project, "New project audio change canceled; the form is unchanged.");
            return;
        }

        await UseAudioAsync(path);
    }

    /// <summary>Read the tags off the UI thread and prefill the form. A failed read still advances,
    ///     falling back to the file name.</summary>
    public async Task UseAudioAsync(string audioFilePath)
    {
        if (_readingTags || string.IsNullOrEmpty(audioFilePath)) return;

        var path = audioFilePath;
        _audioFilePath = path;
        OnPropertyChanged(nameof(HasAudio));
        ((RelayCommand)CreateCommand).NotifyCanExecuteChanged();
        Stage = NewProjectStage.Extracting;

        _readingTags = true;
        AudioMetadataResult tags;
        try
        {
            var sources = _sources;
            tags = await Task.Run(() => sources.ReadTags(path));
        }
        catch (Exception ex)
        {
            _logger.Warning(AppLogCategory.Project,
                $"Audio metadata extraction failed for '{path}'. Falling back to filename heuristics.", ex);
            tags = AudioMetadataResult.Empty;
        }
        finally
        {
            _readingTags = false;
        }

        ApplyTags(path, tags);
        RequestLatinNameSuggestion();
        Stage = NewProjectStage.Form;
        _logger.Info(AppLogCategory.Project,
            $"New project audio chosen. audio='{path}', artist='{Artist}', title='{Title}', hasCover={HasCoverArt}.");
    }

    private void Create()
    {
        if (!HasAudio)
        {
            _logger.Warning(AppLogCategory.Project, "New project creation rejected because no audio file was picked.");
            _state.SetMessage(_localization["Status_NewProjectNeedsAudio"]);
            return;
        }

        if (string.IsNullOrWhiteSpace(Artist) || string.IsNullOrWhiteSpace(Title))
        {
            _logger.Warning(AppLogCategory.Project, "New project creation rejected because artist or title is empty.");
            _state.SetMessage(_localization["Status_ArtistTitleRequired"]);
            return;
        }

        Close(Details());
    }

    /// <summary>Takes the suggestion, moving the original names into the Japanese fields rather than
    ///     discarding them. The album has no such field in the manifest, so it is replaced.</summary>
    private void ApplyNameSuggestion()
    {
        if (SuggestedArtist.Length > 0)
        {
            if (ScriptDetection.NeedsRomanization(Artist)) JapaneseArtist = Artist.Trim();
            Artist = SuggestedArtist;
        }

        if (SuggestedTitle.Length > 0)
        {
            if (ScriptDetection.NeedsRomanization(Title)) JapaneseTitle = Title.Trim();
            Title = SuggestedTitle;
        }

        if (SuggestedAlbum.Length > 0) Album = SuggestedAlbum;
        _logger.Info(AppLogCategory.Project,
            $"Applied online name suggestion. artist='{Artist}', title='{Title}', album='{Album}', " +
            $"originalArtist='{JapaneseArtist}', originalTitle='{JapaneseTitle}'.");
        SuggestedArtist = SuggestedTitle = SuggestedAlbum = "";
    }

    private void ApplyTags(string path, AudioMetadataResult tags)
    {
        var (fileArtist, fileTitle) = NewProjectCreator.ParseArtistTitleFromFileName(path);
        Artist = !string.IsNullOrWhiteSpace(tags.Artist) ? tags.Artist : fileArtist;
        Title = !string.IsNullOrWhiteSpace(tags.Title) ? tags.Title : fileTitle;
        Album = tags.Album;
        AlbumYear = tags.AlbumYear;
        // Not shown: no export reads it. It rides into the project as the
        // file tagged it, and the Year above is already distilled from it.
        _releaseDate = tags.ReleaseDate;
        Genre = tags.Genre;
        // A cover the user chose outlives a change of audio.
        if (!Cover.IsUserChoice) Cover.Seed(tags.CoverArtPng);
        // Tags already in their own script ARE the original names.
        JapaneseArtist = ScriptDetection.NeedsRomanization(Artist) ? Artist.Trim() : "";
        JapaneseTitle = ScriptDetection.NeedsRomanization(Title) ? Title.Trim() : "";
        SuggestedArtist = SuggestedTitle = SuggestedAlbum = "";
    }

    /// <summary>
    ///     Fire-and-forget: a convenience may never delay the dialog or throw. EVERY exit logs at Info,
    ///     because a lookup that silently did nothing was indistinguishable from an unwired one.
    /// </summary>
    private void RequestLatinNameSuggestion()
    {
        if (!ScriptDetection.NeedsRomanization(Artist) && !ScriptDetection.NeedsRomanization(Title) &&
            !ScriptDetection.NeedsRomanization(Album))
        {
            _logger.Info(AppLogCategory.Project, "Online name lookup skipped: artist, title and album are already Latin.");
            return;
        }

        if (!_config.LoadAppConfig().OnlineLatinNameLookup)
        {
            _logger.Info(AppLogCategory.Project, "Online name lookup skipped: turned off in settings.");
            return;
        }

        var (artist, title, album) = (Artist, Title, Album);
        var started = Stopwatch.GetTimestamp();
        _logger.Info(AppLogCategory.Project, $"Online name lookup started for artist='{artist}', title='{title}', album='{album}'.");
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _sources.FindLatinNamesAsync(artist, title, album, partial => _ui.Post(() =>
                {
                    if (!StillShowing(artist, title, album) || HasNameSuggestion) return;
                    SuggestedArtist = partial.Artist;
                    _logger.Info(AppLogCategory.Project, $"Online name suggestion (artist only, {Elapsed(started)} ms): '{partial.Artist}'.");
                })).ConfigureAwait(false);
                if (!result.Ok)
                {
                    _logger.Info(AppLogCategory.Project,
                        $"Online name lookup found nothing after {Elapsed(started)} ms ({result.Error}): {result.Message}");
                    return;
                }

                await _ui.InvokeAsync(() =>
                {
                    // Only for the song still on screen: the form may have changed in flight.
                    if (!StillShowing(artist, title, album))
                    {
                        _logger.Info(AppLogCategory.Project, "Online name lookup discarded: the form changed while it was in flight.");
                        return;
                    }

                    SuggestedArtist = result.Value!.Artist;
                    SuggestedTitle = result.Value.Title;
                    SuggestedAlbum = result.Value.Album;
                    _logger.Info(AppLogCategory.Project,
                        $"Online name suggestion after {Elapsed(started)} ms: artist='{SuggestedArtist}', title='{SuggestedTitle}', album='{SuggestedAlbum}'.");
                });
            }
            catch (Exception ex)
            {
                _logger.Warning(AppLogCategory.Project, "Online name lookup failed", ex);
            }
        });
    }

    private bool StillShowing(string artist, string title, string album) =>
        !IsClosed && string.Equals(artist, Artist, StringComparison.Ordinal) &&
        string.Equals(title, Title, StringComparison.Ordinal) && string.Equals(album, Album, StringComparison.Ordinal);

    private static long Elapsed(long startTimestamp) => (long)Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;

    private void SetSuggestion(ref string field, string? value)
    {
        if (!SetProperty(ref field, value?.Trim() ?? "")) return;
        OnPropertyChanged(nameof(HasNameSuggestion));
        OnPropertyChanged(nameof(HasOriginalScriptOffer));
    }
}
