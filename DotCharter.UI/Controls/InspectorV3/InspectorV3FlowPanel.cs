using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     The v3 design's Flow layout. The first child is the lead (the shape), the rest are sections that keep their
///     order. From 500 px the sections go into two columns (three from 840 px, if that wastes less) with the lead
///     spanning them on top, but never more columns than there are sections to fill them; each section goes into
///     whichever column keeps the tallest one shortest. When the panel is too short, empty sections close from the end
///     until it fits; a section the user opened or closed stays as they left it. When it fits, the last open section of
///     a column takes up to 96 px of the room left so the columns end together. <see cref="ViewportHeight" /> is the
///     height the content should fit, set by the scroller around it.
/// </summary>
public sealed class InspectorV3FlowPanel : Panel
{
    public static readonly StyledProperty<double> ViewportHeightProperty =
        AvaloniaProperty.Register<InspectorV3FlowPanel, double>(nameof(ViewportHeight), double.PositiveInfinity);

    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<InspectorV3FlowPanel, int>(nameof(MaxColumns), 3);

    public static readonly StyledProperty<bool> HasLeadProperty = AvaloniaProperty.Register<InspectorV3FlowPanel, bool>(nameof(HasLead), true);

    public static readonly StyledProperty<bool> KeepsOrderProperty = AvaloniaProperty.Register<InspectorV3FlowPanel, bool>(nameof(KeepsOrder));

    public const double Gap = 8;

    private Plan? _plan;

    static InspectorV3FlowPanel() => AffectsMeasure<InspectorV3FlowPanel>(ViewportHeightProperty, MaxColumnsProperty, HasLeadProperty, KeepsOrderProperty);

    public double ViewportHeight
    {
        get => GetValue(ViewportHeightProperty);
        set => SetValue(ViewportHeightProperty, value);
    }

    /// <summary>The most columns the width may get (the side dock stacks: 1).</summary>
    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    /// <summary>Whether the first section spans the columns on top; a note's Position section takes a column instead.</summary>
    public bool HasLead
    {
        get => GetValue(HasLeadProperty);
        set => SetValue(HasLeadProperty, value);
    }

    /// <summary>
    ///     Whether the sections read in their order down the first column, then the next: each column takes a run of them.
    ///     The Mixer's Chart sound uses it so the design's order holds (Audio engine and Instrument, then Routing and Play style).
    /// </summary>
    public bool KeepsOrder
    {
        get => GetValue(KeepsOrderProperty);
        set => SetValue(KeepsOrderProperty, value);
    }

