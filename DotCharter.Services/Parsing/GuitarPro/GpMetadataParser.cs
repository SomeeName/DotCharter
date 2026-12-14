using System.Globalization;
using System.Xml.Linq;

namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>
///     Extracts song-level metadata (time-signature sequence, initial key,
///     tempo automations) from a Guitar Pro <c>score.gpif</c> document. Pure
///     functions — no instance state.
/// </summary>
public static class GpMetadataParser
{
    public static void Populate(XDocument doc, GpImportMetadata meta)
    {
        var root = doc.Root;
        if (root == null) return;

        // Score-level song metadata. GP writes these as CDATA; XElement.Value
        // unwraps that. Trimmed because Guitar Pro preserves stray user
        // whitespace verbatim, and a whitespace-only value must read as empty
        // (the ChartData sentinel rule: blank means "not carried", and every
        // downstream blank check keys on that).
        var score = root.Element("Score");
        if (score != null)
        {
            meta.Title = score.Element("Title")?.Value.Trim() ?? "";
            meta.Artist = score.Element("Artist")?.Value.Trim() ?? "";
            meta.Album = score.Element("Album")?.Value.Trim() ?? "";
            meta.Tabber = score.Element("Tabber")?.Value.Trim() ?? "";
        }

        var masterBars = root.Element("MasterBars");
        var unfolded = masterBars != null
            ? GpMasterBarSequence.Unfold(masterBars)
            : [];

        var firstKeyCaptured = false;
        foreach (var entry in unfolded)
        {
            ReadFermatas(entry.Element, meta.Bars.Count, meta);
            var mb = entry.Element;
            var bar = ReadBar(mb);
            bar.SourceBarIndex = entry.OriginalIndex;
            bar.RepeatPass = entry.RepeatPass;
            bar.EndingMask = entry.EndingMask;
            bar.StartsBlock = entry.StartsBlock;
            bar.EndsBlock = entry.EndsBlock;
            bar.Marker = GpArrangementParser.ReadMasterBarSection(mb)?.Trim() ?? "";
            meta.Bars.Add(bar);
            if (!firstKeyCaptured)
                firstKeyCaptured = TryReadKey(mb, meta);
        }

        var automations = root.Element("MasterTrack")?.Element("Automations");
        if (automations != null)
        {
            ReadTempoPoints(automations, unfolded, meta);
            ReadSyncPoints(automations, unfolded, meta);
        }

        ReadAudioTrack(root, meta);
    }

    /// <summary>
    ///     The bar's fermatas (<c>&lt;Fermatas&gt;&lt;Fermata&gt;</c>: <c>Type</c>, <c>Offset</c> as a fraction of quarter
    ///     notes from the bar start, the way alphaTab reads it, and <c>Length</c>). A fermata in a repeated bar is held on
    ///     every pass, because the bar is read once per pass.
    /// </summary>
    private static void ReadFermatas(XElement mb, int barIndex, GpImportMetadata meta)
    {
        foreach (var f in mb.Element("Fermatas")?.Elements("Fermata") ?? [])
        {
            var type = f.Element("Type")?.Value.Trim() ?? "";
            if (type.Length == 0) type = "Medium";
            double.TryParse(f.Element("Length")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var length);
            meta.Fermatas.Add(new GpFermata
            {
                BarIndex = barIndex,
                OffsetQuarters = ReadFraction(f.Element("Offset")?.Value),
                Type = type,
                Length = double.IsFinite(length) ? length : 0
            });
        }
    }

    /// <summary>A <c>"n/d"</c> fraction; 0 when it is missing or does not parse.</summary>
    private static double ReadFraction(string? text)
    {
        var parts = text?.Split('/') ?? [];
        if (parts.Length != 2) return 0;
        var n = ReadPositive(parts[0]);
        var d = ReadPositive(parts[1]);
        if (d <= 0) return 0;
        var value = n / d;
        return double.IsFinite(value) && value > 0 ? value : 0;
    }

