using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Ai.Match;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Spectrum;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     The Tone designer's sound card: the tone being edited, converted for the rig and measured by
///     <see cref="ToneSoundSummarizer" /> on the offline renderer (never the live chain). A request waits
///     <see cref="Settle" /> first and only the newest one lands, so a knob drag measures once when it stops. Without a
///     renderer the card says so instead of showing a curve.
/// </summary>
public sealed class ToneSoundSummaryCardViewModel : ObservableObject, IToneSoundSummaryCard
{
    /// <summary>How long a request waits for the next edit before it renders.</summary>
    public static readonly TimeSpan DefaultSettle = TimeSpan.FromMilliseconds(300);

    private readonly ILocalizationService _loc;
    private readonly IOfflineToneRenderer? _renderer;
    private int _generation;
    private IReadOnlyList<double> _eqCurveDb = [];
    private string _statusText = "";
    private string _gainText = "";
    private string _driveText = "";
    private string _modulationText = "";
    private string _echoText = "";

    public ToneSoundSummaryCardViewModel(ILocalizationService loc, IOfflineToneRenderer? renderer, TimeSpan? settle = null)
    {
        _loc = loc;
        _renderer = renderer;
        Settle = settle ?? DefaultSettle;
        if (renderer is null) StatusText = loc["Dialog_Tones_SummaryUnavailable"];
    }

    public TimeSpan Settle { get; }

    /// <summary>The newest request's work (a test seam: await it to see the card it leaves).</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>The newest measurement (null while none is shown, or after a failure).</summary>
    public ToneSoundSummary? Summary { get; private set; }

    public IReadOnlyList<double> EqCurveDb { get => _eqCurveDb; private set => SetProperty(ref _eqCurveDb, value); }

    public string EqRangeText => _loc["Dialog_Tones_SummaryEqRange"];

    public bool IsReady => Summary is not null;

    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (SetProperty(ref _statusText, value)) OnPropertyChanged(nameof(HasStatus));
        }
    }

    public bool HasStatus => StatusText.Length > 0;

    public string GainText { get => _gainText; private set => SetProperty(ref _gainText, value); }

    public string DriveText { get => _driveText; private set => SetProperty(ref _driveText, value); }

    public string ModulationText { get => _modulationText; private set => SetProperty(ref _modulationText, value); }

    public string EchoText { get => _echoText; private set => SetProperty(ref _echoText, value); }

    /// <summary>Measures <paramref name="tone" /> after <see cref="Settle" />; null clears the card.</summary>
    public void Show(RsTone? tone)
    {
        var generation = ++_generation;
        if (_renderer is null) return;
        if (tone is null)
        {
            Apply(null);
            return;
        }

        StatusText = _loc["Dialog_Tones_SummaryMeasuring"];
        Pending = MeasureAsync(tone, generation);
    }

    private async Task MeasureAsync(RsTone tone, int generation)
    {
        if (Settle > TimeSpan.Zero) await Task.Delay(Settle);
        if (generation != _generation) return;
        var renderer = _renderer!;
        var unavailable = false;
        var summary = await Task.Run(() =>
        {
            try
            {
                // Asked off the UI thread: the app's host loads the native rig on first use.
                if (renderer is IOfflineRigHost { IsAvailable: false })
                {
                    unavailable = true;
                    return null;
                }

                return ToneSoundSummarizer.Summarize(new RsToneConverter().ConvertFilled(tone, out _), renderer);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
                return null;
            }
        });
        if (generation != _generation) return;
        Apply(summary);
        if (summary is null) StatusText = _loc[unavailable ? "Dialog_Tones_SummaryUnavailable" : "Dialog_Tones_SummaryFailed"];
    }

    private void Apply(ToneSoundSummary? summary)
    {
        Summary = summary;
        OnPropertyChanged(nameof(IsReady));
        StatusText = "";
        EqCurveDb = summary is null ? [] : [.. summary.EqCurve.Select(p => p.Db)];
        if (summary is null)
        {
            GainText = DriveText = ModulationText = EchoText = "";
            return;
        }

        var culture = CultureInfo.CurrentCulture;
        GainText = string.Format(culture, _loc["Dialog_Tones_SummaryGainValue"], summary.GainDb);
        DriveText = summary.Drive.Count == 0
            ? _loc["Dialog_Tones_SummaryClean"]
            : string.Join(", ", summary.Drive.OrderByDescending(d => d.HarmonicsPercent)
                .Select(d => string.Format(culture, _loc["Dialog_Tones_SummaryDriveStage"], d.ModuleTypeId, d.HarmonicsPercent)));
        ModulationText = Effects(summary.Modulation, culture);
        EchoText = Effects(summary.Echo, culture);
    }

    private string Effects(IReadOnlyList<ToneEffectSummary> effects, CultureInfo culture)
    {
        if (effects.Count == 0) return _loc["Dialog_Tones_SummaryNone"];
        return string.Join(", ", effects.Select(e =>
        {
            var parts = new List<string> { e.ModuleTypeId };
            if (e.Depth is { } depth) parts.Add(string.Format(culture, _loc["Dialog_Tones_SummaryDepth"], depth * 100));
            if (e.Mix is { } mix) parts.Add(string.Format(culture, _loc["Dialog_Tones_SummaryMix"], mix * 100));
            return string.Join(" ", parts);
        }));
    }
}
