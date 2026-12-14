using System.Text;

namespace DotCharter.Tests.Services.Import.Audio;

/// <summary>
///     Synthetic MP3 header bytes for the encoder-delay parse: a LAME info frame, or an ID3v2.3
///     tag holding an iTunes <c>iTunSMPB</c> comment. No audio, no encoder needed.
/// </summary>
internal static class Mp3TagFixture
{
    /// <summary>One MPEG-1 Layer III 44.1 kHz joint-stereo "Info" frame with a LAME tag.</summary>
    public static byte[] LameInfoFrame(int delay, int padding, uint frames)
    {
        var frame = new byte[417];
        frame[0] = 0xFF;
        frame[1] = 0xFB; // MPEG-1, Layer III, no CRC
        frame[2] = 0x90; // 128 kb/s, 44.1 kHz, no padding
        frame[3] = 0x44; // joint stereo: 32 bytes of side info, so the tag sits at 36
        const int xing = 36;
        Encoding.ASCII.GetBytes("Info").CopyTo(frame, xing);
        frame[xing + 7] = 0x0F; // frames, bytes, TOC and quality present
        WriteBe32(frame, xing + 8, frames);
        var lame = xing + 8 + 4 + 4 + 100 + 4;
        Encoding.ASCII.GetBytes("LAME3.100").CopyTo(frame, lame);
        frame[lame + 21] = (byte)(delay >> 4);
        frame[lame + 22] = (byte)(((delay & 0x0F) << 4) | (padding >> 8));
        frame[lame + 23] = (byte)(padding & 0xFF);
        return frame;
    }

    /// <summary>A plain MPEG-1 Layer III frame header with no info tag, padded to a frame.</summary>
    public static byte[] PlainFrame()
    {
        var frame = new byte[417];
        frame[0] = 0xFF;
        frame[1] = 0xFB;
        frame[2] = 0x90;
        frame[3] = 0x44;
        return frame;
    }

    /// <summary>An ID3v2.3 tag whose only frame is the iTunes gapless comment.</summary>
    public static byte[] ItunSmpbTag(int delay, int padding, long length)
    {
        var value = $" 00000000 {delay:X8} {padding:X8} {length:X16} 00000000 00000000";
        var body = new List<byte> { 0 }; // ISO-8859-1
        body.AddRange("eng"u8.ToArray());
        body.AddRange(Encoding.ASCII.GetBytes("iTunSMPB"));
        body.Add(0);
        body.AddRange(Encoding.ASCII.GetBytes(value));

        var frame = new List<byte>();
        frame.AddRange("COMM"u8.ToArray());
        var size = new byte[4];
        WriteBe32(size, 0, (uint)body.Count);
        frame.AddRange(size);
        frame.AddRange([0, 0]);
        frame.AddRange(body);

        var tag = new List<byte> { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0 };
        var total = frame.Count;
        tag.AddRange([(byte)((total >> 21) & 0x7F), (byte)((total >> 14) & 0x7F), (byte)((total >> 7) & 0x7F), (byte)(total & 0x7F)]);
        tag.AddRange(frame);
        return [.. tag];
    }

    private static void WriteBe32(byte[] b, int at, uint v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }
}
