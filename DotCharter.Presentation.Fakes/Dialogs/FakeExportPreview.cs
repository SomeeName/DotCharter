using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Fakes.Dialogs;

/// <summary>A fake <see cref="IExportPreview" />: a listed run with one change of each common kind, or the disabled section.</summary>
public sealed class FakeExportPreview : ObservableObject, IExportPreview
{
    private FakeExportPreview(string unavailable, string summary, IReadOnlyList<IExportPreviewRow> rows)
    {
        UnavailableReason = unavailable;
        Summary = summary;
        Rows = rows;
        ListCommand = unavailable.Length == 0 ? new RelayCommand(() => { }) : new RelayCommand(() => { }, () => false);
    }

    public static FakeExportPreview Sample() => new("", "5 changes",
    [
        new Row("Lead", "Difficulty levels filled: 1 → 18"),
        new Row("Lead · bar 9 · 0:17.143", "Phrase “riff-A!” renamed to “riff A”"),
        new Row("Lead · bar 9 · 0:17.143", "Anchor 5+4 copied onto the phrase start"),
        new Row("Lead · bar 12 · 0:23.571", "String 3, fret 7: Staccato on → off"),
        new Row("Lead · bar 12 · 0:23.571", "String 3, fret 7: Accent off → on")
    ]);

    /// <summary>The Tone designer's listed tone preview: mapped gear, an unmapped pedal and a clipped knob.</summary>
    public static FakeExportPreview ToneSample() => new("", "2 problems",
    [
        new Row("Crunch", "Volume -12.0 dB"),
        new Row("Crunch · Amp", "Amp_MarshallJCM800 → JCM 800"),
        new Row("Crunch · Pre-pedal 1", "Pedal_Imaginary: the game has no such gear for this slot, so the slot stays empty"),
        new Row("Crunch · Pre-pedal 2", "Pedal_TubeScreamer → Tube Screamer"),
        new Row("Crunch · Pre-pedal 2", "Gain: 140 is clipped to 100 (range 0 to 100)")
    ]);

    public static FakeExportPreview ToneUnavailable() => new("Open a chart to see what its tones become in the game.", "", []);

    public static FakeExportPreview Unavailable() => new("Open a chart to see what the export changes.", "", []);

    public string UnavailableReason { get; }
    public bool HasUnavailableReason => !IsAvailable;
    public string Summary { get; }
    public bool HasSummary => Summary.Length > 0;
    public bool HasRows => Rows.Count > 0;
    public IReadOnlyList<IExportPreviewRow> Rows { get; }
    public ICommand ListCommand { get; }

    private bool IsAvailable => UnavailableReason.Length == 0;

    private sealed record Row(string Location, string Message) : IExportPreviewRow;
}
