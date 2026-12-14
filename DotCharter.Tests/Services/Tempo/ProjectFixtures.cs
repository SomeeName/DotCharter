namespace DotCharter.Tests.Services.Tempo;

/// <summary>Small shared project builders for tests that only need a beat grid and one lead arrangement.</summary>
internal static class ProjectFixtures
{
    /// <summary>A project at <paramref name="bpm" /> with an even beat grid (measures marked) and no arrangements.</summary>
    public static ChartProject WithBeats(int beatCount, double bpm = 120.0, double startMs = 0.0)
    {
        var project = new ChartProject { Bpm = bpm };
        foreach (var beat in BeatGridFixtures.Even(beatCount, bpm, startMs, true)) project.Beats.Add(beat);
        return project;
    }

    /// <summary>
    ///     120 BPM beats (measures marked) and one six-string lead arrangement with no levels,
    ///     standard tuning.
    /// </summary>
    public static ChartProject LeadProject(int beatCount)
    {
        var project = WithBeats(beatCount);
        var arr = new Arrangement { ArrangementType = ArrangementType.Lead, StringCount = 6 };
        for (var s = 0; s < 6; s++) arr.TuningPitches.Add(new TuningOffset(0));
        project.Arrangements.Add(arr);
        return project;
    }
}
