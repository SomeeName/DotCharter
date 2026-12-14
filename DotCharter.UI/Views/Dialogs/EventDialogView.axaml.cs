using Avalonia.Controls;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.UI.Views.Dialogs;

public partial class EventDialogView : UserControl
{
    public EventDialogView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => PickFocusTarget();
        PhraseBox.GotFocus += (_, _) =>
        {
            if (FocusOnOpen.GetIsTarget(PhraseBox)) PhraseBox.SelectAll();
        };
    }

    /// <summary>
    ///     Opened from the timeline's Phrases row, the phrase name (whose target flag the markup binds to
    ///     <see cref="IEventScreen.FocusesPhrase" />) takes the open's focus, so the section picker steps aside; its text
    ///     is selected so typing replaces the repeated last phrase. Every other open keeps the section picker.
    /// </summary>
    private void PickFocusTarget() =>
        FocusOnOpen.SetIsTarget(SectionPicker, DataContext is not IEventScreen { FocusesPhrase: true });
}
