using System.Text.RegularExpressions;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     v0.17.1 fix N3: the transport snapshots
///     <c>_stems</c> under <c>_gate</c>, and the <c>Volume</c> setter — which
///     had been calling <c>ApplyGain()</c> WITHOUT the lock its own contract
///     demands — now takes it. That fix had no test because <c>ApplyGain</c>
///     drives a live JUCE engine; the CONTRACT does not need one. This reads
///     the mixer partial and refuses any <c>ApplyGain()</c> call that is not
///     on a line holding <c>lock (_gate)</c>. (The other partials' calls sit
///     inside multi-line gate blocks that <c>PlaybackGateHoldGuardTests</c>
///     already walks.)
/// </summary>
public sealed class MixerGainUnderGateLintTests
{
    [Fact]
    public void Every_ApplyGain_call_in_the_mixer_partial_holds_the_gate()
    {
        var path = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tone", "Audio", "JuceAudioPlaybackService.cs");
        var lines = File.ReadAllLines(path);

        var calls = lines.Select((text, i) => (text, line: i + 1))
            .Where(l => l.text.Contains("ApplyGain();", StringComparison.Ordinal))
            .ToList();
        // The private method's own body mentions the name; only CALL sites count.
        Assert.True(calls.Count >= 2, "the playback service root no longer calls ApplyGain — the lint is looking at the wrong file");

        // A song the media player publishes takes the mix through ApplySongMixLocked, which it only calls
        // under the playback gate (checked below); a call inside that method holds it.
        bool InsideSongMix(int line) =>
            lines.Skip(Math.Max(0, line - 4)).Take(3).Any(l => l.Contains("private void ApplySongMixLocked(", StringComparison.Ordinal));
        var unguarded = calls
            .Where(c => !c.text.Contains("lock (_gate)", StringComparison.Ordinal) && !InsideSongMix(c.line))
            .ToList();
        Assert.True(unguarded.Count == 0,
            "ApplyGain() iterates _stems and its contract says the caller holds _gate. Unguarded call(s): " +
            string.Join(", ", unguarded.Select(u => $"line {u.line}: {u.text.Trim()}")));

        // The media player calls the mix only while publishing: inside SwapMasterSource's Publish step and the
        // rebuild's `reopened =>` callback, both of which run under the playback gate.
        var media = File.ReadAllLines(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tone", "Audio", "Engine", "MasterMediaPlayer.cs"));
        Assert.Contains(media, l => l.Contains("MediaRebuildReplay.Replay<", StringComparison.Ordinal));
        var mixCalls = media.Select((text, i) => (text, i)).Where(l => l.text.Contains("_applyMixLocked(", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, mixCalls.Count);
        Assert.All(mixCalls, c => Assert.Contains(media.Skip(Math.Max(0, c.i - 8)).Take(8),
            l => l.Contains("Publish = (", StringComparison.Ordinal) || l.Contains("reopened =>", StringComparison.Ordinal)));
    }

    [Fact]
    public void ApplyGain_still_documents_the_contract_it_is_linted_against()
    {
        var path = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tone", "Audio", "JuceAudioPlaybackService.cs");
        var source = File.ReadAllText(path);
        var body = source[source.IndexOf("private void ApplyGain()", StringComparison.Ordinal)..];
        Assert.Matches(new Regex(@"Caller must hold _gate", RegexOptions.IgnoreCase), body[..Math.Min(400, body.Length)]);
    }
}
