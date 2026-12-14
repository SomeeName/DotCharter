using Avalonia;
using DotCharter.Rendering.Text;

namespace DotCharter.UI.Editing.Tempo;

/// <summary>
///     The timeline's tempo lane state, one per editor, shared by <c>TempoLaneLayer</c> (drawing) and
///     <c>TempoLaneInteraction</c> (pointer): the frame's <see cref="Geometry" />, so a dot is hit exactly where it was
///     drawn; the song's tempo scale; the dot being dragged or hovered; and the toggle's caption in the UI language.
/// </summary>
public sealed class TempoLane
{
    /// <summary>The characters the lane prints besides its caption: digits, the ramp words and the hover chip's dot.</summary>
    public const string Glyphs = "0123456789.accelrit →·";

    /// <summary>How close to a dot's centre, in pixels, a press must land to take it.</summary>
    public const double HitRadiusPx = 8.0;

    private string? _labelCulture;
    private string _label = "Tempo";
    private IReadOnlyList<BeatMarker>? _rangeBeats;
    private int _rangeCount = -1;
    private long _rangeRevision = long.MinValue;
    private (double Low, double High) _range = (100, 140);

    /// <summary>The lane's layout for the last frame drawn.</summary>
    public TempoLaneGeometry Geometry { get; } = new();

    /// <summary>The beat whose dot is being dragged, or -1.</summary>
    public int DraggedBeat { get; set; } = -1;

    /// <summary>The beat whose dot the pointer is over, or -1.</summary>
    public int HoveredBeat { get; set; } = -1;

    /// <summary>The beat whose LINE the pointer is over in the bar row or the lane (<see cref="BeatLineHover" />), or -1.</summary>
    public int HoveredLine { get; private set; } = -1;

    /// <summary>Where <see cref="HoveredLine" /> sits, in chart time.</summary>
    public double HoveredLineMs { get; private set; }

    /// <summary>What the hovered line's chip says (<see cref="BeatLineHover.Text" />); empty when none is hovered.</summary>
    public string HoveredLineText { get; private set; } = "";

    private (int Index, double Bpm, int Beats, int Denominator) _hoveredKey = (-1, 0, 0, 0);

    /// <summary>
    ///     Hovers beat <paramref name="index" />'s line (-1 for none). The text is worked out again only when the beat or
    ///     its tempo or time signature changed, so a pointer resting on a line costs nothing per move.
    /// </summary>
    public void HoverLine(IList<BeatMarker> beats, int index)
    {
        if (index < 0 || index >= beats.Count)
        {
            HoveredLine = -1;
            HoveredLineText = "";
            _hoveredKey = (-1, 0, 0, 0);
            return;
        }

        var beat = beats[index];
        HoveredLine = index;
        HoveredLineMs = beat.Time;
        var key = (index, beat.Bpm, beat.BeatsInMeasure, beat.NoteDenominator);
        if (key == _hoveredKey) return;
        _hoveredKey = key;
        HoveredLineText = BeatLineHover.Text(beats, index);
    }

    /// <summary>The toggle's caption in the UI language.</summary>
    public string Label(ILocalizationService localization)
    {
        var culture = localization.Culture.Name;
        if (culture == _labelCulture) return _label;
        _labelCulture = culture;
        _label = localization["Timeline_TempoLane"];
        return _label;
    }

    /// <summary>Adds the caption's glyphs, the digits and the ramp words to the chart font before a frame draws them.</summary>
    public void RegisterGlyphs(ChartFontAtlas atlas, ILocalizationService localization)
    {
        atlas.RegisterCharacters(Label(localization));
        atlas.RegisterCharacters(Glyphs);
    }

    /// <summary>
    ///     The song's tempo scale (<see cref="TempoLaneGeometry.SongScaleOf" />), worked out again only when the beats or
    ///     the history revision change. A drag moves the beats without a new revision, so the scale holds still under the
    ///     dot until the release.
    /// </summary>
    public (double Low, double High) SongRange(IReadOnlyList<BeatMarker> beats, long revision)
    {
        if (ReferenceEquals(beats, _rangeBeats) && beats.Count == _rangeCount && revision == _rangeRevision) return _range;
        _rangeBeats = beats;
        _rangeCount = beats.Count;
        _rangeRevision = revision;
        _range = TempoLaneGeometry.SongScaleOf(beats);
        return _range;
    }

    /// <summary>The "Tempo" chip contains <paramref name="point" /> (open or closed).</summary>
    public bool ChipContains(Point point) => Geometry.Height > 0 && Geometry.Chip.Contains(point);

    /// <summary>
    ///     The beat of the dot within <see cref="HitRadiusPx" /> of <paramref name="point" /> (the nearest), or -1. Reads
    ///     the dots of the last frame drawn, so a dot is taken exactly where it is seen.
    /// </summary>
    public int DotAt(Point point)
    {
        var g = Geometry;
        if (!g.IsOpen) return -1;
        var best = -1;
        var bestDistance = HitRadiusPx * HitRadiusPx;
        for (var i = 0; i < g.DotCount; i++)
        {
            var dot = g.Dot(i);
            var dx = dot.X - point.X;
            var dy = dot.Y - point.Y;
            var distance = dx * dx + dy * dy;
            if (distance > bestDistance) continue;
            best = dot.Beat;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>How many BPM one pixel of height is worth on the current scale.</summary>
    public double BpmPerPixel()
    {
        var g = Geometry;
        return (g.Range.High - g.Range.Low) / Math.Max(1f, g.PlotBottom - g.PlotTop);
    }
}
