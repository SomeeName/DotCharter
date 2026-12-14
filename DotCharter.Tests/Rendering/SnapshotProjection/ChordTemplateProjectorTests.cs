using DotCharter.Rendering.Data;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class ChordTemplateProjectorTests
{
    [Fact]
    public void FindTemplate_finds_by_id_even_when_ids_are_not_positions()
    {
        var templates = new List<ChordTemplate> { new() { Id = 5, Name = "A" }, new() { Id = 2, Name = "B" } };

        Assert.Equal("B", ChordTemplateProjector.FindTemplate(templates, 2)?.Name);
        Assert.Null(ChordTemplateProjector.FindTemplate(templates, -1));
        Assert.Null(ChordTemplateProjector.FindTemplate(templates, 9));
    }

    [Fact]
    public void UpdateTemplates_projects_the_table_and_skips_a_table_whose_version_did_not_move()
    {
        var template = new ChordTemplate { Id = 0, Name = "G" };
        var ctx = SnapshotFixture.Context(SnapshotFixture.Beats(4));
        ctx.ActiveTemplates = [template];
        ctx.TemplatesVersion = 1;
        var snapshot = new FrameSnapshot();
        var projector = new ChordTemplateProjector();

        projector.UpdateTemplates(snapshot, ctx);
        Assert.Equal(1, snapshot.TemplateCount);
        Assert.Equal("G", snapshot.Templates[0].Name);

        template.Name = "G5";
        projector.UpdateTemplates(snapshot, ctx);
        Assert.Equal("G", snapshot.Templates[0].Name);

        ctx.TemplatesVersion = 2;
        projector.UpdateTemplates(snapshot, ctx);
        Assert.Equal("G5", snapshot.Templates[0].Name);
    }
}
