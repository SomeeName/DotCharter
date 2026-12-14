using System.Text.Json;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Tempo.RecordingAlignment;
using DotCharter.Tests.Analysis;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     A chart whose grid sits 1.5 s early against a click track of its own notes: <c>get_audio_offsets</c> shows about
///     1.5 s in every measure with notes, and <c>get_recording_alignment</c>, given an alignment that matched nothing
///     (confidence 0.4, shift 0), reports no match and the 1.5 s its onset check finds, never 0 ms.
/// </summary>
public sealed class McpAudioOffsetsToolTests : IDisposable
{
    private const double ShiftMs = 1500;
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    private sealed class NoMatchAlignment : IRecordingAlignmentService
    {
        public Task<RecordingAlignmentAnalysis> AnalyzeAsync(ChartProject project, RecordingAlignmentRange range, bool keepAnchors,
            string? audioPath, CancellationToken cancellationToken, string? projectPath = null)
        {
            var analysis = TempoToolStepProposalTests.Analysis(project, 0);
            var weak = analysis with { Sections = [.. analysis.Sections.Select(s => s with { Confidence = 0.4, MeanShiftMs = 0 })] };
            return Task.FromResult(new RecordingAlignmentAnalysis(weak, RecordingAlignmentFailure.None));
        }

        public RecordingAlignmentApplyStatus Apply(ChartProject project, RecordingAlignmentProposal proposal, IReadOnlySet<int> acceptedSections) =>
            throw new InvalidOperationException("the MCP never applies");
    }

    [Fact]
    public async Task A_grid_shifted_by_one_and_a_half_seconds_reads_one_and_a_half_seconds_in_every_measure()
    {
        var (fixture, noteMs) = Chart();
        WriteClicks(noteMs);
        await using var rig = await McpTestRig.StartAsync(fixture, tempo: _audio.Sources);
        rig.Chart.ProjectPath = _audio.ProjectPath;

        var table = await rig.ReadAsync("get_audio_offsets", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 7, notes = true });

        var rows = table.GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal(6, rows.Count);
        foreach (var row in rows)
        {
            Assert.False(row.GetProperty("noMatch").GetBoolean(), row.ToString());
            Assert.InRange(row.GetProperty("offsetMs").GetDouble(), ShiftMs - 15, ShiftMs + 15);
            Assert.InRange(row.GetProperty("onsetMs").GetDouble() - row.GetProperty("chartMs").GetDouble(), ShiftMs - 15, ShiftMs + 15);
            Assert.All(row.GetProperty("noteRows").EnumerateArray(), n => Assert.InRange(n.GetProperty("offsetMs").GetDouble(), ShiftMs - 15, ShiftMs + 15));
        }

        Assert.Equal(0, table.GetProperty("jumps").GetArrayLength());
        Assert.Equal("song", table.GetProperty("source").GetString());
    }

    [Fact]
    public async Task The_recording_alignment_says_no_match_and_the_onset_check_finds_the_shift_never_zero()
    {
        var (fixture, noteMs) = Chart();
        WriteClicks(noteMs);
        var sources = new McpTempoSources(null!, new NoMatchAlignment(), () => _audio.SongPath, new FakeConfigurationService());
        await using var rig = await McpTestRig.StartAsync(fixture, tempo: sources);

        var answer = await rig.ReadAsync("get_recording_alignment");

        Assert.Equal("the song's mix", answer.GetProperty("matchedAgainst").GetString());
        Assert.Contains("onsets", answer.GetProperty("onsetCheck").GetString(), StringComparison.Ordinal);
        var withNotes = answer.GetProperty("sections").EnumerateArray().Where(s => s.GetProperty("notes").GetInt32() > 0).ToList();
        Assert.NotEmpty(withNotes);
        foreach (var section in withNotes)
        {
            Assert.True(section.GetProperty("noMatch").GetBoolean(), section.ToString());
            Assert.False(section.TryGetProperty("meanShiftMs", out var shift) && shift.ValueKind != JsonValueKind.Null, section.ToString());
            Assert.True(section.TryGetProperty("audioMatch", out var audioMatch) && audioMatch.GetString() == "matched", section.ToString());
            Assert.InRange(section.GetProperty("audioOffsetMs").GetDouble(), ShiftMs - 15, ShiftMs + 15);
        }
    }

    [Fact]
    public async Task The_beat_grid_read_says_it_never_listens_to_the_audio()
    {
        await using var rig = await McpTestRig.StartAsync();

        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        var description = tools.Single(t => t.Name == "get_beat_grid_alignment").Description!;
        Assert.Contains("never with the audio", description, StringComparison.Ordinal);
        Assert.Contains("get_audio_offsets", description, StringComparison.Ordinal);
    }

    // The fixture's 4/4 grid at 120 BPM with uneven notes in measures 2 to 8 (none repeating), and their times.
    private static (ChartProposalFixture Fixture, List<double> NoteMs) Chart()
    {
        var fixture = new ChartProposalFixture();
        var level = fixture.Level;
        level.Notes.Clear();
        level.Chords.Clear();
        level.HandShapes.Clear();
        var times = new List<double>();
        var sixteenth = 4;
        var state = 11u;
        while (sixteenth < 31 * 4)
        {
            var beat = sixteenth / 4;
            var position = sixteenth % 4 == 0 ? new FractionalPosition(beat) : new FractionalPosition(beat, new Fraction(sixteenth % 4, 4));
            level.Notes.Add(new GuitarNote { Position = position, StringIndex = 1, Fret = 3 });
            times.Add(sixteenth * 125.0);
            state = state * 1103515245u + 12345u;
            sixteenth += 1 + (int)((state >> 16) % 4);
        }

        return (fixture, times);
    }

    private void WriteClicks(List<double> noteMs)
    {
        var audio = new float[(int)((noteMs[^1] + ShiftMs + 1500) / 1000 * McpAudioFixture.Rate)];
        foreach (var ms in noteMs) AnalysisTestSignals.AddClick(audio, (ms + ShiftMs) / 1000, 0.5f);
        _audio.Write("song.wav", audio);
    }
}
