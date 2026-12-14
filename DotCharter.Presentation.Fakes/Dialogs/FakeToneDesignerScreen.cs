using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;

namespace DotCharter.Presentation.Fakes.Dialogs;

/// <summary>A services-free <see cref="IToneDesignerScreen" />; Done answers true.</summary>
public sealed class FakeToneDesignerScreen : FakeDialog<bool>, IToneDesignerScreen
{
    private IProjectTone? _selectedTone;
    private bool _isPreviewOn;

    private FakeToneDesignerScreen(IReadOnlyList<(string Key, string Name)> tones, IReadOnlyList<(string Name, string Type)> arrangements,
        IReadOnlyList<(string Key, string Name)> imported, string status = "", bool canPreview = true, string undefinedSlot = "")
    {
        ProjectTones = [.. tones.Select(t => new Tone(t.Key, t.Name))];
        _selectedTone = ProjectTones.FirstOrDefault();
        // The first arrangement uses every tone (and the undefined one, when named); the others only the first.
        Arrangements =
        [
            .. arrangements.Select((a, i) =>
                new Row(a.Name, a.Type, tones, i == 0 ? tones.Count : Math.Min(1, tones.Count), i == 0 ? undefinedSlot : ""))
        ];
        ImportedTones = [.. imported.Select(t => new Imported(t.Key, t.Name))];
        ImportStatus = status;
        CanPreview = canPreview;
        Editor = new FakeToneEditor(_selectedTone?.Key ?? "", _selectedTone?.Name ?? "");
        static ICommand Idle() => new RelayCommand(() => { });
        AddToneCommand = Idle();
        DuplicateToneCommand = HasSelectedTone ? Idle() : Disabled();
        DeleteToneCommand = HasSelectedTone ? Idle() : Disabled();
        ImportCommand = Idle();
        ExportToneCommand = HasSelectedTone ? Idle() : Disabled();
        AddAllImportedCommand = Idle();
        ImportFromToneRigCommand = Idle();
        ProjectSearch = new FakeSearch(Idle());
        AddImportedToProjectCommand = new RelayCommand<IImportedTone>(_ => { });
        UndoCommand = Disabled();
        RedoCommand = Disabled();
        CloseCommand = Answer(true);
    }

