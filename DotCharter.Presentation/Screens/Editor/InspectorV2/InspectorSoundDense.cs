using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Core.Domain.Guitar;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>
///     What a cell button does: set <paramref name="Field" /> to <paramref name="Value" /> on one string, or with
///     <paramref name="StringIndex" /> null on the picked string (all played strings when none is picked). A flag
///     cell toggles; a fret cell steps the fret by <paramref name="Value" />.
/// </summary>
public readonly record struct SoundCellPick(string Field, int? StringIndex, int Value);

/// <summary>One button of the dense table or the whole-sound panel: an icon (<see cref="Glyph" />) or a word, named for tooltips and screen readers.</summary>
public sealed partial class SoundCell : ObservableObject
{
    [ObservableProperty] private bool _isSelected;

    public SoundCell(SoundCellPick pick, string text, string glyph, string name, ICommand command)
    {
        Pick = pick;
        Text = text;
        Glyph = glyph;
        Name = name;
        Command = command;
    }

    public SoundCellPick Pick { get; }

    public string Text { get; }

    /// <summary>The icon's key in the UI's technique glyphs; empty for a word button.</summary>
    public string Glyph { get; }

    public bool HasGlyph => Glyph.Length > 0;

    /// <summary>The full name: tooltip and accessible name ("Mute: Palm, string E").</summary>
    public string Name { get; }

    public ICommand Command { get; }

    /// <summary>The "off" option of its column (–, Off): lit, it stays outlined rather than filled.</summary>
    public bool IsNone => Pick.Field == PendingFields.Finger ? Pick.Value < 0 : Pick.Value == 0;

    public override string ToString() => Name;
}

/// <summary>One string's dot after a whole-sound row: set (filled in the string's colour), off (a ring) or not played (a dash).</summary>
public sealed partial class SoundDot(int index) : ObservableObject
{
    [ObservableProperty] private bool _isSet;
    [ObservableProperty] private bool _isPlayed;

    public int Index { get; } = index;

    /// <summary>A played string without the technique: drawn as a ring.</summary>
    public bool IsOff => IsPlayed && !IsSet;

    partial void OnIsSetChanged(bool value) => OnPropertyChanged(nameof(IsOff));

    partial void OnIsPlayedChanged(bool value) => OnPropertyChanged(nameof(IsOff));
}

/// <summary>One column's buttons on a row of the dense table or on the whole-sound panel.</summary>
public sealed record SoundCellGroup(string Field, string Caption, IReadOnlyList<SoundCell> Cells) : INotifyPropertyChanged
{
    private bool _isMixed;
    private string _text = "";
    private string _dotsTip = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>A flag column: one button that toggles.</summary>
    public bool IsFlag => Cells.Count == 1;

    /// <summary>A stepper column (the slide target): its two cells step the value <see cref="Text" /> shows.</summary>
    public bool IsStepper => Field == PendingFields.SlideTo;

    /// <summary>A flag's one button, or a stepper's − button.</summary>
    public SoundCell? First => Cells.Count > 0 ? Cells[0] : null;

    /// <summary>A stepper's + button.</summary>
    public SoundCell? Second => Cells.Count > 1 ? Cells[1] : null;

    /// <summary>The whole-sound panel's dots, one per string (lowest first): which strings carry the technique.</summary>
    public IReadOnlyList<SoundDot> Dots { get; init; } = [];

    /// <summary>The dots' tooltip: "Mute: strings E A", or "Mute: none set".</summary>
    public string DotsTip
    {
        get => _dotsTip;
        set
        {
            if (_dotsTip == value) return;
            _dotsTip = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DotsTip)));
        }
    }

    /// <summary>A stepper's value: the target fret, or "—" for none.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
        }
    }

    /// <summary>On the whole-sound panel: the strings it edits hold different values, so no option is lit.</summary>
    public bool IsMixed
    {
        get => _isMixed;
        set
        {
            if (_isMixed == value) return;
            _isMixed = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMixed)));
        }
    }
}