    /// <summary>The columns the last layout used, for tests.</summary>
    public int Columns => _plan?.Columns ?? 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        var sections = Children.OfType<InspectorV3Section>().Where(s => s.IsVisible).ToList();
        if (sections.Count == 0) return default;
        var inner = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
        var lead = HasLead ? sections[0] : null;
        var rest = HasLead ? sections.Skip(1).ToList() : sections;
        // Never more columns than sections to fill them: a lone section under the lead takes the whole width.
        var max = Math.Min(Math.Min(MaxColumns, Math.Max(1, rest.Count)), inner >= 840 ? 3 : inner >= 500 ? 2 : 1);
        var choices = max == 3 ? new[] { 2, 3 } : [max];
        var cache = new Dictionary<int, Dictionary<InspectorV3Section, double>>();
        Plan? best = null;
        foreach (var columns in choices)
        {
            var closed = new HashSet<InspectorV3Section>();
            var plan = Try(lead, rest, columns, inner, closed, cache);
            foreach (var section in rest.Where(s => s.IsEmpty && s.ManualOpen is null).Reverse())
            {
                if (plan.Fits) break;
                closed.Add(section);
                var shorter = Try(lead, rest, columns, inner, closed, cache);
                // Closing a section beside the tallest column gains nothing: it stays open.
                if (shorter.Total < plan.Total) plan = shorter;
                else closed.Remove(section);
            }
            if (best is null || plan.IsBetterThan(best)) best = plan;
        }
        _plan = best!;
        foreach (var section in sections)
        {
            section.IsAutoClosed = _plan.Closed.Contains(section);
            section.Grow = _plan.Grow.GetValueOrDefault(section);
        }
        lead?.Measure(new Size(inner, double.PositiveInfinity));
        var width = _plan.ColumnWidth;
        foreach (var section in rest) section.Measure(new Size(width, double.PositiveInfinity));
        var sums = _plan.Cols.Select(col => col.Sum(s => s.DesiredSize.Height) + Gap * Math.Max(0, col.Count - 1)).ToList();
        var top = lead is null ? 0 : lead.DesiredSize.Height + Gap;
        return new Size(inner, rest.Count > 0 ? top + sums.Max() : top - Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_plan is null) return finalSize;
        var sections = Children.OfType<InspectorV3Section>().Where(s => s.IsVisible).ToList();
        if (sections.Count == 0) return finalSize;
        var lead = HasLead ? sections[0] : null;
        lead?.Arrange(new Rect(0, 0, finalSize.Width, lead.DesiredSize.Height));
        var top = lead is null ? 0 : lead.DesiredSize.Height + Gap;
        var width = (finalSize.Width - Gap * (_plan.Columns - 1)) / _plan.Columns;
        for (var c = 0; c < _plan.Cols.Count; c++)
        {
            var y = top;
            foreach (var section in _plan.Cols[c])
            {
                section.Arrange(new Rect(c * (width + Gap), y, width, section.DesiredSize.Height));
                y += section.DesiredSize.Height + Gap;
            }
        }
        return finalSize;
    }

    private Plan Try(InspectorV3Section? lead, List<InspectorV3Section> rest, int columns, double inner, HashSet<InspectorV3Section> closed,
        Dictionary<int, Dictionary<InspectorV3Section, double>> cache)
    {
        var width = (inner - Gap * (columns - 1)) / columns;
        var open = OpenHeights(lead is null ? rest : rest.Prepend(lead), width, cache);
        double Height(InspectorV3Section s) => Closed(s, closed) ? s.ClosedHeight : open[s];
        var assign = Pack(rest.Select(Height).ToList(), columns, KeepsOrder);
        var cols = Enumerable.Range(0, columns).Select(_ => new List<InspectorV3Section>()).ToList();
        for (var i = 0; i < rest.Count; i++) cols[assign[i]].Add(rest[i]);
        var sums = cols.Select(col => col.Sum(Height) + Gap * Math.Max(0, col.Count - 1)).ToList();
        var top = lead is null ? 0 : OpenHeights([lead], inner, cache)[lead] + (rest.Count > 0 ? Gap : 0);
        var total = top + (sums.Count > 0 ? sums.Max() : 0);
        var grow = new Dictionary<InspectorV3Section, double>();
        var waste = 0.0;
        var fits = total <= ViewportHeight;
        if (fits)
        {
            var spares = sums.Select(sum => ViewportHeight - top - sum).ToList();
            // The lead's elastic part takes what every column can spare, then each column's own elastic parts take theirs.
            if (lead is not null && Take(lead, inner, spares.Min(), grow) is var used and > 0)
                spares = spares.Select(spare => spare - used).ToList();
            for (var c = 0; c < columns; c++)
            {
                var spare = spares[c];
                foreach (var section in cols[c].Where(s => !Closed(s, closed))) spare -= Take(section, width, spare, grow);
                var last = cols[c].LastOrDefault(s => !Closed(s, closed));
                if (spare > 4 && spare <= 96 && last is not null) grow[last] = grow.GetValueOrDefault(last) + spare;
                waste += Math.Max(spare, 0) * width;
            }
        }
        return new Plan(columns, width, cols, total, waste, fits, closed.ToHashSet(), grow);
    }

    /// <summary>Gives <paramref name="section" />'s elastic part up to its cap of <paramref name="spare" />; returns what it took.</summary>
    private static double Take(InspectorV3Section section, double width, double spare, Dictionary<InspectorV3Section, double> grow)
    {
        var cap = section.ElasticAt(width);
        if (cap <= 0 || spare <= 0 || double.IsInfinity(spare)) return 0;
        var extra = Math.Min(spare, cap);
        grow[section] = extra;
        return extra;
    }

    private static bool Closed(InspectorV3Section section, HashSet<InspectorV3Section> autoClosed) =>
        !(section.ManualOpen ?? !autoClosed.Contains(section));

    private static Dictionary<InspectorV3Section, double> OpenHeights(IEnumerable<InspectorV3Section> sections, double width,
        Dictionary<int, Dictionary<InspectorV3Section, double>> cache)
    {
        var key = (int)Math.Round(width);
        if (!cache.TryGetValue(key, out var heights)) cache[key] = heights = [];
        foreach (var section in sections.Where(s => !heights.ContainsKey(s)))
        {
            section.Measure(new Size(width, double.PositiveInfinity));
            heights[section] = section.OpenHeight;
        }
        return heights;
    }

    /// <summary>
    ///     The column of each height, in order, that keeps the tallest column shortest; on a tie the earlier sections stay
    ///     left. With <paramref name="inOrder" /> a column only takes the sections after the ones the column before took.
    /// </summary>
    internal static int[] Pack(IReadOnlyList<double> heights, int columns, bool inOrder = false)
    {
        var n = heights.Count;
        var best = new int[n];
        var bestTallest = double.MaxValue;
        var total = (int)Math.Pow(columns, n);
        for (var combo = 0; combo < total; combo++)
        {
            var assign = new int[n];
            var sums = new double[columns];
            for (int i = n - 1, rest = combo; i >= 0; i--, rest /= columns) assign[i] = rest % columns;
            if (inOrder && assign.Zip(assign.Skip(1)).Any(p => p.Second < p.First)) continue;
            for (var i = 0; i < n; i++) sums[assign[i]] += heights[i] + (sums[assign[i]] > 0 ? Gap : 0);
            if (sums.Max() >= bestTallest) continue;
            bestTallest = sums.Max();
            best = assign;
        }
        return best;
    }

    private sealed record Plan(int Columns, double ColumnWidth, List<List<InspectorV3Section>> Cols, double Total, double Waste, bool Fits,
        HashSet<InspectorV3Section> Closed, Dictionary<InspectorV3Section, double> Grow)
    {
        /// <summary>Fits first, then fewer sections closed, then less room wasted (or, when nothing fits, less height).</summary>
        public bool IsBetterThan(Plan other)
        {
            if (Fits != other.Fits) return Fits;
            if (!Fits) return Total < other.Total;
            if (Closed.Count != other.Closed.Count) return Closed.Count < other.Closed.Count;
            return Waste < other.Waste;
        }
    }
}
