using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.Views.Editor.InspectorV2;

/// <summary>
///     Keeps the Inspector's scroll position when the selection changes. Each page scroller remembers where it stood
///     for each rail area and selection kind (nothing, a note, a chord, several sounds): clicking the next chord while
///     Technique is in view keeps Technique in view, even though the page is rebuilt for the new chord and shrinks for a
///     moment on the way. A kind that was never scrolled starts at the top. Only the page's vertical position is kept;
///     the scrollers inside lists and the sideways strips move as they always did. The kept position is only put back
///     after a selection or area change, until the user next touches the Inspector: a list whose height is an estimate
///     changes that height on every wheel notch, and putting the old position back then undid the user's scroll.
/// </summary>
public sealed class InspectorScrollMemory
{
    private readonly Control _root;
    private readonly ConditionalWeakTable<ScrollViewer, Memory> _memory = [];
    private InspectorViewModel? _vm;
    private InspectorSoundViewModel? _sound;
    private bool _restoring;
    private bool _puttingBack;

    public InspectorScrollMemory(Control root)
    {
        _root = root;
        root.AddHandler(ScrollViewer.ScrollChangedEvent, OnScrollChanged);
        root.AddHandler(InputElement.PointerWheelChangedEvent, OnUserInput, RoutingStrategies.Tunnel, true);
        root.AddHandler(InputElement.PointerPressedEvent, OnUserInput, RoutingStrategies.Tunnel, true);
        root.AddHandler(InputElement.KeyDownEvent, OnUserInput, RoutingStrategies.Tunnel, true);
    }

    /// <summary>The area and the selection kind the positions are kept for.</summary>
    public (int Area, SoundKind Kind) Key => (_vm?.SelectedTabIndex ?? 0, _sound?.Kind ?? SoundKind.None);

    /// <summary>Follows <paramref name="vm" />'s area and selection kind; null stops following.</summary>
    public void Watch(InspectorViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        _vm?.PropertyChanged -= OnInspectorChanged;
        _sound?.PropertyChanged -= OnSoundChanged;
        _vm = vm;
        _sound = vm?.SoundV2.Sound;
        _vm?.PropertyChanged += OnInspectorChanged;
        _sound?.PropertyChanged += OnSoundChanged;
    }

    private void OnInspectorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InspectorViewModel.SelectedTabIndex)) RestoreLater();
    }

    private void OnSoundChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InspectorSoundViewModel.Kind)) RestoreLater();
    }

    /// <summary>The user scrolls, clicks or types: from now on the page stays where they put it, whatever its height does.</summary>
    private void OnUserInput(object? sender, RoutedEventArgs e) => _puttingBack = false;

    /// <summary>The kind or the area changed: once the new page is laid out, every page scroller goes where it stood for it.</summary>
    private void RestoreLater() => Dispatcher.UIThread.Post(() =>
    {
        _puttingBack = true;
        foreach (var scroller in _root.GetVisualDescendants().OfType<ScrollViewer>().Where(IsPage)) Restore(scroller, Key);
    }, DispatcherPriority.Loaded);

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_restoring || e.Source is not ScrollViewer scroller || !IsPage(scroller)) return;
        var memory = _memory.GetOrCreateValue(scroller);
        var key = Key;
        if (memory.Key != key)
        {
            Restore(scroller, key);
            return;
        }
        // Right after a selection or area change, a page that shrank or grew under the kept position is put back. Any
        // other change is the user's scroll and becomes the kept position.
        var resized = e.ExtentDelta != default || e.ViewportDelta != default;
        if (_puttingBack && resized && memory.Offsets.TryGetValue(key, out var y) && Math.Abs(scroller.Offset.Y - y) > 0.5) Restore(scroller, key);
        else if (!_puttingBack || !resized) memory.Offsets[key] = scroller.Offset.Y;
    }

    private void Restore(ScrollViewer scroller, (int, SoundKind) key)
    {
        var memory = _memory.GetOrCreateValue(scroller);
        memory.Key = key;
        _puttingBack = true;
        var y = memory.Offsets.GetValueOrDefault(key);
        if (Math.Abs(scroller.Offset.Y - y) <= 0.5) return;
        _restoring = true;
        try
        {
            scroller.Offset = new Vector(scroller.Offset.X, y);
        }
        finally
        {
            _restoring = false;
        }
    }

    /// <summary>A scroller a view declares for its page (not one inside a list's template) that scrolls up and down.</summary>
    private static bool IsPage(ScrollViewer scroller) =>
        scroller.TemplatedParent is null && scroller.VerticalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;

    private sealed class Memory
    {
        public (int, SoundKind)? Key { get; set; }

        public Dictionary<(int, SoundKind), double> Offsets { get; } = [];
    }
}
