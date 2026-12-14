using System.Globalization;
using DotCharter.Services.Editing.Tempo;

namespace DotCharter.Mcp;

/// <summary>
///     Spells chart positions the way the tools show them: milliseconds plus the grid spelling
///     <c>measure.beat</c>, with <c>+n/d</c> of a beat when the position is between beats
///     (measures and beats count from 1). A client quotes positions back in the grid spelling,
///     which is exact, never in milliseconds, which are rounded.
/// </summary>
internal sealed class McpGrid
{
    private readonly IList<BeatMarker> _beats;
    private readonly List<int> _measureStarts = [];

    public McpGrid(IList<BeatMarker> beats)
    {
        _beats = beats;
        for (var i = 0; i < beats.Count; i++)
        {
            if (beats[i].IsMeasure) _measureStarts.Add(i);
        }

        if (_measureStarts.Count == 0 || _measureStarts[0] > 0) _measureStarts.Insert(0, 0);
    }

    /// <summary>
    ///     This grid with <paramref name="measures" /> whole measures added after the last beat, as an addMeasures step at
    ///     the end adds them (<see cref="TempoMapBeats.AppendMeasures(IList{BeatMarker}, double, int)" />), so the steps
    ///     after it can name positions in the new bars. The beat map itself is not touched.
    /// </summary>
    public McpGrid WithMeasuresAppended(int measures, double projectBpm)
    {
        if (_beats.Count == 0 || measures < 1) return this;
        var beats = _beats.Select(b => b.Clone()).ToList();
        TempoMapBeats.AppendMeasures(beats, projectBpm, measures);
        return new McpGrid(beats);
    }

    /// <summary>How many measures the beat map has.</summary>
    public int MeasureCount => _beats.Count == 0 ? 0 : _measureStarts.Count;

    /// <summary>The first beat index of a measure (1-based).</summary>
    public int MeasureStartBeat(int measure) => _measureStarts[measure - 1];

    /// <summary>The beat index just past a measure (1-based): the next measure's start, or the end of the map.</summary>
    public int MeasureEndBeat(int measure) => measure < _measureStarts.Count ? _measureStarts[measure] : _beats.Count;

    /// <summary>The position in milliseconds, rounded to a tenth.</summary>
    public double Ms(FractionalPosition position) =>
        _beats.Count == 0 ? 0 : Math.Round(TimelineMath.CalculateTimeMs(position, _beats), 1);

    /// <summary>The grid spelling of a position.</summary>
    public string Spell(FractionalPosition position)
    {
        var beat = position.BeatId;
        var index = _measureStarts.BinarySearch(beat);
        if (index < 0) index = Math.Max(0, ~index - 1);
        var text = string.Create(CultureInfo.InvariantCulture, $"{index + 1}.{beat - _measureStarts[index] + 1}");
        return position.Fraction.Numerator == 0 ? text : $"{text}+{position.Fraction}";
    }

    /// <summary>
    ///     The grid spelling of a time in milliseconds: the nearest 1/192 of a beat, so a time between grid
    ///     points is spelled near it. Null on a chart without a beat map or for a time off it.
    /// </summary>
    public string? SpellMs(double ms)
    {
        if (PositionAtMs(ms) is not { } position) return null;
        return position < FractionalPosition.Zero || position.BeatId >= _beats.Count ? null : Spell(position);
    }

    /// <summary>The position of a time in milliseconds (the nearest 1/192 of a beat); null for no time or no beat map.</summary>
    public FractionalPosition? PositionAtMs(double? ms) =>
        ms is { } time && _beats.Count >= 2 && double.IsFinite(time) ? TimelineMath.PositionFromMs(time, _beats) : null;

    /// <summary>The 1-based measure a position falls in.</summary>
    public int MeasureOf(FractionalPosition position)
    {
        var index = _measureStarts.BinarySearch(position.BeatId);
        return (index < 0 ? Math.Max(0, ~index - 1) : index) + 1;
    }

    /// <summary>The 1-based measure a time falls in.</summary>
    public int MeasureAtMs(double ms)
    {
        var beat = 0;
        while (beat + 1 < _beats.Count && _beats[beat + 1].Time <= ms) beat++;
        return MeasureOf(new FractionalPosition(beat));
    }

    /// <summary>Reads a grid spelling back; false when it is malformed or off the beat map.</summary>
    public bool TryParse(string? text, out FractionalPosition position)
    {
        position = FractionalPosition.Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var plus = text.IndexOf('+', StringComparison.Ordinal);
        var whole = plus < 0 ? text : text[..plus];
        var fraction = Fraction.Zero;
        if (plus >= 0 && (!Fraction.TryParse(text[(plus + 1)..], out fraction) || fraction.Numerator <= 0 || fraction.DoubleValue >= 1))
            return false;
        var dot = whole.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0
            || !int.TryParse(whole[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var measure)
            || !int.TryParse(whole[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var beat)
            || measure < 1 || measure > MeasureCount || beat < 1)
        {
            return false;
        }

        var index = MeasureStartBeat(measure) + beat - 1;
        if (index >= MeasureEndBeat(measure)) return false;
        position = new FractionalPosition(index, fraction);
        return true;
    }
}
