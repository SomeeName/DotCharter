using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     Inspector v2 on the Note tab: the dock + layout picker and the one Sound view model every v2 layout
///     binds. While the current dock's choice is Classic, the tab shows today's Sound view instead.
/// </summary>
public sealed partial class InspectorSoundV2Panel : ObservableObject, IDisposable
{
    private readonly InspectorSoundSource _source;
    private readonly IConfigurationService _configuration;
    private readonly ProjectState _state;

    public InspectorSoundV2Panel(InspectorSoundSource source, IConfigurationService configuration, ILocalizationService localization,
        ProjectState state, InspectorIssuesViewModel? issues = null)
    {
        _source = source;
        _configuration = configuration;
        _state = state;
        _state.PropertyChanged += OnStateChanged;
        Sound = new InspectorSoundViewModel(source, localization, TimeProvider.System);
        Layouts = new InspectorLayoutChoice(InspectorLayoutCatalog.Built, new ConfigInspectorLayoutStore(configuration), localization);
        // the Issues tab's v3 area shows with a v2 layout, like the Note tab's v2 host
        issues?.ShowV2Layout(Layouts.IsV2);
        _source.HoldsDrafts = Layouts.IsV2;
        Layouts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(InspectorLayoutChoice.IsV2)) return;
            Notify();
            _source.HoldsDrafts = Layouts.IsV2;
            issues?.ShowV2Layout(Layouts.IsV2);
        };
    }

    /// <summary>The Sound view model every v2 layout binds.</summary>
    public InspectorSoundViewModel Sound { get; }

    /// <summary>The dock + layout picker; Classic by default, one choice per dock.</summary>
    public InspectorLayoutChoice Layouts { get; }

    private SideInspectorViewModel? _side;

    /// <summary>Set by the Inspector when the Note tab is (de)selected.</summary>
    [ObservableProperty]
    public partial bool IsTabSelected { get; set; }

    public bool IsClassicShown => IsTabSelected && !Layouts.IsV2;

    public bool IsV2Shown => IsTabSelected && Layouts.IsV2;

    /// <summary>The side dock's state, for the rail's pin; null until the shell hands it over.</summary>
    public SideInspectorViewModel? Side => _side;

    public void Dispose()
    {
        _state.PropertyChanged -= OnStateChanged;
        Sound.Dispose();
        _source.Dispose();
    }

    /// <summary>Settings ▸ Editor saved the Inspector rows: move to the saved dock and show its saved layout.</summary>
    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ProjectState.InspectorLayoutRevision)) return;
        _side?.IsAtSide = _configuration.LoadAppConfig().InspectorAtSide;
        Layouts.Reload();
    }

    /// <summary>Keeps the layout picker on the shell's dock, and lets a Settings save move the Inspector.</summary>
    public void FollowDock(SideInspectorViewModel side)
    {
        _side = side;
        OnPropertyChanged(nameof(Side));
        Layouts.SetDock(side.IsAtSide ? InspectorDock.Side : InspectorDock.Bottom);
        side.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SideInspectorViewModel.IsAtSide))
                Layouts.SetDock(side.IsAtSide ? InspectorDock.Side : InspectorDock.Bottom);
        };
    }

    partial void OnIsTabSelectedChanged(bool value) => Notify();

    private void Notify()
    {
        OnPropertyChanged(nameof(IsClassicShown));
        OnPropertyChanged(nameof(IsV2Shown));
    }
}

/// <summary>Keeps each dock's Inspector layout in <see cref="InspectorLayoutConfig" />.</summary>
public sealed class ConfigInspectorLayoutStore(IConfigurationService configuration) : IInspectorLayoutStore
{
    public string Load(InspectorDock dock)
    {
        var config = configuration.LoadAppConfig();
        return (dock == InspectorDock.Side ? config.InspectorSideLayout : config.InspectorBottomLayout) ?? "";
    }

    public void Save(InspectorDock dock, string key) => configuration.Update(config =>
    {
        if (dock == InspectorDock.Side) config.InspectorSideLayout = key;
        else config.InspectorBottomLayout = key;
    });
}
