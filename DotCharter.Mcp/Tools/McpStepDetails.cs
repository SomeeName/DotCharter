using Op = DotCharter.Mcp.Tools.OperationStepOp;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     Each step's own paragraph for <c>describe_op</c>: its fields and what each means, its limits and its refusals.
///     The notes a family of steps shares are in <see cref="McpStepGuide" />.
/// </summary>
internal static class McpStepDetails
{
    public static readonly IReadOnlyDictionary<Op, string> Text = new Dictionary<Op, string>
    {
        [Op.CopyStructure] = "from, to, optional emptyPhrasesNoguitar, optional restateAnchors, optional fitToTarget: copy the sections and phrases of from onto to; markers at " +
            "the same place are overwritten, others stay. emptyPhrasesNoguitar: phrases of to left with no notes are named noguitar, COUNT and END stay. " +
            "restateAnchors: each phrase start of to that plays something and has no FHP anchor gets a copy of the one in force there. " +
            "fitToTarget: a noguitar marker over notes of to is named for the section before (or transition); a marker cutting a ringing note moves to the next bar line, and a hand shape held across it is split there (as splitHandShapesAtMarkers does); the answer lists each change in notes.",
        [Op.CopyEdits] = "from, to, optional features (any of techniques, fingerings, handShapes, anchors; all when left out), optional fromMeasure, toMeasure (1-based, both included; only those measures): copy the charting edits of from onto to wherever both play the same sound, as Copy edits to another arrangement does: " +
            "techniques, chord fingerings, hand shapes and FHP anchors, matched by pitch when strings or tuning differ; a hand shape copies only when it lies wholly inside the range. It overwrites what to charted " +
            "differently there and makes its easier levels again; check it first with preview_sync. A different capo is allowed: fretted notes match and " +
            "open strings are skipped. Refused with arrangement-mismatch for vocals or no string tuned alike.",
        [Op.MoveGrid] = "offsetMs, or firstMeasureAtMs: move the whole beat grid; every note keeps its time.",
        [Op.AddMeasures] = "count, atStart: whole measures before the first beat or after the last; the chart keeps its times.",
        [Op.SetTempo] = "fromMeasure, toMeasure, bpm: the beats after the range keep their spacing, the chart follows the beats.",
        [Op.AddSilence] = "seconds, atStart: above 0 and at most 600 s, only as the FIRST step. Nothing is written while the proposal waits; on Apply the " +
            "app pads the song and its stems as Tempo map > Add silence does (at the start moving the chart with the music), then runs the other steps on " +
            "the padded chart.",
        [Op.CreateLink] = "runs, optional name: runs that already play the same in compatible arrangements become one group.",
        [Op.LinkAll] = "arrangements: link every clean suggestion of find_link_suggestions.",
        [Op.AddLinkPlacement] = "group, groupId, runs: add placements to a link group (get_link_groups names it).",
        [Op.Unlink] = "group, groupId, runs: the placements to take out.",
        [Op.SplitLinkGroup] = "group, groupId: one group per arrangement.",
        [Op.RenameLinkGroup] = "group, groupId, name.",
        [Op.CopyToNearRepeats] = "arrangement, fromMeasure, optional editedNotesOnly and link: copy that bar onto every bar find_near_repeats pairs it with (all but one or two notes the same); bars that play it exactly stay.",
        [Op.UnlinkAll] = "optional arrangements: every link group and placement in them goes, or every one in the project when left out.",
        [Op.FixChart] = "groups: errors = Auto-fix arrangements, polish = Improve chart, or both; over every arrangement, as Tools > Fix chart.",
        [Op.ExportFix] = "arrangement, fix: autoFix; fillFhp = fret-hand positions before each level's first anchor, none moved; or generateStructure = " +
            "COUNT and END phrases and noguitar over silences.",
        [Op.GenerateHandShapes] = "arrangement: a hand shape over every chord none covers, on every level.",
        [Op.GenerateFhp] = "arrangement: replaces every level's FHP anchors with the generator's; chords whose fingering is still the suggestion follow the hand.",
        [Op.GenerateLevels] = "arrangement, count 2 to 20: difficulty levels made from the hardest level, which stays on top.",
        [Op.FixFinding] = "arrangement, code, at (measure.beat) or ms, optional level, optional alternative: the Fix the Issues tab offers for one finding of get_findings, " +
            "named by its code, ms and level; alternative takes the anchor fix (widen or move) beside a re-fingering. Refused when that finding is gone or " +
            "has no fix; get_findings says which have one.",
        [Op.FixAll] = "arrangement, code, optional range given one way: fromMeasure + toMeasure, start + end as measure.beat, or fromMs + toMs: the Fix of every " +
            "finding with that code there, all levels, in one step; findings with no fix are passed over.",
        [Op.GenerateFingerings] = "arrangement: templates, fingers and empty names for every chord and hand shape that needs them, as the chord template " +
            "panel's Generate fingerings; a name or fingering the charter wrote stays.",
        [Op.GenerateFhpRange] = "arrangement, level, fromMeasure, toMeasure: Generate FHP for a selection, over the notes and chords of those measures.",
        [Op.SuggestAnchors] = "arrangement, level, fromMeasure, toMeasure: the anchors of those measures replaced by the smallest set that covers every note under the charting " +
            "rules (the generator's walk, kept only when it adds no finding); read suggest_anchors first to see it beside the current ones.",
        [Op.DlcBuilderFixes] = "arrangement: what a Rocksmith export does to its copy (DLC Builder's fixes and its difficulty levels), put into the project.",
        [Op.PowerChord] = "arrangement, level, fromMeasure, toMeasure, big: single notes become power chords; big adds the octave. New chords get no hand " +
            "shape, so follow it with generateHandShapes or the result adds a finding.",
        [Op.MergeIntoChords] = "arrangement, level, fromMeasure, toMeasure: notes sharing a position become a chord. New chords get no hand shape, so " +
            "follow it with generateHandShapes or the result adds a finding.",
        [Op.SplitChords] = "arrangement, level, fromMeasure, toMeasure: chords become their notes.",
        [Op.MutedStrumsToChords] = "arrangement, level, fromMeasure, toMeasure: muted strums and fully muted chords on another grip after a chord become " +
            "muted copies of it.",
        [Op.RemoveDoubleStopNames] = "no fields: clears the name of every two-string shape in the project; power chords keep theirs when the app's setting says so.",
        [Op.PairFingering] = "arrangement, pair: powerChord or twoFretOctave, optional fingering: indexRing = 1·3 or indexPinky = 1·4; left out, what one " +
            "press of the editor's toggle sets: every such grip that is unfingered, 1·3 or 1·4.",
        [Op.ChordFlag] = "arrangement, level, fromMeasure, toMeasure, flag: split, onlyBox or passOtherNotes, optional on: set it on or off on every chord " +
            "there; left out, each chord's flag flips.",
        [Op.GhostGems] = "arrangement, level, fromMeasure, toMeasure, optional unghost: the notes and chords there become ghost gems of the hand shape over " +
            "them; unghost gives the ghosts of the hand shapes starting there back to the grip.",
        [Op.TappedHarmonic] = "arrangement, level, fromMeasure, toMeasure: single notes become tapped harmonics held the app's set number of frets lower.",
        [Op.GenerateArpeggio] = "arrangement, level, fromMeasure, toMeasure: one arpeggio hand shape over the notes and chords there, as Generate arpeggio " +
            "from selection.",
        [Op.AcceptSuggestedArpeggios] = "arrangement, level, fromMeasure, toMeasure: the suggested hand shapes over the sounds there become arpeggio hand shapes.",
        [Op.SetToneChangeTone] = "arrangement, changes or positions, tone, optional declare: point those tone changes at the tone.",
        [Op.AddToneChange] = "arrangement, at (measure.beat) or ms, tone, optional declare: a new tone change inside the song, never on top of another.",
        [Op.MoveToneChange] = "arrangement, one of changes or positions, at or ms: it may not pass or land on another tone change.",
        [Op.RemoveToneChange] = "arrangement, changes or positions.",
        [Op.ReplaceToneInArrangement] = "arrangement, fromTone, tone: the base tone, the tone list and every tone change at once, for a swap single edits " +
            "cannot make; a change left switching to the tone already playing goes; fromTone may be a key with no tone behind it.",
        [Op.GenerateShowlights] = "overwrite (optional): stores the generated show lights, as the export dialog's Generate show lights does; refused when the " +
            "project already has some, unless overwrite is true, which replaces them.",
        [Op.AddShowlight] = "light (a type from get_showlights, such as FOG_BLUE or BEAMS_OFF), at or ms: adds one show light.",
        [Op.MoveShowlight] = "showlight (the index get_showlights prints), at or ms: moves that show light.",
        [Op.RemoveShowlight] = "showlight (the index get_showlights prints): removes that show light; later indexes move down by one.",
        [Op.SetAudioCheckSpots] = "arrangement, mark: first or all: marks the audio check spots of get_audio_check_spots checked.",
        [Op.SetSongMetadata] = "any of title, artist, album, year (four digits or empty), previewStart (m:ss, m:ss.fff or seconds; empty = automatic), " +
            "charter, genre, version, japaneseArtist, japaneseTitle: fields left out stay; see get_song_metadata.",
        [Op.AddEvent] = "arrangement, at, events: codes added to the marker there, made when there is none.",
        [Op.EditEvent] = "arrangement, at, events: the marker's codes become exactly these.",
        [Op.MoveEvent] = "arrangement, at, moveTo: the marker moves with its codes, section and phrase; a section only to a bar line.",
        [Op.RemoveEvent] = "arrangement, at, optional events: those codes, or all when left out; a marker left with no code, section or phrase goes.",
        [Op.Notes] = "arrangement, level, edits: the editor's own note edits on one level, the hardest when level is left out; read get_notes first. Each " +
            "edit has a kind and at, a grid position; strings count from 0; frets 0 to 24. Kinds: add (string, fret, optional endAt for the sustain, " +
            "optional techniques); delete (string: that note; no string: every note and the chord at at; templateId or chord (0-based among " +
            "the chords at at): only that one chord, e.g. one of two doubled chords (L15); through: every note, chord and hand shape starting from at " +
            "up to through); move (string and any of newAt, newString, newFret: a note; no string and newAt: the chord and a hand shape " +
            "starting on it); set (string, or none for the chord or every note there; endAt and/or techniques); copy (through, pasteAt: every note, chord " +
            "and hand shape from at up to through pasted again from pasteAt). Techniques: harmonic, pinchHarmonic, palmMute, mute, tremolo, vibrato, " +
            "accent, staccato, leftHandTap, linkNext, ignore, tap, slap, pop, hammerOn, pullOff as true or false (vibrato false also clears its depth); vibratoStrength the " +
            "vibrato depth 0 to 32767 (needs the vibrato on); slideTo or unpitchedSlideTo a fret (-1 clears the slide); bend a preset curve over the " +
            "sustain: bend, release, bendRelease, hold, prebend, prebendBend or prebendRelease; clearBend; bendPoints a free curve of {slot 0 to 12 along " +
            "the sustain, step 0 to 6 half steps}, rising slots; on a single note pickDirection none, down or up, finger -1 none, 0 thumb, 1 to 4, " +
            "passOtherNotes; on a chord strum none, down or up; slideIn none, fromBelow or fromAbove (a short slide into the note); slideInFret its start fret (0 clears it: the start follows the hand position before the note); pickScrape true or false (a pick slide; give its direction as unpitchedSlideTo). Refused with fret-range, string-range, overlap (a sound already there), unknown-sound " +
            "(nothing there) or malformed (a field the kind does not take).",
        [Op.SetChordFrets] = "arrangement, optional level, at, frets: one entry per string, lowest first, -1 = not played.",
        [Op.RepeatPreviousChord] = "arrangement, optional level, at: the nearest chord before at is copied there.",
        [Op.AddChordTemplate] = "arrangement, name, frets, optional fingers, optional arpeggio: one entry per string, lowest first, -1 = none; a missing " +
            "fingering or blank name takes the editor's suggestion.",
        [Op.EditChordTemplate] = "arrangement, templateId (or templateFrets), any of name, frets, fingers, arpeggio: every chord and hand shape on the " +
            "template follows.",
        [Op.SetHandShapeSpan] = "arrangement, level, at, start and / or end: the bar that starts at at gets the new start and / or end, as resizing it does, " +
            "and its grip follows the sounds it now covers; refused when it would overlap another bar.",
        [Op.SplitHandShape] = "arrangement, level, at, splitAt: the bar splits at a beat strictly inside it; the tail takes the grip of its own sounds.",
        [Op.MergeHandShapes] = "arrangement, level, at: the bar and the next one become one.",
        [Op.RemoveHandShape] = "arrangement, level, at: the bar goes, with a grip nothing uses any more; a chord left with no bar adds a finding and the " +
            "proposal is refused.",
        [Op.GenerateGrip] = "arrangement, level, fromMeasure, toMeasure: one hand shape and its chord template over the notes and chords there, as " +
            "Generate hand shape from selection.",
        [Op.ArpeggioToGrip] = "arrangement, level, fromMeasure and toMeasure, or at: arpeggio bars become normal grips, split where the grip changes.",
        [Op.MoveBeat] = "measure, beat, toMs: drag one beat, as the editor's beat drag; it becomes an anchor and the beats up to the anchors around it are " +
            "spaced evenly; a time the drag would not allow is refused with off-grid.",
        [Op.SetBeat] = "measure, beat, any of bpm, beatsInMeasure, noteDenominator, anchor, progressive, deleteTempoPoint: the Beat dialog and the " +
            "timeline's tempo lane; the tempo runs to the next tempo point, constant or (progressive: true) gliding into it, the signature up to " +
            "the next beat with another one; anchors never move; keepLaterBeats: true keeps the next tempo point and everything after it in " +
            "place; deleteTempoPoint: true removes the tempo point on that beat.",
        [Op.InsertBeat] = "measure, beat: Tempo map > Insert beat; that bar grows by a beat and the chart after it moves a beat later.",
        [Op.RemoveBeat] = "measure, beat: Tempo map > Remove beat; that bar shrinks by a beat and the chart after it moves a beat earlier; what starts on " +
            "the removed beat is deleted.",
        [Op.Fermata] = "measure, beat, and ms (extra time) or factor (2 = twice as long), keepLaterBeats: hold the beat longer and mark " +
            "it; the later beats move, or with keepLaterBeats stay from the next anchor or bar line on.",
        [Op.TempoRamp] = "start, end (measure.beat, on a beat), bpm, startBpm (optional): accel. or rit. from startBpm (or the tempo " +
            "already on start) to bpm on end, one tempo per beat, linear over the music; the beats after end play at bpm.",
        [Op.AnchorMeasures] = "fromMeasure, toMeasure (both optional; left out, the whole song): the first beat of each measure becomes an " +
            "anchor, so a beat drag re-spaces only its own measure; anchors already there stay, no beat moves.",
        [Op.ClearAnchors] = "fromMeasure, toMeasure (both optional; left out, the whole song): every beat there loses its anchor flag, " +
            "mid-measure and fermata anchors too; no beat moves.",
        [Op.InsertMeasures] = "measure, count: whole measures before measure, at its signature and beat spacing.",
        [Op.RemoveMeasures] = "fromMeasure, toMeasure: what starts in them is deleted, the chart after them moves earlier.",
        [Op.SquashLevels] = "arrangement: Tools > Squash levels.",
        [Op.CopyLevel] = "arrangement, fromLevel, toLevel, 0-based: toLevel becomes a copy of fromLevel.",
        [Op.ApplyChordTemplate] = "arrangement, level, fromMeasure and toMeasure or at, templateId, optional onlyFromTemplateId: the chords there and the " +
            "hand shapes over them point at that template, as picking a shape for selected chords does; refused with template-frets when its frets are " +
            "not a chord's.",
        [Op.MergeChordTemplate] = "arrangement, fromTemplateId, intoTemplateId: the Chord shapes panel's Merge into; refused with same-template, " +
            "template-frets, template-arpeggio or template-unused.",
        [Op.RemoveUnusedChordTemplates] = "arrangement: the panel's Remove unused.",
        [Op.SlideInToSlide] = "arrangement, level, fromMeasure, toMeasure: each note with a slide-in mark gets a start note a 16th earlier, linked into it, and loses the mark (the I49 fix).",
        [Op.Refret] = "arrangement, level, fromMeasure, toMeasure: the editor's Refret over those measures.",
        [Op.DoubleTime] = "fromMeasure, toMeasure: the editor's Double time over those measures.",
        [Op.HalfTime] = "fromMeasure, toMeasure: the editor's Half time over those measures.",
        [Op.HandShapesFromLetRing] = "arrangement, level, fromMeasure, toMeasure: hand shapes from the let-ring notes there.",
        [Op.AddAnnotation] = "at or ms, text, optional kind: note, reminder or mark.",
        [Op.EditAnnotation] = "annotation, text and / or kind.",
        [Op.ResolveAnnotation] = "annotation, optional resolved (true when left out).",
        [Op.DeleteAnnotation] = "annotation.",
        [Op.SetBookmark] = "slot 0 to 9, at or ms.",
        [Op.ClearBookmark] = "slot.",
        [Op.IgnoreFinding] = "arrangement, code, ms, optional level, optional reason (why it is intended; kept with the ignore and returned by get_findings): a warning of get_findings, as the Issues tab's Ignore; an error is refused with not-ignorable.",
        [Op.UnignoreFinding] = "arrangement, code, ms, optional level: as the Issues tab's Stop ignoring.",
        [Op.SetArrangementSettings] = "arrangement, any of name, tuning (offsets in semitones per string, lowest first; the count sets the strings), capo " +
            "0 to 24, centOffset -1200 to 1200, type (combo, rhythm, lead or bass), subtype (main, bonus or alternate): as the arrangement settings " +
            "dialog; fewer strings are refused with string-range while a note uses one that would go.",
        [Op.AddArrangement] = "the same optional fields as setArrangementSettings: a new empty arrangement at the end; lead, main, six strings E standard " +
            "by default.",
        [Op.DeleteArrangement] = "arrangement: refused with last-arrangement for the only one.",
        [Op.ConvertArrangementTuning] = "arrangement, tuning (offsets in semitones per string, lowest first; the count sets the strings), optional name: a " +
            "copy at the end in the new tuning, the source untouched. Notes keep their string where it sounds the same; a measure with a note out of " +
            "range moves by an octave as a whole. The answer's notes list each octave move and each slide or hammer-on/pull-off that now crosses strings.",
        [Op.PropagatePhrase] = "arrangement, optional level, at: the phrase iteration starting at at is copied over every other iteration of that phrase.",
        [Op.StampSection] = "arrangement, at, section, optional phrase: a section marker at a beat, with its event codes kept when one is there.",
        [Op.RenameSection] = "section, name: every marker of the section, in every arrangement.",
        [Op.DeleteSection] = "section: deleted from every arrangement; a marker that also carries a phrase keeps the phrase.",
        [Op.DeleteChordTemplate] = "arrangement, templateId: the panel's Delete; refused with template-in-use while anything uses it.",
        [Op.SplitChordTemplate] = "arrangement, level, templateId, and fromMeasure and toMeasure, at, or positions: the uses starting there get a copy of " +
            "the template of their own, as Split off selection; refused with every-use when that is all of them.",
        [Op.SetChordTemplatePinned] = "arrangement, templateId, on: a card's Pin grip; refused with ghost-grip for a ghost grip.",
        [Op.ApplySuggestedChordName] = "arrangement, templateId, optional name: a name the chord panel suggests for its frets, the first when left out, " +
            "for every use; refused with no-suggestion or not-offered.",
        [Op.ApplyContainingShape] = "arrangement, level, fromMeasure and toMeasure or at, templateId, intoTemplateId: the chords and hand shapes on " +
            "templateId there move onto a shape that contains it, as the chord panel offers; refused with not-offered.",
        [Op.AddLyric] = "vocals, at, optional end (left out: 250 ms), optional text (left out: +): a syllable in the line around it or a line of its own, " +
            "as Insert vocal at playhead.",
        [Op.MoveLyric] = "vocals, at, moveTo: it keeps its length and may not pass or run into another syllable.",
        [Op.ResizeLyric] = "vocals, at, end.",
        [Op.SetLyricText] = "vocals, at, text: a trailing - makes it a word part.",
        [Op.MarkLyricReviewed] = "vocals, at: clears its auto-sync review marks.",
        [Op.SetLyricPhraseEnd] = "vocals, at, on: on splits the line after it, off joins the next line on.",
        [Op.SetLyricWordPart] = "vocals, at, on: joined to the next syllable; on a line's last syllable it joins the next line.",
        [Op.CloseLyricGaps] = "vocals: each syllable inside a line reaches the next as the spacing settings allow.",
        [Op.AddVocalTrack] = "optional name, optional color #RRGGBB.",
        [Op.RemoveVocalTrack] = "vocals.",
        [Op.SetVocalTrackStyle] = "vocals, name and / or color.",
        [Op.SetVocalPhrases] = "vocals, lines: every line of the track replaced, each line a list of {at, end, text, optional note 0 to 127} in time " +
            "order, as a lyrics import.",
        [Op.AlignBeatGrid] = "optional offsetMs: Align beat grid to notes, by the move get_beat_grid_alignment suggests when left out; refused with " +
            "no-estimate when there are too few notes.",
        [Op.ApplyBpmEstimate] = "bpm, optional fromMs: Estimate BPM's Apply with the tempo estimate_bpm gave, its half or its double, from the beat " +
            "nearest fromMs to the next anchor.",
        [Op.AlignToRecording] = "alignment, optional sections: Fit the tab's tempo to the recording with the analysis of get_recording_alignment, the " +
            "sections named or the suggested ones; refused with alignment-stale once the grid changed.",
        [Op.LockBeatMap] = "locked: lock or unlock the beat map.",
        [Op.SetDefaultStartSilence] = "seconds, 0 to 600: the silence new projects start with, an app setting; the chart does not change.",
        [Op.SetSynthPlayStyle] = "arrangement, any of handShapesRing, holdSingleNoteGaps, singleNoteGap, holdChordGaps, chordGap (a note value 1/n), or " +
            "reset: how the chart synth plays the guitar or bass parts; see get_mixer.",
        [Op.ImportRsXml] = "path: an existing Rocksmith XML file, relative paths read from the project folder; its arrangement, vocals or show lights are " +
            "merged in as File > Import > Rocksmith XML does.",
        [Op.SetPackageMetadata] = "any of dlcKey, artistSort, titleSort, albumSort, cover (an image inside the project folder, empty clears it); fields " +
            "left out stay.",
        [Op.ImportGuitarPro] = "path, optional tracks (the track ids to take, all when left out), optional replaceGrid (the score's tempo map replaces " +
            "the beat map unless it is locked): the tracks become new arrangements as File > Import > Guitar Pro (add new) does; a name the project " +
            "already has gets a number. With arrangement and one track, that track's notes replace the arrangement's; the rest stays and " +
            "notes list spots to check. The project keeps a copy of the file (.dotcharter/tabs) unless keepTab is false.",
        [Op.ImportMidi] = "path, optional track (the track index, all when left out), optional includeDrums, optional replaceGrid (the MIDI's tempo map), " +
            "optional arrangement (whose tuning the frets follow, the first when left out), optional name: a new draft arrangement as File > Import > MIDI does.",
        [Op.AttachTab] = "path: an existing Guitar Pro file (.gp, .gpx, .gp7, .gpa, .gp5, .gp4, .gp3), relative paths read from the project folder; " +
            "get_tab reads it from then on without a path. For a project imported before the import recorded its tab; no chart data changes.",
        [Op.AttachAudio] = "path: an existing audio file named in the call; File > Attach audio copies it into the project folder.",
        [Op.AttachYoutubeAudio] = "url: the YouTube video URL given in the call; applying it opens File > Audio from YouTube with the URL filled in; the " +
            "charter confirms the rights notice and starts the download there, and the audio is attached once it finishes.",
        [Op.SeparateStems] = "no fields; send it with the separate_stems tool.",
        [Op.ShiftNotes] = "shift: fretUp, fretDown, fretUpOctave, fretDownOctave, stringUp, stringDown, stringUpSamePitch, stringDownSamePitch.",
        [Op.NoteTechnique] = "technique: pickSlide, picking, pickingGroup, passOtherNotes, passOtherNotesGroup.",
        [Op.NudgeNotes] = "ms: whole milliseconds, below 0 is earlier.",
        [Op.PasteRange] = "at, optional mode: preserve, overwriteSameType, overwriteAll; left out, Duplicate.",
        [Op.ApplyHandShapeTemplate] = "no fields beyond the run.",
        [Op.AcceptSuggestedHandShapes] = "no fields beyond the run.",
        [Op.NameChords] = "the run or at, name: only those chords take the name.",
        [Op.CaptureRiff] = "arrangement, level, fromMeasure, toMeasure, name: the riff's name in the library.",
        [Op.PasteRiff] = "arrangement, optional level, at, riff (its id from get_riffs) or name (a name only one riff has).",
        [Op.RenameRiff] = "riff, name: the riff keeps its id.",
        [Op.DeleteRiff] = "riff.",
        [Op.AddPhrase] = "arrangement, at, name, optional splitHandShapesAtMarkers: the rules of propose_structure; a phrase on a beat; an added phrase " +
            "brings the FHP anchor it needs on every level; splitHandShapesAtMarkers splits a hand shape held across it there.",
        [Op.RemovePhrase] = "arrangement, at, name (optional): the marker's name as read; left out, the phrase at that spot goes.",
        [Op.SetStructure] = "arrangement, rows ({at, name, phraseOnly}), optional replace, optional splitHandShapesAtMarkers: each row is an addPhrase and, unless phraseOnly, " +
            "an addSection of the same name, run in order; replace clears the arrangement's sections and phrases first.",
        [Op.AddSection] = "arrangement, at, name: the rules of propose_structure; a section on a bar line.",
        [Op.RemoveSection] = "arrangement, at, name (optional): the marker's name as read; left out, the section at that spot goes.",
        [Op.SetAnchor] = "arrangement, optional level, at, fret, optional width: a new anchor (its width left out = the one before it or 4), or the anchor " +
            "there changed; no note is quoted.",
        [Op.MoveAnchor] = "arrangement, optional level, at, moveTo.",
        [Op.RemoveAnchor] = "arrangement, optional level, at.",
        [Op.SetAnchorWidth] = "arrangement, optional level, at, width.",
        [Op.SetArrangementTones] = "arrangement, tones and / or default: the propose_arrangement_tones edit as a step."
    };
}
