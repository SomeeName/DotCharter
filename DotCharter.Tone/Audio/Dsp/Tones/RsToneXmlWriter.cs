using System.Globalization;
using System.Xml.Linq;

namespace DotCharter.Tone.Audio.Dsp.Tones;

/// <summary>
///     Serializes an <see cref="RsTone" /> as the Toolkit's <c>Tone2014</c> DataContract XML, which DLC Builder
///     reads too. A DataContract reader takes elements in alphabetical order, so the order here is the format.
///     Inverse of the XML half of <see cref="RsToneFileReader" />. Pure and invariant-culture.
/// </summary>
public static class RsToneXmlWriter
{
    private static readonly XNamespace Ns = "http://schemas.datacontract.org/2004/07/RocksmithToolkitLib.DLCPackage.Manifest2014.Tone";
    private static readonly XNamespace Arrays = "http://schemas.microsoft.com/2003/10/Serialization/Arrays";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    public static string Write(RsTone tone)
    {
        var root = new XElement(Ns + "Tone2014", new XAttribute(XNamespace.Xmlns + "i", Xsi.NamespaceName),
            new XElement(Ns + "GearList",
                Gear("Amp", "Amps", tone.Amp),
                Gear("Cabinet", "Cabinets", tone.Cabinet),
                Slots("PostPedal", "Pedals", tone.PostPedals),
                Slots("PrePedal", "Pedals", tone.PrePedals),
                Slots("Rack", "Racks", tone.Racks)),
            new XElement(Ns + "IsCustom", true),
            new XElement(Ns + "Key", tone.Key),
            new XElement(Ns + "Name", tone.Name),
            new XElement(Ns + "NameSeparator", RsToneJsonWriter.DefaultNameSeparator),
            new XElement(Ns + "SortOrder", Number(tone.SortOrder ?? 0)),
            new XElement(Ns + "ToneDescriptors", new XAttribute(XNamespace.Xmlns + "a", Arrays.NamespaceName),
                tone.ToneDescriptors.Select(d => new XElement(Arrays + "string", d))),
            new XElement(Ns + "Volume", Number(tone.VolumeDb)));
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + root;
    }

    private static IEnumerable<XElement> Slots(string prefix, string type, IReadOnlyList<RsPedal> pedals) =>
        Enumerable.Range(1, 4).Select(i => pedals.FirstOrDefault(p => p.SlotIndex == i) is { } pedal
            ? Gear(prefix + Number(i), type, pedal)
            : Nil(prefix + Number(i)));

    private static XElement Gear(string slot, string type, RsGear gear) => new(Ns + slot,
        string.IsNullOrEmpty(gear.Category) ? Nil("Category") : new XElement(Ns + "Category", gear.Category),
        new XElement(Ns + "KnobValues", new XAttribute(XNamespace.Xmlns + "a", Arrays.NamespaceName),
            gear.KnobValues.Select(k => new XElement(Arrays + "KeyValueOfstringfloat",
                new XElement(Arrays + "Key", k.Key), new XElement(Arrays + "Value", Number(k.Value))))),
        new XElement(Ns + "PedalKey", gear.GearKey),
        Nil("Skin"),
        Nil("SkinIndex"),
        new XElement(Ns + "Type", type));

    private static XElement Nil(string name) => new(Ns + name, new XAttribute(Xsi + "nil", true));

    private static string Number(float value) => value.ToString(CultureInfo.InvariantCulture);
}
