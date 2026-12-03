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

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "dotcharter-shardhang-" + Guid.NewGuid().ToString("N"));

    public ShardHangDiagnosticsTests() => Directory.CreateDirectory(_scratch);

    public void Dispose() => BestEffortDelete.Directory(_scratch);

    [Fact]
    public void EveryShardFolder_NamesItsClassesAndCommand_AndOnlyAHangDumpProjectGetsTheFlags()
    {
        var output = HeadlessShardsModule.Run(_scratch, $$"""
            $with = Join-Path '{{_scratch}}' 'with.csproj'
            Set-Content -LiteralPath $with -Value '<PackageReference Include="Microsoft.Testing.Extensions.HangDump" />'
            $without = Join-Path '{{_scratch}}' 'without.csproj'
            Set-Content -LiteralPath $without -Value '<PackageReference Include="xunit.v3" />'
            $plan = @([pscustomobject]@{ Index = 1; Classes = [string[]]@('A.One', 'A.Two'); Weight = 1.0 })
            foreach ($p in @($with, $without)) {
                $label = [IO.Path]::GetFileNameWithoutExtension($p)
                $runs = @(Start-TestShards -Plan $plan -DotnetTestArgs @('--project', $p, '--no-such-dotnet-option') -ResultsDir '{{_scratch}}' -Label $label)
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
            """, toolSeconds: 60);

        Assert.Contains($"tests=1:{ProbeClass}.Hangs", output, StringComparison.Ordinal);
    }

    /// <summary>A tool that never prints anything ends at its bound, stacks.txt says so, and the list of tests is empty, not one blank name.</summary>
    [Fact]
    public void AStackToolThatNeverPrints_IsGivenUp_AndStacksTxtSaysSo()
    {
        var output = RunStandInTool("@exit /b 0", toolSeconds: 2);

        Assert.Contains("tests=0:", output, StringComparison.Ordinal);
        Assert.Contains("dotnet-stack printed nothing in ", output, StringComparison.Ordinal);
    }

    /// <summary>Saves the stacks of one idle process with a stand-in for dotnet-stack; returns the named tests and stacks.txt.</summary>
    private string RunStandInTool(string tool, int toolSeconds)
    {
        var path = Path.Combine(_scratch, "stand-in-stack.cmd");
        File.WriteAllText(path, tool.ReplaceLineEndings("\r\n") + "\r\n");
        return HeadlessShardsModule.Run(_scratch, $$"""
            $root = Start-Process -FilePath 'ping.exe' -ArgumentList '-n 600 127.0.0.1' -WindowStyle Hidden -PassThru
            try {
                $run = [pscustomobject]@{ Process = $root; StdOut = (Join-Path '{{_scratch}}' 'stdout.log') }
                $hang = Save-ShardHangStacks $run '{{path}}' -ToolSeconds {{toolSeconds}}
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
            var log = RunProbeShard("hang", hangDump: "", shardTimeoutSeconds: 0, stackTool: tool, detectorAfterCaseStarts: true);

            Assert.True(log.Contains("timedout=True", StringComparison.Ordinal), "The shard was not killed by the detector. Full log:\n" + log);
            var note = log.Split('\n').FirstOrDefault(l => l.Contains("hung. Test methods on its stacks: ", StringComparison.Ordinal));
            Assert.True(note is not null, "The shard printed no hang note. Full log:\n" + log);
            Assert.True(note.Contains(ProbeClass + ".Hangs", StringComparison.Ordinal), $"The hang note does not name the hanging test.{Environment.NewLine}Note: {note}{Environment.NewLine}Full log:{Environment.NewLine}{log}");
            Assert.True(log.Contains("stacks=True", StringComparison.Ordinal), "No stacks.txt was saved. Full log:\n" + log);
        }

        /// <summary>
        ///     The MTP hang dump names the running case itself, well before the deadlock detector. The timer starts with the
        ///     test host, so the 60 s keeps the case running when it fires even if a loaded box takes 3x its usual start-up.
        /// </summary>
        [Fact]
        public void AHangingCase_IsNamedByTheHangDump_BeforeTheDeadlockDetector()
        {
            var log = RunProbeShard("hang", hangDump: "60s", shardTimeoutSeconds: 300, stackTool: "");

            Assert.True(log.Contains("timedout=False", StringComparison.Ordinal), "The detector fired. Full log:\n" + log);
            Assert.True(log.Contains("hang dump fired. Tests still running: [00:", StringComparison.Ordinal), "No hang dump note. Full log:\n" + log);
            Assert.True(log.Contains("] " + ProbeClass + ".Hangs.", StringComparison.Ordinal), "The hang dump does not name the case. Full log:\n" + log);
            Assert.True(log.Contains("dump=True", StringComparison.Ordinal), "No dump file. Full log:\n" + log);
        }

        /// <summary>
        ///     The hang dump timer restarts with each case: six 15 s cases (90 s together) under a 75 s timeout all pass,
        ///     while the shard as a whole overruns the timeout, so a per-shard timer would fire. Each case keeps 60 s of
        ///     slack: the first interval also holds the test host's start-up and the timer restarts a few seconds late,
        ///     and both stretched 3-4x on a loaded merge train. The filter names the probe class: a bare <c>*Slow*</c>
        ///     also ran every other <c>*Slow*</c> method in the assembly.
        /// </summary>
        [Fact]
        public void TheHangDumpTimeout_IsPerCase_NotPerShard()
        {
            var log = RunProbeShard("slow", hangDump: "75s", shardTimeoutSeconds: 300, stackTool: "", filter: "--filter-method", value: "*ShardHangProbeTests.Slow*");

            Assert.True(log.Contains("timedout=False", StringComparison.Ordinal), "The detector fired. Full log:\n" + log);
            Assert.True(log.Contains("exit=0", StringComparison.Ordinal), "The shard did not exit 0. Full log:\n" + log);
            Assert.True(log.Contains("dump=False", StringComparison.Ordinal), "A hang dump fired. Full log:\n" + log);
            Assert.True(log.Contains("cases=6", StringComparison.Ordinal), "Not six cases ran. Full log:\n" + log);
        }

        private string RunProbeShard(string mode, string hangDump, int shardTimeoutSeconds, string stackTool, string filter = "--filter-method", string value = "*ShardHangProbeTests.Hangs", bool detectorAfterCaseStarts = false)
        {
            var bin = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            var configuration = bin.Name.StartsWith("net", StringComparison.Ordinal) ? bin.Parent!.Name : bin.Parent!.Parent!.Name;
            var project = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests", "DotCharter.Tests.csproj");
            var results = Path.Combine(_scratch, "results");
            var marker = Path.Combine(_scratch, "case-started.txt");
            // With the marker, the detector's time is not a clock from the shard's start: wait until the hanging case has
            // started, then let the detector fire 8 s later (one 1 s sample plus margin), however slow the host was.
            var timeout = detectorAfterCaseStarts
                ? """
                    $until = (Get-Date).AddMinutes(10)
                    while (-not (Test-Path -LiteralPath $marker) -and -not $runs[0].Process.HasExited -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 250 }
                    $detector = ((Get-Date) - $runs[0].Started) + [TimeSpan]::FromSeconds(8)
                    """
                : $"$detector = [TimeSpan]::FromSeconds({shardTimeoutSeconds})";
            return HeadlessShardsModule.Run(_scratch, $$"""
                $env:{{ShardHangProbeTests.Variable}} = '{{mode}}'
                $marker = '{{marker}}'
                $env:{{ShardHangProbeTests.MarkerVariable}} = $marker
                $plan = @([pscustomobject]@{ Index = 1; Classes = [string[]]@('{{ProbeClass}}'); Weight = 1.0; CommandArgs = [string[]]@('{{filter}}', '{{value}}') })
                $runs = @(Start-TestShards -Plan $plan -DotnetTestArgs @('test', '--project', '{{project}}', '--no-build', '-c', '{{configuration}}') `
                    -ResultsDir '{{results}}' -Label 'probe' -WorkingDirectory '{{TestPaths.RepoRoot()}}' -HangDumpTimeout '{{hangDump}}')
                {{timeout}}
                $r = @(Wait-TestShards -Runs $runs -ShardTimeout $detector -SampleSeconds 1 -StackTool '{{stackTool}}')[0]
                $dir = Split-Path -Parent $r.LogPath
                "timedout=$($r.TimedOut)"
                "exit=$($r.ExitCode)"
                "stacks=$(Test-Path -LiteralPath (Join-Path $dir 'stacks.txt'))"
                "dump=$(@(Get-ChildItem -LiteralPath $dir -Recurse -Filter '*.dmp').Count -gt 0)"
                "cases=$(if ($r.TrxPath) { @(([xml](Get-Content -LiteralPath $r.TrxPath -Raw)).TestRun.Results.UnitTestResult).Count })"
                "marker=$(Test-Path -LiteralPath $marker)"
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
