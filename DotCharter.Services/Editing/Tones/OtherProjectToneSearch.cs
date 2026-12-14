using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Tones;

/// <summary>A project the app knows (the recent-projects list): where it is and what the list calls it.</summary>
public sealed record KnownProject(string Path, string DisplayName);

/// <summary>
///     One tone found in another project: the tone as saved (<see cref="Tone" /> is a copy, ready to import), the song it
///     belongs to, its chain in signal order, its descriptors, and the arrangements of that song that use it.
/// </summary>
public sealed record ToneSearchHit(string ProjectPath, string Song, ToneDefinition Tone, string Chain, IReadOnlyList<string> Descriptors,
    IReadOnlyList<string> UsedBy);

/// <summary>A project the search could not read, and why; the search goes on without it.</summary>
public sealed record ToneSearchNote(string ProjectPath, string Reason);

/// <summary>What a search found and which projects it had to skip.</summary>
public sealed record ToneSearchResult(IReadOnlyList<ToneSearchHit> Hits, IReadOnlyList<ToneSearchNote> Notes);

/// <summary>
///     Searches the tones of the user's other projects by name and by character. Every project is read with
///     <see cref="DotCharterToneFiles" />: parsed only, never opened in the editor and never written. A missing or broken
///     file is skipped with a note.
///     <para>
///         The character is matched on what the tone says about itself: its descriptors (Clean, Chorus, Overdrive, Lead,
///         Bass, ...), its name and key, and the names of the gear in its chain. Every word of the character must match one of
///         them.
///     </para>
/// </summary>
public static class OtherProjectToneSearch
{
    /// <summary>The words a character may be typed as, each with the other words that mean the same on a chain.</summary>
    private static readonly Dictionary<string, string[]> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["overdrive"] = ["overdrive", "drive", "crunch"],
        ["distortion"] = ["distortion", "high gain"],
        ["lead"] = ["lead"],
        ["clean"] = ["clean"],
        ["chorus"] = ["chorus"],
        ["bass"] = ["bass"]
    };

    /// <summary>
    ///     The tones of <paramref name="projects" /> that match, in the order of the projects then of each project's tones.
    ///     <paramref name="query" /> is a text in the tone's name, key or song; <paramref name="character" /> its sound; both
    ///     optional. <paramref name="openPath" /> (the project being edited) is left out.
    /// </summary>
    public static ToneSearchResult Search(IEnumerable<KnownProject> projects, string? query, string? character, string? openPath = null,
        IAppLogger? logger = null)
    {
        var hits = new List<ToneSearchHit>();
        var notes = new List<ToneSearchNote>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var words = (character ?? "").Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var known in projects)
        {
            if (string.IsNullOrWhiteSpace(known.Path) || !seen.Add(SafeFull(known.Path))) continue;
            if (openPath is not null && string.Equals(SafeFull(known.Path), SafeFull(openPath), StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(known.Path))
            {
                notes.Add(new ToneSearchNote(known.DisplayName, "the file is gone"));
                continue;
            }

            try
            {
                var chart = DotCharterToneFiles.ReadChart(known.Path, logger);
                var song = string.IsNullOrWhiteSpace(chart.Chart.Artist) ? chart.Chart.SongName : $"{chart.Chart.Artist} - {chart.Chart.SongName}";
                foreach (var tone in chart.ToneDefinitions)
                {
                    var hit = Describe(known.Path, song, chart, tone);
                    if (Matches(hit, query, words)) hits.Add(hit);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger?.Warning(AppLogCategory.Project, "Tone search skipped a project it could not read.", e);
                notes.Add(new ToneSearchNote(known.DisplayName, e.Message));
            }
        }

        return new ToneSearchResult(hits, notes);
    }

    private static ToneSearchHit Describe(string path, string song, ChartProject chart, ToneDefinition tone)
    {
        var copy = new ToneDefinition { Key = tone.Key, Name = tone.Name, Json = tone.Json };
        var usedBy = ToneUses.Of(chart, tone).Select(u => u.ArrangementName).Distinct(StringComparer.Ordinal).ToList();
        if (!RsToneJsonParser.TryParse(tone.Json, out var parsed)) return new ToneSearchHit(path, song, copy, "", [], usedBy);
        var chain = string.Join(" > ", parsed!.InSignalOrder().Select(g => GearName(g.GearKey)));
        var descriptors = parsed.ToneDescriptors.Select(DescriptorName).ToList();
        return new ToneSearchHit(path, song, copy, chain, descriptors, usedBy);
    }

    private static bool Matches(ToneSearchHit hit, string? query, string[] words)
    {
        var named = string.IsNullOrWhiteSpace(query) || new[] { hit.Tone.Name, hit.Tone.Key, hit.Song }
            .Any(t => t.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!named) return false;
        var sound = new[] { hit.Tone.Name, hit.Tone.Key, hit.Chain }.Concat(hit.Descriptors).ToList();
        return words.All(w => (Aliases.TryGetValue(w, out var same) ? same : [w])
            .Any(a => sound.Any(s => s.Contains(a, StringComparison.OrdinalIgnoreCase))));
    }

    private static string GearName(string key) => RsGearCatalog.Shared.TryGetGear(key, out var gear) ? gear.Name : key;

    private static string DescriptorName(string uiName) =>
        RsToneAuthoring.Descriptors.FirstOrDefault(d => string.Equals(d.UIName, uiName, StringComparison.Ordinal))?.Name ?? uiName;

    private static string SafeFull(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
