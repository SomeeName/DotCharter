using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace DotCharter.Services.Import.Audio;

/// <summary>
///     What the engine's MP3 reader cuts off the front (and the end) of an MP3 so it starts
///     where the original audio started.
/// </summary>
/// <param name="SkipFrames">Frames dropped from the front of the Windows Media decode.</param>
/// <param name="LengthFrames">The song's real length in frames, or -1 when the file does not say.</param>
/// <param name="SampleRate">The MP3's sample rate.</param>
public sealed record Mp3PrimingInfo(int SkipFrames, long LengthFrames, int SampleRate)
{
    /// <summary>How much the engine drops from the front, in ms: how much earlier the song plays than a decode that keeps it.</summary>
    public double SkipMs => SkipFrames * 1000.0 / SampleRate;
}

/// <summary>
///     Reads an MP3's encoder delay the way the native engine does.
/// </summary>
/// <remarks>
///     The engine decodes an MP3 with Windows Media, which plays the LAME info frame as
///     one frame of silence and keeps the encoder's priming: 1,729 samples late at 44.1 kHz.
///     The engine drops that lead itself (<c>Mp3Priming.h</c> in the native engine); this is
///     the same parse in C#, for the one-time shift of charts timed against a decode that
///     kept it. Change both together.
///     <list type="bullet">
///         <item>
///             A LAME/Xing tag with the encoder delay: skip = the info frame + the delay + 1.
///             Measured: 1,729 at 32, 44.1 and 48 kHz, 1,153 at 22.05 kHz.
///         </item>
///         <item>
///             An iTunes <c>iTunSMPB</c> comment, whose delay counts the decoder's 529
///             samples as ffmpeg does: skip = the info frame, if any, + the delay - 528.
///         </item>
///         <item>An info frame with no delay in it: skip the info frame alone.</item>
///     </list>
///     Anything else (no info frame, no iTunSMPB) is left as it was: the file does not say
///     where its audio starts.
/// </remarks>
public static class Mp3Priming
{
    /// <summary>The decoder delay Windows Media already removes itself (ffmpeg counts 529).</summary>
    private const int WindowsMediaDecoderDelay = 528;

    private const int MaxHeaderBytes = 4096;

    /// <summary>The priming the engine drops from <paramref name="path" />, or null when it drops nothing.</summary>
    public static Mp3PrimingInfo? Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Read(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The priming in an MP3 read from the start of <paramref name="stream" />, or null.</summary>
    public static Mp3PrimingInfo? Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Smpb? smpb = null;
        var head = new byte[10];
        if (ReadFully(stream, head) < 10) return null;

        long audioStart = 0;
        if (head[0] == 'I' && head[1] == 'D' && head[2] == '3')
        {
            var size = SyncSafe(head, 6);
            if (size < 0) return null;
            var footer = (head[5] & 0x10) != 0 ? 10 : 0;
            var tag = new byte[Math.Min(size, 1 << 20)];
            ReadFully(stream, tag);
            smpb = FindItunSmpb(head[3], head[5], tag);
            audioStart = 10 + size + footer;
        }

        stream.Position = audioStart;
        var frame = new byte[MaxHeaderBytes];
        var got = ReadFully(stream, frame);
        var at = 0;
        while (at < got && frame[at] == 0) at++;
        return Parse(frame.AsSpan(at, got - at), smpb);
    }

    private static Mp3PrimingInfo? Parse(ReadOnlySpan<byte> f, Smpb? smpb)
    {
        if (FrameHeader.Read(f) is not { } header) return null;
        var tag = InfoTag.Read(f, header.InfoTagOffset);
        var infoFrame = tag.Present ? header.FrameSamples : 0;
        if (tag.Delay is { } delay)
        {
            var length = tag.Frames > 0 ? tag.Frames * header.FrameSamples - delay - tag.Padding : -1;
            return new Mp3PrimingInfo(infoFrame + delay + 1, length > 0 ? length : -1, header.Rate);
        }

        if (smpb is { } s)
        {
            var skip = Math.Max(0, infoFrame + s.Delay - WindowsMediaDecoderDelay);
            return skip > 0 ? new Mp3PrimingInfo(skip, s.Length > 0 ? s.Length : -1, header.Rate) : null;
        }

        return tag.Present ? new Mp3PrimingInfo(infoFrame, -1, header.Rate) : null;
    }

    /// <summary>The first frame's header: its rate, samples per frame and where an info tag would sit.</summary>
    private readonly record struct FrameHeader(int Rate, int FrameSamples, int InfoTagOffset)
    {
        public static FrameHeader? Read(ReadOnlySpan<byte> f)
        {
            if (f.Length < 4 || f[0] != 0xFF || (f[1] & 0xE0) != 0xE0) return null;
            var version = (f[1] >> 3) & 3; // 0 = MPEG 2.5, 2 = MPEG 2, 3 = MPEG 1
            var layer = (f[1] >> 1) & 3; // 1 = Layer III
            var bitrate = f[2] >> 4;
            var rateIndex = (f[2] >> 2) & 3;
            if (version == 1 || layer != 1 || bitrate is 0 or 15 || rateIndex == 3) return null;

            var mpeg1 = version == 3;
            var rate = (rateIndex switch { 0 => 44100, 1 => 48000, _ => 32000 }) >> (mpeg1 ? 0 : version == 2 ? 1 : 2);
            var mono = f[3] >> 6 == 3;
            var sideInfo = mpeg1 ? mono ? 17 : 32 : mono ? 9 : 17;
            return new FrameHeader(rate, mpeg1 ? 1152 : 576, 4 + sideInfo);
        }
    }

