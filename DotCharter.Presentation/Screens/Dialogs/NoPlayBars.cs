using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>The Play bars control of a Tone designer built without the playback services: always greyed.</summary>
public sealed class NoPlayBars : IToneDesignerPlayBars
{
    public static NoPlayBars Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged
    {
        add { }
        remove { }
    }

    public int FromMeasure { get => 1; set { } }
    public int ToMeasure { get => 1; set { } }
    public bool IsPlaying => false;
    public bool CanPlay => false;
    public string UnavailableReason => "";
    public bool HasUnavailableReason => false;
    public ICommand PlayCommand { get; } = new RelayCommand(() => { }, () => false);
    public string PlayLabel => "Play bars";
}
