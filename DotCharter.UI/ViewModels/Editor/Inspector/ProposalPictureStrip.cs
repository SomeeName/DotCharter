using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Mcp;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.UI.ViewModels.Shell;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     The "Show pictures" strips of the proposal rows, one per held chart proposal, kept while it waits so a rebuilt row keeps its
///     open strip and its pictures. A strip is made only when a row asks for it, and draws nothing until opened.
/// </summary>
public sealed class ProposalPictureStrips(ProposalPictures? pictures, ILocalizationService localization, Func<ChartProject?> project)
{
    private readonly Dictionary<string, ProposalPictureStrip> _strips = new(StringComparer.Ordinal);

    /// <summary>True while any strip is open.</summary>
    public bool AnyOpen => _strips.Values.Any(s => s.IsOpen);

    /// <summary>The strip of a held chart proposal; null for tone proposals, applied rows and builds that cannot draw.</summary>
    public ProposalPictureStrip? For(ChartProposal proposal)
    {
        if (pictures is not { Available: true } || proposal is not { Status: ChartProposalStatus.Held, Tone: null, Revert: null } ||
            proposal.Kind.IsProjectTone())
        {
            return null;
        }

        if (_strips.TryGetValue(proposal.Id, out var known)) return known;
        var made = new ProposalPictureStrip(proposal.Id, localization, Load);
        _strips[proposal.Id] = made;
        return made;
    }

    /// <summary>Drops the strips of proposals that are not waiting now.</summary>
    public void Forget(IEnumerable<ChartProposal> waiting)
    {
        var ids = waiting.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _strips.Keys.Where(id => !ids.Contains(id)).ToList()) _strips.Remove(gone);
    }

    private async Task<ProposalPictureSet?> Load(string id)
    {
        if (pictures is null || project() is not { } active) return null;
        await pictures.PrepareAsync();
        return pictures.Of(active, id);
    }
}

/// <summary>One touched stretch of measures: the caption and the pictures of the chart now and after the proposal. Click to enlarge.</summary>
public sealed partial class ProposalPictureItem(string caption, Bitmap before, Bitmap after, string beforeLabel, string afterLabel)
    : ViewModelBase, IDisposable
{
    /// <summary>The tallest a small picture grows (it first fills the card width); an enlarged one has no cap, the tab scrolls.</summary>
    public const double SmallHeight = 480;

    /// <inheritdoc cref="SmallHeight" />
    public const double LargeHeight = double.PositiveInfinity;

    public string Caption { get; } = caption;

    public Bitmap Before { get; } = before;

    public Bitmap After { get; } = after;

    public string BeforeLabel { get; } = beforeLabel;

    public string AfterLabel { get; } = afterLabel;

    [ObservableProperty][NotifyPropertyChangedFor(nameof(ImageHeight))] private bool _isLarge;

    /// <summary>The tallest a picture of this item may be; the picture keeps its shape and the card's width caps it too.</summary>
    public double ImageHeight => IsLarge ? LargeHeight : SmallHeight;

    [RelayCommand]
    private void Toggle() => IsLarge = !IsLarge;

    public void Dispose()
    {
        Before.Dispose();
        After.Dispose();
    }
}

/// <summary>
///     The "Show pictures" strip of one proposal row: opened, it draws the touched measures once (through
///     <see cref="ProposalPictures" />, on the UI thread) and lists a before/after pair for each stretch. Closed, it costs nothing.
/// </summary>
public sealed partial class ProposalPictureStrip(string proposalId, ILocalizationService localization, Func<string, Task<ProposalPictureSet?>> load)
    : ViewModelBase
{
    private bool _loaded;

    public string ProposalId { get; } = proposalId;

    public ObservableCollection<ProposalPictureItem> Items { get; } = [];

    [ObservableProperty][NotifyPropertyChangedFor(nameof(ButtonText), nameof(ShowItems))] private bool _isOpen;

    [ObservableProperty] private bool _isBusy;

    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasNote))] private string _note = "";

    public bool HasNote => Note.Length > 0;

    public bool ShowItems => IsOpen && Items.Count > 0;

    public string ButtonText => localization[IsOpen ? "Proposals_PicturesHide" : "Proposals_Pictures"];

    public async Task ToggleAsync()
    {
        IsOpen = !IsOpen;
        if (!IsOpen || _loaded || IsBusy) return;
        IsBusy = true;
        try
        {
            var set = await load(ProposalId);
            _loaded = true;
            Items.Clear();
            Note = "";
            if (set is null)
            {
                Note = localization["Proposals_PicturesNone"];
                return;
            }

            foreach (var picture in set.Pictures)
            {
                var region = picture.Region;
                var caption = $"{region.ArrangementName} · {localization.Format("Proposals_PicturesMeasures", region.FirstMeasure, region.LastMeasure)}";
                Items.Add(new ProposalPictureItem(caption, Decode(picture.Before), Decode(picture.After),
                    localization["Proposals_PicturesBefore"], localization["Proposals_PicturesAfter"]));
            }

            if (set.Pictures.Any(p => p.Region.Truncated)) Note = localization["Proposals_PicturesMore"];
            OnPropertyChanged(nameof(ShowItems));
        }
        catch (InvalidOperationException e)
        {
            Note = localization.Format("Proposals_PicturesFailed", e.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(ShowItems));
        }
    }

    private static Bitmap Decode(McpPng png)
    {
        using var stream = new MemoryStream(png.Bytes);
        return new Bitmap(stream);
    }
}
