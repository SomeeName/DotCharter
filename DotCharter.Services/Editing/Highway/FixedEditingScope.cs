using System.Collections.ObjectModel;

namespace DotCharter.Services.Editing.Highway;

/// <summary>An editing scope that always targets one arrangement and level of one project, for a chart step that plans without the live editor.</summary>
internal sealed class FixedEditingScope(ChartProject project, Arrangement arrangement, ChartLevel level) : IEditingScope
{
    public ChartProject? Project => project;
    public Arrangement? Arrangement => arrangement;
    public ChartLevel? Level => level;
    public ObservableCollection<GuitarNote> Notes => level.Notes;
    public ObservableCollection<Chord> Chords => level.Chords;
    public ObservableCollection<HandShape> HandShapes => level.HandShapes;
    public ObservableCollection<FretAnchor> Anchors => level.Anchors;
    public ObservableCollection<EventPoint> EventPoints => arrangement.EventPoints;
    public ObservableCollection<BeatMarker> Beats => project.Beats;

    public void SetResolver(Func<EditingTarget?> resolver) =>
        throw new NotSupportedException("a fixed editing scope has one target");
}
