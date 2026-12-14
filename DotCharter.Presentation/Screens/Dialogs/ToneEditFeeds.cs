using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
/// Sends the buffered edit to the Preview rig, the chart's tone playback and the sound card; <c>build(true)</c> uses the committed key.
/// </summary>
internal sealed class ToneEditFeeds(Func<bool, RsTone?> build, TonePreviewTargets preview, ToneChartPlayback chart, ToneSoundSummaryCardViewModel summary)
{
    public void ApplyPreview(bool previewOn)
    {
        if (previewOn && build(false) is { } tone) preview.Apply(tone);
    }

    /// <summary>Not while the dialog's own Preview holds the rig: two writers would fight over one rig.</summary>
    public void PushLive(bool previewOn)
    {
        if (!chart.HasLiveEdit || previewOn || build(true) is not { } tone) return;
        chart.PushLive(tone);
    }

    public void EndLive() => chart.EndLive();

    public void RefreshSummary() => summary.Show(build(false));
}