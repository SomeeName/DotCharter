using DotCharter.Core.Catalogs;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>Type-ahead over the Rocksmith section names, shared by the section popover and the Place section dialog.</summary>
public static class SectionNameSearch
{
    /// <summary>The stored key the text names: a key or label exactly, else the first suggestion that starts with it.</summary>
    public static string? Resolve(string text)
    {
        var typed = (text ?? "").Trim();
        if (typed.Length == 0) return null;
        return RsSectionCatalog.Normalize(typed) ?? Filter(typed).FirstOrDefault()?.Key;
    }

    /// <summary>Every section name, those that start with the text first, then those that contain it.</summary>
    public static List<SectionSuggestion> Filter(string text)
    {
        var typed = (text ?? "").Trim();
        var all = RsSectionCatalog.Names.Select(n => new SectionSuggestion(n, RsSectionCatalog.DisplayName(n))).ToList();
        if (typed.Length == 0) return all;
        var starts = all.Where(s => s.Display.StartsWith(typed, StringComparison.OrdinalIgnoreCase) ||
                                    s.Key.StartsWith(typed, StringComparison.OrdinalIgnoreCase));
        var contains = all.Where(s => s.Display.Contains(typed, StringComparison.OrdinalIgnoreCase));
        return [.. starts.Concat(contains).Distinct()];
    }
}