    /// <summary>
    ///     The <c>SyncPoint</c> automations. Each names its bar by the WRITTEN bar and the pass through it
    ///     (<c>BarIndex</c>, <c>BarOccurrence</c> counted from 0), so it lands on that pass of the unfolded bars.
    /// </summary>
    private static void ReadSyncPoints(XElement automations, List<GpMasterBarSequence.UnfoldedBar> unfolded, GpImportMetadata meta)
    {
        foreach (var a in automations.Elements("Automation"))
        {
            if (!string.Equals(a.Element("Type")?.Value.Trim(), "SyncPoint", StringComparison.OrdinalIgnoreCase)) continue;
            var value = a.Element("Value");
            if (value == null) continue;
            if (!int.TryParse(value.Element("BarIndex")?.Value ?? a.Element("Bar")?.Value, CultureInfo.InvariantCulture, out var bar)) continue;
            if (!long.TryParse(value.Element("FrameOffset")?.Value, CultureInfo.InvariantCulture, out var frames)) continue;
            int.TryParse(value.Element("BarOccurrence")?.Value, CultureInfo.InvariantCulture, out var occurrence);
            var unfoldedIndex = UnfoldedIndex(unfolded, bar, occurrence);
            if (unfoldedIndex < 0) continue;
            meta.SyncPoints.Add(new GpSyncPoint
            {
                BarIndex = unfoldedIndex,
                FrameOffset = frames,
                ModifiedTempo = ReadPositive(value.Element("ModifiedTempo")?.Value),
                OriginalTempo = ReadPositive(value.Element("OriginalTempo")?.Value)
            });
        }

        meta.SyncPoints.Sort((x, y) => x.BarIndex.CompareTo(y.BarIndex));
    }

    /// <summary>The unfolded index of pass <paramref name="occurrence" /> (from 0) through written bar <paramref name="bar" />; -1 when there is none.</summary>
    private static int UnfoldedIndex(List<GpMasterBarSequence.UnfoldedBar> unfolded, int bar, int occurrence)
    {
        var seen = 0;
        for (var i = 0; i < unfolded.Count; i++)
        {
            if (unfolded[i].OriginalIndex != bar) continue;
            if (seen++ == Math.Max(0, occurrence)) return i;
        }

        return unfolded.Count == 0 && occurrence <= 0 ? bar : -1;
    }

    private static double ReadPositive(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value > 0
            ? value
            : 0;

    /// <summary>The audio track's padding and the asset it plays (<c>&lt;BackingTrack&gt;</c> and its <c>&lt;Asset&gt;</c>).</summary>
    private static void ReadAudioTrack(XElement root, GpImportMetadata meta)
    {
        var track = root.Element("BackingTrack");
        if (track == null) return;
        if (long.TryParse(track.Element("FramePadding")?.Value, CultureInfo.InvariantCulture, out var padding))
            meta.AudioPaddingFrames = padding;

        var assetId = track.Element("AssetId")?.Value.Trim() ?? "";
        var asset = root.Element("Assets")?.Elements("Asset")
            .FirstOrDefault(a => string.Equals(a.Attribute("id")?.Value, assetId, StringComparison.Ordinal));
        if (asset == null) return;
        meta.AudioOriginalSha1 = asset.Element("OriginalFileSha1")?.Value.Trim() ?? "";
        meta.AudioEntryPath = asset.Element("EmbeddedFilePath")?.Value.Trim() ?? "";
    }

    private static GpBarInfo ReadBar(XElement mb)
    {
        var bar = new GpBarInfo();
        var parts = mb.Element("Time")?.Value.Split('/');
        if (parts is { Length: 2 } && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var n) &&
            int.TryParse(parts[1], CultureInfo.InvariantCulture, out var d))
        {
            // This is the THIRD reader of <Time>, and it was the one that
            // did not clamp. GpBeatMapBuilder allocates a BeatMarker (plus
            // a LINQ pass) per iteration of `beatInBar < beatsInMeasure`,
            // so `<Time>2000000000/4</Time>` hung the import and then ran
            // out of memory — behind AppConfig.GpImportTimeSignatures,
            // which is ON by default. Its sibling GpArrangementParser reads
            // the SAME element three hundred lines away and has clamped it
            // all along; the bounds live in one place now so a fourth
            // reader cannot drift from them again.
            bar.BeatsInMeasure = Math.Clamp(n, 1, GpFormatBounds.MaxBeatsInMeasure);
            bar.NoteDenominator = Math.Clamp(d, 1, GpFormatBounds.MaxNoteDenominator);
        }

        var feel = mb.Element("TripletFeel")?.Value;
        if (!string.IsNullOrWhiteSpace(feel)) bar.TripletFeel = feel;
        return bar;
    }

