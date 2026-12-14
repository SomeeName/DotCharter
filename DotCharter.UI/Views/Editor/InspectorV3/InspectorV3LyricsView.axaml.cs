using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The v3 Lyrics area over <see cref="LyricsV3ViewModel" />: the steps in the shared flow panel.</summary>
public partial class InspectorV3LyricsView : UserControl
{
    private const double BodyPadding = 16;

    // The raw text's own height and the most it grows into spare room, as the design's "elastic" text area does.
    private const double AreaHeight = 96;
    private const double AreaCap = 700;

    private LyricsV3ViewModel? _lyrics;
    private InspectorLayoutChoice? _layouts;
    private bool _fitQueued;

    public InspectorV3LyricsView()
    {
        InitializeComponent();
        V3LyricsRawText.Height = AreaHeight;
        V3LyricsScroll.SizeChanged += (_, e) =>
        {
            V3LyricsFlow.ViewportHeight = Math.Max(0, e.NewSize.Height - BodyPadding);
            QueueFit();
        };
        V3LyricsFlow.SizeChanged += (_, _) => QueueFit();
        V3LyricsSyllableText.LostFocus += (_, _) => _lyrics?.Lyrics.CommitSelectedLyricText();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _layouts = (this.FindAncestorOfType<InspectorView>()?.DataContext as InspectorViewModel)?.SoundV2.Layouts;
        _layouts?.PropertyChanged += OnLayoutsChanged;
        ShowHead();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _layouts?.PropertyChanged -= OnLayoutsChanged;
        _layouts = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLayoutsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InspectorLayoutChoice.Dock)) ShowHead();
    }

    /// <summary>The side dock puts the state under the title, the bottom dock beside it.</summary>
    private void ShowHead()
    {
        var side = _layouts?.Dock == InspectorDock.Side;
        V3LyricsHeadText.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        V3LyricsHeadText.Spacing = side ? 0 : 8;
    }

    private void QueueFit()
    {
        if (_fitQueued) return;
        _fitQueued = true;
        Dispatcher.UIThread.Post(Fit, DispatcherPriority.Loaded);
    }

    /// <summary>Grows the raw text into the height the steps leave free, up to its cap; the steps then fill the view.</summary>
    private void Fit()
    {
        _fitQueued = false;
        var viewport = V3LyricsScroll.Bounds.Height - BodyPadding;
        if (viewport <= 0 || !V3LyricsRaw.IsEffectivelyVisible) return;
        var extra = V3LyricsRawText.Height - AreaHeight;
        // The panel stretches to the view and stretches its columns' last steps too, so the steps' own bottom is read.
        var bottom = V3LyricsFlow.Children.OfType<InspectorV3Section>().Where(c => c.IsVisible).Select(c => c.Bounds.Bottom - c.Grow).DefaultIfEmpty(0).Max();
        var spare = viewport - (bottom - extra);
        var height = AreaHeight + Math.Clamp(spare, 0, AreaCap - AreaHeight);
        if (Math.Abs(height - V3LyricsRawText.Height) > 1) V3LyricsRawText.Height = height;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _lyrics?.Lyrics.Syllables.PropertyChanged -= OnSyllablesChanged;
        _lyrics = DataContext as LyricsV3ViewModel;
        _lyrics?.Lyrics.Syllables.PropertyChanged += OnSyllablesChanged;
    }

    private void OnSyllablesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LyricSyllableList.SelectedRow) or nameof(LyricSyllableList.Rows)) MarkCurrent();
    }

    private void OnFilter(object? sender, RoutedEventArgs e)
    {
        if (_lyrics is not null && sender is Button { Tag: string tag } && int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var filter))
            _lyrics.Lyrics.Syllables.FilterIndex = filter;
    }

    /// <summary>A line picked selects its syllable (and moves the playhead there); the line picked already moves it again.</summary>
    private void OnRow(object? sender, RoutedEventArgs e)
    {
        if (_lyrics?.Lyrics.Syllables is not { } list || sender is not Control { DataContext: LyricSyllableRow row }) return;
        if (ReferenceEquals(row, list.SelectedRow)) list.SeekSelected();
        else list.SelectedRow = row;
        MarkCurrent();
    }

    private void MarkCurrent()
    {
        var current = _lyrics?.Lyrics.Syllables.SelectedRow;
        foreach (var button in V3LyricsRows.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "V3LyricsRow"))
            button.Classes.Set("on", ReferenceEquals(button.DataContext, current));
    }
}
