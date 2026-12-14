using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Views.Dialogs;

public partial class LevelGenerationDialogView : UserControl
{
    public LevelGenerationDialogView()
    {
        InitializeComponent();
        CountsScroll.ScrollChanged += (_, _) => MirrorOffsets();
    }

    /// <summary>The cells scroll; the frozen phrase names follow vertically and the level headers horizontally.</summary>
    private void MirrorOffsets()
    {
        var offset = CountsScroll.Offset;
        CountsNamesScroll.Offset = new Vector(0, offset.Y);
        CountsHeaderScroll.Offset = new Vector(offset.X, 0);
    }
}
