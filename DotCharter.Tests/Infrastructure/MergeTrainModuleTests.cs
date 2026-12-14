using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     <c>tools/agent/MergeTrain.psm1</c> — the decisions
///     <c>tools/agent/Merge-Train.ps1</c> makes from data alone (#668): whether a
///     train's change is docs only, and so takes the fast path (the build plus
///     the docs lints) instead of the full gate; which lanes a green record of the
///     tested tree covers (#614); which test hosts are the train's own to kill;
///     and the lock and the merges, which must hold under a race (#610).
///     Executed against the module itself under Windows PowerShell 5.1.
/// </summary>
public sealed class MergeTrainModuleTests : IDisposable
{
    private readonly string _scratch = Path.Combine(
        Path.GetTempPath(), "dotcharter-merge-train-" + Guid.NewGuid().ToString("N"));

    public MergeTrainModuleTests() => Directory.CreateDirectory(_scratch);

    public void Dispose() => BestEffortDelete.Directory(_scratch);

    [Theory]
    [InlineData("README.md|docs/agents/workflow.md|DotCharter.UI/AGENTS.md", true)]
    [InlineData("docs/images/before.png|docs/RSCP-FORMAT-GUARANTEES.md", true)]
    [InlineData("docs/agents/workflow.md|tools/agent/Merge-Train.ps1", false)]
    [InlineData("README.md|DotCharter.Core/Models/Note.cs", false)]
    [InlineData("DotCharter.Localization/Resources.resx", false)]
    [InlineData("docs/agents/workflow.md|DotCharter.Localization/Resources.de-DE.resx", false)]
    [InlineData("docs/agents/ui/dialogs.md|DotCharter.UI/Views/Dialogs/AboutDialog.axaml", false)]
    [InlineData("", false)]
    public void DocsOnly_IsEveryPathMarkdownOrUnderDocs(string paths, bool expected) =>
        Assert.Equal(expected.ToString(), Run($"Test-MergeTrainDocsOnly {PsArray(paths)}"));

    [Theory]
    [InlineData("docs/agents/ui/dialogs.md|DotCharter.UI/Views/Dialogs/AboutDialog.axaml", true)]
    [InlineData("DotCharter.Tone.UI/Rig/AmpFxRigView.axaml", true)]
    [InlineData("DotCharter.UI/Views/Shell/MainWindowPrewarm.cs", true)]
    [InlineData("README.md|DotCharter.Core/Models/Note.cs", false)]
    public void TouchesViews_IsAnyAxamlOrViewsFolder(string paths, bool expected) =>
        Assert.Equal(expected.ToString(), Run($"Test-MergeTrainTouchesViews {PsArray(paths)}"));

    /// <summary>(a) A test that ran in the recorded run and skips now makes the lane red, by name (#1855).</summary>
    [Fact]
    public void SkipRise_AKnownTestThatStartsSkipping_IsRedAndNamed()
    {
        var output = Run("""
            $base = @{ gate = @{ Ran = @('A.One', 'A.Two'); Skipped = @('G.Gpu') } }
            $now = @{ gate = @{ Ran = @('A.One'); Skipped = @('A.Two', 'G.Gpu') } }
            $r = @(Test-MergeTrainSkipRise $now $base)
            "$($r.Count)|$($r[0].Lane)|$($r[0].Risen -join ',')|$($r[0].New -join ',')"
            """);
        Assert.Equal("1|gate|A.Two|", output);
    }

    /// <summary>(b) A brand-new test that skips is a note, not red; a test skipping before and now is silent.</summary>
    [Fact]
    public void SkipRise_ANewTestThatSkips_IsOnlyANote()
    {
        var output = Run("""
            $base = @{ gate = @{ Ran = @('A.One'); Skipped = @('G.Gpu') } }
            $now = @{ gate = @{ Ran = @('A.One'); Skipped = @('G.Gpu', 'G.NewGpu') } }
            $r = @(Test-MergeTrainSkipRise $now $base)
            "$($r.Count)|$($r[0].Risen.Count)|$($r[0].New -join ',')"
            """);
        Assert.Equal("1|0|G.NewGpu", output);
    }

    /// <summary>(c) No baseline, a lane missing from it, or an old count-only file cannot rise.</summary>
    [Fact]
    public void SkipRise_MissingOrOldFormatBaseline_NeverRises()
    {
        var old = Path.Combine(_scratch, "old.json");
        File.WriteAllText(old, "{\"gate\": 57, \"headless\": 3}");
        var output = Run($$"""
            $now = @{ gate = @{ Ran = @(); Skipped = @('A.Two') } }
            $b1 = Read-MergeTrainSkipBaseline '{{old}}'
            $b2 = Read-MergeTrainSkipBaseline '{{Path.Combine(_scratch, "none.json")}}'
            "$($b1.Count)|$($b2.Count)|$(@(Test-MergeTrainSkipRise $now $b1).Count)|$(@(Test-MergeTrainSkipRise $now @{}).Count)|$(@(Test-MergeTrainSkipRise $now @{ release = @{ Ran = @('A.Two'); Skipped = @() } }).Count)"
            """);
        Assert.Equal("0|0|0|0|0", output);
    }

    /// <summary>The gate's outcome files feed the check, and the baseline survives a save and a read.</summary>
    [Fact]
    public void SkipNames_AreReadFromTheOutcomeFile_AndTheBaselineRoundTrips()
    {
        var outcomes = Path.Combine(_scratch, "gate.outcomes.txt");
        File.WriteAllText(outcomes, "R\tA.One\nS\tA.Two\nR\tA.Three\n");
        var baseline = Path.Combine(_scratch, "base.json");
        var output = Run($$"""
            $now = Get-MergeTrainSkipNames @('gate: 1 passed', '  outcomes: gate {{outcomes}}')
            Save-MergeTrainSkipBaseline '{{baseline}}' @{} $now
            $b = Read-MergeTrainSkipBaseline '{{baseline}}'
            $now2 = @{ gate = @{ Ran = @('A.One'); Skipped = @('A.Three') } }
            "$($now.gate.Ran -join ',')|$($now.gate.Skipped -join ',')|$($b.gate.Ran -join ',')|$(@(Test-MergeTrainSkipRise $now2 $b)[0].Risen -join ',')"
            """);
        Assert.Equal("A.One,A.Three|A.Two|A.One,A.Three|A.Three", output);
    }

