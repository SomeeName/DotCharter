using System.Collections.ObjectModel;
using DotCharter.Core.Domain.Events;
using DotCharter.Core.Domain.Vocals;

namespace DotCharter.Core.Domain.Project;

public class ChartProject
{
    /// <summary>
    ///     The project's stable identity (<see cref="ProjectIdentity" />): minted when
    ///     the project is CREATED (so a new, never-saved chart already has one), saved
    ///     as <c>&lt;dcProjectId&gt;</c> on every write, and carried by a move, a copy
    /// or a Save As. It is what the AI chat history keys a conversation by,
    ///     so two projects never see each other's chats. An older <c>.rscp</c> without
    ///     it is given one on open (<c>RscpChartSerializer.Load</c>: derived from the
    ///     file's bytes, so reopening an unsaved legacy file finds the same id), and
    ///     the next save writes it. Not chart content: nothing edits it, nothing undoes
    ///     it, and the restorer copies it only so a clone is the same project.
    /// </summary>
    public string ProjectId { get; set; } = ProjectIdentity.NewId();

    private long _revision = ChartRevisionClock.Next();

    /// <summary>
    ///     A stamp of the whole project, the project-wide twin of <see cref="Arrangement.GetRevision" />: equal
    ///     values mean no committed edit happened in between. The history bumps it on every do, merged gesture
    ///     tick, undo and redo (<c>ChartEditRevisions</c>), so an edit anywhere (a note, the beat grid, a link,
    ///     a tone change) moves it. A proposal of chart steps quotes it and is refused at Apply once it moved.
    ///     <see cref="Charts.ChartProjectCloner.Clone(ChartProject, bool)" /> copies it, so a scratch copy taken to check a
    ///     proposal carries the stamp of the state it was taken from; nothing saves it. Every value comes from
    ///     <see cref="ChartRevisionClock" />, so no other project, no reopened copy and no later app run ever has
    ///     it. A method, not a property, so the reflection walks over the model never see it.
    /// </summary>
    public long GetRevision() => Volatile.Read(ref _revision);

    /// <summary>Records a committed edit to the project: bumps <see cref="GetRevision" />.</summary>
    public void MarkEdited() => Volatile.Write(ref _revision, ChartRevisionClock.Next());

    /// <summary>A copy takes the stamp of the project it was copied from.</summary>
    internal void AdoptRevision(long revision) => Volatile.Write(ref _revision, revision);

    public string AudioFileName { get; set; } = "";
    public double Bpm { get; set; } = 120.0;
    public ChartData Chart { get; set; } = new();
    public string TextContent { get; set; } = "";
    public bool IsBeatMapLocked { get; set; }

    /// <summary>
    ///     Which decode of the song the chart is timed against. <see cref="CurrentAudioTiming" /> (1): an MP3
    ///     starts where its audio starts. 0 (a file without the field): timed against a decode that played
    ///     a LAME MP3 39 ms late; opening it shifts the chart once and sets 1.
    /// </summary>
    public int AudioTiming { get; set; } = CurrentAudioTiming;

    /// <summary>The <see cref="AudioTiming" /> a new or migrated project has.</summary>
    public const int CurrentAudioTiming = 1;

    public ObservableCollection<Stem> Stems { get; set; } = [];

    /// <summary>
    ///     Whether the ORIGINAL mix is silenced while the stems play in its place.
    /// </summary>
    /// <remarks>
    ///     The other half of <see cref="Stem.Muted" />, and it has to be saved with
    ///     it. Saving only the stem half would make the mixer re-derive this one on every
    ///     load as "muted, because stems exist", so the state "I want the original,
    ///     not the stems" — which the mixer's own cross-track exclusion produces by
    ///     muting all six stems — would come back as EVERY channel muted, i.e. a project
    ///     that opens completely silent with a healthy engine and nothing in the log.
    ///     Absent from an older <c>.rscp</c>, it is derived as "muted iff any stem is
    ///     audible", which reads those files the way they were meant.
    /// </remarks>
    public bool OriginalMixMuted { get; set; } = true;

    /// <summary>
    /// Guitar roles: the stem mixer plays the guitar stem as two derived
    ///     stems, Lead (what sits in the centre) and Rhythm (what is panned to the
    ///     sides), in its place. A way of LISTENING, like the stems' own mute and
    ///     solo: the guitar stem itself is untouched and stays in <see cref="Stems" />.
    ///     Saved as <c>&lt;stems guitarRoles="true"&gt;</c>, absent when off.
    /// </summary>
    public bool GuitarRolesSplit { get; set; }

