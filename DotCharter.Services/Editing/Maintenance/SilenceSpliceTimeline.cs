namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
///     The fields of a project that are absolute milliseconds into the song, and so move when silence
/// is spliced in front of it. Everything else is placed by beat and follows the beats.
///     <c>SilenceSpliceTimelineTests</c> fails when the domain gains a time field this does not name.
/// </summary>
public static class SilenceSpliceTimeline
{
    /// <summary>Moves the project <paramref name="leadingMs" /> later, the way the music moved. A negative
    /// amount is silence cut off the front: everything moves earlier, and a bookmark or annotation that would
    /// land before 0:00 stops there.</summary>
    public static void ShiftForLeadingSilence(ChartProject project, double leadingMs)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (leadingMs == 0 || !double.IsFinite(leadingMs)) return;
        Move(project, leadingMs);
        // The silence added to the front of the main audio, which is what a re-sync subtracts.
        project.Chart.MainAudioOffsetAdded += leadingMs;
    }

    /// <summary>Moves everything timed in the project <paramref name="deltaMs" /> later (earlier when negative)
    ///     without touching the audio's own bookkeeping: the chart follows audio that now starts elsewhere.</summary>
    public static void Move(ChartProject project, double deltaMs)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (deltaMs == 0 || !double.IsFinite(deltaMs)) return;
        foreach (var beat in project.Beats) beat.Time += deltaMs;
        foreach (var bookmark in project.Bookmarks) bookmark.Time = Math.Max(0, bookmark.Time + deltaMs);
        foreach (var annotation in project.Annotations) annotation.TimeMs = Math.Max(0, annotation.TimeMs + deltaMs);
        project.Chart.Time += deltaMs;
    }
}
