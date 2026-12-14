using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Targets;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.Services.Editing.ChordShapes;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The grip and hand-shape verbs as chart steps: two-fret fingering, chord flags, ghost gems, tapped harmonic,
///     generate arpeggio and accept suggested as arpeggios. Each is held, changes nothing until Apply, applies as one undo
///     step that one undo takes back, and is refused with a reason when it cannot run. Generate arpeggio plans in the
///     editor's own planner and commits through the highway's drag-and-drop command, so the editor and the step make the
///     same edit.
/// </summary>
public sealed class ShapeStepProposalTests
{
    private const int PowerPair = 7;

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public static ChartArrangementTarget Lead => new(0, "Lead");

        public static ChordStepSpan Span(int from, int to) => new(Lead, null, At(from), At(to));

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(Action<ChartLevel> assertApplied, params ChartOperationStep[] steps)
        {
            var before = State(F.Project);
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(before, State(F.Project));

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            assertApplied(F.Project.Arrangements[0].Levels[0]);
            var applied = State(F.Project);
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, State(F.Project));
            History.Redo();
            Assert.Equal(applied, State(F.Project));
        }

        /// <summary>A two-string power chord (G on the low E, D on the A string) fingered 1·3, with one chord on it.</summary>
        public void AddPowerPair()
        {
            var pair = new ChordTemplate { Id = PowerPair, Name = "G5" };
            pair.Frets[0] = 3;
            pair.Frets[1] = 5;
            pair.Fingers[0] = 1;
            pair.Fingers[1] = 3;
            F.Arrangement.ChordTemplates.Add(pair);
            var chord = new Chord { Position = At(14), TemplateId = PowerPair };
            chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3 });
            chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5 });
            var old = F.ChordAt(14);
            F.Level.Chords[F.Level.Chords.IndexOf(old)] = chord;
        }
    }

    /// <summary>Lead by value: notes with their techniques and tails, chords with flags, hand shapes, templates with fingers.</summary>
    private static string State(ChartProject project)
    {
        var lead = project.Arrangements[0];
        return string.Join("#", lead.Levels.Select(l => string.Join("|",
            string.Join(";", l.Notes.OrderBy(n => n.Position).ThenBy(n => n.StringIndex)
                .Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}:{n.Harmonic}:{n.Hopo}:{n.Sustain}")),
            string.Join(";", l.Chords.Select(c =>
                $"{c.Position.BeatId}:{c.TemplateId}:{c.SplitIntoNotes}{c.ForceNoNotes}{c.PassOtherNotes}:{string.Join(",", c.ChordNotes.Select(n => $"{n.StringIndex}/{n.Fret}/{n.Sustain}"))}")),
            string.Join(";", l.HandShapes.Select(h => $"{h.Position}-{h.EndPosition}:{h.TemplateId}"))))) + "#" +
            string.Join(";", lead.ChordTemplates.Select(t =>
                $"{t.Id}:{t.Name}:{t.IsArpeggio}:{string.Join(",", t.Frets.OrderBy(f => f.Key))}:{string.Join(",", t.Fingers.OrderBy(f => f.Key))}:{t.GhostMask}"));
    }

    [Fact]
    public void PairFingering_WithNoFingering_SetsWhatOnePressOfTheToggleSets_AsOneUndoStep()
    {
        var r = new Rig();
        r.AddPowerPair();

        // What one press of the editor's toggle sets from 1·3 (the planner the toggle calls): 1·4.
        var toggle = TwoFretPairFingering.Plan(r.F.Arrangement, TwoFretPair.PowerChord, null, null);
        Assert.Equal(PairFingering.IndexPinky, toggle!.Fingering);

        r.HoldApplyUndo(_ => Assert.Equal(4, r.F.TemplateById(PowerPair).Fingers[1]),
            new PairFingeringStep(Rig.Lead, TwoFretPair.PowerChord, null));

        AssertRejected(r.Propose(new PairFingeringStep(Rig.Lead, TwoFretPair.PowerChord, PairFingering.IndexPinky)), Codes.NoChange, "already 1·4");
        AssertRejected(r.Propose(new PairFingeringStep(Rig.Lead, TwoFretPair.TwoFretOctave, null)), Codes.NoChange, "no two-fret-octave grip");
    }

    [Fact]
    public void ChordFlag_SetsTheFlagOnTheChordsOfTheRange_AndIsRefusedWhenEveryOneHasIt()
    {
        var r = new Rig();

        r.HoldApplyUndo(level =>
        {
            Assert.All(level.Chords.Where(c => c.Position < At(14)), c => Assert.True(c.SplitIntoNotes));
            Assert.All(level.Chords.Where(c => c.Position >= At(14)), c => Assert.False(c.SplitIntoNotes));
        }, new ChordFlagStep(Rig.Span(8, 14), ChordFlag.SplitIntoNotes, On: true));

        AssertRejected(r.Propose(new ChordFlagStep(Rig.Span(8, 14), ChordFlag.SplitIntoNotes, On: true)), Codes.NoChange, "already on");
        AssertRejected(r.Propose(new ChordFlagStep(Rig.Span(0, 8), ChordFlag.OnlyBox, On: null)), Codes.NoChange, "no chord");
    }

    /// <summary>With no value the step flips each chord, as the editor's toggle does: one on, one off become one off, one on.</summary>
    [Fact]
    public void ChordFlag_WithNoValue_FlipsEachChord_AsTheEditorsToggle()
    {
        var r = new Rig();
        r.F.ChordAt(8).PassOtherNotes = true;

        r.HoldApplyUndo(level =>
        {
            Assert.False(level.Chords.Single(c => c.Position == At(8)).PassOtherNotes);
            Assert.True(level.Chords.Single(c => c.Position == At(10)).PassOtherNotes);
        }, new ChordFlagStep(Rig.Span(8, 11), ChordFlag.PassOtherNotes, On: null));
    }

    [Fact]
    public void GhostGems_TurnTheNotesOfTheRangeIntoGhostsOfTheHandShape_AndUnghostGivesThemBack()
    {
        var r = new Rig();

        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Chords, c => c.Position == At(8));
            Assert.Contains(level.Chords, c => c.Position == At(10));
        }, new GhostGemsStep(Rig.Span(8, 9), Unghost: false));

        AssertRejected(r.Propose(new GhostGemsStep(Rig.Span(0, 8), Unghost: true)), Codes.NoChange, "no hand shape with a ghost gem");
    }

    [Fact]
    public void TappedHarmonic_MakesTheNotesTappedHarmonics_HeldTheGivenFretsLower()
    {
        var r = new Rig();

        r.HoldApplyUndo(level =>
        {
            var tapped = level.Notes.Single(n => n.Position == At(22));
            Assert.Equal(HarmonicType.Normal, tapped.Harmonic);
            Assert.Equal(HopoType.Tap, tapped.Hopo);
            Assert.Contains(level.HandShapes, h => h.Covers(At(22)));
        }, new TappedHarmonicStep(Rig.Span(22, 23), 5));

        AssertRejected(r.Propose(new TappedHarmonicStep(Rig.Span(8, 14), 5)), Codes.NoChange, "no single note");
    }

    [Fact]
    public void GenerateArpeggio_PutsOneArpeggioHandShapeOverTheRange_AsOneUndoStep()
    {
        var r = new Rig();

        r.HoldApplyUndo(level =>
        {
            var bar = Assert.Single(level.HandShapes, h => h.Position == At(20));
            Assert.True(r.F.TemplateById(bar.TemplateId).IsArpeggio);
        }, new GenerateArpeggioStep(Rig.Span(20, 24), new AppConfig()));

        AssertRejected(r.Propose(new GenerateArpeggioStep(Rig.Span(28, 32), new AppConfig())), Codes.NoChange, "no note or chord");
    }

    /// <summary>
    ///     The planning moved out of the highway command's caller: the editor's Generate arpeggio from selection over the
    ///     same sounds and the step write the same chart (bars, minted templates, trimmed tails).
    /// </summary>
    [Fact]
    public void GenerateArpeggio_TheEditorAndTheStep_MakeTheSameEdit()
    {
        var r = new Rig();
        foreach (var note in r.F.Level.Notes.Where(n => n.Position >= At(20) && n.Position < At(24))) note.Sustain = new FractionalPosition(1, 2);
        var editor = ChartProjectCloner.Clone(r.F.Project);
        var step = ChartProjectCloner.Clone(r.F.Project);

        var plan = ChartOperationRegistry.Default.Plan(step, [new GenerateArpeggioStep(Rig.Span(20, 24), new AppConfig())], out var rejection);
        Assert.True(plan is not null, rejection?.Reason);
        plan!.Action.Execute();

        var logger = new FakeAppLogger();
        var state = new ProjectState { ActiveProject = editor, ActiveArrangement = editor.Arrangements[0], ActiveLevel = editor.Arrangements[0].Levels[0] };
        var selection = new SelectionService();
        var config = new FakeConfigurationService();
        var scope = new EditingScope(state);
        var highway = new HighwayEditingService(state, selection, new HistoryService(logger, scope), new StrictCollisionService(),
            config, scope, new EditTargetService(selection, scope, config), logger, FixedChordNamingPolicy.Default);
        var level = editor.Arrangements[0].Levels[0];
        foreach (var note in level.Notes.Where(n => n.Position >= At(20) && n.Position < At(24))) selection.SelectedNotes.Add(note);
        new HandShapeFromSelectionGenerator(new FingeringGenerationService(), highway, selection, logger, FixedChordNamingPolicy.Default)
            .Generate(new TrackEditorContext(editor.Arrangements[0], selection) { Project = editor, Level = level }, arpeggio: true);

        Assert.Equal(State(editor), State(step));
        Assert.NotEqual(State(r.F.Project), State(step));
    }

    [Fact]
    public void AcceptSuggestedArpeggios_AcceptsTheSuggestionsOverTheRange_AsArpeggioBars()
    {
        var r = new Rig();
        // A G5 grip broken into single notes, which the suggester bars.
        r.F.Level.Notes.Clear();
        foreach (var (beat, s, fret) in new[] { (0, 0, 3), (1, 1, 5), (2, 2, 5), (3, 1, 5) })
            r.F.Level.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = s, Fret = fret });

        r.HoldApplyUndo(level =>
        {
            var bar = Assert.Single(level.HandShapes, h => h.Position < At(8));
            Assert.True(r.F.TemplateById(bar.TemplateId).IsArpeggio);
        }, new AcceptSuggestedArpeggiosStep(Rig.Span(0, 8)));

        AssertRejected(r.Propose(new AcceptSuggestedArpeggiosStep(Rig.Span(28, 32))), Codes.NoChange, "no suggested hand shape");
    }

    [Fact]
    public void WrongTargets_AreRefused_AndPlanningTwiceOnTwoCopiesWritesTheSame()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new ChordFlagStep(new ChordStepSpan(new ChartArrangementTarget(0, "Bass"), null, At(8), At(9)), ChordFlag.OnlyBox, true)),
            Codes.UnknownArrangement, "no arrangement 0");
        AssertRejected(r.Propose(new PairFingeringStep(new ChartArrangementTarget(0, "Bass"), TwoFretPair.PowerChord, null)),
            Codes.UnknownArrangement, "no arrangement 0");
        AssertRejected(r.Propose(new GhostGemsStep(Rig.Span(9, 8), false)), Codes.Malformed, "ends before it starts");

        ChartOperationStep[] steps =
        [
            new ChordFlagStep(Rig.Span(8, 14), ChordFlag.OnlyBox, null), new TappedHarmonicStep(Rig.Span(22, 23), 5),
            new GenerateArpeggioStep(Rig.Span(20, 22), new AppConfig())
        ];
        var results = Enumerable.Range(0, 2).Select(_ =>
        {
            var clone = ChartProjectCloner.Clone(r.F.Project);
            var plan = ChartOperationRegistry.Default.Plan(clone, steps, out var rejection);
            Assert.True(plan is not null, rejection?.Reason);
            plan!.Action.Execute();
            return (plan.Changes, State(clone));
        }).ToList();

        Assert.Equal(results[0], results[1]);
    }

    /// <summary>The review row spells each new step in the UI language (its own resx string in English), never the raw op name.</summary>
    [Fact]
    public void TheReviewRow_SpellsEveryNewStep_InTheUiLanguage()
    {
        ChartOperationStep[] steps =
        [
            new PairFingeringStep(Rig.Lead, TwoFretPair.PowerChord, null), new PairFingeringStep(Rig.Lead, TwoFretPair.TwoFretOctave, null),
            new ChordFlagStep(Rig.Span(8, 9), ChordFlag.OnlyBox, true), new GhostGemsStep(Rig.Span(8, 9), false), new GhostGemsStep(Rig.Span(8, 9), true),
            new TappedHarmonicStep(Rig.Span(8, 9), 12), new GenerateArpeggioStep(Rig.Span(8, 9), new AppConfig()),
            new AcceptSuggestedArpeggiosStep(Rig.Span(8, 9))
        ];
        var english = FakeLocalization.English();

        var lines = steps.Select(s => ChartOperationProposalText.Full([s], english, [])).ToList();

        Assert.All(lines.Zip(steps), pair =>
        {
            Assert.DoesNotContain(pair.Second.Op, pair.First, StringComparison.Ordinal);
            Assert.Contains("Lead", pair.First, StringComparison.Ordinal);
        });
        Assert.Equal(lines.Count, lines.Distinct().Count());
    }

    private static ChartProposal AssertHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        return verdict.Proposal!;
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code, string reasonPart)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        var rejection = verdict.Rejections.Single();
        Assert.Equal(code, rejection.Code);
        Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
    }
}