    public static IReadOnlyList<FakeVariant<IToneDesignerScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText),
        new(FakeVariantNames.Full, Full),
        new("PackageReaderOff", PackageReaderOff)
    ];

    public static FakeToneDesignerScreen Default() => new(
        [("clean_verse", "Clean verse"), ("crunch_chorus", "Crunch chorus"), ("lead_solo", "Lead solo")],
        [("Lead", "Lead"), ("Rhythm", "Rhythm")], []);

    /// <summary>A project with no tones and no instrumental arrangement: the rail says so, the editor asks for a tone.</summary>
    public static FakeToneDesignerScreen Empty() => new([], [], []);

    public static FakeToneDesignerScreen LongText() => new(
        [("verzerrter_leadsound_mit_hall", "Verzerrter Leadsound mit langem Hall und Verzögerung"), ("クリーン", "クリーンなアルペジオ（コーラス付き）")],
        [("Leadgitarre (alternative Stimmung)", "Lead"), ("リズムギター", "Rhythm")],
        [("importierter_ton", "Importierter Ton aus einem anderen Paket")],
        status: "3 Töne erzeugt. 1 übersprungen, weil der Name schon existiert. Der Abschnitt klingt verzerrt und mittenbetont.",
        canPreview: false);

    public static FakeToneDesignerScreen Full() => new(
        [.. Enumerable.Range(1, 12).Select(i => ($"tone_{i}", $"Tone {i}"))],
        [("Lead", "Lead"), ("Rhythm", "Rhythm"), ("Bass", "Bass"), ("Alt. lead", "Lead")],
        [("imported_clean", "Imported clean"), ("imported_drive", "Imported drive")],
        status: "Imported 2 tone definitions.",
        undefinedSlot: "old_lead_dist");

    /// <summary>A build that cannot read game packages: the import tip leaves packages out.</summary>
    public static FakeToneDesignerScreen PackageReaderOff()
    {
        var screen = Default();
        screen.ImportTip = "Reads a tone file or a DLC Builder project.";
        return screen;
    }

    /// <summary>This screen with "In the game" greyed for want of a chart.</summary>
    public FakeToneDesignerScreen WithToneExportUnavailable()
    {
        ToneExport = FakeExportPreview.ToneUnavailable();
        return this;
    }

    /// <summary>
    ///     This screen with the "from tone rig" review open over it, a stand-in and a left-out pedal.
    ///     Not a <see cref="Variants" /> entry: the review is modal, so it covers the footer every
    ///     variant is graded on; <c>RigToneImportReviewUiPerfSmokeTests</c> lays it out instead.
    /// </summary>
    public FakeToneDesignerScreen WithRigImportOpen()
    {
        RigImport = FakeRigToneImportReview.WithLosses();
        return this;
    }

    public IReadOnlyList<IProjectTone> ProjectTones { get; }
    public bool HasProjectTones => ProjectTones.Count > 0;

    public IProjectTone? SelectedTone
    {
        get => _selectedTone;
        set => SetProperty(ref _selectedTone, value);
    }

    public bool HasSelectedTone => SelectedTone is not null;
    public IToneEditor Editor { get; }
    private bool CanPreview { get; }
    public string ToneActionUnavailableReason => !CanPreview ? "Preview needs the audio engine's tone rig." : "";
    public bool HasToneActionUnavailableReason => ToneActionUnavailableReason.Length > 0;
    public bool CanPreviewNow => CanPreview && HasSelectedTone;
    public bool IsPreviewOn { get => _isPreviewOn; set => SetProperty(ref _isPreviewOn, value); }
    public IToneDesignerPreviewTargets PreviewTargets { get; } = new Targets();
    public IToneSoundSummaryCard SoundSummary { get; } = new SoundCard();
    public IToneDesignerPlayBars PlayBars { get; } = DotCharter.Presentation.Screens.Dialogs.NoPlayBars.Instance;
    public IReadOnlyList<IToneArrangementRow> Arrangements { get; }
    public bool HasArrangements => Arrangements.Count > 0;
    public IReadOnlyList<IImportedTone> ImportedTones { get; }
    public bool HasImportedTones => ImportedTones.Count > 0;
    public event EventHandler? ImportedTonesListed { add { } remove { } }
    public string ImportStatus { get; }
    public ICommand AddToneCommand { get; }
    public ICommand DuplicateToneCommand { get; }
    public ICommand DeleteToneCommand { get; }
    public void EndEditGesture(bool leavingField = false)
    {
    }

    public ICommand UndoCommand { get; }
    public ICommand RedoCommand { get; }
    public ICommand ImportCommand { get; }
    public string ImportTip { get; private set; } = "Reads a package, a tone file or a DLC Builder project.";
    public ICommand ExportToneCommand { get; }
    public ICommand AddImportedToProjectCommand { get; }
    public ICommand AddAllImportedCommand { get; }
    public ICommand ImportFromToneRigCommand { get; }
    public IToneProjectSearch ProjectSearch { get; }
    public IRigToneImportReview? RigImport { get; private set; }
    public IExportPreview ToneExport { get; private set; } = FakeExportPreview.ToneSample();
    public ICommand CloseCommand { get; }

    private sealed record Choice(string DisplayName) : IToneChoice;

    /// <summary>No tonelab session: the DotCharter rig is the target, Rocksmith is disabled with its reason.</summary>
    /// <summary>A measured crunch tone: a mid hump, a falling top end, one overdrive and a chorus.</summary>
    private sealed class SoundCard : ObservableObject, IToneSoundSummaryCard
    {
        public IReadOnlyList<double> EqCurveDb { get; } =
            [-9, -6, -4, -2.5, -1.5, -1, -0.5, 0, 0.5, 1.5, 3, 4, 4.5, 3.5, 2, 0.5, -1, -3, -6, -9, -13, -17, -21, -25, -28, -30];

        public string EqRangeText => "EQ 40 Hz - 16 kHz";
        public bool IsReady => true;
        public string StatusText => "";
        public bool HasStatus => false;
        public string GainText => "+21.5 dB";
        public string DriveText => "overdrive +38 %, amp +11 %";
        public string ModulationText => "chorus depth 40 % mix 30 %";
        public string EchoText => "None";
    }

    private sealed class Targets : ObservableObject, IToneDesignerPreviewTargets
    {
        public bool IsClone { get => true; set { } }
        public bool IsInGame { get => false; set { } }
        public bool CanUseInGame => false;
        public string InGameUnavailableReason => "In-game unavailable: start Rocksmith with tonelab, then Reconnect.";
        public bool HasInGameUnavailableReason => true;
        public string InGameLoadFailure => "";
        public bool HasInGameLoadFailure => false;
        public ICommand ReconnectCommand { get; } = new RelayCommand(() => { });
        public bool CanLaunch => false;
        public ICommand LaunchCommand { get; } = new RelayCommand(() => { });
        public string AsioNote => "";
        public bool HasAsioNote => false;
        public string Status => "";
        public bool HasStatus => false;
    }

    private sealed class Tone(string key, string name) : ObservableObject, IProjectTone
    {
        public string Key { get; } = key;
        public string Name { get; } = name;
    }

    private sealed class FakeSearch(ICommand command) : ObservableObject, IToneProjectSearch
    {
        public string Text { get; set; } = "";

        public ICommand Command { get; } = command;

        public ObservableCollection<IImportedTone> Results { get; } = [];

        public bool HasResults => false;

        public string Status => "";

        public bool HasStatus => false;
    }

    private sealed record Imported(string Key, string Name) : IImportedTone
    {
        public string Detail => "";
    }

    /// <summary>The first "ticked" tones are ticked, the first one starred; a named
    /// "undefined" key is ticked with no body. Past 5 tones the Extended Range note shows, with a refusal beside it.</summary>
    private sealed class Row : ObservableObject, IToneArrangementRow
    {
        public Row(string name, string type, IReadOnlyList<(string Key, string Name)> tones, int ticked, string undefined)
        {
            Name = name;
            TypeLabel = ArrangementTypeLabel.For(name, type);
            List<IToneArrangementMark> marks = [.. tones.Select((t, i) => new Mark(t.Key, t.Name, false, i < ticked, i == 0, FakeSlot(i, ticked)))];
            if (undefined.Length > 0) marks.Add(new Mark(undefined, undefined, true, true, false, ""));
            Tones = marks;
            var count = marks.Count(m => m.IsTicked);
            ToneCountText = count == 1 ? $"{name}: 1 tone" : $"{name}: {count} tones";
            if (count <= 5) return;
            ExtendedRangeNote = $"Switches between {count} tones. Without the Extended Range mod only the first 5 switch in the game.";
            RefusalNote = $"{tones[0].Key} stays ticked: it is the default tone. Star another tone first.";
        }

        public string Name { get; }
        public string TypeLabel { get; }
        public string ToneCountText { get; }
        public string ExtendedRangeNote { get; } = "";
        public bool HasExtendedRangeNote => ExtendedRangeNote.Length > 0;
        public string RefusalNote { get; } = "";
        public bool HasRefusalNote => RefusalNote.Length > 0;
        public IReadOnlyList<IToneArrangementMark> Tones { get; }
    }

    /// <summary>The first ticked tone is Base, the next ones Slot A, B and so on.</summary>
    private static string FakeSlot(int index, int ticked) =>
        index >= ticked ? "" : index == 0 ? "Base" : $"Slot {(char)('A' + index - 1)}";

    private sealed class Mark(string key, string name, bool undefined, bool ticked, bool isDefault, string slot)
        : ObservableObject, IToneArrangementMark
    {
        public string SlotText { get; } = slot;
        public bool HasSlot => SlotText.Length > 0;
        public string Key { get; } = key;
        public string Name { get; } = name;
        public bool IsUndefined { get; } = undefined;
        public bool IsTicked { get; set; } = ticked;
        public bool IsDefault { get; set; } = isDefault;
    }

    private sealed class Knob(string name, double value, string text, IReadOnlyList<string>? options = null) : ObservableObject, IToneKnob
    {
        public string DisplayName { get; } = name;
        public double Minimum => 0;
        public double Maximum => 100;
        public double Step => 1;
        public bool IsEnum => EnumOptions.Count > 0;
        public IReadOnlyList<string> EnumOptions { get; } = options ?? [];
        public double Value { get; set; } = value;
        public int EnumIndex { get; set; }
        public string ValueText { get; } = text;
    }

    private sealed class GearSlot(string label, IReadOnlyList<IToneChoice> options, int picked, IReadOnlyList<IToneKnob> knobs)
        : ObservableObject, IToneGearSlot
    {
        public string Label { get; } = label;
        public IReadOnlyList<IToneChoice> Options { get; } = options;
        public IToneChoice SelectedOption { get; set; } = options[picked];
        public bool HasGear => SelectedOption.DisplayName != "(empty)";
        public string GearDisplayName => SelectedOption.DisplayName;
        public IReadOnlyList<IToneKnob> Knobs { get; } = knobs;
        public bool HasKnobs => Knobs.Count > 0;
        public bool ShowNoKnobsHint => HasGear && Knobs.Count == 0;
    }

    private sealed class FakeToneEditor : ObservableObject, IToneEditor
    {
        public FakeToneEditor(string key, string name)
        {
            EditKey = key;
            EditName = name;
            DescriptorOptions = [new Choice("None"), new Choice("Clean"), new Choice("Distortion"), new Choice("Chorus"), new Choice("Delay")];
            Descriptor1 = DescriptorOptions[1];
            Descriptor2 = DescriptorOptions[3];
            Descriptor3 = DescriptorOptions[0];
            IReadOnlyList<IToneChoice> amps = [new Choice("Amp_TW40"), new Choice("Amp_Marshall Plexi 1959")];
            IReadOnlyList<IToneChoice> pedals = [new Choice("(empty)"), new Choice("Pedal_Chorus"), new Choice("Pedal_Tube Screamer")];
            GearSlots =
            [
                new GearSlot("Amp", amps, 0,
                [
                    new Knob("Gain", 35, "35%"), new Knob("Bass", 50, "50%"), new Knob("Mid", 60, "60%"),
                    new Knob("Treble", 55, "55%"), new Knob("Channel", 0, "Clean", ["Clean", "Drive"])
                ]),
                new GearSlot("Cabinet", [new Choice("Cab_2x12 Open")], 0, []),
                .. Enumerable.Range(1, 4).Select(i => new GearSlot($"Pre {i}", pedals, i == 1 ? 1 : 0, [])),
                .. Enumerable.Range(1, 4).Select(i => new GearSlot($"Loop {i}", pedals, 0, [])),
                .. Enumerable.Range(1, 4).Select(i => new GearSlot($"Rack {i}", [new Choice("(empty)")], 0, []))
            ];
            SelectedGearSlot = GearSlots[0];
        }

        public string EditKey { get; set; }
        public string EditName { get; set; }
        public string KeyError => "";
        public bool HasKeyError => false;
        public double VolumeAttenuation { get; set; } = 12;
        public double VolumeAttenuationMin => 0.1;
        public double VolumeAttenuationMax => 30;
        public IReadOnlyList<IToneChoice> DescriptorOptions { get; }
        public IToneChoice Descriptor1 { get; set; }
        public IToneChoice Descriptor2 { get; set; }
        public IToneChoice Descriptor3 { get; set; }
        public IReadOnlyList<IToneGearSlot> GearSlots { get; }
        public IToneGearSlot? SelectedGearSlot { get; set; }
        public string GearMoveNote => "";
        public bool HasGearMoveNote => false;
        public bool CanMoveGear(IToneGearSlot from, IToneGearSlot to) => false;
        public bool MoveGear(IToneGearSlot from, IToneGearSlot to) => false;
        public bool MoveGearBy(IToneGearSlot from, int direction) => false;
    }
}
