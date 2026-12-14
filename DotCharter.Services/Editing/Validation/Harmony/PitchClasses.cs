namespace DotCharter.Services.Editing.Validation.Harmony;

/// <summary>
///     Pitch classes (C = 0 up to B = 11) and sets of them, kept as 12-bit masks so a chord's tones are one int. The shared
///     ground of the harmony checks: the bass against the guitar's chord (D132) and notes outside the key (D133).
/// </summary>
public static class PitchClasses
{
    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    /// <summary>The pitch class of a MIDI note.</summary>
    public static int Of(int midi) => ((midi % 12) + 12) % 12;

    public static int Bit(int pitchClass) => 1 << Of(pitchClass);

    public static bool Has(int mask, int pitchClass) => (mask & Bit(pitchClass)) != 0;

    public static string Name(int pitchClass) => Names[Of(pitchClass)];

    /// <summary>The names of a set's pitch classes, from C up, e.g. "C E G".</summary>
    public static string Describe(int mask) =>
        string.Join(" ", Enumerable.Range(0, 12).Where(pc => Has(mask, pc)).Select(Name));

    /// <summary>
    ///     The root a chord name spells: its first letter A-G with an optional sharp or flat ("F#m7" is F#, "Bb" is A#).
    ///     Null when the name does not start with a note letter.
    /// </summary>
    public static int? RootOfName(string? name) => string.IsNullOrWhiteSpace(name) ? null : NoteAt(name.Trim(), 0);

    /// <summary>The bass note after a slash in a chord name ("C/G" is G), or null.</summary>
    public static int? SlashBassOfName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var slash = name.LastIndexOf('/');
        return slash < 0 ? null : NoteAt(name, slash + 1);
    }

    private static int? NoteAt(string text, int index)
    {
        if (index >= text.Length) return null;
        int? natural = char.ToUpperInvariant(text[index]) switch
        {
            'C' => 0,
            'D' => 2,
            'E' => 4,
            'F' => 5,
            'G' => 7,
            'A' => 9,
            'B' => 11,
            _ => null
        };
        if (natural is not { } pc) return null;
        if (index + 1 >= text.Length) return pc;
        return text[index + 1] switch
        {
            '#' => Of(pc + 1),
            'b' => Of(pc - 1),
            _ => pc
        };
    }
}
