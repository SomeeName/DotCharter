using System.Xml.Linq;

namespace DotCharter.Tests.Localization;

/// <summary>
///     #1517 review finding 18: the v3 Inspector's German words follow the design's German dictionary, except where the
///     repo's German terminology policy forbids the design's word (Klänge, Töne, Abspielkopf); those keep the policy's
///     word. Where a classic key says otherwise, the v3 views bind a v3 key of their own.
/// </summary>
public sealed class InspectorV3GermanWordsTests
{
    private static readonly Lazy<Dictionary<string, string>> GermanValues = new(() =>
        XDocument.Load(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", "Resources.de-DE.resx"))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => d.Element("value")!.Value, StringComparer.Ordinal));

    public static TheoryData<string, string> DesignWords => new()
    {
        { "InspectorV2_Kind_Note", "Note" },
        { "InspectorV2_Next", "Nächste ›" },
        { "InspectorV2_NoChanges_Chord", "Keine Änderungen · ↑↓ Saite · 0–9 Bund · ? alle Kürzel" },
        { "InspectorV3_Lyrics_Next", "Nächste ›" },
        { "InspectorV3_Lyrics_Previous", "‹ Vorige" },
        { "InspectorV3_NextUp_Show", "Erstes Problem zeigen" },
        { "InspectorV3_NextUp_AutoFill", "Fingersätze und Namen automatisch füllen" },
        { "InspectorV2_RailLong_Annot", "Anmerkungen" },
        { "InspectorV3_Ann_Type", "Art" },
        { "InspectorV3_Ann_KindNote", "Note" },
        { "InspectorV3_Mixer_Routing", "Routing" },
        { "InspectorV3_Mixer_Instrument", "Instrument" },
        { "InspectorV3_EqType_Bell", "Glocke" },
        { "InspectorV3_EqType_Notch", "Kerbe" },
        { "InspectorV3_EqType_LowShelf", "LS" },
        { "InspectorV3_EqType_LowPass", "LP" }
    };

    [Theory]
    [MemberData(nameof(DesignWords))]
    public void TheV3Word_IsTheDesigns(string key, string german) => Assert.Equal(german, GermanValues.Value[key]);

    /// <summary>The v3 views bind their own keys, not the classic ones whose German differs from the design.</summary>
    [Theory]
    [InlineData("InspectorV3NextUpView.axaml", "Loc Inspector_Task_FixNext}")]
    [InlineData("InspectorV3NextUpView.axaml", "Loc ChordTemplate_GenerateAllFingerings}")]
    [InlineData("InspectorV3AnnotationsView.axaml", "Inspector_Tab_Notes")]
    [InlineData("InspectorV3AnnotationDetailView.axaml", "Notes_Kind_Note")]
    [InlineData("InspectorV3MixerView.axaml", "Mixer_Card_Routing")]
    [InlineData("InspectorV3MixerView.axaml", "Mixer_Card_Instrument")]
    public void TheV3View_BindsItsOwnKey(string view, string classicKey)
    {
        var markup = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI", "Views", "Editor", "InspectorV3", view));
        Assert.DoesNotContain(classicKey, markup, StringComparison.Ordinal);
    }
}