/// <summary>A header of the dense table (a flag's is its icon) or a line of its icon legend.</summary>
public sealed record SoundColumn(string Field, string Caption, string Glyph)
{
    public bool HasGlyph => Glyph.Length > 0;
    public bool HasText => Glyph.Length == 0;
}

/// <summary>
///     The dense table of layouts C and D for one sound: its column headers, each row's cells, D's
///     whole-sound panel and the icon legend, and which cells hold the values the Inspector shows.
/// </summary>
public sealed class SoundDenseTable(ILocalizationService loc, ICommand setCell)
{
    /// <summary>The per-string technique fields in column order (pop / slap only on bass), as the prototype lists them.</summary>
    public static readonly string[] Fields =
    [
        PendingFields.Mute, PendingFields.Legato, PendingFields.Harmonic, PendingFields.PopSlap, PendingFields.SlideTo,
        PendingFields.Accent, PendingFields.Tremolo, PendingFields.Vibrato,
        PendingFields.Slide, PendingFields.LinkNext, PendingFields.PassOther, PendingFields.Ignore
    ];

    /// <summary>The flags in their two column groups: a narrow table breaks its rows only between groups.</summary>
    public static readonly string[] FirstFlags = [PendingFields.Accent, PendingFields.Tremolo, PendingFields.Vibrato];

    public static readonly string[] SecondFlags = [PendingFields.Slide, PendingFields.LinkNext, PendingFields.PassOther, PendingFields.Ignore];

    private static readonly string[] FlagFields = [.. FirstFlags, .. SecondFlags];

    /// <summary>The highest fret a slide can go to.</summary>
    public const int MaxSlideFret = DotCharter.Core.Fretboard.FretLimits.MaxFret;

    private static readonly (string Field, (int Value, string Key, string Glyph)[] Choices)[] SegmentFields =
    [
        (PendingFields.Mute, [(0, "InspectorV2_Mute_Off", ""), ((int)MuteType.Palm, "InspectorV2_Mute_Palm", "Palm"),
            ((int)MuteType.Full, "InspectorV2_Mute_FretHand", "FretHand")]),
        (PendingFields.Legato, [(0, "InspectorV2_Legato_Off", ""), ((int)HopoType.HammerOn, "InspectorV2_Legato_Hammer", "Hammer"),
            ((int)HopoType.PullOff, "InspectorV2_Legato_Pull", "Pull"), ((int)HopoType.Tap, "InspectorV2_Legato_Tap", "Tap")]),
        (PendingFields.Harmonic, [(0, "InspectorV2_Mute_Off", ""), ((int)HarmonicType.Normal, "InspectorV2_Harmonic_Natural", "Natural"),
            ((int)HarmonicType.Pinch, "InspectorV2_Harmonic_Pinch", "Pinch")]),
        (PendingFields.PopSlap, [(0, "InspectorV2_Mute_Off", ""), ((int)BassPickingType.Pop, "InspectorV2_PopSlap_Pop", "Pop"),
            ((int)BassPickingType.Slap, "InspectorV2_PopSlap_Slap", "Slap")])
    ];

    private static readonly (int Value, string Text)[] FingerChoices = [(-1, "–"), (0, "T"), (1, "1"), (2, "2"), (3, "3"), (4, "4")];

    private IReadOnlyList<string> _labels = [];

    public IReadOnlyList<SoundColumn> Columns { get; private set; } = [];

    public IReadOnlyList<SoundCellGroup> WholeGroups { get; private set; } = [];

    /// <summary>The whole-sound panel's flags (accent, tremolo, vibrato, link next), each a chip that toggles.</summary>
    public IReadOnlyList<SoundCellGroup> WholeFlags { get; private set; } = [];

    public IReadOnlyList<SoundColumn> Legend { get; private set; } = [];

    public static bool IsFlag(string field) => FlagFields.Contains(field);

    /// <summary>The pending model's keys for the techniques beyond mute and legato on one string.</summary>
    public static IEnumerable<KeyValuePair<PendingKey, int?>> Keys(int index, SoundString s) =>
        Fields.Skip(2).Select(f => new KeyValuePair<PendingKey, int?>(new PendingKey(f, index), ValueOf(s.Techniques, f)));

