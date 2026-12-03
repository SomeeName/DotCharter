using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using DotCharter.Presentation.Navigation;
using DotCharter.UI.Views.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI.Views.Shell;

/// <summary>
///     The tab strip's content inside a screen: one realized child per
///     contract, shown by an <c>IsVisible</c> flip, with no back stack.
/// </summary>
/// <remarks>
///     <para>
///         Declared in a screen's XAML and bound to that screen's contract —
///         <c>Screens</c> is the list of tab contracts, <c>Current</c> the one to
///         show. It borrows the SCOPE of the <see cref="ScreenHost" /> above it
///         when it attaches, so a tab view model is the same instance the
///         enclosing screen's view model was given (the settings shell takes its
///         tabs as <c>IEnumerable&lt;ISettingsTab&gt;</c> from the same scope).
///         With no <see cref="ScreenHost" /> above it — the gallery, the goldens —
///         it is inert and draws nothing.
///     </para>
///     <para>
///         Every tab in <c>Screens</c> is realized hidden when the shell's prewarm
///         asks for <see cref="HiddenSurfaces" />, so the first switch into a
///         tab costs a visibility flip. A view model that implements
///         <see cref="IScreenLifecycle" /> hears each flip.
///     </para>
/// </remarks>
public sealed class ScreenTabHost : Panel, IPrewarmableSurfaces
{
    public static readonly StyledProperty<Type?> CurrentProperty =
        AvaloniaProperty.Register<ScreenTabHost, Type?>(nameof(Current));

    public static readonly StyledProperty<IReadOnlyList<Type>?> ScreensProperty =
        AvaloniaProperty.Register<ScreenTabHost, IReadOnlyList<Type>?>(nameof(Screens));

    public static readonly StyledProperty<IReadOnlyList<Type>?> StackProperty =
        AvaloniaProperty.Register<ScreenTabHost, IReadOnlyList<Type>?>(nameof(Stack));

    private readonly Dictionary<Type, Control> _views = [];
    private readonly StackPanel _stack = new() { Name = "StackedScreens" };
    private ScrollViewer? _stackScroll;
    private IServiceProvider? _services;
    private ScreenCatalog? _catalog;

    static ScreenTabHost()
    {
        CurrentProperty.Changed.AddClassHandler<ScreenTabHost>((host, _) => host.Apply());
        StackProperty.Changed.AddClassHandler<ScreenTabHost>((host, _) => host.Apply());
    }

    /// <summary>
    ///     Several contracts to show at once, top to bottom in one scroll (a
    ///     settings page that draws more than one tab). With fewer than two, the
    ///     host shows <see cref="Current" /> on its own.
    /// </summary>
    public IReadOnlyList<Type>? Stack
    {
        get => GetValue(StackProperty);
        set => SetValue(StackProperty, value);
    }

    /// <summary>The contract to show, or null to show none of them.</summary>
    public Type? Current
    {
        get => GetValue(CurrentProperty);
        set => SetValue(CurrentProperty, value);
    }

    /// <summary>The contracts this host realizes for prewarm; <see cref="Current" /> is shown even when not listed.</summary>
    public IReadOnlyList<Type>? Screens
    {
        get => GetValue(ScreensProperty);
        set => SetValue(ScreensProperty, value);
    }

    /// <summary>True once an enclosing <see cref="ScreenHost" /> lent this host its scope.</summary>
    public bool IsAttachedToScope => _services is not null;

    public Control? ViewOf(Type contract) => _views.GetValueOrDefault(contract);

    public IReadOnlyList<Control> HiddenSurfaces()
    {
        if (_services is null) return [];
        foreach (var contract in Screens ?? []) Realize(contract);
        return HiddenSubtreePrewarmer.HiddenChildrenOf(this);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_services is not null) return;
        if (this.FindAncestorOfType<ScreenHost>() is not { } host) return;
        _services = host.Services;
        _catalog = host.Catalog;
        Apply();
    }

    private void Apply()
    {
        if (_services is null) return;
        List<Type> wanted = Stack is { Count: > 1 } stack ? [.. stack] : Current is { } one ? [one] : [];
        foreach (var contract in wanted) Realize(contract);

        foreach (var (contract, view) in _views)
        {
            if (view.IsVisible && !wanted.Contains(contract))
            {
                view.IsVisible = false;
                (view.DataContext as IScreenLifecycle)?.OnHidden();
            }
        }

        Restack(wanted.Count > 1 ? wanted : []);
        foreach (var contract in wanted)
        {
            var shown = _views[contract];
            if (shown.IsVisible) continue;
            shown.IsVisible = true;
            (shown.DataContext as IScreenLifecycle)?.OnShown();
        }
    }

    /// <summary>
    ///     Moves the stacked views into the one scroll, in order, and every other
    ///     view back to a child of its own. Each settings view scrolls on its own;
    ///     stacked, its scroll gets all the height it asks for, so only the outer
    ///     one scrolls, and the bottom gap each view keeps for itself is trimmed
    ///     between two of them.
    /// </summary>
    private void Restack(List<Type> stacked)
    {
        foreach (var view in _stack.Children.ToList())
        {
            if (stacked.Any(c => ReferenceEquals(_views[c], view))) continue;
            _stack.Children.Remove(view);
            view.Margin = default;
            SettingsFirstGroup.SetIsStackedBelow(view, false);
            Children.Add(view);
        }

        if (stacked.Count == 0)
        {
            _stackScroll?.IsVisible = false;
            return;
        }

        if (_stackScroll is null)
        {
            _stackScroll = new ScrollViewer { Content = _stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Children.Add(_stackScroll);
        }

        for (var i = 0; i < stacked.Count; i++)
        {
            var view = _views[stacked[i]];
            if (view.Parent is Panel panel && !ReferenceEquals(panel, _stack)) panel.Children.Remove(view);
            var at = _stack.Children.IndexOf(view);
            if (at < 0) _stack.Children.Insert(i, view);
            else if (at != i) _stack.Children.Move(at, i);
            view.Margin = i < stacked.Count - 1 ? StackedGap : default;
            SettingsFirstGroup.SetIsStackedBelow(view, i > 0);
        }

        _stackScroll.IsVisible = true;
        _stackScroll.Offset = default;
    }

    /// <summary>Takes back the 72 px a settings view leaves under its last group, and the 8 px scroll paddings on either
    /// side of the join, when another view follows it: the next view's rule then sits as far below as between two groups.</summary>
    private static readonly Thickness StackedGap = new(0, 0, 0, -88);

    private void Realize(Type contract)
    {
        if (_views.ContainsKey(contract) || _services is null || _catalog is null) return;

        var entry = _catalog.Find(contract)
                    ?? throw new InvalidOperationException($"{contract.Name} is not registered in the screen catalog.");
        var view = entry.CreateView();
        view.DataContext = _services.GetRequiredService(contract);
        view.IsVisible = false;
        _views[contract] = view;
        Children.Add(view);
    }
}
