using System.Globalization;

namespace DotCharter.Services.State;

/// <summary>A vocal track's name and colour, as the Vocal track settings dialog edits them.</summary>
public sealed record VocalTrackStyle(string Name, byte R, byte G, byte B, byte A)
{
    /// <summary>The style <paramref name="track" /> has now.</summary>
    public static VocalTrackStyle From(VocalTrack track) => new(track.Name, track.ColorR, track.ColorG, track.ColorB, track.ColorA);

    /// <summary>Writes this style to <paramref name="track" />.</summary>
    public void ApplyTo(VocalTrack track)
    {
        track.Name = Name;
        track.ColorR = R;
        track.ColorG = G;
        track.ColorB = B;
        track.ColorA = A;
    }

    /// <summary>The colour as the dialog spells it: <c>#RRGGBB</c>, or <c>#AARRGGBB</c> when not opaque.</summary>
    public string Hex => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    /// <summary>Reads <c>#RRGGBB</c> or <c>#AARRGGBB</c>; false for anything else.</summary>
    public static bool TryParseHex(string hex, out (byte A, byte R, byte G, byte B) color)
    {
        color = (255, 255, 255, 255);
        var digits = hex.Trim().TrimStart('#');
        var value = 0u;
        var readable = digits.Length is 6 or 8 && uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        if (!readable) return false;
        color = digits.Length == 6
            ? ((byte)255, (byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : ((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }
}

/// <summary>The Vocal track settings dialog's Save on an existing track: its name and colour, one undo step.</summary>
public sealed class SetVocalTrackStyleAction(VocalTrack track, VocalTrackStyle before, VocalTrackStyle after) : IChartAction, ILinkPolicyAction
{
    /// <summary>Linked measures: cannot change linked content in beats.</summary>
    public LinkPolicy LinkPolicy => LinkPolicy.Retain;

    public bool HasEffect => before != after;

    public void Execute() => after.ApplyTo(track);

    public void Undo() => before.ApplyTo(track);
}

/// <summary>Takes a vocal track out of the project; undo puts it back at the same place with its lyrics.</summary>
public sealed class RemoveVocalTrackAction(IList<VocalTrack> tracks, VocalTrack track) : IChartAction, ILinkPolicyAction
{
    private int _index = -1;

    /// <summary>Linked measures: cannot change linked content in beats.</summary>
    public LinkPolicy LinkPolicy => LinkPolicy.Retain;

    public void Execute()
    {
        _index = tracks.IndexOf(track);
        if (_index >= 0) tracks.RemoveAt(_index);
    }

    public void Undo()
    {
        if (_index >= 0) tracks.Insert(Math.Min(_index, tracks.Count), track);
    }
}
