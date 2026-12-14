using DotCharter.Core.Signal;

namespace DotCharter.Analysis.Features;

/// <summary>
///     A stem's pitch map for the charting view's stem pitch lane: how loud each semitone is over time, as one byte per
///     cell (0 = <see cref="FloorDb" /> or quieter under the stem's loudest peak, 255 = the loudest). Built once from the
///     shared <see cref="StemPitchTrack" /> (the same reading every stem check uses, so the lane and the checks agree),
///     with coarser copies for zoomed-out views: level <c>k</c> keeps the loudest of every <c>2^k</c> frames, the way the
///     waveform keeps its peaks. A frame is shown at the middle of the window it reads (<see cref="DisplayOffsetMs" />),
///     so a note's rise is drawn where the note starts and its fall where it ends. Pure; a draw only reads it.
/// </summary>
public sealed class StemPitchMap
{
    /// <summary>The quietest level the map tells apart from silence, in dB under the stem's loudest peak.</summary>
    public const double FloorDb = -48;

    private readonly byte[][] _levels;
    private readonly int[] _cells;

    private StemPitchMap(byte[][] levels, int[] cells, int minMidi, int maxMidi, double hopMs, double displayOffsetMs)
    {
        _levels = levels;
        _cells = cells;
        MinMidi = minMidi;
        MaxMidi = maxMidi;
        HopMs = hopMs;
        DisplayOffsetMs = displayOffsetMs;
    }

    /// <summary>The lowest semitone in the map.</summary>
    public int MinMidi { get; }

    /// <summary>The highest semitone in the map.</summary>
    public int MaxMidi { get; }

    /// <summary>How many semitones each cell column holds.</summary>
    public int Rows => MaxMidi - MinMidi + 1;

    /// <summary>The time between two frames of level 0.</summary>
    public double HopMs { get; }

    /// <summary>Half the window a frame reads: a frame is shown this long after its window starts.</summary>
    public double DisplayOffsetMs { get; }

    /// <summary>How many levels there are; the last has one cell.</summary>
    public int LevelCount => _levels.Length;

    /// <summary>Reads <paramref name="track" /> into a map. Every frame is read once.</summary>
    public static StemPitchMap From(StemPitchTrack track, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        var min = track.Options.MinMidi;
        var max = track.Options.MaxMidi;
        var rows = max - min + 1;
        var frames = track.FrameCount;
        var level0 = new byte[Math.Max(1, frames) * rows];
        if (track.Loudest > 0)
        {
            for (var f = 0; f < frames; f++)
            {
                if ((f & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                if (track.Peak(f) <= 0) continue;
                for (var m = min; m <= max; m++) level0[f * rows + m - min] = ToByte(track.Level(f, m), track.Loudest);
            }
        }

        var levels = new List<byte[]> { level0 };
        var cells = new List<int> { Math.Max(1, frames) };
        while (cells[^1] > 1)
        {
            var below = levels[^1];
            var count = cells[^1];
            var next = (count + 1) / 2;
            var level = new byte[next * rows];
            for (var c = 0; c < next; c++)
            {
                var a = 2 * c * rows;
                var b = Math.Min(2 * c + 1, count - 1) * rows;
                for (var r = 0; r < rows; r++) level[c * rows + r] = Math.Max(below[a + r], below[b + r]);
            }

            levels.Add(level);
            cells.Add(next);
        }

        return new StemPitchMap([.. levels], [.. cells], min, max, track.FrameTimeMs(1) - track.FrameTimeMs(0), track.WindowMsActual / 2);
    }

    /// <summary>How long one cell of <paramref name="level" /> lasts.</summary>
    public double CellMs(int level) => HopMs * (1 << level);

    /// <summary>How many cells <paramref name="level" /> has.</summary>
    public int CellCount(int level) => _cells[level];

    /// <summary>Where cell <paramref name="cell" /> of <paramref name="level" /> starts on the chart's timeline.</summary>
    public double CellStartMs(int level, int cell) => cell * CellMs(level) + DisplayOffsetMs - HopMs / 2;

    /// <summary>The cell of <paramref name="level" /> shown at <paramref name="ms" /> (may be outside the map).</summary>
    public int CellAt(int level, double ms) => (int)Math.Floor((ms - DisplayOffsetMs + HopMs / 2) / CellMs(level));

    /// <summary>The level of one cell; 0 outside the map.</summary>
    public byte Value(int level, int cell, int midi) =>
        cell < 0 || cell >= _cells[level] || midi < MinMidi || midi > MaxMidi ? (byte)0 : _levels[level][cell * Rows + midi - MinMidi];

    /// <summary>The finest level whose cells are at least <paramref name="minCellPx" /> wide at <paramref name="pixelsPerMs" />.</summary>
    public int LevelFor(double pixelsPerMs, double minCellPx = 2)
    {
        for (var level = 0; level < LevelCount; level++)
        {
            if (CellMs(level) * pixelsPerMs >= minCellPx) return level;
        }

        return LevelCount - 1;
    }

    /// <summary>The loudest semitone of a cell, or -1 when it is silent.</summary>
    public int StrongestMidi(int level, int cell)
    {
        var best = -1;
        byte top = 0;
        for (var m = MinMidi; m <= MaxMidi; m++)
        {
            var v = Value(level, cell, m);
            if (v <= top) continue;
            top = v;
            best = m;
        }

        return best;
    }

    private static byte ToByte(float level, float loudest)
    {
        if (level <= 0) return 0;
        var db = DbMath.ToDb((double)level / loudest, FloorDb);
        return (byte)Math.Round(Math.Clamp(1 - db / FloorDb, 0, 1) * 255);
    }
}
