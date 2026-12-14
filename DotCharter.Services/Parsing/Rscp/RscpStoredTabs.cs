using System.Globalization;
using System.Xml.Linq;
using DotCharter.Services.Import.GuitarPro;

namespace DotCharter.Services.Parsing.Rscp;

/// <summary><c>dcStoredTabs</c> v1: the tab files the project keeps and which arrangement reads which version and track.</summary>
internal static class RscpStoredTabs
{
    public const string RootElement = "dcStoredTabs";
    private const string Version = "1";

    public static void Read(XDocument doc, ChartProject project)
    {
        var node = doc.Root?.Elements(RootElement).FirstOrDefault(e => (string?)e.Attribute("v") == Version);
        if (node == null) return;
        var tabs = new List<StoredTab>();
        foreach (var tab in node.Elements("tab"))
        {
            var id = (string?)tab.Attribute("id") ?? "";
            if (id.Length == 0) continue;
            var versions = new List<StoredTabVersion>();
            foreach (var version in tab.Elements("version"))
            {
                var file = (string?)version.Attribute("file") ?? "";
                if (file.Length == 0 || !int.TryParse((string?)version.Attribute("n"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) continue;
                _ = DateTime.TryParse((string?)version.Attribute("at"), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var at);
                _ = long.TryParse((string?)version.Attribute("bytes"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes);
                versions.Add(new StoredTabVersion(n, file, at, bytes, (string?)version.Attribute("stripped") == "1"));
            }

            tabs.Add(new StoredTab { Id = id, SourcePath = (string?)tab.Attribute("source") ?? "", Versions = versions });
        }

        var links = new List<TabLink>();
        foreach (var link in node.Elements("link"))
        {
            var tabId = (string?)link.Attribute("tab") ?? "";
            var arrangement = (string?)link.Attribute("arrangementId") ?? "";
            // The first build keyed a link by the arrangement's name: give that arrangement an id now and point the link at it.
            if (arrangement.Length == 0 && (string?)link.Attribute("arrangement") is { Length: > 0 } name &&
                project.Arrangements.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) is { } named)
            {
                arrangement = ProjectTabStore.EnsureId(named);
            }

            if (tabId.Length == 0 || arrangement.Length == 0 ||
                !int.TryParse((string?)link.Attribute("version"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var version) ||
                !int.TryParse((string?)link.Attribute("track"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var track))
            {
                continue;
            }

            links.Add(new TabLink(arrangement, tabId, version, track, (string?)link.Attribute("trackName") ?? ""));
        }

        project.StoredTabs = tabs;
        project.TabLinks = links;
    }

    public static void Write(XElement root, ChartProject project)
    {
        if (project.StoredTabs.Count == 0 && project.TabLinks.Count == 0) return;
        root.Add(new XElement(RootElement, new XAttribute("v", Version),
            project.StoredTabs.Select(tab => new XElement("tab", new XAttribute("id", tab.Id), new XAttribute("source", tab.SourcePath),
                tab.Versions.Select(v => new XElement("version", new XAttribute("n", v.Number), new XAttribute("file", v.File),
                    new XAttribute("at", v.ImportedUtc.ToString("o", CultureInfo.InvariantCulture)), new XAttribute("bytes", v.Bytes),
                    v.AudioStripped ? new XAttribute("stripped", "1") : null)))),
            project.TabLinks.Select(l => new XElement("link", new XAttribute("arrangementId", l.ArrangementId), new XAttribute("tab", l.TabId),
                new XAttribute("version", l.Version), new XAttribute("track", l.TrackId),
                l.TrackName.Length > 0 ? new XAttribute("trackName", l.TrackName) : null))));
    }
}
