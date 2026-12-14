using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
///     Stores a show-light set into the project (the export dialog's "Generate show lights", the D12 fix and the MCP
///     show-light steps); undo puts the previous set back. <paramref name="allowEmpty" /> lets an edit store an empty set
///     (the last light removed).
/// </summary>
public sealed class SetShowlightsAction(ChartProject project, IReadOnlyList<Showlight> lights, bool allowEmpty = false) : IChartAction, ILinkPolicyAction
{
    private Showlight[] _before = [];

    public LinkPolicy LinkPolicy => LinkPolicy.Retain;

    public bool HasEffect => allowEmpty || lights.Count > 0;

    public void Execute()
    {
        _before = [.. project.Showlights];
        project.Showlights = [.. lights];
    }

    public void Undo() => project.Showlights = [.. _before];
}