    private static int? ValueOf(SoundTechniques t, string field) => field switch
    {
        PendingFields.SlideTo => t.SlideTo,
        PendingFields.Slide => t.Slide ? 1 : 0,
        PendingFields.PassOther => t.PassOther ? 1 : 0,
        PendingFields.Ignore => t.Ignore ? 1 : 0,
        PendingFields.Harmonic => t.Harmonic,
        PendingFields.PopSlap => t.PopSlap,
        PendingFields.Accent => t.Accent ? 1 : 0,
        PendingFields.Tremolo => t.Tremolo ? 1 : 0,
        PendingFields.Vibrato => t.Vibrato ? 1 : 0,
        _ => t.LinkNext ? 1 : 0
    };

    /// <summary>The caption of a technique value, for the footer's list of staged changes.</summary>
    public string Caption(string field, int? value)
    {
        if (IsFlag(field)) return loc[value == 1 ? "InspectorV2_On" : "InspectorV2_Mute_Off"];
        if (field == PendingFields.SlideTo) return SlideText(value);
        var choices = SegmentFields.FirstOrDefault(s => s.Field == field).Choices ?? [];
        return choices.FirstOrDefault(c => c.Value == value) is { Key: not null } c ? loc[c.Key] : "–";
    }

    /// <summary>What one string carries, for the per-string list: "Palm · Hammer · Accent", or "—".</summary>
    public string Summary(Func<string, int, int?> value, int index, bool isBass)
    {
        var parts = Fields.Where(f => f != PendingFields.PopSlap || isBass).Where(f => value(f, index) is > 0)
            .Select(f => IsFlag(f) ? FieldCaption(f) : f == PendingFields.SlideTo ? FieldCaption(f) + " " + SlideText(value(f, index))
                : Caption(f, value(f, index))).ToList();
        return parts.Count == 0 ? "—" : string.Join(" · ", parts);
    }

    /// <summary>Builds the headers, each row's cells, the whole-sound panel and the legend for a sound just loaded.</summary>
    public void Build(IReadOnlyList<SoundStringRow> rows, IReadOnlyList<string> labels, bool isBass, bool dots = true)
    {
        var fields = Fields.Where(f => f != PendingFields.PopSlap || isBass).ToList();
        Columns = [new SoundColumn(PendingFields.Finger, FieldCaption(PendingFields.Finger), ""),
            .. fields.Select(f => new SoundColumn(f, FieldCaption(f), IsFlag(f) ? Glyph(f) : ""))];
        foreach (var row in rows)
        {
            var where = labels[row.Index];
            row.FretDown = Cell(new SoundCellPick(PendingFields.Fret, row.Index, -1), "−", "", loc.Format("InspectorV2_FretDown", where));
            row.FretUp = Cell(new SoundCellPick(PendingFields.Fret, row.Index, 1), "+", "", loc.Format("InspectorV2_FretUp", where));
            row.Cells = [FingerGroup(row.Index, where), .. fields.Select(f => Group(f, row.Index, where))];
        }
        WholeGroups = fields.Where(f => !IsFlag(f) && f != PendingFields.SlideTo)
            .Select(f => Group(f, null, "") with { Dots = dots ? labels.Select((_, i) => new SoundDot(i)).ToList() : [] }).ToList();
        _labels = labels;
        WholeFlags = fields.Where(IsFlag).Select(f => Group(f, null, "")).ToList();
        Legend = fields.Where(f => f != PendingFields.SlideTo).SelectMany(f => IsFlag(f) ? [new SoundColumn(f, FieldCaption(f), Glyph(f))]
            : SegmentFields.First(s => s.Field == f).Choices.Where(c => c.Glyph.Length > 0).Select(c => new SoundColumn(f, loc[c.Key], c.Glyph)))
            .Append(new SoundColumn(PendingFields.Ghost, loc["InspectorV2_Field_Ghost"], "Ghost")).ToList();
    }