    /// <summary>
    ///     Only test hosts, and only inside THIS worktree: <c>train</c> must not
    ///     claim <c>train-20261006-021523</c> (another checkout) by prefix, and a
    ///     <c>dotnet.exe</c> build node inside it is not a test host.
    /// </summary>
    [Fact]
    public void OwnProcesses_AreTestHostsInsideTheTrainWorktree_OnADirectoryBoundary()
    {
        const string wt = @"C:\repo\.claude\worktrees\train";
        var output = Run($$"""
            $p = @(
              [pscustomobject]@{ Name = 'DotCharter.Tests.exe'; ExecutablePath = '{{wt}}\DotCharter.Tests\bin\Debug\net10.0\DotCharter.Tests.exe'; CommandLine = '' },
              [pscustomobject]@{ Name = 'testhost.exe'; ExecutablePath = 'C:\Program Files\dotnet\testhost.exe'; CommandLine = 'testhost.exe --source C:/repo/.claude/worktrees/train/JuceSharp/x.dll' },
              [pscustomobject]@{ Name = 'DotCharter.Tests.exe'; ExecutablePath = '{{wt}}-20261006-021523\DotCharter.Tests\bin\DotCharter.Tests.exe'; CommandLine = '' },
              [pscustomobject]@{ Name = 'JuceSharp.Tests.exe'; ExecutablePath = 'C:\repo\JuceSharp\tests\JuceSharp.Tests.exe'; CommandLine = '' },
              [pscustomobject]@{ Name = 'dotnet.exe'; ExecutablePath = 'C:\Program Files\dotnet\dotnet.exe'; CommandLine = 'dotnet build {{wt}}\DotCharter.sln' }
            )
            (@(Select-MergeTrainOwnProcesses $p '{{wt}}') | ForEach-Object { $_.Name }) -join '|'
            """);

        Assert.Equal("DotCharter.Tests.exe|testhost.exe", output);
    }

    /// <summary>The fast path's filter names real classes: a renamed lint would otherwise drop out of it silently.</summary>
    [Fact]
    public void DocsOnlyClasses_StartWithDocReferenceLintTests_AndEachNamesARealTestClass()
    {
        var classes = Run("(Get-MergeTrainDocsOnlyClasses) -join '|'").Split('|');

        Assert.Equal("*DocReferenceLintTests", classes[0]);
        var testRoot = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests");
        foreach (var pattern in classes)
        {
            Assert.StartsWith("*", pattern);
            var name = pattern.TrimStart('*');
            Assert.True(
                RepoSnapshot.EnumerateFiles(testRoot, name + ".cs", SearchOption.AllDirectories).Any(),
                $"MergeTrain.psm1's docs fast path names {pattern}, but DotCharter.Tests has no {name}.cs.");
        }
    }

    /// <summary>#325: the train runs every lane in ONE Invoke-Gate.ps1 call and reads each
    /// lane's verdict back from its output — the concurrent `lanes:` line, or, after a
    /// sequential run that stops at the first red lane, the summary lines that were
    /// printed. Columns: gate ok, headless ok, release ok, headless ran, release ran.</summary>
    [Theory]
    [InlineData("lanes: gate exit 0, headless exit 0, release exit 0", 0, true, "True,True,True,True,True")]
    [InlineData("lanes: gate exit 2, release exit 0", 2, false, "False,True,True,False,True")]
    [InlineData("lanes: gate exit 0, headless exit 3, release exit 0", 3, true, "True,False,True,True,True")]
    [InlineData("lanes: gate exit 0, release exit 1", 1, false, "True,True,False,False,True")]
    [InlineData("gate: 9 passed, 0 failed|headless: 1 passed, 1 failed", 3, true, "True,False,True,True,False")]
    [InlineData("gate: 8 passed, 1 failed", 2, false, "False,True,True,False,False")]
    [InlineData("gate: 9 passed, 0 failed|release: 2 passed, 0 failed", 0, false, "True,True,True,False,True")]
    [InlineData("build FAILED", 1, false, "False,True,True,False,False")]
    public void LaneVerdicts_ComeFromTheLanesLine_OrFromTheSequentialRunsSummaries(string lines, int exit, bool headless, string expected) =>
        Assert.Equal(expected, Run(
            $"$v = Get-MergeTrainLaneVerdicts {PsArray(lines)} {exit} ${headless.ToString().ToLowerInvariant()}; " +
            "'{0},{1},{2},{3},{4}' -f $v.GateOk, $v.HeadlessOk, $v.ReleaseOk, $v.RanHeadless, $v.RanRelease"));

    /// <summary>#614: a lane the tested tree already has a green record for is not run again; it
    /// counts as green and covered. Everything reused = no lane run, all green.</summary>
    [Theory]
    [InlineData("release: 1 passed, 1 failed", 1, "gate", false, "True,True,False,False,True")]
    [InlineData("headless: 3 passed, 1 failed", 3, "gate,release", true, "True,False,True,True,True")]
    [InlineData("", 0, "gate,headless,release", true, "True,True,True,True,True")]
    [InlineData("build FAILED", 1, "gate", true, "True,False,True,True,False")]
    public void LaneVerdicts_CountReusedLanesAsGreen(string lines, int exit, string reused, bool headless, string expected) =>
        Assert.Equal(expected, Run(
            $"$v = Get-MergeTrainLaneVerdicts {PsArray(lines)} {exit} ${headless.ToString().ToLowerInvariant()} {PsArray(reused.Replace(',', '|'))}; " +
            "'{0},{1},{2},{3},{4}' -f $v.GateOk, $v.HeadlessOk, $v.ReleaseOk, $v.RanHeadless, $v.RanRelease"));

