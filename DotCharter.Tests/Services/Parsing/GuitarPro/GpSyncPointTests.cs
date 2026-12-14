using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     A Guitar Pro tab's <c>SyncPoint</c> automations say where each synced bar sits in the tab's own audio track
///     (44.1 kHz frames, counted from the padded start). When the chart plays that audio, every sync bar starts on its
///     point, less the audio track's padding, and the tempo in between is scaled to fit.
/// </summary>
public sealed class GpSyncPointTests
{
    private const long Padding = 4410; // 100 ms

    [Fact]
    public void The_parser_reads_sync_points_padding_and_the_audio_asset()
    {
        var meta = Parse(Score(4, ("0", "0", 44100, 120, 120), ("2", "0", 44100 * 6, 150, 120)));

        Assert.Equal([0, 2], meta.SyncPoints.Select(p => p.BarIndex));
        Assert.Equal([44100L, 264600L], meta.SyncPoints.Select(p => p.FrameOffset));
        Assert.Equal(150, meta.SyncPoints[1].ModifiedTempo);
        Assert.Equal(120, meta.SyncPoints[1].OriginalTempo);
        Assert.Equal(Padding, meta.AudioPaddingFrames);
        Assert.Equal("ABCDEF", meta.AudioOriginalSha1);
        Assert.Equal("Content/Assets/song.mp3", meta.AudioEntryPath);
    }

    [Fact]
    public void Every_sync_bar_lands_on_its_frame_offset_less_the_padding()
    {
        var meta = Parse(Score(4, ("0", "0", 44100, 120, 120), ("2", "0", 44100 * 6, 150, 120)));
        meta.UsesTabAudio = true;

        var bars = BarStarts(GpBeatMapBuilder.Build(meta, 120, 0));

        Assert.Equal(900, bars[0], 1);  // 1000 ms - 100 ms padding
        Assert.Equal(5900, bars[2], 1); // 6000 ms - 100 ms padding
        Assert.Equal(3400, bars[1], 1); // the segment is scaled evenly: 2500 ms a bar instead of 2000
        Assert.Equal(7500, bars[3], 1); // after the last point the tempo plays at 150 instead of 120: 1600 ms a bar
    }

    [Fact]
    public void The_tempo_of_a_scaled_segment_matches_its_spacing()
    {
        var meta = Parse(Score(4, ("0", "0", 44100, 120, 120), ("2", "0", 44100 * 6, 150, 120)));
        meta.UsesTabAudio = true;

        var beats = GpBeatMapBuilder.Build(meta, 120, 0);

        Assert.All(beats.Take(8), b => Assert.Equal(96, b.Bpm, 6));
        Assert.All(beats.Skip(8), b => Assert.Equal(150, b.Bpm, 6));
    }

    [Fact]
    public void A_ramp_inside_a_segment_stays_a_ramp()
    {
        var gpif = Score(4, ("0", "0", 44100, 120, 120), ("2", "0", 44100 * 6, 120, 120));
        AddTempo(gpif, ("0", "0", "100", true), ("2", "0", "140", false));
        var meta = Parse(gpif);
        meta.UsesTabAudio = true;

        var beats = GpBeatMapBuilder.Build(meta, 100, 0);

        Assert.Equal(5900, BarStarts(beats)[2], 1);
        for (var i = 1; i < 8; i++) Assert.True(beats[i].Bpm > beats[i - 1].Bpm, $"beat {i} should be faster than beat {i - 1}");
    }

    [Fact]
    public void A_chart_on_other_audio_keeps_the_score_tempo_map()
    {
        var meta = Parse(Score(4, ("0", "0", 44100, 120, 120), ("2", "0", 44100 * 6, 150, 120)));

        var bars = BarStarts(GpBeatMapBuilder.Build(meta, 120, 0));

        Assert.Equal([0, 2000, 4000, 6000], bars.Select(t => Math.Round(t, 6)));
    }

    [Fact]
    public void A_sync_point_names_its_pass_through_a_repeat()
    {
        // Written bars 0 (repeated twice) and 1: unfolded 0, 0, 1. The point on the SECOND pass of bar 0 is unfolded bar 1.
        var gpif = XDocument.Parse($"""
                                    <GPIF>
                                      <MasterTrack><Automations>{Sync("0", "1", 44100 * 3, 120, 120)}{Sync("0", "0", 44100, 120, 120)}</Automations></MasterTrack>
                                      <MasterBars>
                                        <MasterBar><Time>4/4</Time><Bars>0</Bars><Repeat start="true" end="true" count="2" /></MasterBar>
                                        <MasterBar><Time>4/4</Time><Bars>1</Bars></MasterBar>
                                      </MasterBars>
                                    </GPIF>
                                    """);
        var meta = Parse(gpif);
        meta.UsesTabAudio = true;

        Assert.Equal([0, 1], meta.SyncPoints.Select(p => p.BarIndex));
        var bars = BarStarts(GpBeatMapBuilder.Build(meta, 120, 0));
        Assert.Equal(1000, bars[0], 1);
        Assert.Equal(3000, bars[1], 1);
    }

