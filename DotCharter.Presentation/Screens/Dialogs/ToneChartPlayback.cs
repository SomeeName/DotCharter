using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
/// The Tone Designer's link to the chart's own playback: live tone edits and the Play-bars loop. Both are optional.
/// </summary>
public sealed class ToneChartPlayback(IChartToneLiveEdit? liveEdit = null, TonePlayBars? playBars = null)
{
    internal IToneDesignerPlayBars PlayBars => playBars is null ? NoPlayBars.Instance : playBars;

    internal Action? BeforePlay
    {
        set => playBars?.BeforePlay = value;
    }

    internal void PushLive(RsTone tone) => liveEdit?.PreviewToneEdit(tone.Key, RsToneJsonWriter.Write(tone));

    internal void EndLive() => liveEdit?.EndToneEditPreview();

    internal void StopPlayBars() => playBars?.Stop();

    internal bool HasLiveEdit => liveEdit is not null;
}
