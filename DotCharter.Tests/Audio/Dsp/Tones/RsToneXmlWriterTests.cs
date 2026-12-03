using System.Xml.Linq;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Audio.Dsp.Tones;

/// <summary>The Toolkit's XML: a DataContract reader skips any element that is out of alphabetical order.</summary>
public sealed class RsToneXmlWriterTests
{
    [Fact]
    public void Write_OrdersElementsAlphabetically_MarksEmptySlotsNil_AndWritesInvariantNumbers()
    {
        Assert.True(RsToneJsonParser.TryParse(ToneDesignerGearRemoveTests.RocksmithToneJson, out var tone));

        var root = XDocument.Parse(RsToneXmlWriter.Write(tone!)).Root!;

        foreach (var parent in root.DescendantsAndSelf().Where(e => e.Name.Namespace == root.Name.Namespace && e.Elements().Any(c => c.Name.Namespace == root.Name.Namespace)))
        {
            var names = parent.Elements().Select(e => e.Name.LocalName).ToList();
            Assert.Equal(names.Order(StringComparer.Ordinal), names);
        }

        var gear = root.Element(root.Name.Namespace + "GearList")!;
        Assert.Equal(14, gear.Elements().Count());
        Assert.Equal("true", gear.Element(root.Name.Namespace + "Rack2")!.Attributes().Single(a => a.Name.LocalName == "nil").Value);
        Assert.Contains(gear.Descendants(), e => e.Name.LocalName == "Value" && e.Value == "8.5");
        Assert.Equal("-25", root.Element(root.Name.Namespace + "Volume")!.Value);
    }
}