    /// <summary>#614: only lanes without a green record run; -ForceGates runs them all; a red
    /// train records exactly the lanes that ran green.</summary>
    [Fact]
    public void LanePlan_RunsOnlyLanesWithoutAGreenRecord_AndARedTrainKeepsItsGreenLanes()
    {
        var output = Run("""
            $r = [pscustomobject]@{ Tree = ('a' * 40); Source = 'train' }
            function Show([string]$Name, $Plan) { "$Name=run:$($Plan.Run -join ',');reused:$($Plan.Reused -join ',');args:$($Plan.Args -join ',')" }
            Show 'none' (Get-MergeTrainLanePlan -WantHeadless $true)
            Show 'gate+release' (Get-MergeTrainLanePlan -WantHeadless $true -GateRecord $r -ReleaseRecord $r)
            Show 'no-headless' (Get-MergeTrainLanePlan -WantHeadless $false -GateRecord $r -HeadlessRecord $r)
            Show 'force' (Get-MergeTrainLanePlan -WantHeadless $false -GateRecord $r -ReleaseRecord $r -Force $true)
            $red = Get-MergeTrainLaneVerdicts @('lanes: gate exit 0, headless exit 2, release exit 0') 2 $true
            "green=$((Get-MergeTrainGreenLanes $red) -join ',')"
            $redGate = Get-MergeTrainLaneVerdicts @('gate: 8 passed, 1 failed') 2 $true
            "green-red-gate=$((Get-MergeTrainGreenLanes $redGate) -join ',')"
            """).Split('\n').Select(l => l.TrimEnd('\r')).ToArray();

        Assert.Contains("none=run:gate,headless,release;reused:;args:-Gate,-Headless,-ReleaseLane", output);
        Assert.Contains("gate+release=run:headless;reused:gate,release;args:-Headless", output);
        Assert.Contains("no-headless=run:release;reused:gate;args:-ReleaseLane", output);
        Assert.Contains("force=run:gate,release;reused:;args:-Gate,-ReleaseLane", output);
        Assert.Contains("green=gate,release", output);
        // A sequential run that stopped at the red gate ran nothing else: nothing to keep.
        Assert.Contains("green-red-gate=", output);
    }

    /// <summary>#610: the lock is ONE exclusive open, so a second train cannot take it while
    /// the first holds it, and closing it deletes the file.</summary>
    [Fact]
    public void TrainLock_RefusesASecondHolder_AndIsGoneOnceReleased()
    {
        var lockPath = Path.Combine(_scratch, "dotcharter-merge-train.lock");
        var output = Run($$"""
            $first = Enter-MergeTrainLock '{{lockPath}}'
            $second = try { $null = Enter-MergeTrainLock '{{lockPath}}'; 'second-acquired' } catch { 'second-refused' }
            Exit-MergeTrainLock $first
            $after = Test-Path -LiteralPath '{{lockPath}}'
            $again = Enter-MergeTrainLock '{{lockPath}}'
            Exit-MergeTrainLock $again
            "$second|exists-after-release=$after"
            """);

        Assert.Equal("second-refused|exists-after-release=False", output);
    }

    /// <summary>The native bare-repository cases live in MergeTrainLandingTests; these
    /// injection cases also run where native receive-pack is unavailable.</summary>
    [Theory]
    [InlineData(1, "ok", 1, 1)]
    [InlineData(2, "ok", 1, 2)]
    [InlineData(1, "boundary", 1, 0)]
    [InlineData(2, "boundary", 1, 0)]
    [InlineData(2, "head", 0, 0)]
    [InlineData(2, "base", 0, 0)]
    [InlineData(2, "unconfirmed", 1, 0)]
    [InlineData(1, "email", 0, 0)]
    [InlineData(1, "push-error", 1, 0)]
    public void Landing_UsesOneExactTipPush_AndCommentsOnlyAfterAllConfirmations(int count, string scenario, int pushes, int comments)
    {
        var output = Run($$$"""
            $global:TrainCalls = @(); $global:TrainPushed = $false
            $global:TrainBase = '{{{(scenario == "base" ? new string('c', 40) : new string('b', 40))}}}'
            $git = {
                param([string[]]$a)
                $global:TrainCalls += 'git ' + ($a -join ' ')
                if ($a[0] -eq 'config') {
                    $v = if ($a[-1] -eq 'user.name') { 'Bot' } else { '{{{(scenario == "email" ? "unsafe@example.invalid" : "bot@users.noreply.github.com")}}}' }
                    return @{ Code = 0; Out = $v }
                }
                if ($a[0] -eq 'ls-remote') { return @{ Code = 0; Out = "$global:TrainBase refs/heads/main" } }
                if ($a[0] -eq 'push') {
                    if ('{{{scenario}}}' -eq 'boundary') { $global:TrainBase = 'c' * 40; return @{ Code = 1; Out = 'non-fast-forward' } }
                    $global:TrainPushed = $true; $global:TrainBase = 'a' * 40
                    if ('{{{scenario}}}' -eq 'push-error') { return @{ Code = 1; Out = 'reply lost' } }
                    return @{ Code = 0; Out = '' }
                }
                throw "unexpected git: $a"
            }
            $gh = {
                param([string[]]$a)
                $global:TrainCalls += 'gh ' + ($a -join ' ')
                if ($a[0] -eq 'api') { return @{ Code = 0; Out = $global:TrainBase } }
                if ($a[1] -eq 'merge') { $global:TrainPushed = $true; return @{ Code = 0; Out = '' } }
                if ($a[1] -eq 'comment') { return @{ Code = 0; Out = '' } }
                $state = if ($global:TrainPushed -and -not ('{{{scenario}}}' -eq 'unconfirmed' -and $a[2] -eq '2')) { 'MERGED' } else { 'OPEN' }
                $head = if ('{{{scenario}}}' -eq 'head') { 'moved' } else { "head$($a[2])" }
                @{ Code = 0; Out = (@{ state = $state; headRefOid = $head; mergeCommit = @{ oid = ('a' * 40) } } | ConvertTo-Json -Compress) }
            }
            $prs = @(1..{{{count}}} | ForEach-Object { [pscustomobject]@{ Number = $_; Head = "head$_" } })
            $global:ConfirmTime = [DateTime]::new(2020, 1, 1)
            $timing = @{}
            if ((Get-Command Invoke-MergeTrainMerges).Parameters.ContainsKey('ConfirmationClock')) {
                $timing = @{ ConfirmationClock = { $global:ConfirmTime }; ConfirmationDelay = { param([double]$Seconds) $global:ConfirmTime = $global:ConfirmTime.AddSeconds($Seconds) } }
            }
            $outcome = try { $null = Invoke-MergeTrainMerges -Prs $prs -Repo o/r -ExpectedBase ('b' * 40) -Tip ('a' * 40) -Git $git -Gh $gh -Comment tested @timing 6>$null; 'landed' } catch { $_.Exception.Message }
            "OUTCOME=$outcome"
            "PUSHES=$(@($global:TrainCalls | Where-Object { $_ -like 'git push *' }).Count)"
            "COMMENTS=$(@($global:TrainCalls | Where-Object { $_ -like 'gh pr comment *' }).Count)"
            $global:TrainCalls -join "`n"
            """);

        Assert.Contains($"PUSHES={pushes}", output, StringComparison.Ordinal);
        Assert.Contains($"COMMENTS={comments}", output, StringComparison.Ordinal);
        Assert.DoesNotContain("gh pr merge", output, StringComparison.Ordinal);
        Assert.DoesNotContain("--force", output, StringComparison.Ordinal);
        if (pushes > 0)
            Assert.Contains($"git push --porcelain origin {new string('a', 40)}:refs/heads/main", output, StringComparison.Ordinal);
        Assert.Contains(scenario switch
        {
            "ok" => "OUTCOME=landed",
            "boundary" or "base" => "base moved",
            "head" => "head moved",
            "email" => "noreply",
            _ => "confirm"
        }, output, StringComparison.Ordinal);
    }

