using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>One code chip of the Issues summary: "I43 ×12". Picking it filters the list to that code.</summary>
public sealed partial class IssuesSummaryChip : ObservableObject
{
    public IssuesSummaryChip(string code, int count, string caption, string tip, object? first, string firstText)
    {
        Code = code;
        Count = count;
        Caption = caption;
        Tip = tip;
        First = first;
        FirstText = firstText;
    }

    public string Code { get; }
    public int Count { get; }

    /// <summary>"I43 ×12".</summary>
    public string Caption { get; }

    public string Tip { get; }

    /// <summary>The code's first finding in time (what the jump takes).</summary>
    public object? First { get; }

    public string FirstText { get; }

    public bool HasFirst => First is not null;

    [ObservableProperty] private bool _isOn;
}

/// <summary>One song section of the Issues summary: its name, how many findings it holds, by code, and a sample spot to jump to.</summary>
public sealed class IssuesSummarySection
{
    public IssuesSummarySection(string name, string count, string codes, object? first, string firstText)
    {
        Name = name;
        Count = count;
        Codes = codes;
        First = first;
        FirstText = firstText;
    }

    public string Name { get; }

    /// <summary>The number of findings in the section.</summary>
    public string Count { get; }

    /// <summary>"I43 ×9, D40 ×5".</summary>
    public string Codes { get; }

    public object? First { get; }

    /// <summary>"First: M3.1 · 0:12", the jump's caption; empty when the section's first finding has no place.</summary>
    public string FirstText { get; }

    public bool HasFirst => First is not null;
}
