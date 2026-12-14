using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.Services.Audio.LivePlay;

/// <summary>The detection monitor's text helpers, moved out of the live-play view model.</summary>
public sealed class LiveMonitorTextTests
{
    [Theory]
    [InlineData(0, "[00:00.000]", "00:00")]
    [InlineData(-50, "[00:00.000]", "00:00")]
    [InlineData(65_432, "[01:05.432]", "01:05")]
    public void Time_tag_and_label_format_chart_time(double ms, string tag, string label)
    {
        Assert.Equal(tag, LiveMonitorText.TimeTag(ms));
        Assert.Equal(label, LiveMonitorText.TimeLabel(ms));
    }

    [Theory]
    [InlineData(40, "E2")]
    [InlineData(61, "C#4")]
    public void Midi_name_is_scientific_pitch(int midi, string name) => Assert.Equal(name, LiveMonitorText.MidiName(midi));

    [Fact]
    public void Pitch_set_skips_weak_extras_and_stops_at_three()
    {
        var pitches = new LivePitch[] { new(40, 82f, 1f), new(47, 123f, 0.1f), new(52, 164f, 0.9f), new(56, 207f, 0.8f), new(59, 247f, 0.9f) };
        Assert.Equal("E2+E3+G#3", LiveMonitorText.PitchSet(pitches));
    }

    [Fact]
    public void Top_chroma_names_the_strong_classes_and_dashes_silence()
    {
        var chroma = new float[12];
        chroma[4] = 1f;
        chroma[9] = 0.8f;
        chroma[1] = 0.1f;
        Assert.Equal("E A", LiveMonitorText.TopChroma(chroma));
        Assert.Equal("-", LiveMonitorText.TopChroma(new float[12]));
    }

    [Fact]
    public void Flag_text_lists_techniques_and_hides_perc_under_slap()
    {
        Assert.Equal(string.Empty, LiveMonitorText.FlagText(LiveTechniqueFlags.None));
        Assert.Equal("mute legato", LiveMonitorText.FlagText(LiveTechniqueFlags.PalmMute | LiveTechniqueFlags.Legato));
        Assert.Equal("slap", LiveMonitorText.FlagText(LiveTechniqueFlags.Slap | LiveTechniqueFlags.Percussive));
    }
}
