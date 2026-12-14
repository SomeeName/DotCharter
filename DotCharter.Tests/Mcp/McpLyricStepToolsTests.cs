using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client (#1291): <c>get_lyrics</c> shows the vocal tracks, and the lyric and vocal-track steps of
///     <c>propose_steps</c> are held or refused, write nothing while they wait, apply as the Lyrics inspector's own edits in
///     one undo step, and are listed by <c>list_operations</c> with their refusals.
/// </summary>
public sealed class McpLyricStepToolsTests
{
    private static readonly object Vocals = new { vocalTrack = 0, vocalTrackName = "Vocals" };

    [Fact]
    public async Task Syllable_steps_apply_as_the_inspector_edits_in_one_undo_step_and_undo_restores_the_track()
    {
        var f = Fixture();
        await using var rig = await McpTestRig.StartAsync(f);
        var revision = await Revision(rig);
        var before = Snapshot(f);

        var lyrics = await rig.ReadAsync("get_lyrics");
        Assert.Equal(["2.1", "2.3", "3.1", "3.3"], lyrics.GetProperty("syllables").EnumerateArray().Select(s => s.GetProperty("at").GetString()));
        Assert.Equal("LowScore", lyrics.GetProperty("syllables")[0].GetProperty("review").GetString());
        Assert.Equal("Vocals", lyrics.GetProperty("tracks")[0].GetProperty("vocalTrackName").GetString());

        var held = await rig.ReadAsync("propose_steps", Steps(revision,
            new { op = "setLyricText", vocals = Vocals, at = "2.1", text = "One" },
            new { op = "markLyricReviewed", vocals = Vocals, at = "2.1" },
            new { op = "resizeLyric", vocals = Vocals, at = "2.3", end = "2.3+1/2" },
            new { op = "moveLyric", vocals = Vocals, at = "3.3", moveTo = "3.4" },
            new { op = "addLyric", vocals = Vocals, at = "2.4", text = "New" },
            new { op = "setLyricWordPart", vocals = Vocals, at = "3.1", on = true }));
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(before, Snapshot(f));

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());
        var track = f.Project.VocalTracks[0];
        var all = track.Phrases.SelectMany(p => p.Lyrics).ToList();
        Assert.Equal("One", all[0].Text);
        Assert.Equal(LyricReviewReason.None, all[0].ReviewReasons);
        Assert.Equal(new FractionalPosition(6) + new Fraction(1, 2), all[1].EndPosition);
        Assert.Equal(new FractionalPosition(11), all.Single(l => l.Text == "Four").Position);
        Assert.Equal(new FractionalPosition(7), all.Single(l => l.Text == "New").Position);
        Assert.Equal(3, track.Phrases[0].Lyrics.Count);
        Assert.True(all.Single(l => l.Text == "Three").IsWordPart);

        f.History.Undo();
        Assert.Equal(before, Snapshot(f));
    }

    [Fact]
    public async Task Line_steps_join_lines_and_close_gaps_and_set_vocal_phrases_replaces_every_line()
    {
        var f = Fixture();
        await using var rig = await McpTestRig.StartAsync(f);
        var revision = await Revision(rig);
        var before = Snapshot(f);

        var split = await rig.ReadAsync("propose_steps", Steps(revision,
            new { op = "setLyricPhraseEnd", vocals = Vocals, at = "2.3", on = false },
            new { op = "closeLyricGaps", vocals = Vocals }));
        Assert.True(split.GetProperty("status").GetString() == "held", split.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(split.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.Project.VocalTracks[0].Phrases);
        Assert.Single(f.History.GetUndoSteps());
        f.History.Undo();
        Assert.Equal(before, Snapshot(f));

        var replace = await rig.ReadAsync("propose_steps", Steps(await Revision(rig), new
        {
            op = "setVocalPhrases",
            vocals = Vocals,
            lines = new object[][]
            {
                [
                    new { at = "1.1", end = "1.2", text = "A-" }, new { at = "1.2", end = "1.3", text = "b", note = 60 },
                    new { at = "2.1", end = "2.2", text = "Cee" }, new { at = "2.3", end = "2.4", text = "Dee" }
                ]
            }
        }));
        Assert.True(replace.GetProperty("status").GetString() == "held", replace.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(replace.GetProperty("id").GetString()!, f.Project, f.History));
        var lines = f.Project.VocalTracks[0].Phrases;
        Assert.Single(lines);
        Assert.Equal(["A", "b", "Cee", "Dee"], lines[0].Lyrics.Select(l => l.Text));
        Assert.True(lines[0].Lyrics[0].IsWordPart);
        Assert.True(lines[0].Lyrics[3].IsPhraseEnd);
        Assert.False(lines[0].Lyrics[1].IsPhraseEnd);
        Assert.Equal(60, lines[0].Lyrics[1].Note);
        f.History.Undo();
        Assert.Equal(before, Snapshot(f));
    }

    [Fact]
    public async Task Vocal_track_steps_add_restyle_and_delete_a_track_and_undo_restores_it()
    {
        var f = Fixture();
        await using var rig = await McpTestRig.StartAsync(f);
        var before = Snapshot(f);

        var held = await rig.ReadAsync("propose_steps", Steps(await Revision(rig),
            new { op = "addVocalTrack", name = "Harmony", color = "#A78BFA" },
            new { op = "setVocalTrackStyle", vocals = Vocals, name = "Lead vocals", color = "#4ADE80" }));
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Equal(["Lead vocals", "Harmony"], f.Project.VocalTracks.Select(t => t.Name));
        Assert.Equal((byte)0xA7, f.Project.VocalTracks[1].ColorR);
        Assert.Equal((byte)0x4A, f.Project.VocalTracks[0].ColorR);
        var tracks = (await rig.ReadAsync("get_lyrics", new { vocalTrack = 1, vocalTrackName = "Harmony" })).GetProperty("tracks");
        Assert.Equal("#A78BFA", tracks[1].GetProperty("color").GetString());

        var remove = await rig.ReadAsync("propose_steps", Steps(await Revision(rig),
            new { op = "removeVocalTrack", vocals = new { vocalTrack = 0, vocalTrackName = "Lead vocals" } }));
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(remove.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Equal(["Harmony"], f.Project.VocalTracks.Select(t => t.Name));

        f.History.Undo();
        f.History.Undo();
        Assert.Equal(before, Snapshot(f));
    }

    [Fact]
    public async Task Lyric_steps_are_refused_with_their_codes_and_write_nothing()
    {
        var f = Fixture();
        await using var rig = await McpTestRig.StartAsync(f);
        var revision = await Revision(rig);
        var before = Snapshot(f);

        async Task<string> Code(object step) =>
            (await rig.ReadAsync("propose_steps", Steps(revision, step))).GetProperty("rejections")[0].GetProperty("code").GetString()!;

        Assert.Equal(ChartProposalRejectionCodes.UnknownVocalTrack,
            await Code(new { op = "closeLyricGaps", vocals = new { vocalTrack = 0, vocalTrackName = "Other" } }));
        Assert.Equal(ChartProposalRejectionCodes.UnknownLyric, await Code(new { op = "markLyricReviewed", vocals = Vocals, at = "2.2" }));
        Assert.Equal(ChartProposalRejectionCodes.Overlap, await Code(new { op = "moveLyric", vocals = Vocals, at = "2.1", moveTo = "2.4" }));
        Assert.Equal(ChartProposalRejectionCodes.Overlap, await Code(new { op = "resizeLyric", vocals = Vocals, at = "2.1", end = "3.2" }));
        Assert.Equal(ChartProposalRejectionCodes.Overlap, await Code(new { op = "addLyric", vocals = Vocals, at = "2.3" }));
        Assert.Equal(ChartProposalRejectionCodes.Malformed, await Code(new { op = "setLyricText", vocals = Vocals, at = "2.1", text = " - " }));
        Assert.Equal(ChartProposalRejectionCodes.Malformed, await Code(new { op = "addVocalTrack", color = "purple" }));
        Assert.Equal(ChartProposalRejectionCodes.NoChange, await Code(new { op = "markLyricReviewed", vocals = Vocals, at = "2.3" }));
        Assert.Equal(ChartProposalRejectionCodes.Overlap, await Code(new
        {
            op = "setVocalPhrases",
            vocals = Vocals,
            lines = new object[][] { [new { at = "1.1", end = "1.3", text = "a" }, new { at = "1.2", end = "1.4", text = "b" }] }
        }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "closeLyricGaps", vocals = Vocals, at = "2.1" }));
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only", mixed, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(f));
        Assert.Empty(f.History.GetUndoSteps());
    }

    [Fact]
    public async Task List_operations_lists_every_lyric_step_with_its_fields_and_refusals()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());
        var ops = (await rig.ReadListAsync("list_operations", "operations"))
            .ToDictionary(o => o.GetProperty("op").GetString() ?? "", o => o);
        string[] lyricOps =
        [
            "addLyric", "moveLyric", "resizeLyric", "setLyricText", "markLyricReviewed", "setLyricPhraseEnd", "setLyricWordPart",
            "closeLyricGaps", "addVocalTrack", "removeVocalTrack", "setVocalTrackStyle", "setVocalPhrases"
        ];
        foreach (var op in lyricOps)
        {
            Assert.True(ops.ContainsKey(op), op);
            Assert.NotEmpty(ops[op].GetProperty("refusals").EnumerateArray());
        }

        Assert.Contains(ChartProposalRejectionCodes.UnknownLyric, ops["moveLyric"].GetProperty("refusals").EnumerateArray().Select(r => r.GetString()));
        Assert.Contains("lines", ops["setVocalPhrases"].GetProperty("fields").EnumerateArray().Select(r => r.GetString()));
    }

    // Two lines on 4/4 beats of 500 ms: "La Two" (beats 4 and 6) and "Three Four" (beats 8 and 10), each a beat long.
    private static ChartProposalFixture Fixture()
    {
        var f = new ChartProposalFixture();
        var track = new VocalTrack { Name = "Vocals" };
        track.Phrases.Add(Line(4, ("La", LyricReviewReason.LowScore), ("Two", LyricReviewReason.None)));
        track.Phrases.Add(Line(8, ("Three", LyricReviewReason.None), ("Four", LyricReviewReason.None)));
        f.Project.VocalTracks.Add(track);
        return f;
    }

    private static LyricPhrase Line(int beat, params (string Text, LyricReviewReason Review)[] syllables)
    {
        var phrase = new LyricPhrase { Position = new FractionalPosition(beat), EndPosition = new FractionalPosition(beat + 2 * syllables.Length - 1) };
        for (var i = 0; i < syllables.Length; i++)
        {
            phrase.Lyrics.Add(new LyricEvent
            {
                Text = syllables[i].Text,
                Position = new FractionalPosition(beat + 2 * i),
                EndPosition = new FractionalPosition(beat + 2 * i + 1),
                ReviewReasons = syllables[i].Review,
                IsPhraseEnd = i == syllables.Length - 1
            });
        }

        return phrase;
    }

    private static string Snapshot(ChartProposalFixture f) => string.Join("|", f.Project.VocalTracks.Select(t =>
        $"{t.Name}:{t.ColorR}:{t.ColorG}:{t.ColorB}:" + string.Join("/", t.Phrases.Select(p =>
            $"{p.Position}-{p.EndPosition}[" + string.Join(";", p.Lyrics.Select(l =>
                $"{l.Text}@{l.Position}-{l.EndPosition}:{l.IsWordPart}:{l.IsPhraseEnd}:{l.ReviewReasons}:{l.Note}")) + "]"))));

    private static async Task<long> Revision(McpTestRig rig) =>
        (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

    private static object Steps(long revision, params object[] steps) => new { projectRevision = revision, steps };
}
