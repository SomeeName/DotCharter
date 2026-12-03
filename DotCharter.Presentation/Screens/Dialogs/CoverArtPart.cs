using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Session.CoverArt;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>The cover tile New project and Song metadata share: pick, drop, crop, remove.</summary>
public sealed class CoverArtPart : ObservableObject, ICoverArtPart
{
    private readonly ICoverImages _images;
    private readonly ILocalizationService _localization;
    private readonly IAppLogger _logger;
    private readonly CoverCropPart _crop;
    private byte[]? _png;
    private bool _isCropping;

    public CoverArtPart(ICoverImages images, ILocalizationService localization, IAppLogger logger)
    {
        _images = images;
        _localization = localization;
        _logger = logger;
        _crop = new CoverCropPart(images, logger);
        _crop.Finished += OnCropFinished;
        PickCommand = new AsyncRelayCommand(PickAsync);
        RemoveCommand = new RelayCommand(Remove, () => HasCover);
    }

    /// <summary>Raised when the user sets or removes the cover (not when the tags fill it).</summary>
    public event Action? Changed;

    public byte[]? Png
    {
        get => _png;
        private set
        {
            if (!SetProperty(ref _png, value is { Length: > 0 } ? value : null)) return;
            OnPropertyChanged(nameof(HasCover));
            ((RelayCommand)RemoveCommand).NotifyCanExecuteChanged();
        }
    }

    public bool HasCover => _png != null;

    /// <summary>The user picked, cropped or removed a cover since the dialog opened.</summary>
    public bool IsUserChoice { get; private set; }

    public bool IsCropping
    {
        get => _isCropping;
        private set => SetProperty(ref _isCropping, value);
    }

    public ICoverCropPart Crop => _crop;
    public ICommand PickCommand { get; }
    public ICommand RemoveCommand { get; }

    /// <summary>The cover the dialog opened with (the audio's tags, the chart's file); not a user choice.</summary>
    public void Seed(byte[]? png)
    {
        Png = png;
        IsUserChoice = false;
    }

    public bool CanTake(string? path) => CoverImages.IsImageFile(path);

    public async Task TakeFileAsync(string path)
    {
        if (!CanTake(path))
        {
            _logger.Info(AppLogCategory.Project, $"Cover drop ignored: '{path}' is not an image file.");
            return;
        }

        var images = _images;
        var image = await Task.Run(() => images.Load(path));
        if (image == null)
        {
            _logger.Info(AppLogCategory.Project, $"Cover ignored: '{path}' could not be read as an image.");
            return;
        }

        _crop.Begin(image);
        IsCropping = true;
    }

    private async Task PickAsync()
    {
        var path = await _images.PickAsync(_localization["Picker_SelectAlbumArt"], _localization["Picker_ImageFiles"]);
        if (string.IsNullOrEmpty(path))
        {
            _logger.Info(AppLogCategory.Project, "Cover picker canceled; the cover is unchanged.");
            return;
        }

        await TakeFileAsync(path);
    }

    private void Remove()
    {
        Png = null;
        IsUserChoice = true;
        _logger.Info(AppLogCategory.Project, "Cover removed.");
        Changed?.Invoke();
    }

    private void OnCropFinished(byte[]? png)
    {
        IsCropping = false;
        if (png == null) return;
        Png = png;
        IsUserChoice = true;
        Changed?.Invoke();
    }
}
