using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Fretboard;
using DotCharter.Core.Labels;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Fakes.Dialogs;

/// <summary>A services-free <see cref="IArrangementSettingsScreen" />; Save answers true.</summary>
public sealed class FakeArrangementSettingsScreen : FakeDialog<bool>, IArrangementSettingsScreen
{
    private static readonly string[] Derived =
    [
        "Bends", "Slides", "Unpitched slides", "Hammer-ons / pull-offs", "Tapping", "Vibrato", "Tremolo",
        "Sustain", "Palm mutes", "Fret-hand mutes", "Harmonics", "Pinch harmonics", "Slap / pop",
        "Power chords", "Drop D power chords", "Barre chords", "Open chords", "Non-standard chords",
        "Double stops", "Fifths and octaves"
    ];

    private static readonly string[] Authored = ["Finger picking", "Two-finger picking", "Pick direction", "Syncopation"];

    private FakeArrangementSettingsScreen(string name, ArrangementType type, int capo, int[] steps, string preset,
        bool hasScrollSpeed = false, bool overrideDerived = false, int setFlags = 3,
        string[]? derivedLabels = null, string[]? authoredLabels = null)
    {
        Name = name;
        Type = type;
        Capo = capo;
        Strings = steps.Length;
        TuningPreset = preset;
        TuningPresets = PresetsFor(steps.Length, type == ArrangementType.Bass);
        var labels = TuningUtilities.GetStringLabels(steps.Length);
        TuningOffsets = [.. steps.Select((s, i) => new TuningRow(s, labels[i],
            () => DisplayNote(i), $"String {steps.Length - i} ({labels[i]}), half steps", RefreshNotes))];
        PathOptions = [new Path("Automatic (from the type)"), new Path("Lead"), new Path("Rhythm"), new Path("Any"), new Path("Bass")];
        SelectedPath = PathOptions[0];
        HasScrollSpeed = hasScrollSpeed;
        OverrideDerivedFlags = overrideDerived;
        DerivedFlags = [.. (derivedLabels ?? Derived).Select((l, i) => new Flag(l, i < setFlags))];
        AuthoredFlags = [.. (authoredLabels ?? Authored).Select((l, i) => new Flag(l, i == 0))];
        SaveCommand = Answer(true);
        CancelCommand = Answer(false);
    }

