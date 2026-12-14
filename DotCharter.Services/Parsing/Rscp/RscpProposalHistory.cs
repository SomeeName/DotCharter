using System.Globalization;
using System.Xml.Linq;
using ChartProject = DotCharter.Core.Domain.Project.ChartProject;
using ProposalActor = DotCharter.Core.Domain.Project.ProposalActor;
using ProposalHistoryEntry = DotCharter.Core.Domain.Project.ProposalHistoryEntry;
using ProposalOutcome = DotCharter.Core.Domain.Project.ProposalOutcome;

namespace DotCharter.Services.Parsing.Rscp;

/// <summary>
///     The <c>.dcproj</c> spelling of <see cref="ChartProject.ProposalHistory" />: a root <c>&lt;dcProposalHistory&gt;</c>
///     holding one <c>&lt;dcProposal id title created status at by /&gt;</c> per finished proposal, absent when there is
///     none so every other chart stays byte-identical. Optional on read: an older project has none and opens as before. A
///     child missing its id, or with a status or time this build cannot read, is dropped; only the newest
///     <see cref="ProposalHistoryEntry.MaxEntries" /> are kept.
/// </summary>
internal static class RscpProposalHistory
{
    public const string RootElement = "dcProposalHistory";
    public const string ItemElement = "dcProposal";

    public static void Write(XElement root, ChartProject project)
    {
        if (project.ProposalHistory.Count == 0) return;
        var node = new XElement(RootElement);
        foreach (var entry in project.ProposalHistory)
        {
            node.Add(new XElement(ItemElement,
                new XAttribute("id", entry.Id),
                new XAttribute("title", entry.Title),
                new XAttribute("created", Time(entry.Created)),
                new XAttribute("status", entry.Status.ToString().ToLowerInvariant()),
                new XAttribute("at", Time(entry.At)),
                new XAttribute("by", entry.By == ProposalActor.Mcp ? "mcp" : "charter")));
        }

        root.Add(node);
    }

    public static void Parse(XElement? node, ChartProject project)
    {
        if (node == null) return;
        foreach (var item in node.Elements(ItemElement))
        {
            var id = item.Attribute("id")?.Value;
            if (string.IsNullOrEmpty(id)) continue;
            if (!Enum.TryParse<ProposalOutcome>(item.Attribute("status")?.Value, ignoreCase: true, out var status) ||
                !Enum.IsDefined(status))
            {
                continue;
            }

            if (TimeOf(item.Attribute("created")?.Value) is not { } created || TimeOf(item.Attribute("at")?.Value) is not { } at) continue;
            var by = item.Attribute("by")?.Value == "mcp" ? ProposalActor.Mcp : ProposalActor.Charter;
            ProposalHistoryEntry.Record(project, new ProposalHistoryEntry(id, item.Attribute("title")?.Value ?? "", created, status, at, by));
        }
    }

    private static string Time(DateTimeOffset at) => at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset? TimeOf(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
}
