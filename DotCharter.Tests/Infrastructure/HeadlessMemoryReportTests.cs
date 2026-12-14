using System.Text.Json;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     The retained-heap report of the headless lane (#1697), run against the real
///     <c>tools/ci/HeadlessShards.psm1</c>: how the per-class growth is read from a
///     <c>HeadlessMemoryProbe</c> log, which classes make the top list and which
///     pass the threshold, which fails the headless lane (#1721).
/// </summary>
public sealed class HeadlessMemoryReportTests : IDisposable
{
    private readonly string _scratch = Path.Combine(
        Path.GetTempPath(), "dotcharter-memreport-" + Guid.NewGuid().ToString("N"));

    public HeadlessMemoryReportTests() => Directory.CreateDirectory(_scratch);

    public void Dispose() => BestEffortDelete.Directory(_scratch);

    private const string Lines = """
        $lines = @(
          "A.First`tm1`t900`t100.0",
          "A.First`tm2`t900`t110.0",
          "B.Second`tm1`t950`t150.5",
          "C.Third`tm1`t950`t140.0",
          "D.Fourth`tm1`t990`t400.0",
          "D.Fourth`tm2`t990`t410.0",
          "broken line",
          "E.Fifth`tm1`t990`tnot-a-number"
        )
        """;

    [Fact]
    public void Growth_IsTheLastHeapOfAClassMinusTheLastHeapOfTheClassBefore_FirstClassIsZero()
    {
        var text = HeadlessShardsModule.Run(_scratch, Lines + """

            @(Get-HeadlessMemoryGrowth $lines | ForEach-Object { "$($_.Class)=$($_.GrowthMB)" }) -join '|'
            """);
        Assert.Equal("A.First=0|B.Second=40.5|C.Third=-10.5|D.Fourth=270", text);
    }

    [Fact]
    public void Report_ListsTopGrowersOnly_LargestFirst_AndFlagsThoseOverTheThreshold()
    {
        var json = HeadlessShardsModule.Run(_scratch, Lines + """

            $rows = @(Get-HeadlessMemoryGrowth $lines)
            $r = Get-HeadlessMemoryReport $rows 2 100
            $off = Get-HeadlessMemoryReport $rows 10 0
            [pscustomobject]@{
                Top = (@($r.Top | ForEach-Object { "$($_.Class):$($_.Exceeds)" }) -join '|')
                Exceeds = $r.Exceeds
                OffCount = @($off.Top).Count
                OffExceeds = $off.Exceeds
            } | ConvertTo-Json -Compress
            """);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("D.Fourth:True|B.Second:False", root.GetProperty("Top").GetString());
        Assert.Equal(1, root.GetProperty("Exceeds").GetInt32());
        Assert.Equal(2, root.GetProperty("OffCount").GetInt32());   // shrinking and flat classes never listed
        Assert.Equal(0, root.GetProperty("OffExceeds").GetInt32()); // threshold 0 = no flag
    }

    [Fact]
    public void TheGatesReport_FailsAClassOverFiftyMegabytesByDefault_AndNotOneUnder()
    {
        var log = Path.Combine(_scratch, "memlog.tsv").Replace("'", "''");
        var json = HeadlessShardsModule.Run(_scratch, Lines + $$"""

            Set-Content -LiteralPath '{{log}}' -Value $lines
            $m = Format-HeadlessMemoryReport @([pscustomobject]@{ MemLogs = @('{{log}}') })
            [pscustomobject]@{ Exceeds = $m.Exceeds; Over = @($m.Lines | Where-Object { $_ -like '*OVER THRESHOLD*' }).Count } | ConvertTo-Json -Compress
            """);
        using var doc = JsonDocument.Parse(json);
        // D.Fourth grew 270 MB and fails; B.Second grew 40.5 MB and does not.
        Assert.Equal(1, doc.RootElement.GetProperty("Exceeds").GetInt32());
        Assert.Equal(1, doc.RootElement.GetProperty("Over").GetInt32());
    }
}
