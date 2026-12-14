using DotCharter.Services.Editing.Proposals;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI;

/// <summary>A held tone proposal that ticks a tone or moves the default names the row in words, never a resource key.</summary>
public sealed class ToneProposalTextTests
{
    [Fact]
    public void ATickedToneAndANewDefault_AreLabelledInWords()
    {
        var localization = FakeLocalization.English();
        var text = ToneProposalText.Full(
        [
            new ToneProposalChange(ToneChangeKind.Slot, "Base", "clean", "lead"),
            new ToneProposalChange(ToneChangeKind.Slot, "Tones", "", "lead")
        ], localization).Split(Environment.NewLine);

        Assert.StartsWith("Base tone", text[0]);
        Assert.StartsWith("Tones per arrangement", text[1]);
        Assert.Contains("lead", text[1]);
    }
}
