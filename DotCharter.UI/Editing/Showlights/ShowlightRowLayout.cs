namespace DotCharter.UI.Editing.Showlights;

/// <summary>
///     Where each block of the SHOWLIGHTS row sits, as an offset from its cue's time and a width, so
///     the drawing (<c>ShowlightLayer</c>) and the pointer (<c>EventInteractionTool</c>) use the same
///     rectangles. Pure: text is measured through a passed-in function.
///     <para>
///         The cues at one position are drawn side by side in lane order (fog, beams, lasers). Each
///         position gets the longest labels that fit before the next position: "Fog: Green", then
///         "Green", then plain colour swatches. Rebuilt only when the list, the zoom, the row height,
///         the font or the language changed, never per frame; the arrays are reused.
///     </para>
/// </summary>
public sealed class ShowlightRowLayout
{
    /// <summary>Space between two blocks of one position, and the room kept before the next position.</summary>
    public const float Gap = 2f;

    /// <summary>Text inset on each side of a label block.</summary>
    public const float TextPad = 6f;

    private Showlight[] _lights = [];
    private double[] _timeMs = [];
    private float[] _offsets = [];
    private float[] _widths = [];
    private string?[] _texts = [];
    private int[] _order = [];

    private object? _source;
    private int _sourceCount = -1;
    private long _revision = -1;
    private double _zoom = double.NaN;
    private float _bar = float.NaN;
    private object? _font;
    private ShowlightRowLabels? _labels;

    /// <summary>How many cues the layout holds.</summary>
    public int Count { get; private set; }

    public Showlight Light(int i) => _lights[i];
    public double TimeMs(int i) => _timeMs[i];
    public float Offset(int i) => _offsets[i];
    public float Width(int i) => _widths[i];

    /// <summary>The label printed in block <paramref name="i" />, or null for a plain swatch.</summary>
    public string? Text(int i) => _texts[i];

    /// <summary>True when the layout was built for exactly these inputs.</summary>
    public bool IsCurrent(IReadOnlyList<Showlight> lights, long revision, double zoom, float bar, object? font,
        ShowlightRowLabels labels) =>
        ReferenceEquals(lights, _source) && lights.Count == _sourceCount && revision == _revision && zoom == _zoom &&
        bar == _bar && ReferenceEquals(font, _font) && ReferenceEquals(labels, _labels);

    /// <summary>
    ///     True when the layout was built from <paramref name="lights" /> as it is now (same list, same
    ///     number of cues). False after the cues were undone or another project was opened, so the
    ///     pointer never hits a cue that is gone.
    /// </summary>
    public bool Holds(IReadOnlyList<Showlight> lights) => ReferenceEquals(lights, _source) && lights.Count == _sourceCount;

    /// <summary>Forgets every block: the row has nothing to draw, so nothing can be hit.</summary>
    public void Reset()
    {
        Count = 0;
        _source = null;
        _sourceCount = -1;
        _revision = -1;
        Array.Clear(_lights);
    }

    /// <summary>Lays out <paramref name="lights" /> (sorted by position) at <paramref name="zoom" /> px/ms.</summary>
    public void Build(IReadOnlyList<Showlight> lights, IList<BeatMarker> beats, long revision, double zoom, float bar,
        object? font, ShowlightRowLabels labels, Func<string, float> measure)
    {
        ArgumentNullException.ThrowIfNull(lights);
        ArgumentNullException.ThrowIfNull(measure);
        _source = lights;
        _sourceCount = lights.Count;
        _revision = revision;
        _zoom = zoom;
        _bar = bar;
        _font = font;
        _labels = labels;

        var n = lights.Count;
        Ensure(n);
        Count = n;
        for (var i = 0; i < n; i++)
        {
            _lights[i] = lights[i];
            _timeMs[i] = lights[i].GetTimeMs(beats);
        }

        var start = 0;
        while (start < n)
        {
            var end = start + 1;
            while (end < n && _lights[end].Position == _lights[start].Position) end++;
            var room = end < n ? (float)((_timeMs[end] - _timeMs[start]) * zoom) - Gap * 2f : float.PositiveInfinity;
            LayGroup(start, end, room, bar, labels, measure);
            start = end;
        }
    }

    /// <summary>The cue whose block holds <paramref name="ms" /> at this layout's zoom; the block drawn last wins.</summary>
    public Showlight? HitTest(double ms)
    {
        for (var i = Count - 1; i >= 0; i--)
        {
            var x = (ms - _timeMs[i]) * _zoom - _offsets[i];
            if (x >= 0 && x <= _widths[i]) return _lights[i];
        }

        return null;
    }

    private void LayGroup(int start, int end, float room, float bar, ShowlightRowLabels labels, Func<string, float> measure)
    {
        // Lane order inside the position: insertion sort over a reused index buffer.
        var count = end - start;
        for (var k = 0; k < count; k++) _order[k] = start + k;
        for (var k = 1; k < count; k++)
        {
            var item = _order[k];
            var key = SortKey(_lights[item]);
            var j = k - 1;
            while (j >= 0 && SortKey(_lights[_order[j]]) > key)
            {
                _order[j + 1] = _order[j];
                j--;
            }

            _order[j + 1] = item;
        }

        var tier = Width(start, end, labels, measure, full: true) <= room ? 2
            : Width(start, end, labels, measure, full: false) <= room ? 1
            : 0;
        var x = 0f;
        for (var k = 0; k < count; k++)
        {
            var i = _order[k];
            var note = NoteOf(_lights[i]);
            var text = tier switch { 2 => labels.Full(note), 1 => labels.Short(note), _ => null };
            _texts[i] = text;
            _widths[i] = text == null ? SwatchWidth(bar) : measure(text) + TextPad * 2f;
            _offsets[i] = x;
            x += _widths[i] + Gap;
        }
    }

    private float Width(int start, int end, ShowlightRowLabels labels, Func<string, float> measure, bool full)
    {
        var total = 0f;
        for (var i = start; i < end; i++)
        {
            var note = NoteOf(_lights[i]);
            total += measure(full ? labels.Full(note) : labels.Short(note)) + TextPad * 2f + Gap;
        }

        return total;
    }

    /// <summary>A block with no text: narrow, but still easy to click.</summary>
    public static float SwatchWidth(float bar) => Math.Max(6f, bar * 0.55f);

    /// <summary>The catalogue note <paramref name="light" /> stands for (its type wins over a raw note).</summary>
    public static int NoteOf(Showlight light) => ShowlightCatalog.NormalizeNote(light.Type, light.Note);

    private static int SortKey(Showlight light) => ShowlightCatalog.GetSortOrder(light.Type, light.Note);

    private void Ensure(int n)
    {
        if (_lights.Length >= n) return;
        var size = Math.Max(n, _lights.Length * 2);
        _lights = new Showlight[size];
        _timeMs = new double[size];
        _offsets = new float[size];
        _widths = new float[size];
        _texts = new string?[size];
        _order = new int[size];
    }
}
