namespace DotCharter.Services.Export;

/// <summary>
///     A whole project as the companions that write Rocksmith terms (EOF, Charter) read it: every sound through
///     <see cref="RocksmithMarks.ForRocksmith(GuitarNote)" />. The XML and SNG writers read sound by sound through
///     <c>LinkLandingBreakup.Project</c> instead.
/// </summary>
internal static class RocksmithMarkProjection
{
    /// <summary>
    ///     <paramref name="project" /> itself when no sound carries a mark that changes a Rocksmith field, else a copy
    ///     whose levels hold the translated sounds. The caller's project is never changed.
    /// </summary>
    public static ChartProject Apply(ChartProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.Arrangements.Any(a => a.Levels.Any(HasMark))) return project;

        var copy = ChartProjectCloner.Clone(project, retainIdentities: true);
        foreach (var level in copy.Arrangements.SelectMany(a => a.Levels))
        {
            for (var i = 0; i < level.Notes.Count; i++) level.Notes[i] = RocksmithMarks.ForRocksmith(level.Notes[i]);
            for (var i = 0; i < level.Chords.Count; i++) level.Chords[i] = RocksmithMarks.ForRocksmith(level.Chords[i]);
        }

        return copy;
    }

    private static bool HasMark(ChartLevel level)
        => level.Notes.Any(n => n.PickScrape) || level.Chords.Any(c => c.ChordNotes.Any(cn => cn.PickScrape));
}
