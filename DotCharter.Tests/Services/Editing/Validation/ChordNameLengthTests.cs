using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Services.Parsing.GuitarPro;
using static DotCharter.Tests.Services.Editing.Validation.FhpHandFindingsTestKit;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>#1674: one chord-name limit (30 characters, the export contract), shared by every place, plus D131.</summary>
public sealed class ChordNameLengthTests
{
    private static readonly string Long = new('G', ChordNameLimit.MaxBytes + 5);

    [Fact]
    public void EveryPlaceThatLimitsChordNames_UsesTheOneLimit()
    {
        Assert.Equal(30, ChordNameLimit.MaxBytes);
        Assert.Equal(ChordNameLimit.MaxBytes, ChartChordProposalValidator.MaxNameLength);
        Assert.Equal(ChordNameLimit.MaxBytes, NameChordsStep.MaxNameLength);
        Assert.Equal(ChordNameLimit.MaxBytes, GpAuthoredChordNames.MaxNameLength);
        Assert.Equal(ChordNameLimit.MaxBytes, Rs7Projection.MaxChordNameLength);
        Assert.Equal(ChordNameLimit.MaxBytes, Rs7Projection.AsciiChordName(Long).Length);
        Assert.Equal(ChordNameLimit.MaxBytes, GpAuthoredChordNames.Normalize(Long)!.Length);
    }

    [Fact]
    public void Export_CutsOnACodePointBoundary()
    {
        var name = new string('A', 30) + "ää"; // 30 + 2 + 2 bytes
        Assert.True(ChordNameLimit.Exceeds(name));
        Assert.Equal(new string('A', 30), ChordNameLimit.Export(name));
        Assert.False(ChordNameLimit.Exceeds(new string('A', 30)));
        Assert.Equal("Am7", ChordNameLimit.Export("Am7"));
    }

    [Fact]
    public void TheRule_FlagsALongName_WithTheExportedForm_AndLeavesShortOnesAlone()
    {
        var (arrangement, _) = Chart();
        arrangement.ChordTemplates.Add(new ChordTemplate { Id = 0, Name = "Am7" });
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == "D131");

        arrangement.ChordTemplates.Add(new ChordTemplate { Id = 1, Name = Long });
        var finding = Assert.Single(Validate(arrangement), i => i.Code == "D131");
        Assert.Equal(ArrangementIssueType.ChordNameTooLong, finding.Type);
        Assert.Contains(ChordNameLimit.Export(Long), finding.Message);
        Assert.Contains(Long, finding.Message);
    }
}
