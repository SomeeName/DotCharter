using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Infrastructure.Documents;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.Tone.Online;
using DotCharter.Services.Online.MusicBrainz;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.Session;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.UI.ViewModels.Dialogs;

public sealed partial class NewProjectViewModelTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("dotcharter-newprojectvm-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_tempDir);

    // ---- harness --------------------------------------------------------------

    private sealed class FakeProjectDocumentService : IProjectDocumentService
    {
        public ChartProject LoadChart(string filePath) => throw new NotSupportedException();
        public void SaveChart(string filePath, ChartProject project, double? audioLengthMs = null) { }
        public void RefreshArrangementFileManifest(ChartProject project) { }

        public void SaveDlcBuilderXmlBundle(string projectPath, ChartProject project,
            double? audioLengthMs = null)
        { }

        public ChartProject AssembleProject(ChartProject? baseProject, double bpm, string audioFileName,
            IEnumerable<LyricPhrase> lyrics) => baseProject ?? new ChartProject();

        // Mirrors the real service: one stub arrangement with one level.
        public ChartProject CreateNewProject(string title, string artist, string audioFileName)
        {
            var project = new ChartProject();
            var arr = new Arrangement { Name = "Lead Guitar" };
            for (var i = 0; i < 6; i++) arr.TuningPitches.Add(new TuningOffset(0));
            arr.Levels.Add(new ChartLevel { DifficultyIndex = 0 });
            project.Arrangements.Add(arr);
            project.Chart = new ChartData { SongName = title, Artist = artist };
            project.AudioFileName = audioFileName;
            return project;
        }
    }

    private sealed class FakeProjectSessionService : IProjectSessionService
    {
        public int FreeAudioCalls { get; private set; }
        public List<string> LoadedAudioFiles { get; } = [];

        public AppConfig AppConfig { get; } = new();
        public void Initialize() { }
        public void LoadAppConfig() { }
        public void SaveAppConfig() { }
        public void FreeAudio() => FreeAudioCalls++;
        public Task LoadFile(string filePath) => Task.CompletedTask;

        public Task LoadAudioFile(string filePath, bool generateBeats = true, bool preferMemoryPlayback = false)
        {
            LoadedAudioFiles.Add(filePath);
            return Task.CompletedTask;
        }

        public Task<bool> AttachAudioAsync(string sourcePath) => Task.FromResult(true);

        public Task LoadSilentTransportAsync(double projectLengthMs) => Task.CompletedTask;

        public Task OpenProject() => Task.CompletedTask;
        public bool HasUnsavedWork() => IsProjectDirty;
        public Task<bool> SaveProjectAsync(SaveInitiator initiator) => Task.FromResult(true);
        public Task<bool> SaveProjectAsAsync() => Task.FromResult(true);
        public IReadOnlyList<RecentProjectEntry> GetRecentProjects() => [];
        public event Action? RecentProjectsChanged { add { } remove { } }
        public bool IsProjectDirty => false;

        /// <summary>No shell is listening, so a replace is always allowed.</summary>
        public Func<Task<bool>>? ConfirmDiscardAsync { get; set; }

        public Task<bool> MayReplaceOpenProjectAsync() => Task.FromResult(true);

        public int CleanMarks { get; private set; }
        public int DirtyMarks { get; private set; }
        public void MarkProjectClean() => CleanMarks++;
        public void MarkProjectDirty() => DirtyMarks++;
        public event Action? ProjectDirtyChanged { add { } remove { } }
        public void Dispose() { }
    }

    // ---- DLC Builder fields (#292) -------------------------------------------

    [Fact]
    public void TheSortNamesAndDlcKey_ArePrefilledFromTheNames_AndFollowThemUntilEdited()
    {
        var h = new Harness();

        h.Vm.Artist = "The Polkadot Stingray";
        h.Vm.Title = "The Sakasama";
        Assert.Equal(SongMetadataDefaults.ArtistSort("The Polkadot Stingray"), h.Vm.ArtistSort);
        Assert.Equal(SongMetadataDefaults.TitleSort("The Sakasama"), h.Vm.TitleSort);
        Assert.Equal(SongMetadataDefaults.DlcKey("The Polkadot Stingray", "The Sakasama"), h.Vm.DlcKey);

        h.Vm.Title = "An Ice Wall";
        Assert.Equal(SongMetadataDefaults.TitleSort("An Ice Wall"), h.Vm.TitleSort);

        // An edited field stops following.
        h.Vm.TitleSort = "Wall, Ice";
        h.Vm.Title = "Ice Wall II";
        Assert.Equal("Wall, Ice", h.Vm.TitleSort);
    }

    [Fact]
    public async Task Create_StoresOnlyWhatWasAuthored_AndTheAuthorOverridesTheDefault()
    {
        var h = new Harness();
        h.Storage.NextFolder = _tempDir;
        await PickAudioAsync(h);
        h.Vm.Artist = "The Polkadot Stingray";
        h.Vm.Title = "The Sakasama";
        h.Vm.AlbumSort = "Wall, Ice";
        h.Vm.DlcKey = "DCMyOwnKey1";
        h.Vm.Version = "4";
        h.Vm.Charter = "Zed";

        await h.CreateAsync();

        var chart = h.State.ActiveProject!.Chart;
        Assert.Equal("", chart.TitleSort);          // left at its derived value: blank, keeps following
        Assert.Equal("Wall, Ice", chart.AlbumSort); // authored
        Assert.Equal("DCMyOwnKey1", chart.DlcKey);
        Assert.Equal("4", chart.Version);
        Assert.Equal("Zed", chart.Charter);
    }

    [Fact]
    public void ANonLatinMainName_OffersToMoveToTheJapaneseField()
    {
        var h = new Harness();
        Assert.False(h.Vm.HasOriginalScriptOffer);
        Assert.False(h.Vm.ShowJapaneseFields);

        h.Vm.Artist = "藤川千愛";
        h.Vm.Title = "Chiai song";
        Assert.True(h.Vm.HasOriginalScriptOffer);

        h.Vm.MoveToOriginalScriptCommand.Execute(null);

        Assert.Equal("藤川千愛", h.Vm.JapaneseArtist);
        Assert.Equal("", h.Vm.Artist);       // no online name yet: the charter types the Latin one
        Assert.Equal("Chiai song", h.Vm.Title);
        Assert.True(h.Vm.ShowJapaneseFields);
        Assert.False(h.Vm.HasOriginalScriptOffer);
    }

    [Fact]
    public async Task NewProjectWithAudio_OffersTheTuningCorrection()
    {
        var h = new Harness();
        h.Storage.NextFolder = _tempDir;
        var source = Path.Combine(_tempDir, "source.wav");
        File.WriteAllBytes(source, [0]);
        var details = new NewProjectDetails("Band", "Song", "", "", "", "", "", "", null, source);
        var services = new ChartEditDialogServices(h.Editor, new HistoryService(new FakeAppLogger()), h.State, h.Config,
            FakeLocalization.English(), new FakeAppLogger(), FixedChordNamingPolicy.Default);
        var offer = new ReferencePitchOffer(new FixedPitch(-31), services);
        h.Storage.NextOpenFile = source;
        var launcher = h.Launcher(new AnsweringDialogs(details), offer);

        await launcher.OpenAsync();

        Assert.IsType<StatusMessageAction>(h.State.MainDisplayAction);
    }

    private sealed class FixedPitch(double cents) : DotCharter.Services.Audio.Tuning.IReferencePitchService
    {
        public Task<DotCharter.Services.Audio.Tuning.ReferencePitchCheck> MeasureAsync(bool bass, double authoredCentOffset,
            CancellationToken cancellationToken) =>
            Task.FromResult(DotCharter.Services.Audio.Tuning.ReferencePitchCheck.From(
                new DotCharter.Analysis.Tuning.ReferencePitchEstimate(cents, 0.8, 500, 60), authoredCentOffset,
                DotCharter.Services.Editing.Tempo.RecordingAlignment.RecordingAlignmentSource.Mix));
    }

    private sealed class AnsweringDialogs(NewProjectDetails answer) : DotCharter.Presentation.Dialogs.IDialogs
    {
        public bool HasOpenDialog => false;

        public event EventHandler<DotCharter.Presentation.Dialogs.DialogChange>? Changed { add { } remove { } }

        public Task<TResult?> ShowAsync<TContract, TResult>(Action<TContract>? init = null)
            where TContract : class, DotCharter.Presentation.Dialogs.IDialogScreen<TResult> =>
            Task.FromResult((TResult?)(object?)answer);

        public Task<bool> MessageAsync(string title, string message, bool isConfirmation = false) => Task.FromResult(false);

        public bool CloseTop() => false;
    }

    private sealed class Harness
    {
        public Harness(
            Func<string, AudioMetadataResult>? extractor = null,
            PrepareImportAudio? preparer = null)
        {
            var logger = new FakeAppLogger();
            Transport = new TransportViewModel(new FakeAudioPlaybackService(), State, Config, FakeLocalization.KeysOnly());
            var selection = new SelectionService();
            Editor = new ChartEditorViewModel(
                State, Transport, new HistoryService(logger), selection,
                new TempoService(logger), new TrackContextRegistry(State, selection), FakeLocalization.KeysOnly(), FixedChordNamingPolicy.Default);

            Vm = new NewProjectViewModel(Storage, Config, new FakeSources(extractor, Covers), State,
                FakeLocalization.English(), logger, new TestUiDispatcher());
            // Default to a deterministic verbatim copy so the audio-path tests never
            // spawn the real ffmpeg. Tests that exercise baking inject their own fake.
            Creator = new NewProjectCreator(Editor, Transport, State, Session, Storage, Config, Documents,
                new TempoService(logger), new DotCharter.Tone.Infrastructure.Storage.ExportTargetWriter(), logger, preparer ?? DefaultVerbatimPreparer,
                FakeLocalization.English());
        }

        public NewProjectCreator Creator { get; }

        /// <summary>The cover seam: real image work over a scripted picker.</summary>
        public FakeCoverImages Covers { get; } = new();

        /// <summary>File ▸ New project as the app wires it, on these fakes.</summary>
        public NewProjectLauncher Launcher(DotCharter.Presentation.Dialogs.IDialogs dialogs, ReferencePitchOffer? offer = null) =>
            new(dialogs, Creator, Storage, Config, FakeLocalization.English(), State, offer);

        /// <summary>The dialog's Choose audio, awaited.</summary>
        public Task ChangeAudioAsync() => ((IAsyncRelayCommand)Vm.ChangeAudioCommand).ExecuteAsync(null);

        /// <summary>Create as the launcher runs it: the dialog answers, then the creator builds on that
        ///     answer. A refused Create leaves the dialog open and creates nothing.</summary>
        public async Task CreateAsync()
        {
            Vm.CreateCommand.Execute(null);
            if (Vm.Result.IsCompleted && await Vm.Result is { } details) await Creator.CreateAsync(details);
        }

        private sealed class FakeSources(Func<string, AudioMetadataResult>? extractor, DotCharter.Services.Session.CoverArt.ICoverImages covers) : INewProjectSources
        {
            public AudioMetadataResult ReadTags(string audioFilePath) =>
                extractor?.Invoke(audioFilePath) ?? AudioMetadataResult.Empty;

            public Task<OnlineResult<LatinNameSuggestion>> FindLatinNamesAsync(string artist, string title,
                string album, Action<LatinNameSuggestion> onArtist) =>
                Task.FromResult(OnlineResult<LatinNameSuggestion>.Fail(OnlineError.NotConfigured, "offline in tests"));

            public DotCharter.Services.Session.CoverArt.ICoverImages CoverImages => covers;
        }

        // The verbatim-copy fallback the preparer produces when no silence is
        // baked: copies the source to song.<ext> and reports SilenceBaked=false.
        private static ImportAudioResult DefaultVerbatimPreparer(
            string src, string dir, double lead, double trail)
        {
            var name = "song" + Path.GetExtension(src);
            File.Copy(src, Path.Combine(dir, name), overwrite: true);
            return new ImportAudioResult(name, OriginalFileName: null, SilenceBaked: false);
        }

        public ProjectState State { get; } = new();
        public FakeConfigurationService Config { get; } = new();
        public FakeFileStorageService Storage { get; } = new();
        public FakeProjectDocumentService Documents { get; } = new();
        public FakeProjectSessionService Session { get; } = new();
        public TransportViewModel Transport { get; }
        public ChartEditorViewModel Editor { get; }
        public NewProjectViewModel Vm { get; }
    }

    private static string AudioPickerTitle => FakeLocalization.English()["Picker_SelectAudioFile"];
    private static string FolderPickerTitle => FakeLocalization.English()["Picker_SelectProjectFolder"];

    // A tiny valid-ish source audio file so File.Copy has something to copy.
    private string CreateSourceAudio(string fileName)
    {
        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllBytes(path, [0x49, 0x44, 0x33, 1, 2, 3, 4]);
        return path;
    }

    // ---- the audio requirement ------------------------------------------------

    /// <summary>The dialog's Change audio on a fresh source file; the form then holds its names.</summary>
    private async Task PickAudioAsync(Harness h, string fileName = "source.wav")
    {
        h.Storage.NextOpenFile = CreateSourceAudio(fileName);
        await h.ChangeAudioAsync();
        Assert.True(h.Vm.IsFormStage);
    }

    /// <summary>The launcher starts the tag read and returns; wait for it (bounded, not a timing assertion).</summary>
    private static async Task WaitForFormAsync(NewProjectViewModel vm)
    {
        for (var i = 0; i < 500 && !vm.IsFormStage; i++) await Task.Delay(10);
        Assert.True(vm.IsFormStage);
    }

    /// <summary>Shows the given screen: runs the launcher's init on it and answers nothing.</summary>
    private sealed class DialogsShowing(object screen) : DotCharter.Presentation.Dialogs.IDialogs
    {
        public int Shown { get; private set; }

        public bool HasOpenDialog => false;

        public event EventHandler<DotCharter.Presentation.Dialogs.DialogChange>? Changed { add { } remove { } }

        public Task<TResult?> ShowAsync<TContract, TResult>(Action<TContract>? init = null)
            where TContract : class, DotCharter.Presentation.Dialogs.IDialogScreen<TResult>
        {
            Shown++;
            init?.Invoke((TContract)screen);
            return Task.FromResult(default(TResult));
        }

        public Task<bool> MessageAsync(string title, string message, bool isConfirmation = false) => Task.FromResult(false);

        public bool CloseTop() => false;
    }

    /// <summary>
    ///     A chart is timed to its song, so the dialog cannot create a project until an audio
    ///     file is picked. Create is disabled, and even run directly it answers nothing.
    /// </summary>
    [Fact]
    public async Task Create_WithoutAudio_IsDisabled_AndCreatesNothing()
    {
        var h = new Harness();
        h.Storage.NextFolder = _tempDir;
        h.Vm.Artist = "Some Artist";
        h.Vm.Title = "Some Song";

        Assert.False(h.Vm.HasAudio);
        Assert.False(h.Vm.CreateCommand.CanExecute(null));
        await h.CreateAsync();

        Assert.False(h.Vm.Result.IsCompleted);
        Assert.Empty(h.Storage.RequestedTitles);
        Assert.Equal("", h.State.CurrentProjectPath);
        Assert.Null(h.State.ActiveProject);
    }

    [Fact]
    public async Task PickingAudio_EnablesCreate()
    {
        var h = new Harness();
        await PickAudioAsync(h);

        Assert.True(h.Vm.HasAudio);
        Assert.True(h.Vm.CreateCommand.CanExecute(null));
    }

    /// <summary>The creator refuses an answer without audio too, so no other caller can make an empty chart.</summary>
    [Fact]
    public async Task Creator_RefusesDetailsWithoutAudio()
    {
        var h = new Harness();
        h.Storage.NextFolder = _tempDir;

        await h.Creator.CreateAsync(new NewProjectDetails("Some Artist", "Some Song", "", "", "", "", "", "", null, null));

        Assert.Empty(h.Storage.RequestedTitles);
        Assert.Equal("", h.State.CurrentProjectPath);
        Assert.Null(h.State.ActiveProject);
        Assert.Empty(Directory.GetDirectories(_tempDir));
    }

    /// <summary>File ▸ New project opens the audio picker FIRST; the picked file opens the dialog on it.</summary>
    [Fact]
    public async Task NewProject_PicksAudioFirst_ThenOpensTheDialogOnIt()
    {
        var h = new Harness(_ => new AudioMetadataResult("Tag Artist", "Tag Title", "", "", "", "", null));
        h.Storage.NextOpenFile = CreateSourceAudio("source.mp3");
        var dialogs = new DialogsShowing(h.Vm);

        await h.Launcher(dialogs).OpenAsync();
        await WaitForFormAsync(h.Vm);

        Assert.Equal(new[] { AudioPickerTitle }, h.Storage.RequestedTitles);
        Assert.Equal(1, dialogs.Shown);
        Assert.True(h.Vm.HasAudio);
        Assert.Equal("Tag Artist", h.Vm.Artist);
        Assert.Equal("Tag Title", h.Vm.Title);
    }

    /// <summary>Cancelling that first audio picker opens no dialog and creates nothing.</summary>
    [Fact]
    public async Task NewProject_CancellingTheAudioPicker_OpensNothing()
    {
        var h = new Harness();
        h.Storage.NextOpenFile = null;
        var dialogs = new DialogsShowing(h.Vm);

        await h.Launcher(dialogs).OpenAsync();

        Assert.Equal(new[] { AudioPickerTitle }, h.Storage.RequestedTitles);
        Assert.Equal(0, dialogs.Shown);
        Assert.Equal("", h.State.CurrentProjectPath);
    }

    /// <summary>Change audio opens the OS picker straight from the form; the picked file re-reads the tags.</summary>
    [Fact]
    public async Task ChangeAudio_Picked_ReReadsTheTagsIntoTheForm()
    {
        var h = new Harness(path => Path.GetFileName(path).StartsWith("Second", StringComparison.Ordinal)
            ? new AudioMetadataResult("Tag Artist 2", "Tag Title 2", "Tag Album 2", "2021", "", "Rock", null)
            : AudioMetadataResult.Empty);
        await PickAudioAsync(h, "First Band - First Song.wav");
        Assert.Equal("First Band", h.Vm.Artist);

        h.Storage.NextOpenFile = CreateSourceAudio("Second Band - Second Song.wav");
        await h.ChangeAudioAsync();

        Assert.Equal(new[] { AudioPickerTitle, AudioPickerTitle }, h.Storage.RequestedTitles);
        Assert.True(h.Vm.IsFormStage);
        Assert.Equal("Tag Artist 2", h.Vm.Artist);
        Assert.Equal("Tag Title 2", h.Vm.Title);
        Assert.Equal("Tag Album 2", h.Vm.Album);
        Assert.Equal("2021", h.Vm.AlbumYear);
    }

    /// <summary>
    ///     A new project is DIRTY, and it has to say so out loud.
    ///     <para>
    ///         <c>CurrentProjectPath</c> is where the project WILL be written —
    ///         nothing has written it. Until v0.42.2 this read dirty by accident:
    ///         <c>ApplyProject(resetHistory: true)</c> mints a new history root id
    ///         and nobody re-baselined <c>ProjectDirtyTracker</c>, so every replace
    ///         path was stuck dirty. Fixing that for the LOAD paths (a library song
    ///         genuinely has no unsaved changes) would have silently taken the
    ///         close prompt away from this one too, and a new project with a beat
    ///         grid and copied audio is real work to lose.
    ///     </para>
    /// </summary>
    [Fact]
    public async Task Create_MarksTheSessionDirty_BecauseNothingHasWrittenTheProjectYet()
    {
        var h = new Harness();
        h.Storage.NextFolder = _tempDir;
        await PickAudioAsync(h);
        h.Vm.Artist = "Some Artist";
        h.Vm.Title = "Some Song";

        await h.CreateAsync();

        Assert.Equal(1, h.Session.DirtyMarks);
        Assert.Equal(0, h.Session.CleanMarks);
    }

    /// <summary>
    ///     The folder name is DERIVED from artist + title, so the same song
    ///     always lands on the same one — and <c>Directory.CreateDirectory</c> is
    ///     a no-op on an existing folder. Creating over a folder that already
    ///     holds a project therefore pointed the session at its
    ///     <c>project.dcproj</c> (truncated by the first save) and, on the
    ///     audio-backed path, overwrote its working audio outright.
    /// </summary>
    [Fact]
    public async Task Create_WhenTheDerivedFolderAlreadyHoldsAProject_LeavesItAlone()
    {
        var h = new Harness();
        h.Storage.NextFolder = _tempDir;

        var existing = Path.Combine(_tempDir, "Some Artist - Some Song");
        Directory.CreateDirectory(existing);
        File.WriteAllText(Path.Combine(existing, "project.dcproj"), "<project>the earlier one</project>");

        await PickAudioAsync(h);
        h.Vm.Artist = "Some Artist";
        h.Vm.Title = "Some Song";

        await h.CreateAsync();

        Assert.Equal(Path.Combine(_tempDir, "Some Artist - Some Song (2)", "project.dcproj"),
            h.State.CurrentProjectPath);
        Assert.Equal("<project>the earlier one</project>",
            File.ReadAllText(Path.Combine(existing, "project.dcproj")));
    }

    [Fact]
    public async Task Create_WithoutArtistOrTitle_IsRejected()
    {
        var h = new Harness();
        h.Storage.NextFolder = _tempDir;

        await PickAudioAsync(h);
        h.Vm.Artist = "";
        h.Vm.Title = "Something";

        await h.CreateAsync();

        Assert.Equal(new[] { AudioPickerTitle }, h.Storage.RequestedTitles); // no folder picker reached
        Assert.Equal("", h.State.CurrentProjectPath);
        Assert.Equal(0, h.Session.FreeAudioCalls);
    }

    [Fact]
    public async Task Create_CancelingFolderPickerAbortsCreation()
    {
        var h = new Harness();
        h.Storage.NextFolder = null; // user cancels the folder picker

        await PickAudioAsync(h);
        h.Vm.Artist = "A";
        h.Vm.Title = "B";

        await h.CreateAsync();

        Assert.Equal(new[] { AudioPickerTitle, FolderPickerTitle }, h.Storage.RequestedTitles);
        Assert.Equal("", h.State.CurrentProjectPath);
        Assert.Equal(0, h.Session.FreeAudioCalls);
    }

    // ---- audio-first path -----------------------------------------------------

    [Fact]
    public async Task ChangeAudio_CancelledPicker_LeavesTheFormUnchanged()
    {
        var h = new Harness();
        await PickAudioAsync(h, "First Band - First Song.wav");
        h.Vm.Album = "Edited Album";
        h.Storage.NextOpenFile = null; // user cancels the audio picker

        await h.ChangeAudioAsync();

        Assert.Equal(new[] { AudioPickerTitle, AudioPickerTitle }, h.Storage.RequestedTitles);
        Assert.True(h.Vm.IsFormStage);
        Assert.True(h.Vm.HasAudio);
        Assert.True(h.Vm.CreateCommand.CanExecute(null));
        Assert.Equal("First Band", h.Vm.Artist);
        Assert.Equal("First Song", h.Vm.Title);
        Assert.Equal("Edited Album", h.Vm.Album);
    }

    [Fact]
    public async Task ChangeAudio_ExtractsMetadata_PrefillsEditableFields()
    {
        var meta = new AudioMetadataResult(
            "Tag Artist", "Tag Title", "Tag Album", "2019", "2019-05-01", "Metal", null);
        var h = new Harness(_ => meta);
        h.Storage.NextOpenFile = CreateSourceAudio("source.mp3");

        await h.ChangeAudioAsync();

        Assert.True(h.Vm.IsFormStage);
        Assert.Equal("Tag Artist", h.Vm.Artist);
        Assert.Equal("Tag Title", h.Vm.Title);
        Assert.Equal("Tag Album", h.Vm.Album);
        Assert.Equal("2019", h.Vm.AlbumYear);
        Assert.Equal("Metal", h.Vm.Genre);
    }

    [Fact]
    public async Task ChangeAudio_EmptyTags_FallsBackToFilenameHeuristic()
    {
        var h = new Harness(_ => AudioMetadataResult.Empty);
        h.Storage.NextOpenFile = CreateSourceAudio("Some Band - Cool Song.mp3");

        await h.ChangeAudioAsync();

        Assert.True(h.Vm.IsFormStage);
        Assert.Equal("Some Band", h.Vm.Artist);
        Assert.Equal("Cool Song", h.Vm.Title);
    }

    [Fact]
    public async Task Create_WithAudio_AppliesMetadataAndWritesCoverArt()
    {
        var cover = new byte[] { 10, 20, 30, 40, 50 };
        var meta = new AudioMetadataResult(
            "Tag Artist", "Tag Title", "Tag Album", "2019", "2019-05-01", "Metal", cover);
        var h = new Harness(_ => meta);
        h.Storage.NextOpenFile = CreateSourceAudio("source.mp3");
        h.Storage.NextFolder = _tempDir;

        // Audio first…
        await h.ChangeAudioAsync();
        Assert.True(h.Vm.IsFormStage);

        // …then folder + create.
        await h.CreateAsync();

        // Ordering: audio picker, THEN folder picker.
        Assert.Equal(new[] { AudioPickerTitle, FolderPickerTitle }, h.Storage.RequestedTitles);

        var projectDir = Path.Combine(_tempDir, "Tag Artist - Tag Title");
        Assert.True(Directory.Exists(projectDir));
        Assert.Equal(Path.Combine(projectDir, "project.dcproj"), h.State.CurrentProjectPath);

        // Audio copied as song.<ext> and loaded through the session.
        Assert.Equal("song.mp3", h.State.CurrentAudioFileName);
        Assert.True(File.Exists(Path.Combine(projectDir, "song.mp3")));
        Assert.Contains(Path.Combine(projectDir, "song.mp3"), h.Session.LoadedAudioFiles);

        // All six metadata fields land on the chart.
        var chart = h.State.ActiveProject!.Chart;
        Assert.Equal("Tag Title", chart.SongName);
        Assert.Equal("Tag Artist", chart.Artist);
        Assert.Equal("Tag Album", chart.AlbumName);
        Assert.Equal("2019", chart.AlbumYear);
        Assert.Equal("2019-05-01", chart.ReleaseDate);
        Assert.Equal("Metal", chart.Genre);

        // Cover art written into the folder and referenced by the chart.
        var coverPath = Path.Combine(projectDir, "cover.png");
        Assert.True(File.Exists(coverPath));
        Assert.Equal(cover, File.ReadAllBytes(coverPath));
        Assert.Equal("cover.png", chart.CoverArtPath);
    }

    [Fact]
    public async Task Create_WithAudio_FailedExtraction_StillAdvancesUsingFilename()
    {
        var h = new Harness(_ => throw new InvalidOperationException("ffprobe blew up"));
        h.Storage.NextOpenFile = CreateSourceAudio("Broken Band - Broken Song.flac");
        h.Storage.NextFolder = _tempDir;

        await h.ChangeAudioAsync();

        // A throwing extractor degrades to filename-derived fields, still on the form.
        Assert.True(h.Vm.IsFormStage);
        Assert.Equal("Broken Band", h.Vm.Artist);
        Assert.Equal("Broken Song", h.Vm.Title);

        await h.CreateAsync();

        var projectDir = Path.Combine(_tempDir, "Broken Band - Broken Song");
        Assert.True(Directory.Exists(projectDir));
        Assert.Equal("song.flac", h.State.CurrentAudioFileName);
        Assert.False(File.Exists(Path.Combine(projectDir, "cover.png")));
        Assert.Equal("", h.State.ActiveProject!.Chart.CoverArtPath);
    }

    // ---- silence baking / timeline offset -------------------------------------

    [Fact]
    public async Task Create_WithAudio_SilenceBaked_UsesSongOggAndKeepsBeatGridOffset()
    {
        double? capturedLead = null, capturedTrail = null;
        // Fake a successful bake: song.ogg working audio + preserved original.
        var h = new Harness(
            extractor: _ => AudioMetadataResult.Empty,
            preparer: (src, _, lead, trail) =>
            {
                capturedLead = lead;
                capturedTrail = trail;
                return new ImportAudioResult("song.ogg", "original" + Path.GetExtension(src), SilenceBaked: true);
            });
        h.Storage.NextOpenFile = CreateSourceAudio("Band - Song.mp3");
        h.Storage.NextFolder = _tempDir;

        // Defaults: pad on, 10 s lead + 2 s trail.
        h.Config.AppConfig.PadSilenceOnNewProject = true;
        h.Config.AppConfig.LeadingSilenceSeconds = 10.0;
        h.Config.AppConfig.TrailingSilenceSeconds = 2.0;

        await h.ChangeAudioAsync();
        // A padded song is longer than the audio; give the beat generator a length.
        h.State.TotalAudioLengthMs = 60_000;

        await h.CreateAsync();

        // The configured lead/trail reached the preparer as SECONDS.
        Assert.Equal(10.0, capturedLead);
        Assert.Equal(2.0, capturedTrail);

        // Baked ⇒ the working audio is song.ogg (loaded through the session).
        Assert.Equal("song.ogg", h.State.CurrentAudioFileName);
        var projectDir = Path.Combine(_tempDir, "Band - Song");
        Assert.Contains(Path.Combine(projectDir, "song.ogg"), h.Session.LoadedAudioFiles);

        // Beat 0 sits at the leading boundary (10 s) — the offset is NOT double
        // counted; GenerateInitialBeats still received exactly leadingMs.
        Assert.True(h.Editor.Beats.Count > 1);
        Assert.Equal(10_000.0, h.Editor.Beats[0].Time, 3);

        // The baked leading amount is recorded on the chart (EOF convention).
        Assert.Equal(10_000.0, h.State.ActiveProject!.Chart.MainAudioOffsetAdded, 3);
    }

    [Fact]
    public async Task Create_WithAudio_BakeFallback_CopiesVerbatimAndStillShiftsGrid()
    {
        // Fake the fallback: no ffmpeg / encode failed ⇒ verbatim song.<ext>.
        var h = new Harness(
            extractor: _ => AudioMetadataResult.Empty,
            preparer: (src, dir, _, _) =>
            {
                var name = "song" + Path.GetExtension(src);
                File.Copy(src, Path.Combine(dir, name), overwrite: true);
                return new ImportAudioResult(name, OriginalFileName: null, SilenceBaked: false);
            });
        h.Storage.NextOpenFile = CreateSourceAudio("Band - Song.mp3");
        h.Storage.NextFolder = _tempDir;
        h.Config.AppConfig.PadSilenceOnNewProject = true;
        h.Config.AppConfig.LeadingSilenceSeconds = 10.0;
        h.Config.AppConfig.TrailingSilenceSeconds = 2.0;

        await h.ChangeAudioAsync();
        h.State.TotalAudioLengthMs = 60_000;

        await h.CreateAsync();

        // Fallback ⇒ verbatim copy keeps the source extension.
        Assert.Equal("song.mp3", h.State.CurrentAudioFileName);
        Assert.True(File.Exists(Path.Combine(_tempDir, "Band - Song", "song.mp3")));

        // The grid is STILL shifted by the leading amount (today's behaviour).
        Assert.Equal(10_000.0, h.Editor.Beats[0].Time, 3);

        // Not baked ⇒ no offset recorded (the audio on disk is unpadded).
        Assert.Equal(0.0, h.State.ActiveProject!.Chart.MainAudioOffsetAdded, 3);
    }

    [Fact]
    public async Task Create_WithAudio_PadSilenceOff_NoShiftNoOffset()
    {
        var h = new Harness(extractor: _ => AudioMetadataResult.Empty);
        h.Storage.NextOpenFile = CreateSourceAudio("Band - Song.mp3");
        h.Storage.NextFolder = _tempDir;
        h.Config.AppConfig.PadSilenceOnNewProject = false;

        await h.ChangeAudioAsync();
        h.State.TotalAudioLengthMs = 60_000;

        await h.CreateAsync();

        // Off ⇒ verbatim copy, and the beat grid starts at 0 (no shift).
        Assert.Equal("song.mp3", h.State.CurrentAudioFileName);
        Assert.Equal(0.0, h.Editor.Beats[0].Time, 3);
        Assert.Equal(0.0, h.State.ActiveProject!.Chart.MainAudioOffsetAdded, 3);
    }

    // ---- pure filename heuristic ----------------------------------------------

    [Theory]
    [InlineData("Polyphia - Playing God.mp3", "Polyphia", "Playing God")]
    [InlineData("Some Band - Cool Song.flac", "Some Band", "Cool Song")]
    [InlineData("A - B - C.mp3", "A", "B - C")] // split on the FIRST separator
    [InlineData("  Spaced Band  -  Spaced Song  .ogg", "Spaced Band", "Spaced Song")]
    [InlineData("JustATitle.wav", "", "JustATitle")]
    [InlineData("no-separator-dashes.mp3", "", "no-separator-dashes")]
    [InlineData("", "", "")]
    public void ParseArtistTitleFromFileName_HandlesConventions(string fileName, string artist, string title)
    {
        var (parsedArtist, parsedTitle) = NewProjectCreator.ParseArtistTitleFromFileName(fileName);
        Assert.Equal(artist, parsedArtist);
        Assert.Equal(title, parsedTitle);
    }

    [Fact]
    public void ParseArtistTitleFromFileName_StripsDirectoryAndExtension()
    {
        var path = Path.Combine("C:", "music", "Polyphia - Playing God.flac");
        var (artist, title) = NewProjectCreator.ParseArtistTitleFromFileName(path);
        Assert.Equal("Polyphia", artist);
        Assert.Equal("Playing God", title);
    }

    // ── a second song in one open starts from nothing ─────────────────────────

    [Fact]
    public void Conforms_to_its_contract()
    {
        var h = new Harness();
        Assert.Empty(DotCharter.Tests.Presentation.ContractConformanceTests.Violations(
            typeof(DotCharter.Presentation.Contracts.Dialogs.INewProjectScreen), h.Vm));
    }

    [Fact]
    public void A_fresh_dialog_opens_on_the_tag_read_with_an_empty_form()
    {
        var h = new Harness();

        Assert.True(h.Vm.IsExtracting);
        Assert.False(h.Vm.IsFormStage);
        Assert.Equal("", h.Vm.Artist);
        Assert.Equal("", h.Vm.JapaneseArtist);
        Assert.False(h.Vm.HasNameSuggestion);
    }

    /// <summary>The one-button in-dialog chooser is gone for good: no stage, member or command leads back to it.</summary>
    [Fact]
    public async Task The_chooser_screen_cannot_be_reached()
    {
        NewProjectStage[] onlyStages = [NewProjectStage.Extracting, NewProjectStage.Form];
        Assert.Equal(onlyStages, Enum.GetValues<NewProjectStage>());
        var members = typeof(DotCharter.Presentation.Contracts.Dialogs.INewProjectScreen).GetMembers().Select(m => m.Name).ToArray();
        Assert.DoesNotContain(members, name => name.Contains("Chooser", StringComparison.Ordinal) ||
                                               name is "BackCommand" or "ChooseAudioCommand" or "AcceptedAudioFormats");

        var h = new Harness();
        var stages = new List<NewProjectStage> { h.Vm.Stage };
        h.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(NewProjectViewModel.Stage)) stages.Add(h.Vm.Stage); };
        await PickAudioAsync(h, "First Band - First Song.wav");
        h.Storage.NextOpenFile = null;
        await h.ChangeAudioAsync();
        await PickAudioAsync(h, "Second Band - Second Song.wav");

        Assert.All(stages, stage => Assert.True(stage is NewProjectStage.Extracting or NewProjectStage.Form));
        Assert.Equal(NewProjectStage.Form, stages[^1]);
    }

    [Fact]
    public async Task Cancel_answers_nothing_and_creates_nothing()
    {
        var h = new Harness();
        h.Vm.CancelCommand.Execute(null);

        Assert.Null(await h.Vm.Result);
        Assert.Equal("", h.State.CurrentProjectPath);
    }
}