    [Fact]
    public void The_project_audio_is_the_tab_audio_when_it_is_the_original_file_or_the_embedded_copy()
    {
        var dir = Directory.CreateTempSubdirectory("dc-gp-sync-");
        try
        {
            byte[] original = [1, 2, 3, 4, 5];
            byte[] embedded = [9, 8, 7];
            var gpFile = Path.Combine(dir.FullName, "tab.gp");
            using (var zip = ZipFile.Open(gpFile, ZipArchiveMode.Create))
            {
                using var stream = zip.CreateEntry("Content/Assets/song.mp3").Open();
                stream.Write(embedded);
            }

            var meta = Parse(Score(2, ("0", "0", 0, 120, 120)));
            meta.AudioOriginalSha1 = Convert.ToHexString(SHA1.HashData(original)).ToLowerInvariant();
            var originalPath = Write(dir, "original.mp3", original);
            var embeddedPath = Write(dir, "extracted.mp3", embedded);
            var otherPath = Write(dir, "other.mp3", [42]);

            Assert.True(GpTabAudio.IsProjectAudio(meta, gpFile, originalPath));
            Assert.True(GpTabAudio.IsProjectAudio(meta, gpFile, embeddedPath));
            Assert.False(GpTabAudio.IsProjectAudio(meta, gpFile, otherPath));
            Assert.False(GpTabAudio.IsProjectAudio(meta, gpFile, null));
            meta.SyncPoints.Clear();
            Assert.False(GpTabAudio.IsProjectAudio(meta, gpFile, originalPath));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static string Write(DirectoryInfo dir, string name, byte[] bytes)
    {
        var path = Path.Combine(dir.FullName, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static List<double> BarStarts(List<BeatMarker> beats) => [.. beats.Where(b => b.IsMeasure).Select(b => b.Time)];

    private static GpImportMetadata Parse(XDocument gpif)
    {
        var meta = new GpImportMetadata();
        GpMetadataParser.Populate(gpif, meta);
        return meta;
    }

    private static void AddTempo(XDocument gpif, params (string Bar, string Position, string Bpm, bool Linear)[] points)
    {
        var automations = gpif.Root!.Element("MasterTrack")!.Element("Automations")!;
        foreach (var p in points)
        {
            automations.Add(XElement.Parse(
                $"<Automation><Type>Tempo</Type><Linear>{(p.Linear ? "true" : "false")}</Linear><Bar>{p.Bar}</Bar>" +
                $"<Position>{p.Position}</Position><Value>{p.Bpm} 2</Value></Automation>"));
        }
    }

    private static string Sync(string bar, string occurrence, long frames, double modified, double original) =>
        $"<Automation><Type>SyncPoint</Type><Linear>false</Linear><Bar>{bar}</Bar><Position>0</Position><Value>" +
        $"<BarIndex>{bar}</BarIndex><BarOccurrence>{occurrence}</BarOccurrence><ModifiedTempo>{modified}</ModifiedTempo>" +
        $"<OriginalTempo>{original}</OriginalTempo><FrameOffset>{frames}</FrameOffset></Value></Automation>";

    /// <summary><paramref name="barCount" /> 4/4 bars, an audio track padded by <see cref="Padding" /> frames, and the given
    ///     sync points (bar, occurrence, frame offset, played tempo, score tempo).</summary>
    private static XDocument Score(int barCount, params (string Bar, string Occurrence, long Frames, double Modified, double Original)[] points)
    {
        var masterBars = string.Concat(Enumerable.Range(0, barCount)
            .Select(i => $"<MasterBar><Time>4/4</Time><Bars>{i}</Bars></MasterBar>"));
        var automations = string.Concat(points.Select(p => Sync(p.Bar, p.Occurrence, p.Frames, p.Modified, p.Original)));
        return XDocument.Parse($"""
                                <GPIF>
                                  <BackingTrack><Source>Local</Source><AssetId>0</AssetId><FramePadding>{Padding}</FramePadding></BackingTrack>
                                  <Assets><Asset id="0"><OriginalFileSha1>ABCDEF</OriginalFileSha1><EmbeddedFilePath>Content/Assets/song.mp3</EmbeddedFilePath></Asset></Assets>
                                  <MasterTrack><Automations>{automations}</Automations></MasterTrack>
                                  <MasterBars>{masterBars}</MasterBars>
                                </GPIF>
                                """);
    }
}
