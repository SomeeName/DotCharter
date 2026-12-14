using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What a held chart-steps proposal reads and writes when at least one of its steps works on more than one spot:
///     the spans of its range steps (<see cref="ChartOperationFootprint" />) plus the named parts of the project its
///     whole-project steps declare (<see cref="PartsOf" />: the beat grid, every arrangement, one whole arrangement, the
///     show lights, the song details, the tones, the annotations and so on), each with a hash of what it held when the
///     proposal was checked. The proposal turns stale only when one of those changed, so a tempo proposal survives an
///     applied edit to the song details and a show-light proposal survives a note edit. A step kind with no declared
///     footprint has none, and its proposal keeps the strict check: stale on any applied change.
/// </summary>
public sealed record ChartProjectPartsFootprint(IReadOnlyList<ChartOperationSpan> Spans, IReadOnlyDictionary<string, string> Parts)
{
    /// <summary>The beat grid and its lock.</summary>
    public const string Grid = "beatGrid";

    /// <summary>Every arrangement, whole.</summary>
    public const string Arrangements = "arrangements";

    /// <summary>The project's show lights.</summary>
    public const string Showlights = "showlights";

    /// <summary>The song details (title, artist, album and the rest of the song metadata).</summary>
    public const string SongDetails = "songDetails";

    /// <summary>The project's tone definitions.</summary>
    public const string Tones = "tones";

    /// <summary>The annotations.</summary>
    public const string Annotations = "annotations";

    /// <summary>The bookmarks.</summary>
    public const string Bookmarks = "bookmarks";

    /// <summary>The vocal tracks.</summary>
    public const string VocalTracks = "vocalTracks";

    /// <summary>The link groups and their placements.</summary>
    public const string LinkGroups = "linkGroups";

    private const string ArrangementPrefix = "arrangement:";
    private const string SpansPart = "spans";

    private static readonly JsonSerializerOptions Json = new() { ReferenceHandler = ReferenceHandler.IgnoreCycles };

    // Everything a step that moves the grid can carry along with it.
    private static readonly string[] GridAndChart = [Grid, Arrangements, Showlights, VocalTracks, Annotations, Bookmarks, LinkGroups];

    /// <summary>The part that holds one whole arrangement, named by its place and its name.</summary>
    public static string Arrangement(ChartArrangementTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return ArrangementPrefix + target.Index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + target.Name;
    }

    /// <summary>
    ///     The footprint of <paramref name="steps" /> on <paramref name="project" />; null when any step has no declared
    ///     footprint (unknown or unclear), or when a place it names is gone.
    /// </summary>
    public static ChartProjectPartsFootprint? Of(ChartProject project, IReadOnlyList<ChartOperationStep> steps, ChartPartHashes? hashes = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(steps);
        var spans = new List<ChartOperationSpan>();
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var step in steps)
        {
            if (ChartOperationFootprint.StepSpans(project, step) is { } stepSpans)
            {
                spans.AddRange(stepSpans);
                continue;
            }

            if (PartsOf(step) is not { } parts) return null;
            names.UnionWith(parts);
        }

