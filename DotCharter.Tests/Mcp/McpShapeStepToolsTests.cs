using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client: <c>pairFingering</c>, <c>chordFlag</c>, <c>ghostGems</c>, <c>tappedHarmonic</c>,
///     <c>generateArpeggio</c> and <c>acceptSuggestedArpeggios</c> are read from <c>propose_steps</c>, held or refused with
///     the planner's reason, and write nothing while they wait.
/// </summary>
public sealed class McpShapeStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Grip_and_hand_shape_steps_are_read_held_or_refused_and_write_nothing()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        // One note left in measure 6: tapped harmonics on notes a beat apart get abutting hand shapes, which D15 refuses.
        foreach (var note in fixture.Level.Notes.Where(n => n.Position > ChartProposalFixture.At(20) && n.Position < ChartProposalFixture.At(24)).ToList())
            fixture.Level.Notes.Remove(note);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        // Measure 3 is beats 8 to 11: the C5 chords at 8 and 10. Measure 1 is beats 0 to 3 and measure 6 beats 20 to 23: single notes.
        var flag = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "chordFlag", arrangement = Lead, fromMeasure = 3, toMeasure = 3, flag = "onlyBox", on = true }));
        var tapped = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "tappedHarmonic", arrangement = Lead, fromMeasure = 6, toMeasure = 6 }));
        var arpeggio = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "generateArpeggio", arrangement = Lead, fromMeasure = 1, toMeasure = 1 }));
        var pair = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "pairFingering", arrangement = Lead, pair = "twoFretOctave" }));
        var accept = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "acceptSuggestedArpeggios", arrangement = Lead, fromMeasure = 3, toMeasure = 3 }));
        var unghost = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "ghostGems", arrangement = Lead, fromMeasure = 1, toMeasure = 1, unghost = true }));
        var (noFlag, noFlagError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "chordFlag", arrangement = Lead, fromMeasure = 3, toMeasure = 3 }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "tappedHarmonic", arrangement = Lead, fromMeasure = 6, toMeasure = 6, on = true }));

        Assert.True(flag.GetProperty("status").GetString() == "held", flag.ToString());
        Assert.Equal(2, flag.GetProperty("changes").GetInt32());
        Assert.True(arpeggio.GetProperty("status").GetString() == "held", arpeggio.ToString());
        Assert.True(tapped.GetProperty("status").GetString() == "held", tapped.ToString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, pair.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Contains("no two-fret-octave grip", pair.GetProperty("rejections")[0].GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.Equal(ChartProposalRejectionCodes.NoChange, accept.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, unghost.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(noFlagError, noFlag);
        Assert.Contains("needs flag", noFlag, StringComparison.Ordinal);
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only arrangement, level, fromMeasure, toMeasure", mixed, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
        Assert.All(fixture.Level.Chords, c => Assert.False(c.ForceNoNotes));
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