    /// <summary>Marks the cells holding the shown values; the whole-sound panel's where every target string holds it.</summary>
    public void Refresh(IReadOnlyList<SoundStringRow> rows, Func<string, int, int?> value, IReadOnlyList<int> wholeTargets)
    {
        bool Holds(string field, int index, int v) => field == PendingFields.Finger ? (value(field, index) ?? -1) == v : (value(field, index) ?? 0) == v;
        foreach (var row in rows)
        {
            foreach (var group in row.Cells)
            {
                group.Text = group.IsStepper ? SlideText(value(group.Field, row.Index)) : "";
                if (!group.IsStepper)
                {
                    foreach (var cell in group.Cells) cell.IsSelected = Holds(group.Field, row.Index, cell.Pick.Value);
                }
            }
        }
        foreach (var group in WholeGroups.Concat(WholeFlags))
        {
            foreach (var cell in group.Cells) cell.IsSelected = wholeTargets.Count > 0 && wholeTargets.All(i => Holds(group.Field, i, cell.Pick.Value));
            group.IsMixed = wholeTargets.Select(i => value(group.Field, i) ?? 0).Distinct().Count() > 1;
            foreach (var dot in group.Dots)
            {
                dot.IsPlayed = value(PendingFields.Fret, dot.Index) is not null;
                dot.IsSet = dot.IsPlayed && value(group.Field, dot.Index) is > 0;
            }
            var on = group.Dots.Where(d => d.IsSet).Select(d => _labels[d.Index]).ToList();
            if (group.Dots.Count > 0)
                group.DotsTip = group.Caption + ": " + (on.Count > 0 ? loc.Format("InspectorV2_DotsStrings", string.Join(" ", on)) : loc["InspectorV2_NoneSet"]);
        }
    }

    private SoundCellGroup FingerGroup(int index, string where) => new(PendingFields.Finger, FieldCaption(PendingFields.Finger),
        FingerChoices.Select(c => Cell(new SoundCellPick(PendingFields.Finger, index, c.Value), c.Text, "",
            CellName(PendingFields.Finger, c.Value < 0 ? loc["InspectorV2_Mute_Off"] : c.Text, where))).ToList());

    private SoundCellGroup Group(string field, int? index, string where)
    {
        if (field == PendingFields.SlideTo)
        {
            return new SoundCellGroup(field, FieldCaption(field),
            [
                Cell(new SoundCellPick(field, index, -1), "−", "", loc.Format("InspectorV2_SlideDown", where)),
                Cell(new SoundCellPick(field, index, 1), "+", "", loc.Format("InspectorV2_SlideUp", where))
            ]);
        }
        if (IsFlag(field))
        {
            return new SoundCellGroup(field, FieldCaption(field),
                [Cell(new SoundCellPick(field, index, 1), index is null ? FieldCaption(field) : "", Glyph(field), CellName(field, null, where))]);
        }
        // The rows show icons ("–" for off); the whole-sound panel (no string) shows words, as the prototype does.
        var choices = SegmentFields.First(s => s.Field == field).Choices;
        return new SoundCellGroup(field, FieldCaption(field), choices.Select(c => Cell(new SoundCellPick(field, index, c.Value),
            index is null ? loc[c.Key] : c.Glyph.Length == 0 ? "–" : "", index is null ? "" : c.Glyph,
            CellName(field, loc[c.Key], where))).ToList());
    }

    private string CellName(string field, string? choice, string where)
    {
        var name = choice is null ? FieldCaption(field) : loc.Format("InspectorV2_CellChoice", FieldCaption(field), choice);
        return where.Length == 0 ? name : loc.Format("InspectorV2_CellOnString", name, where);
    }

    private static string SlideText(int? fret) => fret is > 0 ? fret.Value.ToString(System.Globalization.CultureInfo.CurrentCulture) : "—";

    private SoundCell Cell(SoundCellPick pick, string text, string glyph, string name) => new(pick, text, glyph, name, setCell);

    private string FieldCaption(string field) => loc["InspectorV2_Field_" + char.ToUpperInvariant(field[0]) + field[1..]];

    private static string Glyph(string field) => char.ToUpperInvariant(field[0]) + field[1..];
}
