using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tests.Services.Export.Preview;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.UI.ViewModels.Dialogs;

/// <summary>
///     The Tone designer's "In the game" section: greyed with its reason without a chart or a gear list, and on
///     List each tone's volume, mapped gear and problems become rows in the app's words, in every language.
/// </summary>
public sealed class ToneExportPreviewSectionTests
{
    [Fact]
    public void NoChart_IsGreyedWithItsReason()
    {
        var section = new ToneExportPreviewSection(FakeLocalization.English(), new FakeAppLogger(), null, () => []);

        Assert.False(section.IsAvailable);
        Assert.True(section.HasUnavailableReason);
        Assert.NotEmpty(section.UnavailableReason);
        Assert.False(section.ListCommand.CanExecute(null));
    }

    [Fact]
    public void NoGearList_IsGreyedWithItsOwnReason()
    {
        var section = new ToneExportPreviewSection(FakeLocalization.English(), new FakeAppLogger(), new ChartProject(), () => [], RsGearCatalog.Empty);

        Assert.False(section.IsAvailable);
        Assert.NotEqual(new ToneExportPreviewSection(FakeLocalization.English(), new FakeAppLogger(), null, () => []).UnavailableReason,
            section.UnavailableReason);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("ja-JP")]
    public void List_WordsEveryRowAndCountsTheProblems(string culture)
    {
        var amp = RsToneAuthoring.GearOptions(RsGearCatalog.Shared, RsGearType.Amp)[0];
        var knob = amp.Knobs![0];
        var tone = ToneExportPreviewTests.Default("crunch") with
        {
            VolumeDb = 5f,
            Amp = new RsAmp(amp.Key, amp.Category, new Dictionary<string, float>(RsToneAuthoring.DefaultKnobValues(amp))
            {
                [knob.Key] = Math.Max(knob.MinValue, knob.MaxValue) + 10,
                [amp.Key + "_Nothing"] = 1f
            }),
            PrePedals = [new RsPedal(RsGearRole.PrePedal, 1, "Pedal_NotInTheGame", RsGearType.Pedal, null, new Dictionary<string, float>())]
        };
        var localization = FakeLocalization.For(culture);
        var section = new ToneExportPreviewSection(localization, new FakeAppLogger(), new ChartProject(),
            () => [ToneExportPreviewTests.Definition(tone), new ToneDefinition { Key = "broken", Name = "Broken", Json = "x" }]);

        section.ListCommand.Execute(null);

        Assert.True(section.HasRows);
        Assert.Equal(5, section.Entries.Sum(e => e.ProblemCount));
        Assert.Equal(localization.Plural("Dialog_ToneExport_Count_One", "Dialog_ToneExport_Count_Many", 5), section.Summary);
        Assert.All(section.Rows, r =>
        {
            Assert.DoesNotContain("Dialog_ToneExport_", r.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Dialog_ToneExport_", r.Location, StringComparison.Ordinal);
        });
        Assert.Contains(section.Rows, r => r.Message.Contains("Pedal_NotInTheGame", StringComparison.Ordinal));
        Assert.Contains(section.Rows, r => r.Message.StartsWith(knob.Name, StringComparison.Ordinal));
        // The volume, the unmapped pedal, the amp and its two knobs, the cabinet, and the unreadable tone.
        Assert.Equal(7, section.Rows.Count);
        Assert.Equal("Broken", section.Rows[^1].Location);
    }

    [Fact]
    public void CleanTones_SayEveryToneArrivesAsWritten_AndNoTonesSaySo()
    {
        var english = FakeLocalization.English();
        var clean = new ToneExportPreviewSection(english, new FakeAppLogger(), new ChartProject(),
            () => [ToneExportPreviewTests.Definition(ToneExportPreviewTests.Default("clean"))]);
        var empty = new ToneExportPreviewSection(english, new FakeAppLogger(), new ChartProject(), () => []);

        clean.ListCommand.Execute(null);
        empty.ListCommand.Execute(null);

        Assert.Equal(english["Dialog_ToneExport_None"], clean.Summary);
        Assert.Equal(3, clean.Rows.Count);
        Assert.Equal(english["Dialog_ToneExport_NoTones"], empty.Summary);
        Assert.False(empty.HasRows);
    }
}
