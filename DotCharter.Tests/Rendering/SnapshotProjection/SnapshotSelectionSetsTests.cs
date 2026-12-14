using DotCharter.Rendering.Data;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class SnapshotSelectionSetsTests
{
    [Fact]
    public void A_versioned_context_rehashes_only_when_the_version_moves()
    {
        var first = new GuitarNote();
        var second = new GuitarNote();
        var sets = new SnapshotSelectionSets();
        var ctx = new SnapshotUpdateContext { SelectionVersion = 3, SelectedNotes = [first] };

        sets.Refresh(ctx);
        Assert.Contains(first, sets.Notes);

        ctx.SelectedNotes = [second];
        sets.Refresh(ctx);
        Assert.Contains(first, sets.Notes);

        ctx.SelectionVersion = 4;
        sets.Refresh(ctx);
        Assert.DoesNotContain(first, sets.Notes);
        Assert.Contains(second, sets.Notes);
    }

    [Fact]
    public void An_unversioned_context_rehashes_every_time()
    {
        var first = new GuitarNote();
        var sets = new SnapshotSelectionSets();
        var ctx = new SnapshotUpdateContext { SelectedNotes = [first] };

        sets.Refresh(ctx);
        Assert.Contains(first, sets.Notes);

        ctx.SelectedNotes = [];
        sets.Refresh(ctx);
        Assert.Empty(sets.Notes);
    }
}
