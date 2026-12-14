using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>A chord's name and its Arpeggio and Double-stop options, staged in the same pending edits as its frets, so the
///     footer lists them and Apply writes them with the grip.</summary>
public sealed partial class InspectorSoundOptions(PendingSoundEdits edits) : ObservableObject
{
    private static readonly PendingKey NameKey = new(PendingFields.Name, null);
    private static readonly PendingKey ArpeggioKey = new(PendingFields.Arpeggio, null);
    private static readonly PendingKey DoubleStopKey = new(PendingFields.DoubleStop, null);
    private SoundSnapshot _sound = SoundSnapshot.Nothing;

    /// <summary>The typed name, written when <see cref="HasName" />.</summary>
    public string NameDraft { get; private set; } = "";

    public bool HasName => edits.IsStaged(NameKey);

    public bool IsArpeggio => edits.Value(ArpeggioKey) == 1;

    public bool IsDoubleStop => edits.Value(DoubleStopKey) == 1;

    /// <summary>The name to show: the typed one while it is staged, else <paramref name="chart" />.</summary>
    public string Name(string chart) => HasName ? NameDraft : chart;

    /// <summary>The baseline values of a new sound.</summary>
    public IEnumerable<KeyValuePair<PendingKey, int?>> Load(SoundSnapshot sound)
    {
        _sound = sound;
        NameDraft = sound.Name;
        if (sound.Kind != SoundKind.Chord) return [];
        return
        [
            new(ArpeggioKey, sound.Arpeggio ? 1 : 0), new(DoubleStopKey, sound.DoubleStop ? 1 : 0), new(NameKey, 0)
        ];
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsArpeggio));
        OnPropertyChanged(nameof(IsDoubleStop));
        OnPropertyChanged(nameof(HasName));
    }

    [RelayCommand]
    private void ToggleArpeggio() => Toggle(ArpeggioKey);

    [RelayCommand]
    private void ToggleDoubleStop() => Toggle(DoubleStopKey);

    /// <summary>Stages a typed chord name; typing the chart's name back takes the edit out.</summary>
    [RelayCommand]
    private void SetName(string? name)
    {
        var text = (name ?? "").Trim();
        if (_sound.Kind != SoundKind.Chord || text == Name(_sound.Name)) return;
        NameDraft = text;
        if (text == _sound.Name) edits.Revert(NameKey);
        else edits.Set(NameKey, 1);
    }

    private void Toggle(PendingKey key)
    {
        if (_sound.Kind == SoundKind.Chord) edits.Set(key, edits.Value(key) == 1 ? 0 : 1);
    }
}
