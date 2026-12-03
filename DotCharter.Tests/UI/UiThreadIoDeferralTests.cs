namespace DotCharter.Tests.UI;

/// <summary>
///     Commands that used to do their file I/O on the UI thread froze a visible
///     surface for as long as the disk took (the highway screenshot was the first;
///     it left with #1111).
///     <para>
///         Source lints plus reflection, for the same reason as
///         <c>StartupWorkDeferralTests</c>: these view models need the whole app
///         booted, so their behavioural tests are <c>*UiPerfSmokeTests</c> outside
///         the default gate. Never a wall-clock assertion — these assert the
///         STRUCTURE that makes the freeze impossible (what is inside the
///         <c>Task.Run</c> and what deliberately is not).
///     </para>
/// </summary>
public sealed class UiThreadIoDeferralTests
{
    /// <summary>
    ///     The sheet PDF export was the straggler: both sibling exporters
    ///     (Guitar Pro, EOF) snapshot the chart and serialize it on a worker,
    ///     while this one handed <c>SheetPdfExporter</c> the LIVE project,
    ///     arrangement and beat collection and let <c>AlphaTexExporter.Export</c>
    ///     — a full walk of the level — run inline on the UI thread ahead of the
    ///     first await. Moving that walk onto a worker is only safe WITH the
    ///     snapshot: an <c>ObservableCollection</c> enumerated off-thread while
    ///     the editor mutates it throws, and the beat map is what every emitted
    ///     position is resolved through.
    /// </summary>
    [Fact]
    public void TheSheetPdfExportSnapshotsTheChartBeforeHandingItToTheExporter()
    {
        var method = MethodBody(
            Source("DotCharter.UI", "ViewModels", "Shell", "ExportMenuViewModel.cs"),
            "private async Task ExportSheetPdf()");
        Assert.NotNull(method);

        Assert.Contains("SnapshotForExport(arrangement, level)", method, StringComparison.Ordinal);
        Assert.Contains("ChartProjectCloner.Clone(", method, StringComparison.Ordinal);
        Assert.Contains("_projectState.Beats.ToList()", method, StringComparison.Ordinal);

        // …and none of the live handles may reach the exporter call itself.
        var call = method[method.IndexOf("ExportToFileAsync(", StringComparison.Ordinal)..];
        Assert.DoesNotContain("_projectState.ActiveProject", call, StringComparison.Ordinal);
        Assert.DoesNotContain("_projectState.Beats,", call, StringComparison.Ordinal);
    }

    /// <summary>
    ///     …and the exporter half: the alphaTex build must sit inside a
    ///     <c>Task.Run</c> that is given the cancellation token, so it neither
    ///     runs on the caller's thread nor starts at all once the export is
    ///     cancelled.
    /// </summary>
    [Fact]
    public void TheSheetPdfExporterBuildsItsAlphaTexOnAWorker()
    {
        var method = MethodBody(
            Source("DotCharter.Services", "Export", "Sheet", "SheetPdfExporter.cs"), "public async Task ExportAsync(");
        Assert.NotNull(method);

        // The lambda is an EXPRESSION, not a block, so there is no body to take:
        // assert instead that the export call and the token are inside the same
        // Task.Run STATEMENT — no `;` may separate them.
        var run = method.IndexOf("Task.Run(", StringComparison.Ordinal);
        Assert.True(run >= 0, "the alphaTex build must go through Task.Run");
        var statement = method[run..(method.IndexOf(';', run) + 1)];
        Assert.Contains("AlphaTexExporter.Export(", statement, StringComparison.Ordinal);
        Assert.Contains("cancellationToken", statement, StringComparison.Ordinal);
        // …and nothing may build it a second time on the caller's thread.
        Assert.Equal(1, Occurrences(method, "AlphaTexExporter.Export("));
    }

    /// <summary>
    ///     The MRU probe is the same freeze one phase EARLIER:
    ///     <c>ProjectMenuViewModel</c>'s constructor calls <c>RefreshRecentProjects</c>,
    ///     and the composition root builds it (with the shell) before <c>new MainWindow()</c>
    ///     — so <c>RecentProjectsList.Prune</c>'s <c>File.Exists</c> per entry
    ///     (ten of them) ran on the UI thread before the window existed. One
    ///     cloud-synced or network row blocks it for the share's timeout, which
    ///     is exactly the case <c>AddReceivedSongToLibrary</c>'s
    ///     <c>Directory.Exists</c> was moved off the thread for.
    ///     <para>
    ///         Source lint: which half runs on which thread is a property of the
    ///         code's shape, not of what a fake session returns.
    ///     </para>
    /// </summary>
    [Fact]
    public void TheRecentProjectsPruneRunsOffTheUiThread_ButTheRowsArePublishedOnIt()
    {
        var source = Source("DotCharter.UI", "ViewModels", "Shell", "ProjectMenuViewModel.cs");

        var refresh = MethodBody(source, "internal void RefreshRecentProjects()");
        Assert.NotNull(refresh);
        // The synchronous half may not touch the disk at all.
        Assert.DoesNotContain("GetRecentProjects()", refresh!, StringComparison.Ordinal);
        Assert.Contains("GetRecentProjectsUnverified()", refresh, StringComparison.Ordinal);
        Assert.Contains("_recentProjectsGeneration++", refresh, StringComparison.Ordinal);

        var prune = MethodBody(source, "private async Task PruneRecentProjectsAsync()");
        Assert.NotNull(prune);
        Assert.Contains("await _projectSession.GetRecentProjectsAsync()", prune!, StringComparison.Ordinal);
        // …and the bound collection is written back through the dispatcher, not
        // on whatever thread the probe finished on.
        Assert.Contains("_ui.Post(", prune, StringComparison.Ordinal);
        Assert.Contains("var generation = _recentProjectsGeneration", prune, StringComparison.Ordinal);
        var posted = BalancedBlockAfter(prune, prune.IndexOf("_ui.Post(", StringComparison.Ordinal));
        Assert.NotNull(posted);
        Assert.Contains("if (generation == _recentProjectsGeneration)", posted, StringComparison.Ordinal);
        Assert.Contains("PublishRecentProjects(pruned)", posted, StringComparison.Ordinal);
        Assert.DoesNotContain("RecentProjects.Clear()", prune, StringComparison.Ordinal);
    }

