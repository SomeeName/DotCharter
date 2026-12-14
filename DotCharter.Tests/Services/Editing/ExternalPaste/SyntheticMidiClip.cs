namespace DotCharter.Tests.Services.Editing.ExternalPaste;

/// <summary>
///     Builds a small Standard MIDI File in memory, shaped like Guitar Pro's copy:
///     format 1, 480 ticks per quarter, an optional conductor track (tempo and time
///     signature) and one guitar track on one channel with fixed velocity and pitch
///     bends. Synthetic on purpose: no recorded file is checked in.
/// </summary>
internal sealed class SyntheticMidiClip
{
    public const int TicksPerQuarter = 480;

    private readonly List<(long Tick, byte[] Bytes)> _events = [];
    private (int Numerator, int Denominator, double Bpm)? _conductor;

    public SyntheticMidiClip WithConductor(int numerator, int denominator, double bpm)
    {
        _conductor = (numerator, denominator, bpm);
        return this;
    }

    /// <summary>A note at <paramref name="startTick" /> lasting <paramref name="lengthTicks" />.</summary>
    public SyntheticMidiClip Note(int pitch, long startTick, long lengthTicks)
    {
        _events.Add((startTick, [0x90, (byte)pitch, 89]));
        _events.Add((startTick + lengthTicks, [0x80, (byte)pitch, 0]));
        return this;
    }

    /// <summary>A pitch bend of <paramref name="semitones" /> at a range of 2 semitones.</summary>
    public SyntheticMidiClip Bend(long tick, double semitones)
    {
        var value = Math.Clamp((int)Math.Round(semitones / 2 * 8192) + 8192, 0, 16383);
        _events.Add((tick, [0xE0, (byte)(value & 0x7F), (byte)(value >> 7)]));
        return this;
    }

    public byte[] Build()
    {
        var tracks = new List<byte[]>();
        if (_conductor is { } c)
        {
            var mpq = (int)Math.Round(60_000_000 / c.Bpm);
            var log2 = (byte)Math.Log2(c.Denominator);
            tracks.Add(Track([
                (0, [0xFF, 0x58, 0x04, (byte)c.Numerator, log2, 24, 8]),
                (0, [0xFF, 0x51, 0x03, (byte)(mpq >> 16), (byte)(mpq >> 8), (byte)mpq])
            ]));
        }

        // Note-offs sort before note-ons at the same tick, as a sequencer writes them.
        tracks.Add(Track([.. _events.OrderBy(e => e.Tick).ThenBy(e => e.Bytes[0] == 0x90 ? 1 : 0)]));

        var file = new List<byte>();
        file.AddRange("MThd"u8.ToArray());
        file.AddRange(U32(6));
        file.AddRange([0, 1, 0, (byte)tracks.Count, TicksPerQuarter >> 8, TicksPerQuarter & 0xFF]);
        foreach (var track in tracks) file.AddRange(track);
        return [.. file];
    }

    private static byte[] Track(List<(long Tick, byte[] Bytes)> events)
    {
        var body = new List<byte>();
        long last = 0;
        foreach (var (tick, bytes) in events)
        {
            body.AddRange(VarLen(tick - last));
            body.AddRange(bytes);
            last = tick;
        }

        body.AddRange([0, 0xFF, 0x2F, 0]);
        return [.. "MTrk"u8.ToArray(), .. U32(body.Count), .. body];
    }

    private static byte[] U32(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static List<byte> VarLen(long value)
    {
        var bytes = new List<byte> { (byte)(value & 0x7F) };
        while ((value >>= 7) > 0) bytes.Insert(0, (byte)((value & 0x7F) | 0x80));
        return bytes;
    }
}