    /// <summary>The song's key from the bar's <c>&lt;Key&gt;</c>; false when the bar carries none.</summary>
    private static bool TryReadKey(XElement mb, GpImportMetadata meta)
    {
        var keyNode = mb.Element("Key");
        if (keyNode == null) return false;

        if (int.TryParse(keyNode.Element("AccidentalCount")?.Value, CultureInfo.InvariantCulture, out var acc))
            meta.KeyAccidentals = acc;
        var mode = keyNode.Element("Mode")?.Value;
        meta.KeyIsMinor = string.Equals(mode, "Minor", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private static void ReadTempoPoints(XElement automations, List<GpMasterBarSequence.UnfoldedBar> unfolded,
        GpImportMetadata meta)
    {
        // Build map: original bar index -> list of unfolded indices that
        // reference it, so a tempo point inside a repeated section fires on
        // every pass.
        var origToUnfolded = new Dictionary<int, List<int>>();
        for (var idx = 0; idx < unfolded.Count; idx++)
        {
            var orig = unfolded[idx].OriginalIndex;
            if (!origToUnfolded.TryGetValue(orig, out var list))
                origToUnfolded[orig] = list = [];
            list.Add(idx);
        }

        foreach (var a in automations.Elements("Automation"))
        {
            if (!TryReadTempo(a, out var origBarIdx, out var pos, out var bpm)) continue;
            var linear = string.Equals(a.Element("Linear")?.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase);

            if (origToUnfolded.TryGetValue(origBarIdx, out var passes))
            {
                foreach (var unfoldedIdx in passes)
                {
                    meta.TempoPoints.Add(new GpTempoPoint
                    { BarIndex = unfoldedIdx, BarPosition = pos, Bpm = bpm, IsLinear = linear });
                }
            }
            else
            {
                meta.TempoPoints.Add(new GpTempoPoint
                { BarIndex = origBarIdx, BarPosition = pos, Bpm = bpm, IsLinear = linear });
            }
        }
    }

    private static bool TryReadTempo(XElement a, out int origBarIdx, out double pos, out double bpm)
    {
        pos = 0.0;
        bpm = 0.0;
        if (!string.Equals(a.Element("Type")?.Value, "Tempo", StringComparison.OrdinalIgnoreCase))
        {
            origBarIdx = 0;
            return false;
        }

        if (!int.TryParse(a.Element("Bar")?.Value, CultureInfo.InvariantCulture, out origBarIdx)) return false;
        var posStr = a.Element("Position")?.Value;
        if (!string.IsNullOrWhiteSpace(posStr))
            double.TryParse(posStr, NumberStyles.Float, CultureInfo.InvariantCulture, out pos);

        var valueStr = a.Element("Value")?.Value ?? "";
        var valueParts = valueStr.Split([' '], StringSplitOptions.RemoveEmptyEntries);
        if (valueParts.Length == 0) return false;
        if (!double.TryParse(valueParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out bpm))
            return false;
        // A non-positive (or non-finite) tempo makes GpBeatMapBuilder's
        // `60000.0 / bpm` Infinity, so every later BeatMarker.Time is
        // Infinity and the imported project is unusable with no error; a
        // negative one gives a backwards grid, silently breaking
        // TimelineMath.BinarySearchBeats' ascending-order assumption. Both
        // sibling paths already guard (GpLegacyImporter, SongsterrConverter).
        return double.IsFinite(bpm) && bpm > 0;
    }
}