    /// <summary>The service half: the pruning API has to be the one that goes to
    /// a worker, and the unverified one has to touch no filesystem.</summary>
    [Fact]
    public void TheSessionServicesUnverifiedMruReadDoesNoFileProbe()
    {
        // The session forwards the recent list to RecentProjectsTracker, which owns it.
        var source = Source("DotCharter.Services", "Session", "RecentProjectsTracker.cs");

        // Expression-bodied, so slice to the terminating semicolon rather than
        // brace-matching.
        var unverified = ExpressionBody(source,
            "public IReadOnlyList<RecentProjectEntry> GetUnverified()");
        Assert.NotNull(unverified);
        Assert.DoesNotContain("Prune", unverified!, StringComparison.Ordinal);

        var async = MethodBody(source,
            "public Task<IReadOnlyList<RecentProjectEntry>> GetAsync()");
        Assert.NotNull(async);
        // The prune — and therefore every File.Exists — goes to the worker over
        // a snapshot; taking the snapshot on the caller's thread is what keeps
        // it from racing Record's write to the same list.
        Assert.Contains("Task.Run<IReadOnlyList<RecentProjectEntry>>(() => RecentProjectsList.Prune(snapshot))",
            async!, StringComparison.Ordinal);
    }

    // ---- helpers ---------------------------------------------------------------

    private static int Occurrences(string haystack, string needle)
    {
        var count = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal);
             i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>The brace-balanced body of the method whose signature is
    /// <paramref name="signature" />, comments stripped so a doc comment cannot
    /// stand in for a call.</summary>
    private static string? MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        return start < 0 ? null : BalancedBlockAfter(source, start);
    }

    /// <summary>The expression body (<c>=&gt; … ;</c>) of an expression-bodied
    /// member, which <see cref="MethodBody" /> cannot brace-match.</summary>
    private static string? ExpressionBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        if (start < 0) return null;
        var end = source.IndexOf(';', start + signature.Length);
        return end < 0 ? null : source[(start + signature.Length)..end];
    }

    /// <summary>The body of the LAST <c>Task.Run(</c> opened in
    /// <paramref name="method" /> — these methods have exactly one, and taking
    /// the innermost keeps a future nested lambda from widening it.</summary>
    private static string? InnermostTaskRunBody(string method)
    {
        var index = method.LastIndexOf("Task.Run(", StringComparison.Ordinal);
        return index < 0 ? null : BalancedBlockAfter(method, index);
    }

    private static string? BalancedBlockAfter(string source, int from)
    {
        var open = source.IndexOf('{', from);
        if (open < 0) return null;

        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) return source[open..(i + 1)];
        }

        return null;
    }

    private static string Source(params string[] parts) =>
        StripComments(UiSourceTree.ReadAllText(Path.Combine([TestPaths.RepoRoot(), .. parts])));

    /// <summary>Blanks comments while keeping every character position, so brace
    /// matching and the index comparisons above still line up. Without it the
    /// method's own doc comment — which names <c>Task.Run</c> and
    /// <c>SetMessage</c> — would satisfy the assertions on its own.</summary>
    private static string StripComments(string source)
    {
        var chars = source.ToCharArray();
        var i = 0;
        while (i < chars.Length)
        {
            if (chars[i] == '/' && i + 1 < chars.Length && chars[i + 1] == '/')
            {
                while (i < chars.Length && chars[i] != '\n')
                    chars[i++] = ' ';
            }
            else if (chars[i] == '/' && i + 1 < chars.Length && chars[i + 1] == '*')
            {
                while (i < chars.Length && !(chars[i] == '*' && i + 1 < chars.Length && chars[i + 1] == '/'))
                {
                    if (chars[i] != '\n') chars[i] = ' ';
                    i++;
                }

                if (i < chars.Length) chars[i++] = ' ';
                if (i < chars.Length) chars[i++] = ' ';
            }
            else
            {
                i++;
            }
        }

        return new string(chars);
    }
}