    /// <summary>A Xing/Info tag and the LAME extension after it.</summary>
    private readonly record struct InfoTag(bool Present, long Frames, int? Delay, int Padding)
    {
        public static InfoTag Read(ReadOnlySpan<byte> f, int at)
        {
            if (f.Length < at + 8 || !(f.Slice(at, 4).SequenceEqual("Xing"u8) || f.Slice(at, 4).SequenceEqual("Info"u8)))
                return default;

            var flags = BinaryPrimitives.ReadUInt32BigEndian(f.Slice(at + 4));
            var p = at + 8;
            long frames = -1;
            if ((flags & 1) != 0 && f.Length >= p + 4) frames = BinaryPrimitives.ReadUInt32BigEndian(f.Slice(p));
            p += ((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 100 : 0) + ((flags & 8) != 0 ? 4 : 0);
            if (f.Length < p + 24 || !IsLameEncoder(f.Slice(p, 4))) return new InfoTag(true, frames, null, 0);
            return new InfoTag(true, frames, (f[p + 21] << 4) | (f[p + 22] >> 4), ((f[p + 22] & 0x0F) << 8) | f[p + 23]);
        }
    }

    private static bool IsLameEncoder(ReadOnlySpan<byte> name) =>
        name.SequenceEqual("LAME"u8) || name.SequenceEqual("Lavf"u8) || name.SequenceEqual("Lavc"u8);

    private readonly record struct Smpb(int Delay, long Length);

    /// <summary>The iTunSMPB comment in an ID3v2.2/2.3/2.4 tag body, or null.</summary>
    private static Smpb? FindItunSmpb(byte major, byte flags, byte[] tag)
    {
        // Unsynchronised or extended-header tags are rare enough to read as "no comment".
        if (major is < 2 or > 4 || (flags & 0xC0) != 0) return null;
        var idLength = major == 2 ? 3 : 4;
        var headerLength = major == 2 ? 6 : 10;
        var at = 0;
        while (at + headerLength <= tag.Length && tag[at] != 0)
        {
            var size = major switch
            {
                2 => (tag[at + 3] << 16) | (tag[at + 4] << 8) | tag[at + 5],
                3 => (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(tag.AsSpan(at + 4)), int.MaxValue),
                _ => SyncSafe(tag, at + 4)
            };
            if (size <= 0 || at + headerLength + size > tag.Length) return null;
            var id = Encoding.ASCII.GetString(tag, at, idLength);
            if (id is "COM" or "COMM" && size <= 1024 &&
                ParseComment(tag.AsSpan(at + headerLength, size)) is { } smpb)
            {
                return smpb;
            }

            at += headerLength + size;
        }

        return null;
    }

    private static Smpb? ParseComment(ReadOnlySpan<byte> body)
    {
        if (body.Length < 5) return null;
        var wide = body[0] is 1 or 2;
        var text = Ascii(body[4..], wide);
        var split = text.IndexOf('\0');
        if (split < 0 || text[..split] != "iTunSMPB") return null;

        var fields = text[(split + 1)..].Split([' ', '\0'], StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 4) return null;
        var parsed = int.TryParse(fields[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var delay) &
                     long.TryParse(fields[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var length);
        return parsed ? new Smpb(delay, length) : null;
    }

    /// <summary>The ASCII characters of a Latin-1, UTF-8 or UTF-16 comment, with its terminators kept as NULs.</summary>
    private static string Ascii(ReadOnlySpan<byte> bytes, bool wide)
    {
        var sb = new StringBuilder(bytes.Length);
        if (!wide)
        {
            foreach (var b in bytes) sb.Append((char)b);
            return sb.ToString();
        }

        // UTF-16 with a BOM per string: keep each code unit's ASCII byte, drop the BOMs.
        var bigEndian = false;
        for (var i = 0; i + 1 < bytes.Length; i += 2)
        {
            if (bytes[i] == 0xFF && bytes[i + 1] == 0xFE) { bigEndian = false; continue; }
            if (bytes[i] == 0xFE && bytes[i + 1] == 0xFF) { bigEndian = true; continue; }
            sb.Append((char)(bigEndian ? bytes[i + 1] : bytes[i]));
        }

        return sb.ToString();
    }

    private static int SyncSafe(byte[] b, int at)
    {
        if (((b[at] | b[at + 1] | b[at + 2] | b[at + 3]) & 0x80) != 0) return -1;
        return (b[at] << 21) | (b[at + 1] << 14) | (b[at + 2] << 7) | b[at + 3];
    }

    private static int ReadFully(Stream stream, byte[] buffer)
    {
        var total = 0;
        int read;
        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0) total += read;
        return total;
    }
}
