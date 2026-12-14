using System.Xml.Linq;
using DotCharter.Services.Parsing.Rscp;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     The stored half of "ignored findings stay visible": an ignore keeps who made it and when, the project
///     file saves both and still loads an older entry without them, the match ignores them, and the one list of rules
///     DLC Builder also checks picks the ignored findings export readiness warns about.
/// </summary>
public sealed class IgnoredFindingVisibilityTests
{
    private static readonly DateTimeOffset When = new(2026, 12, 10, 13, 2, 0, TimeSpan.Zero);

    [Fact]
    public void WhoAndWhen_AreNotPartOfTheMatch()
    {
        var plain = new IgnoredFinding("I43", "Finger changes during the slide", "0123456789abcdef");
        var stamped = plain with { By = IgnoredFindingSource.Mcp, At = When };

        Assert.Equal(plain, stamped);
        Assert.Equal(plain.GetHashCode(), stamped.GetHashCode());
        Assert.NotEqual(plain, plain with { Subject = "fedcba9876543210" });
    }

    [Fact]
    public void Stored_ReturnsTheProjectsEntry_WithItsWhoAndWhen()
    {
        var project = new ChartProject();
        var note = new GuitarNote { Position = new FractionalPosition(2), StringIndex = 1, Fret = 5, SlideTo = 7 };
        var issue = new ArrangementIssue(ArrangementIssueType.FingerChangeDuringSlide, "Finger changes during the slide", 1000, Note: note);
        Assert.Null(FindingIgnores.Stored(issue, project));

        project.IgnoredFindings.Add(FindingIgnores.EntryFor(issue, project, IgnoredFindingSource.Charter, When));

        var stored = FindingIgnores.Stored(issue, project);
        Assert.NotNull(stored);
        Assert.Equal(IgnoredFindingSource.Charter, stored.By);
        Assert.Equal(When, stored.At);
    }

    [Fact]
    public void ProjectFile_SavesWhoAndWhen_AndLoadsThemBack()
    {
        var project = new ChartProject();
        project.IgnoredFindings.Add(new IgnoredFinding("I43", "m", "s1") { By = IgnoredFindingSource.Mcp, At = When });
        project.IgnoredFindings.Add(new IgnoredFinding("D13", "m", "s2") { By = IgnoredFindingSource.Charter, At = When.AddHours(1) });
        var root = new XElement("song");

        RscpIgnoredFindings.Write(root, project);
        var loaded = new ChartProject();
        RscpIgnoredFindings.Parse(root.Element(RscpIgnoredFindings.RootElement), loaded);

        Assert.Equal(2, loaded.IgnoredFindings.Count);
        Assert.Equal((IgnoredFindingSource.Mcp, (DateTimeOffset?)When), (loaded.IgnoredFindings[0].By, loaded.IgnoredFindings[0].At));
        Assert.Equal((IgnoredFindingSource.Charter, (DateTimeOffset?)When.AddHours(1)), (loaded.IgnoredFindings[1].By, loaded.IgnoredFindings[1].At));
    }

    [Fact]
    public void ProjectFile_SavesTheReason_AndLoadsItBack_AndAnEntryWithoutOneWritesNoAttribute()
    {
        var project = new ChartProject();
        project.IgnoredFindings.Add(new IgnoredFinding("I43", "m", "s1") { By = IgnoredFindingSource.Charter, At = When, Reason = "5 notes over 3 beats: the tab has it" });
        project.IgnoredFindings.Add(new IgnoredFinding("D13", "m", "s2") { By = IgnoredFindingSource.Charter, At = When });
        var root = new XElement("song");

        RscpIgnoredFindings.Write(root, project);
        var items = root.Element(RscpIgnoredFindings.RootElement)!.Elements(RscpIgnoredFindings.ItemElement).ToList();
        Assert.Equal("5 notes over 3 beats: the tab has it", items[0].Attribute("reason")?.Value);
        Assert.Null(items[1].Attribute("reason"));

        var loaded = new ChartProject();
        RscpIgnoredFindings.Parse(root.Element(RscpIgnoredFindings.RootElement), loaded);
        Assert.Equal(["5 notes over 3 beats: the tab has it", ""], loaded.IgnoredFindings.Select(e => e.Reason));
    }

    [Fact]
    public void OlderProjectFile_WithoutAReason_LoadsWithAnEmptyReason()
    {
        var node = XElement.Parse("<dcIgnoredFindings><dcIgnoredFinding code=\"I43\" message=\"m\" subject=\"abc\" by=\"charter\" /></dcIgnoredFindings>");
        var project = new ChartProject();

        RscpIgnoredFindings.Parse(node, project);

        Assert.Equal("", Assert.Single(project.IgnoredFindings).Reason);
    }

    [Fact]
    public void EntryFor_KeepsTheTrimmedReason_ButItIsNotPartOfTheMatch()
    {
        var project = new ChartProject();
        var note = new GuitarNote { Position = new FractionalPosition(1), StringIndex = 0, Fret = 3 };
        var issue = new ArrangementIssue(ArrangementIssueType.FingerChangeDuringSlide, "Finger changes during the slide", 1000, Note: note);

        var withReason = FindingIgnores.EntryFor(issue, project, IgnoredFindingSource.Charter, When, "  intended  ");
        project.IgnoredFindings.Add(withReason);

        Assert.Equal("intended", withReason.Reason);
        Assert.Equal("intended", FindingIgnores.Stored(issue, project)!.Reason);
        Assert.Equal(FindingIgnores.EntryFor(issue, project), withReason);
    }

    [Fact]
    public void OlderProjectFile_WithoutWhoAndWhen_StillLoadsAndMatches()
    {
        var node = XElement.Parse("""
            <dcIgnoredFindings>
              <dcIgnoredFinding code="I43" message="Finger changes during the slide" subject="0123456789abcdef" />
            </dcIgnoredFindings>
            """);
        var project = new ChartProject();

        RscpIgnoredFindings.Parse(node, project);

        var entry = Assert.Single(project.IgnoredFindings);
        Assert.Equal(IgnoredFindingSource.Unknown, entry.By);
        Assert.Null(entry.At);
        Assert.Equal(new IgnoredFinding("I43", "Finger changes during the slide", "0123456789abcdef"), entry);
        // Saved again, an entry with no who and when stays as the older file wrote it.
        var root = new XElement("song");
        RscpIgnoredFindings.Write(root, project);
        var written = root.Element(RscpIgnoredFindings.RootElement)!.Element(RscpIgnoredFindings.ItemElement)!;
        Assert.Null(written.Attribute("by"));
        Assert.Null(written.Attribute("at"));
    }

    [Fact]
    public void DlcBuilderAlsoChecks_CountsOnlyItsRules()
    {
        var slide = new ArrangementIssue(ArrangementIssueType.FingerChangeDuringSlide, "slide");
        var other = new ArrangementIssue(ArrangementIssueType.PossiblyWrongChordFingering, "other");

        var among = DlcBuilderAlsoChecks.Among([slide, other, slide with { TimeMs = 5 }]);

        Assert.Equal([("I43", 2)], among);
        Assert.True(DlcBuilderAlsoChecks.Covers("I43"));
        Assert.False(DlcBuilderAlsoChecks.Covers(other.Code));
        Assert.Empty(DlcBuilderAlsoChecks.Among([other]));
    }
}
