using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>A key the Sound view answers, already mapped from the platform's key.</summary>
public enum SoundKey
{
    Up,
    Down,
    Left,
    Right,
    Digit,
    X,
    F,
    T,
    M,
    H,
    P,
    Enter,
    Escape,
    Help
}

/// <summary>One string's line in the shape table (highest string first) or column of the upright neck (lowest first).</summary>
public sealed partial class SoundStringRow : ObservableObject
{
    [ObservableProperty] private string _fretText = "";
    [ObservableProperty] private string _fingerText = "";
    [ObservableProperty] private string _techniqueText = "";
    [ObservableProperty] private string _matrixText = "";

    /// <summary>The sounding pitch ("A2"), or "–" for a string not played.</summary>
    [ObservableProperty] private string _pitch = "–";
    [ObservableProperty] private bool _isPlayed;
    [ObservableProperty] private bool _isFocused;
    [ObservableProperty] private bool _isStaged;
    [ObservableProperty] private bool _isShown = true;
    [ObservableProperty] private IReadOnlyList<SoundCellGroup> _cells = [];
    [ObservableProperty] private SoundCell? _fretDown;
    [ObservableProperty] private SoundCell? _fretUp;
    [ObservableProperty] private bool _isGhost;
    [ObservableProperty] private bool _canGhost;

    /// <summary>A finding names this string: the dense table rings its fret and finger cells.</summary>
    [ObservableProperty] private bool _isFlagged;

    public SoundStringRow(int index, string label, ICommand select)
    {
        Index = index;
        Label = label;
        SelectCommand = select;
    }

    public int Index { get; }
    public string Label { get; }

    /// <summary>"6 E": the string's number (the lowest is the highest number) and its name, as the dense table lists it.</summary>
    public string Caption { get; init; } = "";
    public ICommand SelectCommand { get; }

    /// <summary>Toggles the ghost flag of this string (chords only); its parameter is <see cref="Index" />.</summary>
    public ICommand? GhostCommand { get; init; }

    /// <summary>The ghost check box's accessible name ("Ghost, string E").</summary>
    public string GhostName { get; init; } = "";
}

/// <summary>One staged change in the footer; clicking it undoes only that change.</summary>
public sealed record PendingItemRow(string Text, IRelayCommand UndoCommand);

/// <summary>One button of a segmented technique row (mute or legato) for the picked string.</summary>
public sealed partial class SoundChoice : ObservableObject
{
    [ObservableProperty] private bool _isSelected;

    public SoundChoice(int value, string caption, ICommand choose)
    {
        Value = value;
        Caption = caption;
        ChooseCommand = choose;
    }

    public int Value { get; }
    public string Caption { get; }
    public ICommand ChooseCommand { get; }

    /// <summary>The "none" option (–, Off): lit, it stays outlined rather than filled.</summary>
    public bool IsNone { get; init; }
}

/// <summary>One line of the keyboard-shortcut list.</summary>
public sealed record SoundShortcutRow(string Keys, string Text)
{
    public static IReadOnlyList<SoundShortcutRow> All(ILocalizationService loc) =>
    [
        new(loc["InspectorV2_Key_Click"], loc["InspectorV2_Key_ClickText"]),
        new(loc["InspectorV2_Key_ShiftClick"], loc["InspectorV2_Key_ShiftClickText"]),
        new("↑ ↓", loc["InspectorV2_Key_String"]),
        new("0–9", loc["InspectorV2_Key_Fret"]),
        new("x02210", loc["InspectorV2_Key_Shape"]),
        new("X", loc["InspectorV2_Key_NotPlayed"]),
        new("← →", loc["InspectorV2_Key_Nudge"]),
        new("F · T, 1–4", loc["InspectorV2_Key_Finger"]),
        new("M", loc["InspectorV2_Key_Mute"]),
        new("H  P  T", loc["InspectorV2_Key_Legato"]),
        new("Enter", loc["InspectorV2_Key_Enter"]),
        new("Shift+Enter", loc["InspectorV3_Key_ShiftEnter"]),
        new("Ctrl+Enter", loc["InspectorV2_Key_CtrlEnter"]),
        new("Esc", loc["InspectorV2_Key_Esc"]),
        new("?", loc["InspectorV2_Key_Help"])
    ];
}