    [Fact]
    public void Commit_UsesConfiguredIdentityAndGithubMessage_ThenRestoresEnvironment()
    {
        var output = Run("""
            $env:GIT_AUTHOR_EMAIL = 'unsafe@example.invalid'; $env:GIT_COMMITTER_NAME = 'Wrong'
            $git = {
                param([string[]]$a)
                if ($a[0] -eq 'config') { return @{ Code = 0; Out = $(if ($a[-1] -eq 'user.name') { 'Bot' } else { 'bot@users.noreply.github.com' }) } }
                if ($a[0] -eq '-c') {
                    $global:CommitMessage = $a[6]
                    $global:CommitIdentity = "$env:GIT_AUTHOR_NAME|$env:GIT_AUTHOR_EMAIL|$env:GIT_COMMITTER_NAME|$env:GIT_COMMITTER_EMAIL"
                }
                @{ Code = 0; Out = ('a' * 40) }
            }
            $p = [pscustomobject]@{ Number = 42; Head = 'head'; Owner = 'owner'; Branch = 'topic'; Title = 'The title' }
            $null = New-MergeTrainCommit $p $git
            $global:CommitMessage
            $global:CommitIdentity
            "restored=$env:GIT_AUTHOR_EMAIL|$env:GIT_COMMITTER_NAME"
            """);

        Assert.Contains("Merge pull request #42 from owner/topic\n\nThe title", output.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Bot|bot@users.noreply.github.com|Bot|bot@users.noreply.github.com", output, StringComparison.Ordinal);
        Assert.Contains("restored=unsafe@example.invalid|Wrong", output, StringComparison.Ordinal);
    }

    [Fact]
    public void LaneVerdicts_AMissingRequestedSummary_IsIncompleteEvenWhenTheProcessExitsZero() =>
        Assert.Equal("False", Run("(Get-MergeTrainLaneVerdicts @('lanes: gate exit 0') 0 $true).Complete"));

    /// <summary>Configuration and lane-list contents are inputs to every cached lane, including partial green runs.</summary>
    [Fact]
    public void LanePlan_RefusesRecordsFromAnotherConfigurationOrLaneList()
    {
        var output = Run("""
            $r = [pscustomobject]@{ Tree = ('a' * 40); Configuration = 'Release'; InputKey = 'list-v1' }
            $debug = [pscustomobject]@{ Tree = ('a' * 40); Configuration = 'Debug'; InputKey = 'list-v1' }
            $oldList = [pscustomobject]@{ Tree = ('a' * 40); Configuration = 'Release'; InputKey = 'list-v0' }
            $legacy = [pscustomobject]@{ Tree = ('a' * 40) }
            foreach ($record in @($r, $debug, $oldList, $legacy)) {
                $p = Get-MergeTrainLanePlan -WantHeadless $true -GateRecord $record -HeadlessRecord $record -ReleaseRecord $record -Configuration Release -InputKey list-v1
                "run=$($p.Run -join ',');reused=$($p.Reused -join ',')"
            }
            """);

        Assert.Equal("run=;reused=gate,headless,release\n" +
                     string.Join('\n', Enumerable.Repeat("run=gate,headless,release;reused=", 3)),
            output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void LaneRecords_RoundTripConfigurationAndLaneInputs_AndChangingEitherRunsTheLane()
    {
        var cache = Path.Combine(_scratch, "cache");
        var laneFile = Path.Combine(_scratch, "release-lane.json");
        File.WriteAllText(laneFile, "list-v1");
        var output = Run($$"""
            Import-Module '{{Path.Combine(TestPaths.RepoRoot(), "tools", "release", "ReleaseCache.psm1")}}' -Force
            $env:DOTCHARTER_RELEASE_CACHE = '{{cache}}'
            $key = Get-PinKey -Root '{{_scratch}}' -RelativePaths 'release-lane.json'
            [void](Save-GateRecord -Tree ('a' * 40) -Gate -ReleaseLane -Source train -Configuration Release -InputKey $key)
            $r = Find-GateRecord -Trees @(('a' * 40)) -Kind gate
            $p = Get-MergeTrainLanePlan -GateRecord $r -Configuration Release -InputKey $key
            "same=$($p.Reused -join ',')"
            $p = Get-MergeTrainLanePlan -GateRecord $r -Configuration Debug -InputKey $key
            "debug=$($p.Reused -join ',')"
            [IO.File]::WriteAllText('{{laneFile}}', 'list-v2')
            $p = Get-MergeTrainLanePlan -GateRecord $r -Configuration Release -InputKey (Get-PinKey -Root '{{_scratch}}' -RelativePaths 'release-lane.json')
            "changed-list=$($p.Reused -join ',')"
            $other = Find-GateRecord -Trees @(('b' * 40)) -Kind gate
            "other-tree=$([bool]$other)"
            """);

        Assert.Equal("same=gate\ndebug=\nchanged-list=\nother-tree=False", output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false, false, "install pinned")]
    [InlineData(false, false, true, "install pinned")]
    [InlineData(true, false, false, "stop")]
    [InlineData(true, false, true, "stop")]
    [InlineData(false, true, false, "keep")]
    [InlineData(true, true, false, "keep")]
    public void NativePairPlan_TrainRequiresBothPinnedHashes(bool attempted, bool matching, bool onlyDll, string expected)
    {
        var output = Run($$"""
            Import-Module '{{Path.Combine(TestPaths.RepoRoot(), ".claude", "skills", "dotcharter-worktree", "scripts", "AgentWorktree.psm1")}}' -Force
            $entry = [pscustomobject]@{ commit = ('a' * 40); files = @{ 'juce_sharp.dll' = ('b' * 64); 'juce_vst_host.exe' = ('c' * 64) } }
            $hashes = @{}
            if (${{matching}}) { $hashes = $entry.files.Clone() }
            if (${{onlyDll}}) { $hashes['juce_sharp.dll'] = $entry.files['juce_sharp.dll'] }
            $p = Get-JuceNativePairPlan -Gitlink ('a' * 40) -CopiedHead ('a' * 40) -SiblingFound $true -ManifestEntry $entry -Hashes $hashes -Train -InstallAttempted:${{attempted}}
            "$($p.Action)|$($p.Reason)"
            """);
        Assert.StartsWith(expected + "|", output);
        if (expected == "stop") Assert.Contains("juce_vst_host.exe", output);
    }

    [Fact]
    public void NativePairPlan_TrainStopsWithoutPin() =>
        Assert.StartsWith("stop|No native runtime pin for JuceSharp ", Run($$"""
            Import-Module '{{Path.Combine(TestPaths.RepoRoot(), ".claude", "skills", "dotcharter-worktree", "scripts", "AgentWorktree.psm1")}}' -Force
            $p = Get-JuceNativePairPlan -Gitlink ('a' * 40) -Hashes @{} -Train
            "$($p.Action)|$($p.Reason)"
            """));

    [Fact]
    public void Script_ChecksTestedTreesNativePairBeforeEveryGate()
    {
        var code = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "tools", "agent", "Merge-Train.ps1"));
        var tip = code.IndexOf("$testedTip = $tipResult.Out", StringComparison.Ordinal);
        var check = code.IndexOf("Get-JuceNativePairPlan", tip, StringComparison.Ordinal);
        var gate = code.IndexOf("& powershell -NoProfile -File $gate", StringComparison.Ordinal);
        Assert.True(check > tip && gate > check, "the tested tree's native pair must be checked before every gate");
        var preflight = code[tip..gate];
        Assert.Contains("Get-JuceSharpGitlink $wt", preflight);
        Assert.Contains("Get-JuceNativePairState -RepoRoot $wt", preflight);
        Assert.Contains("-Train", preflight);
        Assert.Contains("-InstallAttempted", preflight);
        Assert.Contains("-File $installer -Force", preflight);
        Assert.Contains("throw $nativePlan.Reason", preflight);
        Assert.DoesNotContain("if ($rebuild)", preflight);
    }

    /// <summary>
    ///     #1432, a load flake: a timing class that failed in the full run is re-run alone,
    ///     passes, and the lane counts as green with the class logged as a flake (class and
    ///     the first run's failure text).
    /// </summary>
    [Fact]
    public void FlakeRetry_ALoadFlakeThatPassesAlone_IsGreenAndLoggedWithItsFailureText()
    {
        var output = RunGateShards("""
            $first = @([pscustomobject]@{ Name = 'DotCharter.Tests.Audio.ClockTests.Tick_IsOnTime'; Class = 'DotCharter.Tests.Audio.ClockTests'; Message = 'Timed out after 5000 ms' })
            $d = Get-FlakeRetryDecision $first ''
            $v = Get-FlakeRetryVerdict $d.Classes $first @() @('DotCharter.Tests.Audio.ClockTests') 0
            '{0}|{1}|{2}|{3}|{4}' -f $d.Action, ($d.Classes -join ','), $v.Passed, $v.Flakes[0].Class, $v.Flakes[0].Text
            """);

        Assert.Equal("Rerun|DotCharter.Tests.Audio.ClockTests|True|DotCharter.Tests.Audio.ClockTests|DotCharter.Tests.Audio.ClockTests.Tick_IsOnTime: Timed out after 5000 ms", output);
    }

    /// <summary>#1432: a class that fails again alone, reports nothing alone, or whose retry
    /// process exits non-zero stays red.</summary>
    [Theory]
    [InlineData("@([pscustomobject]@{ Name = 'N.ClockTests.Tick'; Class = 'N.ClockTests'; Message = 'still late' })", "@('N.ClockTests')", 2, "False|failed again alone: N.ClockTests.Tick")]
    [InlineData("@()", "@()", 0, "False|reported nothing alone: N.ClockTests")]
    [InlineData("@()", "@('N.ClockTests')", 3, "False|the retry process exited 3")]
    public void FlakeRetry_ARealFailure_StaysRed(string retryFailures, string ran, int exit, string expected)
    {
        var output = RunGateShards($$"""
            $first = @([pscustomobject]@{ Name = 'N.ClockTests.Tick'; Class = 'N.ClockTests'; Message = 'late' })
            $v = Get-FlakeRetryVerdict @('N.ClockTests') $first {{retryFailures}} {{ran}} {{exit}}
            '{0}|{1}' -f $v.Passed, $v.Reason
            """);

        Assert.Equal(expected, output);
    }

    /// <summary>#1432: a lint or ratchet class reads source, not timing, so its failure is
    /// never retried; a crashed lane and a broad failure are not retried either.</summary>
    [Theory]
    [InlineData("N.DocReferenceLintTests", "", "Stop|lint class(es) failed, never retried: N.DocReferenceLintTests")]
    [InlineData("N.ServiceLocatorRatchetTests|N.SourceFileSizeBudgetTests", "", "Stop|lint class(es) failed, never retried: N.ServiceLocatorRatchetTests, N.SourceFileSizeBudgetTests")]
    [InlineData("N.ClockTests", "shard 2 exit 7", "Stop|shard 2 exit 7")]
    [InlineData("", "", "Stop|no failed case in the results - a crash or an empty run is not a flake")]
    [InlineData("N.A1Tests|N.A2Tests|N.A3Tests|N.A4Tests|N.A5Tests|N.A6Tests|N.A7Tests|N.A8Tests|N.A9Tests|N.B1Tests|N.B2Tests", "", "Stop|11 classes failed, more than 10 - not a load flake")]
    public void FlakeRetry_ALintFailureOrABlockedLane_IsNeverRetried(string classes, string blocked, string expected)
    {
        var failures = "@(" + string.Join(", ", classes.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(c => $"[pscustomobject]@{{ Name = '{c}.Case'; Class = '{c}'; Message = 'm' }}")) + ")";
        var output = RunGateShards($"$d = Get-FlakeRetryDecision {failures} '{blocked}'; '{{0}}|{{1}}' -f $d.Action, $d.Reason");

        Assert.Equal(expected, output);
    }

    /// <summary>
    ///     #1439 review: a failed lint next to timing failures kept the train from retrying the
    ///     timing classes at all. Now only the lint is held back: the other classes get their one
    ///     retry, and the lint is reported so the lane stays red.
    /// </summary>
    [Fact]
    public void FlakeRetry_ALintNextToTimingFailures_StillRetriesTheTimingClasses()
    {
        var output = RunGateShards("""
            $first = @(
                [pscustomobject]@{ Name = 'N.McpPipeBridgeTests.A'; Class = 'N.McpPipeBridgeTests'; Message = 'timed out' },
                [pscustomobject]@{ Name = 'N.McpPipeBridgeTests.B'; Class = 'N.McpPipeBridgeTests'; Message = 'timed out' },
                [pscustomobject]@{ Name = 'N.ServiceLocatorRatchetTests.A'; Class = 'N.ServiceLocatorRatchetTests'; Message = 'new use' },
                [pscustomobject]@{ Name = 'N.ClockTests.Tick'; Class = 'N.ClockTests'; Message = 'late' })
            $d = Get-FlakeRetryDecision $first ''
            '{0}|{1}|{2}|{3}' -f $d.Action, ($d.Classes -join ','), ($d.Lints -join ','), $d.Reason
            """);

        Assert.Equal("Rerun|N.ClockTests,N.McpPipeBridgeTests|N.ServiceLocatorRatchetTests|3 failure(s) in 2 class(es); "
            + "lint class(es) failed, never retried: N.ServiceLocatorRatchetTests - the lane stays red", output);
    }

    /// <summary>#1439 review: Invoke-Gate keeps the lane red after a passing retry when a lint failed.</summary>
    [Fact]
    public void Script_AFailedLintKeepsTheLaneRedAfterAPassingRetry()
    {
        var gate = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "tools", "agent", "Invoke-Gate.ps1"));
        var retry = gate[gate.IndexOf("function Invoke-LaneFlakeRetry", StringComparison.Ordinal)..gate.IndexOf("function Get-ShardBlockReason", StringComparison.Ordinal)];
        var lintCheck = retry.IndexOf("if ($lints.Count -gt 0)", StringComparison.Ordinal);
        Assert.True(lintCheck > retry.IndexOf("foreach ($f in $verdict.Flakes)", StringComparison.Ordinal), "the flakes must be logged before the lint check");
        var lintBlock = retry[lintCheck..retry.IndexOf("\n    }", lintCheck, StringComparison.Ordinal)];
        Assert.Contains("return $FirstExit", lintBlock);
        Assert.DoesNotContain("return 0", lintBlock);
    }

    /// <summary>The lint patterns are the ONE list (#1432, and #1433's -Lints): each is a runner
    /// filter (wildcard at the start) that names real classes, and a timing class is not a lint.
    /// LintSetCoverageTests proves the list holds every class that reads repo files.</summary>
    [Fact]
    public void LintClassPatterns_EachMatchesARealClass_AndATimingClassIsNotALint()
    {
        var patterns = RunGateShards("(Get-LintClassPatterns) -join '|'").Split('|');
        var testRoot = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests");
        var declared = RepoSnapshot.EnumerateFiles(testRoot, "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(RepoSnapshot.ReadAllText(f), @"\bclass\s+(\w+)").Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);
        Assert.True(patterns.Length > 100, $"only {patterns.Length} lint patterns: the source-reading half (#1433) is missing.");
        foreach (var pattern in patterns)
        {
            Assert.StartsWith("*", pattern);
            Assert.Contains(declared, c => c.EndsWith(pattern.TrimStart('*'), StringComparison.Ordinal));
        }

        // ClosableProgressTests reads one source file but races threads: a timing class (#1439 review).
        Assert.Equal("True|True|False|False|False", RunGateShards(
            "'{0}|{1}|{2}|{3}|{4}' -f (Test-LintClassName 'DotCharter.Tests.Infrastructure.CommentHygieneTests'), (Test-LintClassName 'AssemblyLayeringTests'), " +
            "(Test-LintClassName 'DotCharter.Tests.Audio.PlayheadClockTests'), (Test-LintClassName 'DotCharter.Tests.LintTests.Helpers'), " +
            "(Test-LintClassName 'DotCharter.Tests.Presentation.ClosableProgressTests')"));
    }

    /// <summary>#1432: the train reads Invoke-Gate's flake lines into its summary and PR comment;
    /// other output, a race re-run line included, is not a flake.</summary>
    [Fact]
    public void Flakes_AreReadFromInvokeGatesFlakeLines()
    {
        var output = Run("""
            $lines = @('gate: 9 passed, 1 failed', '  gate flake retry: PASSED - 1 class(es) green alone', '  flake: gate N.ClockTests - N.ClockTests.Tick: Timed out', 'headless race re-run: PASSED on attempt 1', '  flake: release N.CorpusTests - N.CorpusTests.All: took 9 s')
            (@(Get-MergeTrainFlakes $lines) | ForEach-Object { "$($_.Lane)/$($_.Class)/$($_.Text)" }) -join '|'
            """);

        Assert.Equal("gate/N.ClockTests/N.ClockTests.Tick: Timed out|release/N.CorpusTests/N.CorpusTests.All: took 9 s", output);
    }

    /// <summary>#1432: every lane the train runs goes through the retry, and the train asks for it.</summary>
    [Fact]
    public void Script_RunsEveryLaneWithTheFlakeRetry()
    {
        var root = TestPaths.RepoRoot();
        var train = File.ReadAllText(Path.Combine(root, "tools", "agent", "Merge-Train.ps1"));
        Assert.Contains("-RaceReruns $RaceReruns -FlakeRetry", train);
        Assert.Contains("Get-MergeTrainFlakes @($gateOut)", train);

        var gate = File.ReadAllText(Path.Combine(root, "tools", "agent", "Invoke-Gate.ps1"));
        var complete = gate[gate.IndexOf("function Complete-GateShardedRun", StringComparison.Ordinal)..gate.IndexOf("function Invoke-LaneFlakeRetry", StringComparison.Ordinal)];
        Assert.Equal(3, complete.Split("return Invoke-LaneFlakeRetry $label $trx $exit $blocked").Length - 1);
        Assert.DoesNotContain("return $exit", complete);
        Assert.Contains("$exit = Invoke-LaneFlakeRetry $Label $trx $exit $blocked", gate);
        Assert.Contains("return Invoke-LaneFlakeRetry $Label $trx $exit $blocked", gate);
    }

    /// <summary>#1433: the train runs the lint sweep before the long lanes, and a red sweep runs no lane.</summary>
    [Fact]
    public void Script_RunsTheLintSweepFirst_AndARedSweepRunsNoLane()
    {
        var code = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "tools", "agent", "Merge-Train.ps1"));
        var lints = code.IndexOf("-Configuration Release -Lints", StringComparison.Ordinal);
        var lanes = code.IndexOf("-Configuration Release @laneArgs", StringComparison.Ordinal);
        Assert.True(lints > 0 && lanes > lints, "Merge-Train.ps1 must run Invoke-Gate.ps1 -Lints before the lanes");
        var between = code[lints..lanes];
        Assert.Contains("$LASTEXITCODE -ne 0", between);
        Assert.Contains("$laneArgs = @()", between);
    }

    // ---- #1619: append-only registry conflicts are unioned, everything else still stops ----

    private const string TrainRepoSetup = """
        $gitExe = (Get-Command git).Source
        $repo = Join-Path '__SCRATCH__' 'repo'
        New-Item -ItemType Directory -Force -Path $repo | Out-Null
        $git = {
            param([string[]]$a)
            $ErrorActionPreference = 'Continue'
            $o = & $gitExe -C $repo @a 2>&1
            $c = $LASTEXITCODE
            $ErrorActionPreference = 'Stop'
            @{ Code = $c; Out = ($o | Out-String).Trim() }
        }.GetNewClosure()
        function Put($path, $text) {
            $full = Join-Path $repo $path
            New-Item -ItemType Directory -Force -Path (Split-Path $full -Parent) | Out-Null
            [IO.File]::WriteAllText($full, $text.Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
        }
        function Branch($name, $edits) {
            $null = & $git @('checkout', '-q', '-b', $name, 'main')
            foreach ($k in $edits.Keys) { Put $k $edits[$k] }
            $null = & $git @('add', '-A')
            $null = & $git @('commit', '-q', '-m', $name)
            return (& $git @('rev-parse', 'HEAD')).Out
        }
        function Pr($n, $head) { [pscustomobject]@{ Number = $n; Head = $head; Owner = 'o'; Branch = "b$n"; Title = "T$n" } }
        $null = & $git @('init', '-q', '-b', 'main')
        $null = & $git @('config', 'user.name', 'Bot')
        $null = & $git @('config', 'user.email', 'bot@users.noreply.github.com')
        $null = & $git @('config', 'core.autocrlf', 'false')
        $enum = "enum Issue`n{`n    A,`n    B,`n}`n"
        $reg = "void R()`n{`n    Add(A);`n    Add(B);`n}`n"
        $pins = "const int McpBudget = 1000;`n"
        Put 'DotCharter.Core/Domain/Validation/ArrangementIssueType.cs' $enum
        Put 'DotCharter.UI/App.ValidationServices.cs' $reg
        Put 'DotCharter.Tests/Pins.cs' $pins
        $null = & $git @('add', '-A')
        $bc = & $git @('commit', '-q', '-m', 'base'); if ($bc.Code -ne 0) { throw "base commit: $($bc.Out)" }
        """;

    private string TrainSetup => TrainRepoSetup.Replace("__SCRATCH__", _scratch, StringComparison.Ordinal);

    [Fact]
    public void Commit_AutoResolvesTwoBranchesAppendingAtTheSameSpot_AndKeepsBothMainFirst()
    {
        var output = Run(TrainSetup + """
            $h1 = Branch 'one' @{
                'DotCharter.Core/Domain/Validation/ArrangementIssueType.cs' = "enum Issue`n{`n    A,`n    B,`n    One,`n}`n"
                'DotCharter.UI/App.ValidationServices.cs' = "void R()`n{`n    Add(A);`n    Add(B);`n    Add(One);`n}`n" }
            $null = & $git @('checkout', '-q', 'main')
            $h2 = Branch 'two' @{
                'DotCharter.Core/Domain/Validation/ArrangementIssueType.cs' = "enum Issue`n{`n    A,`n    B,`n    Two,`n}`n"
                'DotCharter.UI/App.ValidationServices.cs' = "void R()`n{`n    Add(A);`n    Add(B);`n    Add(Two);`n}`n" }
            $null = & $git @('checkout', '-q', 'main')
            $m1 = New-MergeTrainCommit (Pr 1 $h1) $git
            $m2 = New-MergeTrainCommit (Pr 2 $h2) $git
            "codes=$($m1.Code),$($m2.Code)|auto1=$(@($m1.AutoResolved).Count)|auto2=$(@($m2.AutoResolved) -join ';')|commit=$($m2.Commit.Length)"
            "enum=" + ((Get-Content (Join-Path $repo 'DotCharter.Core/Domain/Validation/ArrangementIssueType.cs')) -join ',')
            "reg=" + ((Get-Content (Join-Path $repo 'DotCharter.UI/App.ValidationServices.cs')) -join ',')
            "parents=" + (& $git @('rev-list', '--parents', '-n', '1', 'HEAD')).Out.Split(' ').Count
            "status=" + (& $git @('status', '--porcelain')).Out
            """);

        var lines = output.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        Assert.Equal("codes=0,0|auto1=0|auto2=DotCharter.Core/Domain/Validation/ArrangementIssueType.cs;DotCharter.UI/App.ValidationServices.cs|commit=40", lines[0]);
        Assert.Equal("enum=enum Issue,{,    A,,    B,,    One,,    Two,,}", lines[1]);
        Assert.Equal("reg=void R(),{,    Add(A);,    Add(B);,    Add(One);,    Add(Two);,}", lines[2]);
        Assert.Equal("parents=3", lines[3]);
        Assert.Equal("status=", lines[4]);
    }

    [Fact]
    public void Commit_StillStops_OnANonAdditiveHunk_AndOnANonAllowListedFile()
    {
        var output = Run(TrainSetup + """
            $enumPath = 'DotCharter.Core/Domain/Validation/ArrangementIssueType.cs'
            $h1 = Branch 'one' @{ ($enumPath) = "enum Issue`n{`n    A,`n    B2,`n}`n" }
            $null = & $git @('checkout', '-q', 'main')
            $h2 = Branch 'two' @{ ($enumPath) = "enum Issue`n{`n    A,`n    B3,`n}`n" }
            $null = & $git @('checkout', '-q', 'main')
            $null = New-MergeTrainCommit (Pr 1 $h1) $git
            $edit = New-MergeTrainCommit (Pr 2 $h2) $git
            "edit=$($edit.Code -ne 0)|auto=$(@($edit.AutoResolved).Count)"
            $null = & $git @('merge', '--abort')
            $null = & $git @('reset', '--hard', '-q', 'main')

            $h3 = Branch 'three' @{ 'DotCharter.Tests/Pins.cs' = "const int McpBudget = 1100;`n" }
            $null = & $git @('checkout', '-q', 'main')
            $h4 = Branch 'four' @{ 'DotCharter.Tests/Pins.cs' = "const int McpBudget = 1200;`n" }
            $null = & $git @('checkout', '-q', 'main')
            $null = New-MergeTrainCommit (Pr 3 $h3) $git
            $pin = New-MergeTrainCommit (Pr 4 $h4) $git
            "pin=$($pin.Code -ne 0)|auto=$(@($pin.AutoResolved).Count)"
            $null = & $git @('merge', '--abort')
            $null = & $git @('reset', '--hard', '-q', 'main')

            # Additions on both sides, but in a file that is not on the allow-list: the same pure-addition shape stops.
            $h5 = Branch 'five' @{ 'DotCharter.Tests/Pins.cs' = "const int McpBudget = 1000;`nconst int X = 1;`n" }
            $null = & $git @('checkout', '-q', 'main')
            $h6 = Branch 'six' @{ 'DotCharter.Tests/Pins.cs' = "const int McpBudget = 1000;`nconst int Y = 2;`n" }
            $null = & $git @('checkout', '-q', 'main')
            $null = New-MergeTrainCommit (Pr 5 $h5) $git
            $other = New-MergeTrainCommit (Pr 6 $h6) $git
            "other=$($other.Code -ne 0)|auto=$(@($other.AutoResolved).Count)"
            """);

        var lines = output.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        Assert.Equal("edit=True|auto=0", lines[0]);
        Assert.Equal("pin=True|auto=0", lines[1]);
        Assert.Equal("other=True|auto=0", lines[2]);
    }

    [Fact]
    public void AppendOnlyText_KeepsBothSidesOfAnAdditiveHunk_AndRefusesABaseSection()
    {
        var output = Run("""
            $add = "a`n<<<<<<< HEAD`nx`n||||||| base`n=======`ny`n>>>>>>> topic`nb`n"
            $edit = "a`n<<<<<<< HEAD`nx`n||||||| base`nold`n=======`ny`n>>>>>>> topic`nb`n"
            (Merge-MergeTrainAppendOnlyText $add).Replace("`n", ',')
            "edit=" + ($null -eq (Merge-MergeTrainAppendOnlyText $edit))
            "open=" + ($null -eq (Merge-MergeTrainAppendOnlyText "<<<<<<< HEAD`nx`n"))
            """);

        var lines = output.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        Assert.Equal("a,x,y,b,", lines[0]);
        Assert.Equal("edit=True", lines[1]);
        Assert.Equal("open=True", lines[2]);
    }

    private static string PsArray(string joined) =>
        "@(" + string.Join(", ", joined.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => $"'{p.Replace("'", "''")}'")) + ")";

    private string Run(string body) => HeadlessShardsModule.RunModule(_scratch, body, "tools", "agent", "MergeTrain.psm1");

    private string RunGateShards(string body) => HeadlessShardsModule.RunModule(_scratch, body, "tools", "ci", "GateShards.psm1");
}
