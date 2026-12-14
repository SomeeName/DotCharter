namespace DotCharter.Services.Editing.ChordShapes;

/// <summary>
///     The name a NEWLY MADE chord template gets: the suggester's first name while "Name new
///     chords automatically" is on (<c>AppConfig.AutoNameNewChords</c>), empty while it is off.
///     Every editor-side creation path asks it — the resolver's mint, accepted hand-shape
///     suggestions, a minted reshape, the chord panel's display seed and Generate fingerings —
///     and Guitar Pro import does for a chord its file leaves unnamed. A name the source carries
///     (a paste's source template, an imported name) is kept by the caller and never asks.
///     <para>
///         Every path takes the <see cref="IChordNamingPolicy" /> its caller got from DI (tests and tools
///         pass <see cref="FixedChordNamingPolicy.Default" />), so a settings change applies to the
///         next chord made.
///     </para>
/// </summary>
public static class NewChordNames
{
    /// <summary>The double-stop naming policy shared by automatic naming and export.</summary>
    public static DoubleStopNameOptions OptionsFor(AppConfig config) =>
        new(config.SuppressDoubleStopChordNames, config.KeepPowerChordNames);

    /// <summary>The name for a new template on <paramref name="frets" />: suggested, or empty while naming is off.</summary>
    public static string For(IChordNamingPolicy policy, Arrangement arrangement, IReadOnlyDictionary<int, int> frets,
        ChordNamingOptions? naming = null) =>
        policy.AutomaticNaming
            ? Suggest(arrangement, frets, naming ?? ChordNamingOptions.For(policy.Style, arrangement, policy.ProjectChartOf(arrangement)),
                policy.DoubleStops)
            : string.Empty;

    /// <summary>The naming options <paramref name="policy" /> gives <paramref name="arrangement" />.</summary>
    public static ChordNamingOptions NamingFor(IChordNamingPolicy policy, Arrangement arrangement, ChartData? sourceChart = null) =>
        ChordNamingOptions.For(policy.Style, arrangement, sourceChart ?? policy.ProjectChartOf(arrangement));

    /// <summary>The first suggestion for an explicit action, independent of automatic naming.</summary>
    public static string Suggest(Arrangement arrangement, IReadOnlyDictionary<int, int> frets,
        ChordNamingOptions options, DoubleStopNameOptions? doubleStops = null)
    {
        var name = ChordNameSuggester.SuggestFirstChordName(arrangement, frets, doubleStops, options);
        return TuningDisplayNames.ChordSuggestion(name, arrangement, options.Key);
    }

    /// <summary>Distinct suggestions for deliberate selection, including manual double-stop names.</summary>
    public static IEnumerable<string> Offers(Arrangement arrangement, IReadOnlyDictionary<int, int> frets, ChordNamingOptions naming) =>
        ChordNameSuggester.SuggestChordNames(arrangement, frets, naming)
            .Select(name => TuningDisplayNames.ChordSuggestion(name, arrangement, naming.Key))
            .Distinct(StringComparer.Ordinal);

    /// <summary>
    ///     Whether an automatic flow may give <paramref name="template" /> a name: naming is on,
    ///     the template has no name yet, and the charter did not choose none.
    /// </summary>
    public static bool MayFill(IChordNamingPolicy policy, ChordTemplate template) =>
        policy.AutomaticNaming && string.IsNullOrEmpty(template.Name) && !template.Unnamed;
}
