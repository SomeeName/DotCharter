using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Controls;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Panels;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The bend presets as one picker, in the order of <see cref="BendEditorViewModel.BendPreset" /> ("No bend" first).
///     Picking stages the curve like the preset buttons do; the picker shows the curve's preset as it changes, and is
///     off while no curve can be edited. Its data context is the Inspector's view model.
/// </summary>
public partial class InspectorV3BendPicker : UserControl
{
    private StagedBendsViewModel? _bends;
    private bool _quiet;

    public InspectorV3BendPicker() => InitializeComponent();

    /// <summary>The picked preset's index, for tests.</summary>
    public int Picked => V3BendPick.SelectedIndex;

    /// <summary>Picks a preset as the user would.</summary>
    public void Pick(int index) => V3BendPick.SelectedIndex = index;

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow((DataContext as InspectorViewModel)?.Staged.Bends);
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (VisualRoot is not null) Follow((DataContext as InspectorViewModel)?.Staged.Bends);
    }

    private void Follow(StagedBendsViewModel? bends)
    {
        _bends?.PropertyChanged -= OnBendsChanged;
        _bends = bends;
        _bends?.PropertyChanged += OnBendsChanged;
        Show();
    }

    private void OnBendsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StagedBendsViewModel.PresetName) or nameof(StagedBendsViewModel.Editor) or "" or null) Show();
    }

    private void Show()
    {
        _quiet = true;
        try
        {
            var editor = _bends?.Editor;
            V3BendPick.IsEnabled = editor is not null;
            V3BendPick.SelectedIndex = editor is null ? 0 : (int)editor.ActivePreset;
        }
        finally
        {
            _quiet = false;
        }
    }

    private void OnPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_quiet || _bends?.Editor is not { } editor || V3BendPick.SelectedIndex < 0) return;
        if ((int)editor.ActivePreset == V3BendPick.SelectedIndex) return;
        ICommand command = (BendEditorViewModel.BendPreset)V3BendPick.SelectedIndex switch
        {
            BendEditorViewModel.BendPreset.Bend => editor.PresetBendCommand,
            BendEditorViewModel.BendPreset.Release => editor.PresetReleaseCommand,
            BendEditorViewModel.BendPreset.BendRelease => editor.PresetBendReleaseCommand,
            BendEditorViewModel.BendPreset.Hold => editor.PresetHoldCommand,
            BendEditorViewModel.BendPreset.Prebend => editor.PresetPrebendCommand,
            BendEditorViewModel.BendPreset.PrebendBend => editor.PresetPrebendBendCommand,
            BendEditorViewModel.BendPreset.PrebendRelease => editor.PresetPrebendReleaseCommand,
            _ => editor.ResetCommand
        };
        command.Execute(null);
    }
}