    public static IReadOnlyList<FakeVariant<IArrangementSettingsScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText),
        new(FakeVariantNames.Full, Full)
    ];

    /// <summary>A lead in Drop D with a capo.</summary>
    public static FakeArrangementSettingsScreen Default() =>
        new("Lead", ArrangementType.Lead, 2, [-2, 0, 0, 0, 0, 0], "Drop D");

    /// <summary>A new arrangement: E standard, nothing derived yet.</summary>
    public static FakeArrangementSettingsScreen Empty() =>
        new("Arrangement 2", ArrangementType.Lead, 0, [0, 0, 0, 0, 0, 0], "E Standard", setFlags: 0);

    /// <summary>German name and flag labels, the longest copy the dialog carries.</summary>
    public static FakeArrangementSettingsScreen LongText() =>
        new("Leadgitarre (alternative Stimmung, zweite Fassung)", ArrangementType.Rhythm, 0, [-2, -2, -2, -2, -2, -2],
            "D Standard", derivedLabels:
            [
                "Saitenziehen", "Slides", "Tonlose Slides", "Hammer-ons / Pull-offs", "Tapping", "Vibrato",
                "Tremolo", "Ausklingen", "Handballendämpfung", "Greifhanddämpfung", "Flageoletts",
                "Gezupfte Flageoletts", "Slap / Pop", "Powerchords", "Drop-D-Powerchords", "Barrégriffe",
                "Offene Akkorde", "Nicht-Standard-Akkorde", "Doppelgriffe", "Quinten und Oktaven"
            ], authoredLabels: ["Fingerpicking", "Zwei-Finger-Anschlag", "Anschlagsrichtung", "Synkopierung"]);

    /// <summary>A seven-string in Drop A (the picker names it for seven strings), a scroll speed
    ///     set, the derived flags pinned.</summary>
    public static FakeArrangementSettingsScreen Full() =>
        new("Rhythm", ArrangementType.Rhythm, 5, [-2, 0, 0, 0, 0, 0, 0], "Drop D",
            hasScrollSpeed: true, overrideDerived: true, setFlags: 14);

    public string Name { get; set; }

    public ArrangementType Type { get; set; }

    public IReadOnlyList<ArrangementType> ArrangementTypes { get; } =
        [ArrangementType.Lead, ArrangementType.Rhythm, ArrangementType.Bass];

    public ArrangementSubtype Subtype { get; set; } = ArrangementSubtype.Main;

    public IReadOnlyList<ArrangementSubtype> ArrangementSubtypes { get; } = Enum.GetValues<ArrangementSubtype>();

    public int Capo { get; set; }

    public double CentOffset { get; set; }

    public int Strings { get; set; }

    public string TuningPreset { get; set; }

    public IReadOnlyList<ITuningPresetOption> TuningPresets { get; }

    public IReadOnlyList<ITuningStep> TuningOffsets { get; }

    public IReadOnlyList<IArrangementPathOption> PathOptions { get; }

    public IArrangementPathOption? SelectedPath { get; set; }

    public bool HasScrollSpeed { get; set; }

    public double ScrollSpeed { get; set; } = 1.3;

    public bool IsBass => Type == ArrangementType.Bass;

    public bool PickedBass { get; set; }

    public IReadOnlyList<IArrangementFlag> AuthoredFlags { get; }

    public bool OverrideDerivedFlags { get; set; }

    public IReadOnlyList<IArrangementFlag> DerivedFlags { get; }

    public IReferencePitchPanel ReferencePitch { get; } = new FakeReferencePitch();

    public ICommand SaveCommand { get; }

    public ICommand CancelCommand { get; }

    private string DisplayNote(int index) =>
        TuningDisplayNames.For(TuningOffsets.Count, TuningOffsets.Select(row => row.Step).ToArray(), IsBass)[index];

    private void RefreshNotes()
    {
        foreach (var row in TuningOffsets.OfType<TuningRow>()) row.RefreshNote();
    }

    /// <summary>A measured song 15 cents sharp of a chart at A440, with the correction offered.</summary>
    private sealed class FakeReferencePitch : ObservableObject, IReferencePitchPanel
    {
        public string StatusText =>
            "Measured 443.8 Hz, 15 cents sharp of A440 (confidence 92%)";

        public bool HasSuggestion => true;

        public string ApplyLabel => "Correct by 15 cents";

        public ICommand MeasureCommand { get; } = new RelayCommand(() => { });

        public ICommand ApplyCommand { get; } = new RelayCommand(() => { });
    }

    private sealed class TuningRow(int step, string label, Func<string> note, string accessibleName, Action changed) : ObservableObject, ITuningStep
    {
        private int _step = step;

        public int Step
        {
            get => _step;
            set
            {
                if (SetProperty(ref _step, value)) changed();
            }
        }

        public void RefreshNote() => OnPropertyChanged(nameof(ResultingNote));

        public string StringLabel { get; } = label;

        public string ResultingNote => note();

        public string AccessibleName { get; } = accessibleName;
    }

    private sealed record Path(string Label) : IArrangementPathOption;

    private sealed class PresetOption(string key, string label) : ObservableObject, ITuningPresetOption
    {
        public string Key { get; } = key;

        public string Label { get; } = label;
    }

    /// <summary>The picker's labels for <paramref name="strings" />, as the real screen names them:
    ///     the instrument's name for the tuning and the notes beside it.</summary>
    private static ITuningPresetOption[] PresetsFor(int strings, bool bass)
    {
        (string Key, int Shift, int Drop)[] rules =
        [
            ("E Standard", 0, 0), ("Drop D", 0, -2), ("Eb Standard", -1, 0), ("D Standard", -2, 0), ("Drop C", -2, -2)
        ];
        var options = rules.Select(rule =>
        {
            var offsets = ExtendedRangeTunings.StandardOffsets(strings, bass).Select(step => step + rule.Shift).ToArray();
            offsets[0] += rule.Drop;
            var notes = string.Join(" ", TuningDisplayNames.For(strings, offsets, bass));
            var name = TuningNameResolver.ResolveFromOffsets(strings, offsets);
            return (ITuningPresetOption)new PresetOption(rule.Key, name is null ? notes : $"{name} ({notes})");
        });
        return [.. options, new PresetOption("Custom", "Custom")];
    }

    private sealed class Flag(string label, bool isSet) : ObservableObject, IArrangementFlag
    {
        public string Label { get; } = label;

        public bool IsSet { get; set; } = isSet;
    }
}
