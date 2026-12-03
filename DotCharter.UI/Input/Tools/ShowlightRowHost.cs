using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.Input.Tools;

/// <summary>
///     What the SHOWLIGHTS row works on: the open project, the editor, and the way to open the
///     Showlights editor, either on one cue's exact position or (null) on the playhead.
///     The window supplies it (<see cref="ShowlightRowInteraction" />); tests supply their own.
/// </summary>
public sealed record ShowlightRowHost(ChartProject? Project, ChartEditorViewModel Editor, Action<FractionalPosition?> OpenEditor);