    /// <summary>
    /// Where this project's content came from. Set on import by
    ///     a source that marks its content play-only; <see cref="ChartProvenance.PlayOnly" />
    ///     makes the whole project play-only (the beats, lyrics and showlights are
    ///     the source's too). Saved as <c>&lt;dcProvenance&gt;</c>, absent when
    ///     unrestricted.
    /// </summary>
    public ChartProvenance Provenance { get; set; }
    public ObservableCollection<string> ArrangementFiles { get; set; } = [];
    public ObservableCollection<BeatMarker> Beats { get; set; } = [];
    public ObservableCollection<Showlight> Showlights { get; set; } = [];
    public ObservableCollection<VocalTrack> VocalTracks { get; set; } = [];
    public ObservableCollection<Arrangement> Arrangements { get; set; } = [];
    public ObservableCollection<Bookmark> Bookmarks { get; set; } = [];
    public ObservableCollection<ChartAnnotation> Annotations { get; set; } = [];

    /// <summary>Full Rocksmith tone definitions the project owns (authored in
    /// the tone editor or imported from an existing package), keyed by
    /// <see cref="ToneDefinition.Key"/>. Arrangements reference them by name
    /// via their tone slots / tone changes; the exporter embeds the referenced
    /// bodies into the package manifest.</summary>
    public ObservableCollection<ToneDefinition> ToneDefinitions { get; set; } = [];

    /// <summary>How the built-in chart synth plays this song: one rule set for
    /// guitar arrangements, one for bass. Saved as <c>dcSynthPlayStyle</c> only when it
    /// differs from the defaults.</summary>
    public ChartSynthPlayStyle SynthPlayStyle { get; set; } = new();

    /// <summary>Linked measures: groups of runs kept equal across their copies. Saved as
    /// <c>dcLinkGroups</c> only when non-empty. See <see cref="LinkGroup" />.</summary>
    public ObservableCollection<LinkGroup> LinkGroups { get; set; } = [];

    /// <summary>Written Guitar Pro bars on the imported beat grid, saved as <c>dcGpSource</c>.</summary>
    public ObservableCollection<GpSourceBar> GpSourceBars { get; set; } = [];

    /// <summary>The Guitar Pro file the last add-new import read, as it was then; empty when none. Saved with <c>dcGpSource</c>.</summary>
    public string GpSourceFile { get; set; } = "";

    /// <summary>The tab files kept with the project, one entry per source file and every stored version of it. Saved as <c>dcStoredTabs</c>.</summary>
    public List<StoredTab> StoredTabs { get; set; } = [];

    /// <summary>Per arrangement, the stored tab version and track its notes came from. Saved with <c>dcStoredTabs</c>.</summary>
    public List<TabLink> TabLinks { get; set; } = [];

    /// <summary>The chart-check warnings the charter ignored in the Issues tab, saved as
    /// <c>dcIgnoredFindings</c> only when non-empty. See <see cref="Validation.IgnoredFinding" />.</summary>
    public ObservableCollection<Validation.IgnoredFinding> IgnoredFindings { get; set; } = [];

    /// <summary>The newest finished proposals (<see cref="ProposalHistoryEntry" />), oldest first, saved as
    /// <c>dcProposalHistory</c> only when non-empty. Not chart content: nothing undoes it.</summary>
    public ObservableCollection<ProposalHistoryEntry> ProposalHistory { get; set; } = [];

    /// <summary>
    ///     Top-level project nodes a NEWER build wrote that this build does not
    ///     understand, each as one normalized XML fragment, in the order they
    ///     appeared in the file. Carried through untouched so the next save puts
    ///     them back instead of deleting them — the forward-compatibility half of
    ///     <c>docs/DCPROJ-FORMAT-GUARANTEES.md</c>.
    ///     <para>
    ///         Empty for every project this build's writer produced, for every
    ///         import, and for a brand-new chart: it only ever holds bytes that
    ///         came off disk. It is deliberately NOT a general extension point —
    ///         nothing in the app may read, write or interpret its contents. The
    ///         `.dcproj` reader is the only producer and the `.dcproj` writer the
    ///         only consumer.
    ///     </para>
    ///     <para>
    ///         Only the ROOT's own children are captured. Unknown attributes, and
    ///         unknown nodes nested deeper (on a note, a chord, an arrangement),
    ///         are dropped — re-attaching those needs an identity the format does
    ///         not give them, and mis-attaching a newer build's hint to the wrong
    ///         note is worse than losing it. The guarantees doc states that split
    ///         as a promise; `RscpForwardCompatibilityTests` pins it.
    ///     </para>
    /// </summary>
    public ObservableCollection<string> UnknownRscpNodes { get; set; } = [];

    /// <summary>
    ///     The writer version (or <c>format-N</c> when only the chart format is newer) of
    ///     the NEWER build that wrote the file this project was loaded from, else null.
    ///     Not persisted: it exists so the session can warn on open and the saver can keep
    ///     a <c>.bak</c> of the original before the first overwrite drops what this build
    ///     cannot re-attach.
    /// </summary>
    public string? NewerWriterVersion { get; set; }
}
