using System.ComponentModel;

namespace DotCharter.Presentation.Screens.Settings;

/// <summary>One settings tab as the shell sees it: rail key, screen contract (null while the old page draws it),
/// the four footer verbs and the searchable rows. Registered by <see cref="SettingsModule.RegisterTab{TContract,TViewModel}" />.</summary>
public interface ISettingsTab : INotifyPropertyChanged
{
    string Key { get; }

    Type? Screen { get; }

    /// <summary>A second part of this tab, drawn at the bottom of its page after every other tab there; null for none.</summary>
    Type? TrailingScreen => null;

    void Load();

    void Save();

    /// <summary>A failed save keeps the page open so its pending input can be retried.</summary>
    bool HasSaveError => false;

    void Revert();

    void Reset();

    IReadOnlyList<SettingsSearchGroup> SearchGroups { get; }

    void ApplySearch(string query);
}

/// <summary>A tab split across pages (<see cref="SettingsRail.MovedGroups" />).</summary>
public interface ISettingsPagedTab
{
    void ShowPageGroups(IReadOnlySet<int> offPage);

    /// <summary>The group index one of its <see cref="ISettingsChangeSource.UnsavedSettings" /> keys belongs to.</summary>
    int GroupOf(string setting);

    /// <summary>Discards the unsaved edits in <paramref name="groups" /> and keeps every other one.</summary>
    void ResetGroups(IReadOnlySet<int> groups);
}

/// <summary>A tab with a row that opens another settings page; the shell answers <see cref="PageRequested" /> by selecting it.</summary>
public interface ISettingsPageLinks
{
    /// <summary>Raised with a page key (<see cref="SettingsPageKeys" />) or a tab key.</summary>
    event Action<string>? PageRequested;
}

/// <summary>The keys a split tab hides because the page on screen does not show them, merged into what its search
/// hides. A split tab also hides its Advanced disclosure header (<paramref name="disclosureKey" />).</summary>
public sealed class SettingsPageGroups(Func<int, string> groupKey, string disclosureKey)
{
    private HashSet<string> _off = [];
    private HashSet<string> _notCurated = [];

    public bool IsSplit => _off.Count > 0 || _notCurated.Count > 0;

    /// <summary>Hides every row outside <paramref name="rows" />, each group left empty, and the disclosure; null shows all again.</summary>
    public void ShowOnly(IReadOnlySet<string>? rows, IReadOnlyList<SettingsSearchGroup> groups)
    {
        _notCurated = [];
        if (rows is null) return;
        for (var i = 0; i < groups.Count; i++)
        {
            var hidden = groups[i].Rows.Select(r => r.Key).Where(k => !rows.Contains(k)).ToList();
            _notCurated.UnionWith(hidden);
            if (hidden.Count == groups[i].Rows.Count) _notCurated.Add(groupKey(i));
        }

        _notCurated.Add(disclosureKey);
    }

    public void Set(IReadOnlySet<int> offPage)
    {
        _off = new HashSet<string>(offPage.Select(groupKey), StringComparer.Ordinal);
        if (_off.Count > 0) _off.Add(disclosureKey);
    }

    public IReadOnlySet<string> Merge(IReadOnlySet<string> searchHidden) => !IsSplit
        ? searchHidden
        : new HashSet<string>(searchHidden.Concat(_off).Concat(_notCurated), StringComparer.Ordinal);

    /// <summary>Resets <paramref name="tab" />, then puts back its unsaved edits outside <paramref name="groups" />.</summary>
    public static void ResetOnly(ISettingsTab tab, IReadOnlySet<int> groups)
    {
        var paged = (ISettingsPagedTab)tab;
        var type = tab.GetType();
        var kept = ((ISettingsChangeSource)tab).UnsavedSettings
            .Where(k => !groups.Contains(paged.GroupOf(k)))
            .Select(k => type.GetProperty(k[(k.IndexOf('.') + 1)..])
                         ?? throw new InvalidOperationException($"{type.Name} has no property for unsaved setting '{k}'."))
            .Select(p => (Property: p, Value: p.GetValue(tab)))
            .ToList();
        tab.Reset();
        foreach (var (property, value) in kept) property.SetValue(tab, value);
    }
}

/// <summary>What the footer's unsaved count sums over: the settings that differ from the last baseline, as <c>tab.Setting</c> keys.</summary>
public interface ISettingsChangeSource : INotifyPropertyChanged
{
    IReadOnlyList<string> UnsavedSettings { get; }

    void Rebaseline();
}
