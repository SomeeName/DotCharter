using System.Text.RegularExpressions;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     <c>tools/agent/DevBuild.psm1</c> (#153): the agent scripts' dev builds run
///     with the SDK's implicit SourceLink off, so a new commit (an agent's own in
///     a worktree, a train's merge commit) does not recompile every project.
///     The module is executed under Windows PowerShell 5.1; the two scripts are
///     linted for calling it, and the release scripts for never doing so.
/// </summary>
public sealed class DevBuildModuleTests : IDisposable
{
    private readonly string _scratch = Path.Combine(
        Path.GetTempPath(), "dotcharter-devbuild-" + Guid.NewGuid().ToString("N"));

    public DevBuildModuleTests() => Directory.CreateDirectory(_scratch);

    public void Dispose() => DotCharter.Tone.Infrastructure.Storage.BestEffortDelete.Directory(_scratch);

    [Fact]
    public void Enable_TurnsSourceLinkOffWhenUnset() =>
        Assert.Equal("true", Run("$env:SuppressImplicitGitSourceLink = $null\nEnable-IncrementalDevBuild\n$env:SuppressImplicitGitSourceLink"));

    [Fact]
    public void Enable_KeepsAValueTheCallerSet() =>
        Assert.Equal("false", Run("$env:SuppressImplicitGitSourceLink = 'false'\nEnable-IncrementalDevBuild\n$env:SuppressImplicitGitSourceLink"));

    [Theory]
    [InlineData("Invoke-Gate.ps1")]
    [InlineData("Merge-Train.ps1")]
    public void DevBuildScripts_ImportTheModuleAndEnableItBeforeBuilding(string script)
    {
        var code = Code(Read("tools", "agent", script));
        Assert.Contains("'DevBuild.psm1'", code);
        Assert.Matches(@"(?m)^\s*Enable-IncrementalDevBuild\s*$", code);
        Assert.DoesNotContain("SuppressImplicitGitSourceLink", code);
    }

    [Fact]
    public void InvokeGate_EnablesItInsideTheBuildFunction()
    {
        var code = Code(Read("tools", "agent", "Invoke-Gate.ps1"));
        var build = code.IndexOf("function Invoke-Build", StringComparison.Ordinal);
        var enable = code.IndexOf("Enable-IncrementalDevBuild", build, StringComparison.Ordinal);
        var dotnet = code.IndexOf("& dotnet @buildArgs", build, StringComparison.Ordinal);
        Assert.True(build >= 0 && enable > build && enable < dotnet,
            "Invoke-Build must call Enable-IncrementalDevBuild before its `dotnet build`.");
    }

    // ---- the CPU plan (#171): the decision is pure, so every case injects its inputs ----

    [Theory]
    [InlineData("-Processors 16", "all|FFFF|8|default")]
    [InlineData("-Processors 24", "all|FFFFFF|8|default")]
    [InlineData("-Processors 32", "all|FFFFFFFF|8|default")]
    [InlineData("-Processors 64", "all|3FFFFFFFFFFFFFFF|8|default")]
    [InlineData("-Processors 32 -AllCores", "all|FFFFFFFF|8|default")]
    [InlineData("-Processors 16 -HalfCores", "half|FF00|4|-HalfCores")]
    [InlineData("-Processors 24 -HalfCores", "half|FF00|4|-HalfCores")]
    [InlineData("-Processors 32 -HalfCores", "chiplet2|FFFF0000|4|CPUs 16-31")]
    [InlineData("-Processors 64 -HalfCores", "chiplet2|FFFF0000|4|CPUs 16-31")]
    [InlineData("-Processors 8", "unchanged|0|4|8 logical")]
    [InlineData("-Processors 8 -HalfCores", "unchanged|0|4|8 logical")]
    public void CpuPlan_DefaultsToAllCores_AndGoesHalfOnlyOnRequest(string args, string expected)
    {
        var plan = Run($"$env:DOTCHARTER_CPU_MASK = $null\n$p = Get-DevCpuPlan {args}\n'{{0}}|{{1:X}}|{{2}}|{{3}}' -f $p.Name, $p.Mask, $p.Shards, $p.Reason");
        var (name, mask, shards, reason) = (expected.Split('|')[0], expected.Split('|')[1], expected.Split('|')[2], expected.Split('|')[3]);
        var got = plan.Split('|');
        Assert.Equal([name, mask, shards], got[..3]);
        Assert.Contains(reason, got[3]);
    }

    [Theory]
    [InlineData("FF0000", "override|FF0000|4")]
    [InlineData("0xFF0000", "override|FF0000|4")]
    [InlineData("F00000", "override|F00000|2")]
    [InlineData("100000", "override|100000|1")]
    [InlineData("FFFFFF", "override|FFFFFF|8")]
    public void CpuPlan_HonoursTheMaskOverrideWithAShardCountThatFitsIt(string mask, string expected)
    {
        var plan = Run($"$env:DOTCHARTER_CPU_MASK = '{mask}'\n$p = Get-DevCpuPlan -Processors 24 -AllCores\n'{{0}}|{{1:X}}|{{2}}|{{3}}' -f $p.Name, $p.Mask, $p.Shards, $p.Reason");
        var got = plan.Split('|');
        Assert.Equal(expected.Split('|'), got[..3]);
        Assert.Contains("DOTCHARTER_CPU_MASK", got[3]);
    }

    [Theory]
    [InlineData("xyz")]
    [InlineData("0")]
    [InlineData("0x")]
    [InlineData("FF00 FF")]
    public void CpuPlan_RejectsAnInvalidMaskOverrideWithAClearError(string mask) =>
        Assert.Contains("DOTCHARTER_CPU_MASK must be a non-zero hex CPU mask", Run(
            $"$env:DOTCHARTER_CPU_MASK = '{mask}'\ntry {{ $null = Get-DevCpuPlan -Processors 24; 'no error' }} catch {{ $_.Exception.Message }}"));

    [Fact]
    public void CpuPlan_BlankMaskOverrideMeansTheDefault() =>
        Assert.Equal("all|FFFF|8", Run("$env:DOTCHARTER_CPU_MASK = '  '\n$p = Get-DevCpuPlan -Processors 16\n'{0}|{1:X}|{2}' -f $p.Name, $p.Mask, $p.Shards"));

    [Theory]
    [InlineData("16", "", "Normal")]
    [InlineData("32", "", "Normal")]
    [InlineData("8", "", "Normal")]
    [InlineData("16", "-HalfCores", "BelowNormal")]
    [InlineData("24", "-HalfCores", "BelowNormal")]
    [InlineData("32", "-HalfCores", "Idle")]
    [InlineData("64", "-HalfCores", "Idle")]
    public void CpuPlan_RunsAtNormalByDefault_AndTheOldHalfPlanLowered(string processors, string switches, string expected) =>
        Assert.Equal(expected, Run($"$env:DOTCHARTER_CPU_MASK = $null\n(Get-DevCpuPlan -Processors {processors} {switches}).Priority"));

    [Theory]
    [InlineData("Idle")]
    [InlineData("Normal")]
    [InlineData("AboveNormal")]
    public void SetCpuPlan_PutsTheProcessAtNormal_EvenFromIdle(string start) =>
        Assert.Equal("Normal", Run(
            $"$env:DOTCHARTER_CPU_MASK = 'FF00'\n$self = [Diagnostics.Process]::GetCurrentProcess()\n$self.PriorityClass = '{start}'\n"
            + "$null = Set-DevCpuPlan -Quiet\n[Diagnostics.Process]::GetCurrentProcess().PriorityClass"));

    [Fact]
    public void CpuPlan_HasNoGameDetection()
    {
        var module = Code(Read("tools", "agent", "DevBuild.psm1"));
        foreach (var gone in new[] { "Read-GameProcessList", "game-processes", "GameProcesses", "RunningProcesses" })
            Assert.DoesNotContain(gone, module);
    }

    [Theory]
    [InlineData("Invoke-Gate.ps1")]
    [InlineData("Merge-Train.ps1")]
    public void DevBuildScripts_PinThroughTheSharedPlanAndKeepNoMaskOfTheirOwn(string script)
    {
        var code = Code(Read("tools", "agent", script));
        Assert.Matches(@"(?m)Set-DevCpuPlan\s+-AllCores:\$AllCores\s+-HalfCores:\$HalfCores\s*$", code);
        Assert.DoesNotContain("ProcessorAffinity", code);
        Assert.DoesNotContain("0xFF00", code, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MergeTrain_PassesItsChoiceToEveryChildGate()
    {
        var code = Code(Read("tools", "agent", "Merge-Train.ps1"));
        var calls = Regex.Matches(code, @"-File \$gate[^\r\n]*");
        Assert.Equal(3, calls.Count); // docs fast path, the lint sweep (#1433), the lanes
        Assert.All(calls, c => Assert.Contains("@cpuSwitch", c.Value));
        Assert.Contains("@(if ($HalfCores) { '-HalfCores' })", code);
    }

    [Theory]
    [InlineData("New-Release.ps1")]
    [InlineData("Export-PublicSnapshot.ps1")]
    public void ReleaseScripts_KeepTheRealVersionStamp(string script)
    {
        var code = Code(Read("tools", "release", script));
        Assert.DoesNotContain("Enable-IncrementalDevBuild", code);
        Assert.DoesNotContain("SuppressImplicitGitSourceLink", code);
    }

    // ---- the gate's result folder (#613): pure, so every case injects its paths ----

    [Fact]
    public void GateResults_TwoCheckoutsWithTheSameLeaf_GetDifferentFolders() =>
        Assert.Equal("False|True|True", Run(
            "$a = Get-GateCheckoutRoot -RepoRoot 'C:\\one\\worktrees\\w1' -TempRoot 'C:\\t'\n"
            + "$b = Get-GateCheckoutRoot -RepoRoot 'D:\\two\\worktrees\\w1' -TempRoot 'C:\\t'\n"
            + "'{0}|{1}|{2}' -f ($a -eq $b), $a.StartsWith('C:\\t\\dotcharter-gate-w1-'), $b.StartsWith('C:\\t\\dotcharter-gate-w1-')"));

    [Fact]
    public void GateResults_TheSameCheckoutSpelledDifferently_GetsOneFolder() =>
        Assert.Equal("True", Run(
            "$a = Get-GateCheckoutRoot -RepoRoot 'C:\\Repo\\Worktrees\\W1\\' -TempRoot 'C:\\t'\n"
            + "$b = Get-GateCheckoutRoot -RepoRoot 'c:\\repo\\worktrees\\w1' -TempRoot 'C:\\t'\n"
            + "$a -eq $b"));

    [Fact]
    public void GateResults_TwoRunsInOneCheckout_WriteToDifferentFolders() =>
        Assert.Equal("False|True", Run(
            "$now = [datetime]'2026-11-14T10:00:00'\n"
            + "$r1 = New-GateRunId -Now $now -ProcessId 100\n$r2 = New-GateRunId -Now $now -ProcessId 200\n"
            + "$a = Get-GateResultRoot -RepoRoot 'C:\\r' -TempRoot 'C:\\t' -RunId $r1\n"
            + "$b = Get-GateResultRoot -RepoRoot 'C:\\r' -TempRoot 'C:\\t' -RunId $r2\n"
            + "'{0}|{1}' -f ($a -eq $b), ((Split-Path -Parent $a) -eq (Split-Path -Parent $b))"));

    [Fact]
    public void GateResults_AnExplicitResultsDir_IsTheCallers() =>
        Assert.Equal(@"C:\r\out\gate", Run("Get-GateResultRoot -RepoRoot 'C:\\r' -ResultsDir 'out\\gate' -TempRoot 'C:\\t' -RunId 'x'"));

    /// <summary>An absolute folder on another drive (a CI runner's temp) is used as given, not glued onto the repo (#888).</summary>
    [Fact]
    public void GateResults_AnAbsoluteResultsDirOnAnotherDrive_IsUsedAsGiven() =>
        Assert.Equal(@"D:\elsewhere\gate", Run("Get-GateResultRoot -RepoRoot 'C:\\r' -ResultsDir 'D:\\elsewhere\\gate' -TempRoot 'C:\\t' -RunId 'x'"));

    [Fact]
    public void GateResults_PruningKeepsTheNewestTenRuns() =>
        Assert.Equal("20261101-000000-1,20261102-000000-1", Run(
            "$names = 1..12 | ForEach-Object { '202611{0:D2}-000000-1' -f $_ }\n"
            + "(Select-StaleGateRuns -Names $names -Keep 10) -join ','"));

    [Fact]
    public void GateResults_PruningSparesTheCurrentRunEvenWhenItIsTheOldest() =>
        Assert.Equal("20261102-000000-1", Run(
            "$names = 1..12 | ForEach-Object { '202611{0:D2}-000000-1' -f $_ }\n"
            + "(Select-StaleGateRuns -Names $names -Keep 10 -Except '20261101-000000-1') -join ','"));

    [Fact]
    public void InvokeGate_WritesItsLogsThroughTheSharedResultFolder()
    {
        var code = Code(Read("tools", "agent", "Invoke-Gate.ps1"));
        Assert.Contains("Get-GateResultRoot", code);
        Assert.Contains("New-GateRunId", code);
        Assert.DoesNotContain("'dotcharter-gate'", code);
        Assert.DoesNotContain("\"dotcharter-gate-$", code);
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([TestPaths.RepoRoot(), .. parts]));

    private static string Code(string text) => string.Join('\n', Regex.Replace(text, "<#.*?#>", "", RegexOptions.Singleline)
        .Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

    private string Run(string body) => HeadlessShardsModule.RunModule(_scratch, body, "tools", "agent", "DevBuild.psm1");
}
