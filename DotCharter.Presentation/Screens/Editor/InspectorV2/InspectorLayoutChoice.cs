using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>Where the Inspector is docked.</summary>
public enum InspectorDock
{
    Bottom,
    Side
}

/// <summary>One choice in the layout picker: a dock, the layout's letter (or Classic) and its resx name.</summary>
public sealed record InspectorLayoutOption(InspectorDock Dock, string Key, string NameKey);

/// <summary>The key every dock offers besides its v2 layouts: today's Inspector.</summary>
public static class InspectorLayoutKeys
{
    public const string Classic = nameof(Classic);
    public const string ClassicNameKey = "InspectorV2_Layout_Classic";
}

/// <summary>Where each dock's layout choice is kept between runs.</summary>
public interface IInspectorLayoutStore
{
    /// <summary>The saved key; empty when nothing was saved.</summary>
    string Load(InspectorDock dock);

    void Save(InspectorDock dock, string key);
}

/// <summary>A layout choice the picker lists, with its caption.</summary>
public sealed record InspectorLayoutItem(InspectorLayoutOption Option, string Caption)
{
    public InspectorDock Dock => Option.Dock;
    public string Key => Option.Key;
    public override string ToString() => Caption;
}

/// <summary>
///     The dock + layout picker. Each dock offers Classic plus the layouts the app has built and remembers
///     its own choice; the dock itself is set by the app (<see cref="SetDock" />). A dock with no choice of its own
///     starts on the layout last picked on the other dock; Classic is the default when neither has one, and what an
///     unknown saved key reads as.
/// </summary>
public sealed partial class InspectorLayoutChoice : ObservableObject
{
    private readonly IReadOnlyList<InspectorLayoutOption> _built;
    private readonly IInspectorLayoutStore _store;
    private readonly ILocalizationService _loc;

    private InspectorLayoutItem _selected;
    private bool _swappingOptions;

    [ObservableProperty]
    private IReadOnlyList<InspectorLayoutItem> _options = [];

    public InspectorLayoutChoice(IReadOnlyList<InspectorLayoutOption> built, IInspectorLayoutStore store, ILocalizationService loc)
    {
        _built = built;
        _store = store;
        _loc = loc;
        _selected = Load(InspectorDock.Bottom);
    }

    /// <summary>The layout on screen; setting it is a pick, saved for the dock. A picker writes back its old item, or null, while
    /// its list is swapped: that is no pick and is ignored, or docking or reloading would save over the user's choice.</summary>
    public InspectorLayoutItem Selected
    {
        get => _selected;
        set
        {
            if (value is null || _swappingOptions) return;
            if (!SetProperty(ref _selected, value)) return;
            OnPropertyChanged(nameof(IsV2));
            OnPropertyChanged(nameof(Active));
            // Classic is saved only over a choice: picking it where neither dock chose anything keeps the store empty.
            if (value.Dock == Dock && _store.Load(Dock) != value.Key && !(value.Key == InspectorLayoutKeys.Classic && Saved(Dock).Length == 0))
                _store.Save(Dock, value.Key);
        }
    }

    /// <summary>The dock the Inspector is in now.</summary>
    public InspectorDock Dock { get; private set; } = InspectorDock.Bottom;

    /// <summary>True when the current dock shows a v2 layout rather than Classic.</summary>
    public bool IsV2 => Selected.Key != InspectorLayoutKeys.Classic;

    /// <summary>The v2 layout on screen, or null for Classic.</summary>
    public InspectorLayoutOption? Active => IsV2 ? Selected.Option : null;

    /// <summary>Picks <paramref name="item" />: the Note tab's right-click menu, which reaches the picker while Classic is on screen.</summary>
    [RelayCommand]
    private void Choose(InspectorLayoutItem item) => Selected = item;

    /// <summary>Follows the Inspector to another dock, showing that dock's own choice.</summary>
    public void SetDock(InspectorDock dock)
    {
        if (dock == Dock && Options.Count > 0) return;
        Dock = dock;
        OnPropertyChanged(nameof(Dock));
        Show(Load(dock));
    }

    /// <summary>Shows the saved choice again, after Settings ▸ Editor saved one.</summary>
    public void Reload() => Show(Load(Dock));

    /// <summary>Shows the saved choice without saving it, and tells a picker even when the item is the same.</summary>
    private void Show(InspectorLayoutItem item)
    {
        _selected = item;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(IsV2));
        OnPropertyChanged(nameof(Active));
    }

    private InspectorLayoutItem Load(InspectorDock dock)
    {
        var saved = Saved(dock);
        _swappingOptions = true;
        try
        {
            Options =
            [
                Item(new InspectorLayoutOption(dock, InspectorLayoutKeys.Classic, InspectorLayoutKeys.ClassicNameKey)),
                .._built.Where(o => o.Dock == dock).Select(Item)
            ];
        }
        finally
        {
            _swappingOptions = false;
        }

        return Options.FirstOrDefault(o => o.Key == saved) ?? Options[0];
    }

    /// <summary>The dock's saved key, else the one saved on the other dock, else empty.</summary>
    private string Saved(InspectorDock dock) => _store.Load(dock) is { Length: > 0 } own ? own
        : _store.Load(dock == InspectorDock.Side ? InspectorDock.Bottom : InspectorDock.Side);

    private InspectorLayoutItem Item(InspectorLayoutOption option) => new(option, _loc[option.NameKey]);
}
