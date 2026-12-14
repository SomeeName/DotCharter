using System.Globalization;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     #1127: a gate shard that hangs must say which test hung. Run against the real
///     <c>tools/ci/HeadlessShards.psm1</c>: every shard folder names its classes and command line,
///     the MTP hang dump is passed only to a project that has the extension, the deadlock detector saves
///     the testhost's stacks before the kill, and a real hanging case (<c>ShardHangProbeTests</c>) is
///     named in the shard's log, both by the stacks and by the hang dump (<see cref="RealShard" />, release lane).
/// </summary>
public sealed class ShardHangDiagnosticsTests : IDisposable
{
    private const string ProbeClass = "DotCharter.Tests.Infrastructure.ShardHangProbeTests";

    private const string HeartbeatClass = "DotCharter.Tests.Infrastructure.ShardHangProbeHeartbeatTests";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "dotcharter-shardhang-" + Guid.NewGuid().ToString("N"));

    public ShardHangDiagnosticsTests() => Directory.CreateDirectory(_scratch);

    public void Dispose() => BestEffortDelete.Directory(_scratch);

    [Fact]
    public void EveryShardFolder_NamesItsClassesAndCommand_AndOnlyAHangDumpProjectGetsTheFlags()
    {
        var output = HeadlessShardsModule.Run(_scratch, $$"""
            $env:DOTCHARTER_FREE_MEMORY_GB = '0.1'
            $with = Join-Path '{{_scratch}}' 'with.csproj'
            Set-Content -LiteralPath $with -Value '<PackageReference Include="Microsoft.Testing.Extensions.HangDump" />'
            $without = Join-Path '{{_scratch}}' 'without.csproj'
            Set-Content -LiteralPath $without -Value '<PackageReference Include="xunit.v3" />'
            $plan = @([pscustomobject]@{ Index = 1; Classes = [string[]]@('A.One', 'A.Two'); Weight = 1.0 })
            foreach ($p in @($with, $without)) {
                $label = [IO.Path]::GetFileNameWithoutExtension($p)
                $runs = @(Start-TestShards -Plan $plan -DotnetTestArgs @('--project', $p, '--no-such-dotnet-option') -ResultsDir '{{_scratch}}' -Label $label -MinFreeGB 0)
                $null = Wait-TestShards -Runs $runs -SampleSeconds 1 -StackTool ''
                $dir = Join-Path '{{_scratch}}' "$label-shard1"
                "$label classes=$((Get-Content -LiteralPath (Join-Path $dir 'classes.txt')) -join '|')"
                "$label hangdump=$((Get-Content -LiteralPath (Join-Path $dir 'args.txt') -Raw).Contains('--hangdump --hangdump-timeout 20m'))"
            }
            $listed = New-TestShardArgs @('test') @() 't.trx' 'C:\r' -ListTests -HangDumpTimeout '20m'
            "listing hangdump=$($listed -contains '--hangdump')"
            """);

        Assert.Equal(
            "with classes=A.One|A.Two\nwith hangdump=True\nwithout classes=A.One|A.Two\nwithout hangdump=False\nlisting hangdump=False",
            output.ReplaceLineEndings("\n"));
    }

    /// <summary>
    ///     A stack tool that never answers cannot hold a hung shard for a minute per process: all the calls together share
    ///     twice one call's bound, and a process past it is listed, not sampled. The tree is at least three processes (cmd,
    ///     cmd, ping) and the stand-in tool sleeps far past the 2 s bound, so the third can only be reached past the budget.
    /// </summary>
    [Fact]
    public void AStuckStackTool_SharesOneBudget_AcrossTheShardsProcesses()
    {
        var output = HeadlessShardsModule.Run(_scratch, $$"""
            $tool = Join-Path '{{_scratch}}' 'stuck-stack.cmd'
            Set-Content -LiteralPath $tool -Value '@ping -n 120 127.0.0.1 >nul'
            $root = Start-Process -FilePath 'cmd.exe' -ArgumentList '/c cmd /c ping -n 120 127.0.0.1 >nul' -WindowStyle Hidden -PassThru
            try {
                $until = (Get-Date).AddSeconds(60)
                do {
                    $all = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId)
                    $kids = @($all | Where-Object { $_.ParentProcessId -eq $root.Id } | ForEach-Object { [int]$_.ProcessId })
                    $grandchildren = @($all | Where-Object { $kids -contains [int]$_.ParentProcessId })
                    if ($grandchildren.Count -ge 1) { break }
                    Start-Sleep -Milliseconds 200
                } while ((Get-Date) -lt $until)
                $run = [pscustomobject]@{ Process = $root; StdOut = (Join-Path '{{_scratch}}' 'stdout.log') }
                $null = Save-ShardHangStacks $run $tool -ToolSeconds 2
                $text = Get-Content -LiteralPath (Join-Path '{{_scratch}}' 'stacks.txt')
                "atLeastThree=$(@($text | Where-Object { $_ -like '=== process *' }).Count -ge 3)"
                "skipped=$(@($text | Where-Object { $_ -eq 'Not sampled: the stack budget was spent.' }).Count -gt 0)"
            }
            finally { Stop-ProcessTree $root.Id }
            """);

        Assert.Contains("atLeastThree=True", output, StringComparison.Ordinal);
        Assert.Contains("skipped=True", output, StringComparison.Ordinal);
    }

    /// <summary>
    ///     #1162: on a loaded box dotnet-stack can exit 0 without printing anything while a later call works. The stand-in
    ///     tool does the same for each process (%3 is its id): nothing on the first call, then a test's frame. One empty report must not
    ///     leave the hanging test unnamed.
    /// </summary>
    [Fact]
    public void AnEmptyStackReport_IsAskedForAgain_AndTheTestIsNamed()
    {
        var output = RunStandInTool("""
            @if not exist "%~dp0called-%3.txt" (echo called> "%~dp0called-%3.txt" & exit /b 0)
            @echo   DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs()
            """);

        Assert.Contains($"tests=1:{ProbeClass}.Hangs", output, StringComparison.Ordinal);
    }

    /// <summary>
    ///     #1218: on a loaded train the deadlock detector's note named no test although the probe was blocked in one. A report
    ///     can hold managed stacks but not yet the test's thread; the stand-in does that on its first call for each process (%3
    ///     is its id) and prints the test's frame on the next. A report without the test is asked for again, but only until
    ///     one process has named a test: the tree (ping and its console host) takes one call per process plus the one retry.
    /// </summary>
    [Fact]
    public void AReportWithoutTheTest_IsAskedForAgain_AndTheTestIsNamed()
    {
        var output = RunStandInTool("""
            @if not exist "%~dp0called-%3.txt" (echo called> "%~dp0called-%3.txt" & echo   System.Private.CoreLib!System.Threading.Thread.Sleep^(int32^) & exit /b 0)
            @echo   DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs()
            """);

        Assert.Contains($"tests=1:{ProbeClass}.Hangs", output, StringComparison.Ordinal);
        Assert.Equal(ProcessHeaders(output) + 1, StandInCalls());
    }

    /// <summary>
    ///     Error text with no managed frame (dotnet-stack pointed at a process that is not .NET) is not asked for again: the
    ///     retry above is for a .NET process whose report missed the test, and must not spend the budget on anything else.
    /// </summary>
    [Fact]
    public void AnErrorWithoutManagedFrames_IsNotAskedForAgain()
    {
        var output = RunStandInTool("@echo [ERROR] The process is not a .NET process.\n@exit /b 1");

        Assert.Contains("tests=0:", output, StringComparison.Ordinal);
        Assert.Equal(ProcessHeaders(output), StandInCalls());
    }

    private static int ProcessHeaders(string output) => output.Split('\n').Count(l => l.StartsWith("=== process ", StringComparison.Ordinal));

    private int StandInCalls() => File.ReadAllLines(Path.Combine(_scratch, "calls.txt")).Length;

    /// <summary>
    ///     #1218: the shard's root is the dotnet test CLI, which never runs a test; sampled first, its slow reports could spend
    ///     the shared budget before the test host got its turn. The root is sampled last. The tree is a cmd root with a ping
    ///     child, and the stand-in answers at once for both.
    /// </summary>
    [Fact]
    public void TheShardsRoot_IsSampledLast()
    {
        var tool = Path.Combine(_scratch, "stand-in-stack.cmd");
        File.WriteAllText(tool, "@echo   DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs()\r\n");
        var output = HeadlessShardsModule.Run(_scratch, $$"""
            $root = Start-Process -FilePath 'cmd.exe' -ArgumentList '/c ping -n 120 127.0.0.1 >nul' -WindowStyle Hidden -PassThru
            try {
                $until = (Get-Date).AddSeconds(60)
                do {
                    $kids = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId | Where-Object { $_.ParentProcessId -eq $root.Id })
                    if ($kids.Count -ge 1) { break }
                    Start-Sleep -Milliseconds 200
                } while ((Get-Date) -lt $until)
                $run = [pscustomobject]@{ Process = $root; StdOut = (Join-Path '{{_scratch}}' 'stdout.log') }
                $null = Save-ShardHangStacks $run '{{tool}}' -ToolSeconds 30
                $headers = @(Get-Content -LiteralPath (Join-Path '{{_scratch}}' 'stacks.txt') | Where-Object { $_ -like '=== process *' })
                "processes=$($headers.Count -ge 2)"
                "rootLast=$($headers[-1] -like "=== process $($root.Id) *")"
            }
            finally { Stop-ProcessTree $root.Id }
            """);

        Assert.Contains("processes=True", output, StringComparison.Ordinal);
        Assert.Contains("rootLast=True", output, StringComparison.Ordinal);
    }

    /// <summary>
    ///     A tool that never prints anything ends at the shared budget, stacks.txt says so, and the list of tests is empty, not one
    ///     blank name. The budget runs on the call clock below, so it is spent after exactly four empty calls however slowly a
    ///     loaded box starts them. On the real clock (#1170) the last call could be cut off and reported as "no report in time".
    /// </summary>
    [Fact]
    public void AStackToolThatNeverPrints_IsGivenUp_AndStacksTxtSaysSo()
    {
        var output = RunStandInTool("@exit /b 0");

        Assert.Contains("tests=0:", output, StringComparison.Ordinal);
        Assert.Contains("dotnet-stack printed nothing in 4 call(s).", output, StringComparison.Ordinal);
        Assert.DoesNotContain("gave no report in time", output, StringComparison.Ordinal);
    }

    /// <summary>
    ///     #1218: on a loaded train the test host printed nothing call after call while its fixed half of the budget ran out,
    ///     and the CLI root then spent the other half. The first process sampled may use the whole shared budget (four calls
    ///     on the call clock), so a test host that answers on its fourth call still names the test.
    /// </summary>
    [Fact]
    public void AnEmptyReport_IsAskedForAgain_ForTheWholeSharedBudget()
    {
        var output = RunStandInTool("""
            @if not exist "%~dp0a-%3.txt" (echo a> "%~dp0a-%3.txt" & exit /b 0)
            @if not exist "%~dp0b-%3.txt" (echo b> "%~dp0b-%3.txt" & exit /b 0)
            @if not exist "%~dp0c-%3.txt" (echo c> "%~dp0c-%3.txt" & exit /b 0)
            @echo   DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs()
            """);

        Assert.Contains($"tests=1:{ProbeClass}.Hangs", output, StringComparison.Ordinal);
        Assert.Equal(4, StandInCalls());
    }

    /// <summary>
    ///     #1218, the root cause: dotnet-stack samples for 10 ms by default, and on a loaded box that window catches no thread.
    ///     The stand-in prints the test's frame only when asked for a four-second window (its third call), as a real test host
    ///     under load answers only a long enough one.
    /// </summary>
    [Fact]
    public void TheSamplingWindow_GrowsWithEachCall_UntilTheTestShowsUp()
    {
        var output = RunStandInTool("""
            @if not "%4 %5"=="--duration 00:00:04" exit /b 0
            @echo   DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs()
            """);

        Assert.Contains($"tests=1:{ProbeClass}.Hangs", output, StringComparison.Ordinal);
    }

    /// <summary>
    ///     A call that gives no report in time is killed, waited for, and asked again while the budget lasts: the stand-in hangs
    ///     on its first call for each process and answers on the next. The bound per call is 5 s (real time, so the hung call
    ///     costs 5 s) and the call clock moves 1 s per call, so the budget of 10 s leaves room for the second call.
    /// </summary>
    [Fact]
    public void AStackCallThatGivesNoReport_IsKilled_AndAskedAgain()
    {
        var output = RunStandInTool("""
            @if not exist "%~dp0called-%3.txt" (echo called> "%~dp0called-%3.txt" & ping -n 120 127.0.0.1 >nul & exit /b 0)
            @echo   DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs()
            """, toolSeconds: 5, secondsPerCall: 1);

        Assert.Contains($"tests=1:{ProbeClass}.Hangs", output, StringComparison.Ordinal);
        Assert.Contains("dotnet-stack gave no report in time (call 1).", output, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Saves the stacks of one idle process with a stand-in for dotnet-stack; returns the named tests and stacks.txt. Every call
    ///     of the stand-in adds a line to calls.txt, and the clock handed to Save-ShardHangStacks moves
    ///     <paramref name="secondsPerCall" /> per line from a fixed start: by default the shared 120 s budget is spent by the
    ///     fourth call and every real wait is at least 30 s (a deadlock detector, not a budget). What the cases see never
    ///     depends on how much wall-clock time passes (#1170).
    /// </summary>
    private string RunStandInTool(string tool, int toolSeconds = 60, int secondsPerCall = 30)
    {
        var path = Path.Combine(_scratch, "stand-in-stack.cmd");
        var calls = Path.Combine(_scratch, "calls.txt");
        File.WriteAllText(path, ("@echo call>>\"%~dp0calls.txt\"\n" + tool).ReplaceLineEndings("\r\n") + "\r\n");
        return HeadlessShardsModule.Run(_scratch, $$"""
            $root = Start-Process -FilePath 'ping.exe' -ArgumentList '-n 600 127.0.0.1' -WindowStyle Hidden -PassThru
            try {
                $run = [pscustomobject]@{ Process = $root; StdOut = (Join-Path '{{_scratch}}' 'stdout.log') }
                $clock = { [datetime]::new(2000, 1, 1).AddSeconds({{secondsPerCall}} * @(if (Test-Path -LiteralPath '{{calls}}') { Get-Content -LiteralPath '{{calls}}' }).Count) }
                $hang = Save-ShardHangStacks $run '{{path}}' -ToolSeconds {{toolSeconds}} -Clock $clock
                "tests=$(@($hang.Tests).Count):$(@($hang.Tests) -join '|')"
                Get-Content -LiteralPath $hang.Path
            }
            finally { Stop-ProcessTree $root.Id }
            """);
    }

    [Fact]
    public void StackFrames_NameTheTestMethods_SyncAndAsync()
    {
        var output = HeadlessShardsModule.Run(_scratch, """
            $text = @(
                '  System.Private.CoreLib!System.Threading.Thread.Sleep(int32)',
                '  DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Block()',
                '  DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs()',
                '  DotCharter.Tests!DotCharter.Tests.Audio.Tonelab.TonelabSessionTests+<AStalledPipeCall>d__12.MoveNext()',
                '  DotCharter.Tests!DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs()'
            ) -join "`n"
            (Get-ShardStackTestFrames $text) -join '|'
            """);

        Assert.Equal(
            "DotCharter.Tests.Infrastructure.ShardHangProbeTests.Block|DotCharter.Tests.Infrastructure.ShardHangProbeTests.Hangs"
            + "|DotCharter.Tests.Audio.Tonelab.TonelabSessionTests.AStalledPipeCall",
            output);
    }

    /// <summary>
    ///     The same diagnostics on a real shard: a nested <c>dotnet test</c> of <c>ShardHangProbeTests</c> that
    ///     hangs on purpose. Each case waits out a real timeout (up to ~5 minutes), so the class runs in the release lane.
    /// </summary>
    public sealed class RealShard : IDisposable
    {
        private readonly string _scratch = Path.Combine(Path.GetTempPath(), "dotcharter-shardhang-" + Guid.NewGuid().ToString("N"));

        public RealShard() => Directory.CreateDirectory(_scratch);

        public void Dispose() => BestEffortDelete.Directory(_scratch);

        /// <summary>
        ///     The deadlock detector's path, on a real hung testhost: stacks saved, the hanging test named, the shard killed.
        ///     The detector counts from the shard's start, so a fixed time could fire before a slow test host reached the
        ///     hanging case (#1148). The case writes a marker file when it starts to block; the test waits for it (up to
        ///     ten minutes) and sets the detector to fire a few seconds later. The note must name the test method; which
        ///     helper frames sit above it (the JIT may inline <c>Block</c>) is not the signal.
        /// </summary>
        [Fact]
        public void AShardPastTheDeadlockDetector_SavesItsStacks_AndNamesTheHangingTest()
        {
            var tool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools", "dotnet-stack.exe");
            Assert.SkipUnless(File.Exists(tool), "dotnet-stack is not installed; the shard falls back to the MTP hang dump.");
            var log = RunProbeShard("hang", hangDump: "", stackTool: tool, detectorAfterCaseStarts: TimeSpan.FromSeconds(8));

            Assert.True(log.Contains("timedout=True", StringComparison.Ordinal), "The shard was not killed by the detector. Full log:\n" + log);
            var note = log.Split('\n').FirstOrDefault(l => l.Contains("hung. Test methods on its stacks: ", StringComparison.Ordinal));
            Assert.True(note is not null, "The shard printed no hang note. Full log:\n" + log);
            Assert.True(note.Contains(ProbeClass + ".Hangs", StringComparison.Ordinal), $"The hang note does not name the hanging test.{Environment.NewLine}Note: {note}{Environment.NewLine}Full log:{Environment.NewLine}{log}");
            Assert.True(log.Contains("stacks=True", StringComparison.Ordinal), "No stacks.txt was saved. Full log:\n" + log);
        }

        /// <summary>
        ///     The MTP hang dump names the running case itself, before the deadlock detector. Its timer starts when the test
        ///     host connects, and a loaded merge train once spent the whole 60 s starting up, so the dump fired before the
        ///     case began and listed no test (#1218). The heartbeat case (<see cref="ShardHangProbeHeartbeatTests" />) passes
        ///     the moment the probe case starts, which restarts the timer then. Writing the heap dump took ~3 minutes on that
        ///     train, so the detector is not a clock from the shard's start either: it fires only after the probe case
        ///     would have ended by itself, so it can never be what ends a shard whose hang dump works. Nothing restarts the
        ///     timer during start-up itself, so a start-up longer than the timeout still fires the dump before any case:
        ///     <see cref="SkipIfTheDumpBeatTheCase" /> skips that run with its reason instead of failing it.
        /// </summary>
        [Fact]
        public void AHangingCase_IsNamedByTheHangDump_BeforeTheDeadlockDetector()
        {
            var log = RunProbeShard("hang", hangDump: "60s", stackTool: "", detectorAfterCaseStarts: AfterTheProbeEnds);
            SkipIfTheDumpBeatTheCase(log, TimeSpan.FromSeconds(60));

            Assert.True(log.Contains("timedout=False", StringComparison.Ordinal), "The detector fired. Full log:\n" + log);
            Assert.True(log.Contains("hang dump fired. Tests still running: [00:", StringComparison.Ordinal), "No hang dump note. Full log:\n" + log);
            Assert.True(log.Contains("] " + ProbeClass + ".Hangs.", StringComparison.Ordinal), "The hang dump does not name the case. Full log:\n" + log);
            Assert.True(log.Contains("dump=True", StringComparison.Ordinal), "No dump file. Full log:\n" + log);
        }

        /// <summary>
        ///     The hang dump timer restarts with each case: six 15 s cases (90 s together) under a 75 s timeout all pass,
        ///     while the shard as a whole overruns the timeout, so a per-shard timer would fire. The heartbeat passes when
        ///     the first case starts, so the test host's start-up is not in the first interval however long it took, and
        ///     each case keeps 60 s of slack for the timer restarting a few seconds late. The filter names the probe class:
        ///     a bare <c>*Slow*</c> also ran every other <c>*Slow*</c> method in the assembly.
        /// </summary>
        [Fact]
        public void TheHangDumpTimeout_IsPerCase_NotPerShard()
        {
            var log = RunProbeShard("slow", hangDump: "75s", stackTool: "", value: "*ShardHangProbeTests.Slow*", detectorAfterCaseStarts: AfterTheProbeEnds);
            SkipIfTheDumpBeatTheCase(log, TimeSpan.FromSeconds(75));

            Assert.True(log.Contains("timedout=False", StringComparison.Ordinal), "The detector fired. Full log:\n" + log);
            Assert.True(log.Contains("exit=0", StringComparison.Ordinal), "The shard did not exit 0. Full log:\n" + log);
            Assert.True(log.Contains("dump=False", StringComparison.Ordinal), "A hang dump fired. Full log:\n" + log);
            Assert.True(log.Contains("cases=7", StringComparison.Ordinal), "Not the six cases and the heartbeat ran. Full log:\n" + log);
        }

        /// <summary>
        ///     Skips a run whose hang dump fired before a probe case had started: the test host's start-up took longer than
        ///     the hang dump timeout, and no timer restart can cover start-up, so that run cannot tell whether the dump names
        ///     a running case. Measured from the files, not a clock: with the heartbeat, a dump taken while a case runs
        ///     comes a full timeout after the case's marker, while one taken during start-up comes before it or within the
        ///     few seconds createdump needs to start. Half the timeout tells the two apart.
        /// </summary>
        private static void SkipIfTheDumpBeatTheCase(string log, TimeSpan hangDump)
        {
            const string key = "dumpAfterCaseStart=";
            var line = log.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(key, StringComparison.Ordinal));
            if (line is null or key + "none") return;
            var seconds = line == key + "nocase" ? double.NegativeInfinity : double.Parse(line[key.Length..], CultureInfo.InvariantCulture);
            Assert.SkipWhen(seconds < hangDump.TotalSeconds / 2,
                $"The hang dump fired {line[key.Length..]} s after the probe case started (nocase: before it started): the test host's start-up took longer than the {hangDump.TotalSeconds} s timeout, so this run cannot tell whether the dump names a running case (#1218).");
        }

        /// <summary>The probe case blocks for <see cref="ShardHangProbeTests.HangFor" />; 30 s past that it has ended by itself.</summary>
        private static readonly TimeSpan AfterTheProbeEnds = ShardHangProbeTests.HangFor + TimeSpan.FromSeconds(30);

        private string RunProbeShard(string mode, string hangDump, string stackTool, TimeSpan detectorAfterCaseStarts, string value = "*ShardHangProbeTests.Hangs")
        {
            var bin = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            var configuration = bin.Name.StartsWith("net", StringComparison.Ordinal) ? bin.Parent!.Name : bin.Parent!.Parent!.Name;
            var project = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests", "DotCharter.Tests.csproj");
            var results = Path.Combine(_scratch, "results");
            var marker = Path.Combine(_scratch, "case-started.txt");
            // The detector's time is not a clock from the shard's start: wait until a probe case has started (the marker),
            // then let the detector fire that much later, however slow the host was to get there.
            var after = detectorAfterCaseStarts.TotalSeconds.ToString(CultureInfo.InvariantCulture);
            return HeadlessShardsModule.Run(_scratch, $$"""
                $env:{{ShardHangProbeTests.Variable}} = '{{mode}}'
                $marker = '{{marker}}'
                $env:{{ShardHangProbeTests.MarkerVariable}} = $marker
                $plan = @([pscustomobject]@{ Index = 1; Classes = [string[]]@('{{ProbeClass}}', '{{HeartbeatClass}}'); Weight = 1.0
                    CommandArgs = [string[]]@('--filter-method', '{{value}}', '--filter-method', '*ShardHangProbeHeartbeatTests.Beat') })
                $runs = @(Start-TestShards -Plan $plan -DotnetTestArgs @('test', '--project', '{{project}}', '--no-build', '-c', '{{configuration}}') `
                    -ResultsDir '{{results}}' -Label 'probe' -WorkingDirectory '{{TestPaths.RepoRoot()}}' -HangDumpTimeout '{{hangDump}}')
                $until = (Get-Date).AddMinutes(10)
                while (-not (Test-Path -LiteralPath $marker) -and -not $runs[0].Process.HasExited -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 250 }
                $detector = ((Get-Date) - $runs[0].Started) + [TimeSpan]::FromSeconds({{after}})
                $r = @(Wait-TestShards -Runs $runs -ShardTimeout $detector -SampleSeconds 1 -StackTool '{{stackTool}}')[0]
                $dir = Split-Path -Parent $r.LogPath
                "timedout=$($r.TimedOut)"
                "exit=$($r.ExitCode)"
                "stacks=$(Test-Path -LiteralPath (Join-Path $dir 'stacks.txt'))"
                "dump=$(@(Get-ChildItem -LiteralPath $dir -Recurse -Filter '*.dmp').Count -gt 0)"
                "cases=$(if ($r.TrxPath) { @(([xml](Get-Content -LiteralPath $r.TrxPath -Raw)).TestRun.Results.UnitTestResult).Count })"
                "marker=$(Test-Path -LiteralPath $marker)"
                $dmp = @(Get-ChildItem -LiteralPath $dir -Recurse -Filter '*.dmp' | Sort-Object CreationTimeUtc) | Select-Object -First 1
                $gap = if (-not $dmp) { 'none' } elseif (-not (Test-Path -LiteralPath $marker)) { 'nocase' } else {
                    [Math]::Round(($dmp.CreationTimeUtc - (Get-Item -LiteralPath $marker).CreationTimeUtc).TotalSeconds, 1).ToString([Globalization.CultureInfo]::InvariantCulture) }
                "dumpAfterCaseStart=$gap"
                Get-Content -LiteralPath $r.LogPath
                # The scratch folder is deleted with the test, so a failure message must carry the saved stacks itself.
                $stacks = Join-Path $dir 'stacks.txt'
                if (Test-Path -LiteralPath $stacks) {
                    $lines = @(Get-Content -LiteralPath $stacks)
                    "--- stacks.txt ($($lines.Count) lines, the first 300 shown) ---"
                    $lines | Select-Object -First 300
                }
                """);
        }
    }
}
