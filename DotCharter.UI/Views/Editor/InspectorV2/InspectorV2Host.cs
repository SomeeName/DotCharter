using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Diagnostics;

namespace DotCharter.UI.Views.Editor.InspectorV2;

/// <summary>
///     Hosts the Inspector v2 layouts. Only the layout on screen is built, the first time it is shown, and then
///     kept, so going back to a layout is an <c>IsVisible</c> flip and keeps what is staged (every layout binds the
///     same view model, handed down from the host's own DataContext and never inherited from above it), and a switch
///     from Classic pays for one layout, not eight. The kept hidden layouts are handed to the prewarmer. Keys pressed inside go to <see cref="InspectorSoundViewModel.HandleKey" />.
/// </summary>
public sealed class InspectorV2Host : Panel
{
    public static readonly StyledProperty<InspectorLayoutOption?> ActiveProperty =
        AvaloniaProperty.Register<InspectorV2Host, InspectorLayoutOption?>(nameof(Active));

    private readonly List<(InspectorLayoutOption Option, Control View)> _views = [];
    private InspectorSoundViewModel? _sound;

    public InspectorLayoutOption? Active
    {
        get => GetValue(ActiveProperty);
        set => SetValue(ActiveProperty, value);
    }

    /// <summary>The layout on screen: the picked one, or its dock's A layout with several sounds or none selected in C
    ///     and D (the design flows those states as A does; B puts each section in a tab) and for a single note in side C
    ///     and D, whose note the design lays out as A's sections (side C stands its board upright).</summary>
    public InspectorLayoutOption Shown
    {
        get
        {
            var picked = Active ?? InspectorLayoutViews.Options[0];
            var asA = _sound is { IsMulti: true } or { IsNothing: true } && picked.Key != "B"
                      || _sound is { IsNote: true } && picked is { Dock: InspectorDock.Side, Key: "C" or "D" };
            return !asA ? picked : InspectorLayoutViews.Options.FirstOrDefault(o => o.Dock == picked.Dock && o.Key == "A") ?? picked;
        }
    }

    /// <summary>The view of <paramref name="option" />, or null while it has never been shown; for tests.</summary>
    public Control? ViewOf(InspectorLayoutOption option) => _views.FirstOrDefault(v => v.Option == option).View;

    /// <summary>How many layouts are built so far.</summary>
    public int BuiltCount => _views.Count;

    public IReadOnlyList<Control> HiddenSurfaces() => _views.Where(v => !v.View.IsVisible).Select(v => v.View).ToList();

    /// <summary>Builds the layout on screen if it is not built yet. The first measure does it, and so does the
    ///     prewarm through <c>InspectorView.HiddenSurfaces()</c>, so the user's layout is ready before the Note tab
    ///     is clicked.</summary>
    public void EnsureShownBuilt()
    {
        var shown = Shown;
        if (ViewOf(shown) is not null) return;
        var layout = InspectorLayoutViews.All.First(l => l.Option == shown);
        Control view = null!;
        SurfaceShowTiming.Measure($"Inspector v2 layout {shown.Dock} {shown.Key}", () => view = layout.Create());
        // Never inherited: a layout binds only a Sound view model (OnDataContextChanged), so a host
        // placed under another view model (the shell's, before its own context arrives) binds nothing.
        view.DataContext = _sound;
        _views.Add((shown, view));
        Children.Add(view);
        ShowLayout();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureShownBuilt();
        return base.MeasureOverride(availableSize);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActiveProperty) ShowLayout();
    }

    // A layout not built yet is built on the next measure (EnsureShownBuilt), so a binding that arrives in steps
    // (DataContext, then Active) builds only the layout it ends on.
    private void ShowLayout()
    {
        var shown = Shown;
        if (ViewOf(shown) is null) InvalidateMeasure();
        foreach (var (option, view) in _views) view.IsVisible = option == shown;
        var upright = Active is { Dock: InspectorDock.Side, Key: "C" };
        if (ViewOf(shown) is { } on)
            foreach (var note in on.GetLogicalDescendants().OfType<DotCharter.UI.Views.Editor.InspectorV3.InspectorV3NoteView>()) note.IsUpright = upright;
    }

    private void OnSoundChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InspectorSoundViewModel.Kind)) ShowLayout();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        var sound = DataContext as InspectorSoundViewModel;
        _sound?.PropertyChanged -= OnSoundChanged;
        _sound = sound;
        _sound?.PropertyChanged += OnSoundChanged;
        foreach (var (_, view) in _views) view.DataContext = sound;
        ShowLayout();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not InspectorSoundViewModel vm || e.Source is TextBox) return;
        if (InspectorV2Keys.Map(e.Key, e.KeyModifiers) is not var (key, digit)) return;
        e.Handled = vm.HandleKey(key, digit, e.KeyModifiers.HasFlag(KeyModifiers.Control), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
    }

    // "?" is read from the typed text, so it works on every keyboard layout (Shift+ß on a German one).
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || DataContext is not InspectorSoundViewModel vm || e.Source is TextBox) return;
        if (InspectorV2Keys.MapText(e.Text) is { } key) e.Handled = vm.HandleKey(key);
    }
}

/// <summary>Maps a platform key onto the Sound view's keys; null when it has none.</summary>
public static class InspectorV2Keys
{
    public static (SoundKey Key, int Digit)? Map(Key key, KeyModifiers modifiers) => key switch
    {
        >= Key.D0 and <= Key.D9 when !modifiers.HasFlag(KeyModifiers.Shift) => (SoundKey.Digit, key - Key.D0),
        >= Key.NumPad0 and <= Key.NumPad9 => (SoundKey.Digit, key - Key.NumPad0),
        Key.Up => (SoundKey.Up, 0),
        Key.Down => (SoundKey.Down, 0),
        Key.Left => (SoundKey.Left, 0),
        Key.Right => (SoundKey.Right, 0),
        Key.X => (SoundKey.X, 0),
        Key.F => (SoundKey.F, 0),
        Key.T => (SoundKey.T, 0),
        Key.M => (SoundKey.M, 0),
        Key.H => (SoundKey.H, 0),
        Key.P => (SoundKey.P, 0),
        Key.Enter => (SoundKey.Enter, 0),
        Key.Escape => (SoundKey.Escape, 0),
        _ => null
    };

    /// <summary>Maps typed text onto the Sound view's keys: "?" shows or hides the shortcut list.</summary>
    public static SoundKey? MapText(string? text) => text == "?" ? SoundKey.Help : null;
}
