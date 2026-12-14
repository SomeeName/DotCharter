using Arrangement = DotCharter.Core.Domain.Project.Arrangement;

namespace DotCharter.Services.Parsing.GuitarPro;

public class GpTrackInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class GpImportMetadata
{
    public List<GpBarInfo> Bars { get; } = [];
    public List<GpTempoPoint> TempoPoints { get; } = [];

    /// <summary>Guitar Pro's audio sync points (<c>SyncPoint</c> automations): where each synced bar sits in the tab's
    ///     own audio track, in bar order.</summary>
    public List<GpSyncPoint> SyncPoints { get; } = [];

    /// <summary>The tab's audio track padding (<c>&lt;BackingTrack&gt;&lt;FramePadding&gt;</c>), in 44.1 kHz frames:
    ///     the sync point times are counted from the padded start, so it is taken off every one of them.</summary>
    public long AudioPaddingFrames { get; set; }

    /// <summary>The SHA-1 (hex) of the file the tab's audio track was made from (<c>&lt;OriginalFileSha1&gt;</c>), or empty.</summary>
    public string AudioOriginalSha1 { get; set; } = "";

    /// <summary>Where the tab keeps its audio track inside the <c>.gp</c> archive (<c>&lt;EmbeddedFilePath&gt;</c>), or empty.</summary>
    public string AudioEntryPath { get; set; } = "";

    /// <summary>
    ///     True when the chart plays the tab's own audio track, so the beat map is lined up with the sync points. The
    ///     parser never sets it: the import decides it from the project's audio (<c>GpTabAudio</c>).
    /// </summary>
    public bool UsesTabAudio { get; set; }

    /// <summary>The fermatas of the (unfolded) bars, in bar order.</summary>
    public List<GpFermata> Fermatas { get; } = [];
    public int KeyAccidentals { get; set; }
    public bool KeyIsMinor { get; set; }

    internal ChartData ChordNamingChart() => new() { KeyAccidentals = KeyAccidentals, KeyIsMinor = KeyIsMinor };

    // Score-level song metadata (gpif <Score>, GP3-5 song-attributes header).
    // Both GP importers fill these; the import dialog copies a NON-EMPTY value
    // onto the project's ChartData (SongName/Artist/AlbumName/Charter — all
    // fields the .dcproj round-trips). Empty = the file did not carry it.
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";

    /// <summary>The "tabbed by" credit (gpif <c>&lt;Tabber&gt;</c>, binary
    /// header "tab" field) — maps onto <c>ChartData.Charter</c>.</summary>
    public string Tabber { get; set; } = "";
}

public class GpBarInfo
{
    public int BeatsInMeasure { get; set; } = 4;
    public int NoteDenominator { get; set; } = 4;
    public string TripletFeel { get; set; } = "";

    /// <summary>The AUTHORED master bar this (unfolded) bar plays: two bars with the same
    /// index are one written bar played twice through a repeat. -1 = not known.</summary>
    public int SourceBarIndex { get; set; } = -1;

    /// <summary>Which pass of its repeat this bar is (1 = the first time through).</summary>
    public int RepeatPass { get; set; } = 1;

    public int EndingMask { get; set; }
    public bool StartsBlock { get; set; }
    public bool EndsBlock { get; set; }
    public string Marker { get; set; } = "";
}

public class GpTempoPoint
{
    public int BarIndex { get; set; }

    // Fractional position within the bar in range [0, 1).
    public double BarPosition { get; set; }
    public double Bpm { get; set; }

    /// <summary>Guitar Pro's <c>Linear</c> flag: the tempo glides from this point to the next one (accel. / rit.).</summary>
    public bool IsLinear { get; set; }
}

/// <summary>One Guitar Pro audio sync point: bar <see cref="BarIndex" /> (unfolded) starts at <see cref="FrameOffset" />
///     frames (44.1 kHz) into the padded audio track.</summary>
public class GpSyncPoint
{
    public int BarIndex { get; set; }
    public long FrameOffset { get; set; }

    /// <summary>The tempo Guitar Pro plays from this point on (<c>ModifiedTempo</c>); 0 when not given.</summary>
    public double ModifiedTempo { get; set; }

    /// <summary>The score's own tempo at this point (<c>OriginalTempo</c>); 0 when not given.</summary>
    public double OriginalTempo { get; set; }
}

/// <summary>
///     A Guitar Pro fermata: the beat <see cref="OffsetQuarters" /> quarter notes into (unfolded) bar
///     <see cref="BarIndex" /> is held longer. <see cref="Length" /> is the extra time as a share of that beat
///     (0.5 = the beat lasts half as long again).
/// </summary>
public class GpFermata
{
    public int BarIndex { get; set; }
    public double OffsetQuarters { get; set; }
    public string Type { get; set; } = "Medium";
    public double Length { get; set; }
}

public class GpImportResult
{
    public List<Arrangement> Arrangements { get; } = [];
    /// <summary>Source track ids survive filtering and duplicate display names.</summary>
    public Dictionary<int, Arrangement> ArrangementsByTrackId { get; } = [];
    public GpImportMetadata Metadata { get; } = new();
    internal HashSet<IGuitarSound> DeadSlideSounds { get; } = [];

    /// <summary>The sounds a grace ornament was placed against without the tab stating before or on the beat (D110).</summary>
    internal HashSet<IGuitarSound> GraceTimingGuesses { get; } = [];

    /// <summary>The tab's raw <c>Slide</c> flags per sound, by reference (gpif only; <see cref="GpNoteParser.SlideFlags" />).</summary>
    internal Dictionary<IGuitarSound, int> SlideFlags { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    ///     Per arrangement, how many slide-in ornaments became real slides — a short
    ///     origin sound that slides into the authored note
    ///     (<see cref="GpPostProcessor.MarkSlideIns"/>). That origin is
    ///     indistinguishable from an authored slide in the chart, so this tally is
    ///     the only witness the tab-corpus census has for the ornament.
    /// </summary>
    public Dictionary<Arrangement, int> SlideInsMarked { get; } = [];

    /// <summary>Per arrangement, the hand shapes wider than four frets: kept, but named
    /// in the import report instead of passing silently.</summary>
    public Dictionary<Arrangement, int> WideHandShapes { get; } = [];

    /// <summary>Per arrangement, the source notes the import could not place and dropped:
    /// a string the track does not have, or a negative fret.</summary>
    public Dictionary<Arrangement, int> DroppedNotes { get; } = [];

    /// <summary>Per arrangement, the tones the import left out because the track switches between more than
    ///     <see cref="GpToneChanges.MaxTones"/>, in order of first use. Changes to them are dropped.</summary>
    public Dictionary<Arrangement, IReadOnlyList<string>> DroppedTones { get; } = [];
}
