using System.Xml.Linq;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Parsing.Xml.Song;

namespace DotCharter.Tests.Services.Export;

/// <summary>
///     The slot planner: Base is the default, then the old A to D entries still ticked or used, in their old
///     order, then the other used tones in order of first use, at most 26. Also the load-time ticking of an old project,
///     the D111/D112 notes, and an imported chart whose A to D export unchanged.
/// </summary>
public sealed class ToneSlotPlannerTests
{
    private static List<BeatMarker> Beats(int count = 64)
    {
        var beats = new List<BeatMarker>();
        for (var i = 0; i < count; i++) beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, IsMeasure = i % 4 == 0 });
        return beats;
    }

    private static Arrangement WithChanges(params string[] toneNames)
    {
        var arr = new Arrangement { Name = "Lead" };
        arr.Levels.Add(new ChartLevel());
        for (var i = 0; i < toneNames.Length; i++)
            arr.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(i + 1), ToneName = toneNames[i] });
        return arr;
    }

    [Fact]
    public void OldSlotsStillUsed_KeepTheirOrder_ThenTheRestInOrderOfFirstUse()
    {
        var arr = WithChanges("lead", "verse", "solo", "chorus", "verse");
        arr.ToneBase = "clean";
        arr.ToneA = "chorus";
        arr.ToneB = "unused";
        arr.ToneC = "verse";

        var plan = ToneSlotPlanner.Plan(arr);

        Assert.Equal("clean", plan.Base);
        Assert.Equal(["chorus", "verse", "lead", "solo"], plan.Slots);
        Assert.Empty(plan.Unslotted);
    }

    [Fact]
    public void AnOldSlotStillTicked_KeepsItsPlace_EvenWithNoToneChange()
    {
        var arr = WithChanges("lead", "verse");
        arr.ToneBase = "clean";
        (arr.ToneA, arr.ToneB, arr.ToneC) = ("spare", "verse", "dropped");
        foreach (var name in new[] { "clean", "spare", "verse", "lead" }) arr.ToneNames.Add(name);

        var plan = ToneSlotPlanner.Plan(arr);

        Assert.Equal(["spare", "verse", "lead"], plan.Slots);
    }

    [Fact]
    public void TheDefaultIsBase_FallingBackToTheStartingTone_ThenTheFirstChange()
    {
        var arr = WithChanges("drive", "clean");
        Assert.Equal("drive", ToneSlotPlanner.Plan(arr).Base);
        arr.StartingTone = "start";
        Assert.Equal("start", ToneSlotPlanner.Plan(arr).Base);
        arr.ToneBase = "default";
        Assert.Equal("default", ToneSlotPlanner.Plan(arr).Base);
    }

    [Fact]
    public void PastTwentySixTones_TheExtrasGetNoSlot_AndThePlanSaysSo()
    {
        var arr = WithChanges([.. Enumerable.Range(1, 28).Select(i => $"t{i}")]);

        var plan = ToneSlotPlanner.Plan(arr);

        Assert.Equal(26, plan.Slots.Count);
        Assert.Equal(["t27", "t28"], plan.Unslotted);
        Assert.Equal(["t1", "t2", "t3", "t4"], plan.ClassicSlots);
        Assert.Equal("Z", ToneSlotPlan.SlotLetter(25));
    }

    [Fact]
    public void AnOldProject_TicksEveryToneItNames_OnLoad()
    {
        var project = new ChartProject();
        foreach (var beat in Beats()) project.Beats.Add(beat);
        var arr = WithChanges("crunch", "lead");
        arr.ToneBase = "clean";
        arr.ToneA = "crunch";
        project.Arrangements.Add(arr);

        var path = Path.Combine(Path.GetTempPath(), $"tone-ticks-{Guid.NewGuid():N}.rscp");
        try
        {
            new RscpChartSerializer().Save(path, project);
            // What an older build wrote: an A to D entry no tone change uses, and no ticked list.
            var doc = XDocument.Load(path);
            var node = doc.Descendants().First(e => e.Attribute("toneA") != null);
            node.SetAttributeValue("toneD", "old");
            node.Elements("tones").Remove();
            doc.Save(path);

            var loaded = new RscpChartSerializer().Load(path).Arrangements[0];

            Assert.Equal(["clean", "crunch", "lead", "old"], loaded.ToneNames.Order(StringComparer.Ordinal));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MoreThanFiveTones_IsANote_AndMoreThanTwentySixIsAnError()
    {
        var service = new ArrangementValidationService(new FakeAppLogger());

        var five = WithChanges("a", "b", "c", "d");
        five.ToneBase = "base";
        Assert.DoesNotContain(service.Validate(five, Beats()), i => i.Type == ArrangementIssueType.TonesNeedExtendedRange);

        var six = WithChanges("a", "b", "c", "d", "e");
        six.ToneBase = "base";
        var note = Assert.Single(service.Validate(six, Beats()), i => i.Type == ArrangementIssueType.TonesNeedExtendedRange);
        Assert.Equal(ArrangementIssueSeverity.Warning, note.Type.GetSeverity());
        Assert.Contains("Extended Range", note.Message, StringComparison.Ordinal);

        var many = WithChanges([.. Enumerable.Range(1, 27).Select(i => $"t{i}")]);
        var issues = service.Validate(many, Beats());
        var error = Assert.Single(issues, i => i.Type == ArrangementIssueType.TooManyTonesToSwitch);
        Assert.Equal(ArrangementIssueSeverity.Important, error.Type.GetSeverity());
        Assert.DoesNotContain(issues, i => i.Type == ArrangementIssueType.TonesNeedExtendedRange);
    }

    [Fact]
    public void AnImportedChart_ExportsItsAToDUnchanged()
    {
        var project = new ChartProject();
        foreach (var beat in Beats()) project.Beats.Add(beat);
        // First use runs d, b, a, c; the imported order A to D must win.
        var arr = WithChanges("toneD", "toneB", "toneA", "toneC");
        (arr.ToneBase, arr.ToneA, arr.ToneB, arr.ToneC, arr.ToneD) = ("base", "toneA", "toneB", "toneC", "toneD");
        project.Arrangements.Add(arr);

        var first = new RsXmlSongWriter().Write(project, null);
        var imported = new RsXmlSongReader().ReadDocument(first, "imported.xml");
        var again = new RsXmlSongWriter().Write(imported, null);

        string[] Slots(XDocument doc) => [.. new[] { "tonebase", "tonea", "toneb", "tonec", "toned" }.Select(n => doc.Root!.Element(n)?.Value ?? "")];
        Assert.Equal(["base", "toneA", "toneB", "toneC", "toneD"], Slots(first));
        Assert.Equal(Slots(first), Slots(again));
        Assert.Equal(["base", "toneA", "toneB", "toneC", "toneD"], imported.Arrangements[0].ToneNames);
    }
}