        if (names.Count == 0) return null;
        var taken = HashesOf(project, spans, names, hashes);
        return taken is null ? null : new ChartProjectPartsFootprint(spans, taken);
    }

    /// <summary>
    ///     True when every part is as it was when the proposal was checked. With <paramref name="hashes" />, a part is read
    ///     once per project revision however many proposals ask, instead of once per proposal.
    /// </summary>
    public bool StillMatches(ChartProject project, ChartPartHashes? hashes = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var now = HashesOf(project, Spans, Parts.Keys.Where(k => k != SpansPart), hashes);
        return now is not null && now.Count == Parts.Count &&
            Parts.All(p => now.TryGetValue(p.Key, out var hash) && string.Equals(hash, p.Value, StringComparison.Ordinal));
    }

    /// <summary>
    ///     The project parts a whole-project step kind reads and writes; null for a kind with no declared footprint, which
    ///     keeps the strict check. Steps with a span (<see cref="ChartOperationFootprint" />) are not asked.
    /// </summary>
    public static IReadOnlyList<string>? PartsOf(ChartOperationStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (!Declared.TryGetValue(step.GetType(), out var declared)) return null;
        if (!declared.OwnArrangement) return declared.Parts;
        return step.GetType().GetProperty("Arrangement", typeof(ChartArrangementTarget))?.GetValue(step) is ChartArrangementTarget target
            ? [.. declared.Parts, Arrangement(target)]
            : null;
    }

    // Each whole-project step kind and the parts it declares; OwnArrangement adds the whole arrangement the step names.
    private static readonly Dictionary<Type, (string[] Parts, bool OwnArrangement)> Declared = BuildDeclared();

    private static Dictionary<Type, (string[] Parts, bool OwnArrangement)> BuildDeclared()
    {
        var table = new Dictionary<Type, (string[] Parts, bool OwnArrangement)>();
        void Add(string[] parts, bool ownArrangement, params Type[] types)
        {
            foreach (var type in types) table.Add(type, (parts, ownArrangement));
        }

        Add(GridAndChart, false, typeof(MoveBeatStep), typeof(SetBeatStep), typeof(InsertBeatStep), typeof(RemoveBeatStep),
            typeof(TempoRampStep), typeof(FermataStep), typeof(AnchorMeasuresStep), typeof(ClearAnchorsStep), typeof(InsertMeasuresStep),
            typeof(RemoveMeasuresStep), typeof(MoveBeatGridStep), typeof(AddMeasuresStep), typeof(SetMeasureTempoStep),
            typeof(AlignBeatGridStep), typeof(ApplyBpmEstimateStep), typeof(LockBeatMapStep));
        Add([Showlights, Grid, Arrangements], false, typeof(GenerateShowlightsStep));
        Add([Showlights], false, typeof(AddShowlightStep), typeof(MoveShowlightStep), typeof(RemoveShowlightStep));
        Add([SongDetails], false, typeof(SetSongMetadataStep));
        Add([Tones], true, typeof(SetArrangementTonesStep), typeof(ReplaceToneInArrangementStep));
        Add([Tones, Grid], true, typeof(SetToneChangeToneStep), typeof(AddToneChangeStep), typeof(MoveToneChangeStep),
            typeof(RemoveToneChangesStep));
        Add([Grid], true, typeof(StampSectionStep), typeof(PropagatePhraseStep), typeof(SetAudioCheckSpotsStep));
        Add([Arrangements, Grid], false, typeof(RenameSectionStep), typeof(DeleteSectionStep));
        Add([Annotations], false, typeof(AddAnnotationStep), typeof(EditAnnotationStep), typeof(ResolveAnnotationStep),
            typeof(DeleteAnnotationStep));
        Add([Bookmarks], false, typeof(SetBookmarkStep), typeof(ClearBookmarkStep));
        return table;
    }

    // One hash per part, the spans' content as one more; null when a span or a named arrangement is gone.
    private static Dictionary<string, string>? HashesOf(ChartProject project, IReadOnlyList<ChartOperationSpan> spans, IEnumerable<string> names,
        ChartPartHashes? cache)
    {
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (spans.Count > 0)
        {
            if (ChartOperationFootprint.Over(project, spans) is not { } over) return null;
            hashes[SpansPart] = over.Content;
        }

        foreach (var name in names)
        {
            var hash = cache is null ? HashOf(project, name, null) : cache.Of(project, name, (p, n) => HashOf(p, n, cache));
            if (hash is null) return null;
            hashes[name] = hash;
        }

        return hashes;
    }

    // The hash of one part as the project is now; null when it names an arrangement that is gone, or cannot be read.
    private static string? HashOf(ChartProject project, string name, ChartPartHashes? cache) =>
        ContentOf(project, name, cache) is { } text ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))) : null;

    // The text of one part as the project is now; null when it names an arrangement that is gone, or cannot be read.
    private static string? ContentOf(ChartProject project, string name, ChartPartHashes? cache)
    {
        try
        {
            return name switch
            {
                Grid => GridText(project),
                Arrangements => string.Join("\n", project.Arrangements.Select(a => Digest(a, cache))),
                Showlights => JsonSerializer.Serialize(project.Showlights, Json),
                SongDetails => JsonSerializer.Serialize(project.Chart, Json),
                Tones => JsonSerializer.Serialize(project.ToneDefinitions, Json),
                Annotations => JsonSerializer.Serialize(project.Annotations, Json),
                Bookmarks => JsonSerializer.Serialize(project.Bookmarks, Json),
                VocalTracks => JsonSerializer.Serialize(project.VocalTracks, Json),
                LinkGroups => LinkText(project),
                _ when name.StartsWith(ArrangementPrefix, StringComparison.Ordinal) => ArrangementText(project, name, cache),
                _ => null
            };
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or JsonException)
        {
            return null;
        }
    }

    private static string? ArrangementText(ChartProject project, string name, ChartPartHashes? cache)
    {
        foreach (var (arrangement, index) in project.Arrangements.Select((a, i) => (a, i)))
        {
            if (string.Equals(Arrangement(new ChartArrangementTarget(index, arrangement.Name)), name, StringComparison.Ordinal))
                return Digest(arrangement, cache);
        }

        return null;
    }

    // One arrangement's content as a digest; with a cache, read again only when the arrangement's own revision moved.
    private static string Digest(Arrangement arrangement, ChartPartHashes? cache) =>
        cache is null ? Scan(arrangement) : cache.DigestOf(arrangement, Scan);

    private static string Scan(Arrangement arrangement) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(arrangement, Json))));

    private static string GridText(ChartProject project)
    {
        var text = new StringBuilder().Append(project.IsBeatMapLocked).Append('|');
        foreach (var beat in project.Beats)
        {
            text.Append(beat.Time).Append(',').Append(beat.IsMeasure).Append(',').Append(beat.BeatsInMeasure).Append(',')
                .Append(beat.NoteDenominator).Append(',').Append(beat.Bpm).Append(',').Append(beat.IsAnchor).Append(';');
        }

        return text.ToString();
    }

    // A placement holds its arrangement by reference, so it is named by the arrangement's place.
    private static string LinkText(ChartProject project)
    {
        var text = new StringBuilder();
        foreach (var group in project.LinkGroups)
        {
            text.Append(group.Id).Append(',').Append(group.Letter).Append(',').Append(group.Name).Append(',').Append(group.Rule).Append('[');
            foreach (var placement in group.Placements)
            {
                var index = placement.Arrangement is null ? -1 : project.Arrangements.IndexOf(placement.Arrangement);
                text.Append(index).Append('@').Append(placement.Position.ToString()).Append('-').Append(placement.EndPosition.ToString()).Append(';');
            }

            text.Append(']');
        }

        return text.ToString();
    }
}
