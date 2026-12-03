using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Tones;

/// <summary>Writes one tone to a file DLC Builder and the Toolkit read (the inverse of <see cref="ToneFileImport" />).</summary>
public static class ToneFileExport
{
    public const string JsonExtension = ".tone2014.json";
    public const string XmlExtension = ".tone2014.xml";

    /// <summary>
    ///     An <c>.xml</c> name gets the Toolkit's XML, anything else the tone JSON; a name with neither
    ///     extension gets <see cref="JsonExtension" />. Returns the path written.
    /// </summary>
    public static async Task<string> WriteAsync(string path, string json, CancellationToken cancellationToken = default)
    {
        var xml = path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
        if (!xml && !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += JsonExtension;
        var text = json;
        if (xml)
        {
            if (!RsToneJsonParser.TryParse(json, out var tone) || tone is null) throw new FormatException("The tone's body cannot be read.");
            text = RsToneXmlWriter.Write(tone);
        }

        await AtomicFile.WriteAllTextAsync(path, text, cancellationToken).ConfigureAwait(false);
        return path;
    }
}
