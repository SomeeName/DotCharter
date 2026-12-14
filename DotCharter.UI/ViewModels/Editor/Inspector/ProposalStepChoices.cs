using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>One step of a held chart-steps proposal in the review block: its line, whether it is ticked and the note left when it is not.</summary>
public sealed partial class ProposalStepChoice(int number, string text) : ObservableObject
{
    /// <summary>The step's 1-based number in the proposal.</summary>
    public int Number { get; } = number;

    /// <summary>"3. Move anchor ..." : the step in words.</summary>
    public string Text { get; } = $"{number}. {text}";

    /// <summary>True while the step stays in the accept; a new step is ticked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNote))]
    private bool _isKept = true;

    /// <summary>The charter's short note for an unticked step, sent back to the AI app.</summary>
    [ObservableProperty] private string _note = "";

    /// <summary>The note box shows only while the step is unticked.</summary>
    public bool ShowNote => !IsKept;
}

/// <summary>A row's step choices; they outlive the row's rebuilds, so a refresh does not untick or clear anything.</summary>
public sealed partial class ProposalStepChoices : ObservableObject
{
    private readonly Func<int, int, string> _acceptText;

    /// <param name="steps">The steps, all ticked.</param>
    /// <param name="acceptText">Builds the Accept button's text from the ticked count and the step count ("Accept 2 of 3").</param>
    public ProposalStepChoices(IReadOnlyList<ProposalStepChoice> steps, Func<int, int, string> acceptText)
    {
        Steps = steps;
        _acceptText = acceptText;
        foreach (var step in steps)
        {
            step.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ProposalStepChoice.IsKept)) OnPropertyChanged(nameof(AcceptText));
            };
        }
    }

    public IReadOnlyList<ProposalStepChoice> Steps { get; }

    /// <summary>True while the step list is open.</summary>
    [ObservableProperty] private bool _isChoosing;

    /// <summary>The 1-based numbers of the ticked steps.</summary>
    public IReadOnlyList<int> Kept => [.. Steps.Where(s => s.IsKept).Select(s => s.Number)];

    /// <summary>The notes of the unticked steps, by step number.</summary>
    public IReadOnlyDictionary<int, string?> Notes => Steps.Where(s => !s.IsKept).ToDictionary(s => s.Number, s => (string?)s.Note);

    /// <summary>"Accept 2 of 3": the Accept selected button's text.</summary>
    public string AcceptText => _acceptText(Steps.Count(s => s.IsKept), Steps.Count);
}
