using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Session.CoverArt;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>The square crop step shared by New project and Song metadata. The math is
///     <see cref="CoverCrop" />; the encode runs off the UI thread through <see cref="ICoverImages" />.</summary>
public sealed class CoverCropPart : ObservableObject, ICoverCropPart
{
    private const double ZoomPerNotch = 1.1;
    private const double Frame = 252;

    private readonly ICoverImages _images;
    private readonly IAppLogger _logger;
    private CoverImage? _source;
    private double _zoom = CoverCrop.MinZoom;
    private double _offsetX;
    private double _offsetY;
    private bool _isBusy;
    private CoverCropRect _rect;

    public CoverCropPart(ICoverImages images, IAppLogger logger)
    {
        _images = images;
        _logger = logger;
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => _source != null && !_isBusy);
        CancelCommand = new RelayCommand(() =>
        {
            _logger.Info(AppLogCategory.Project, "Cover crop canceled; the cover is unchanged.");
            Close(null);
        });
    }

    /// <summary>Raised when the step closes: the 512 × 512 PNG, or null when cancelled.</summary>
    public event Action<byte[]?>? Finished;

    public byte[]? SourceBytes => _source?.Bytes;
    public double FrameSize => Frame;
    public double ImageLeft => -_rect.X * Scale;
    public double ImageTop => -_rect.Y * Scale;
    public double ImageWidth => SourceWidth * Scale;
    public double ImageHeight => SourceHeight * Scale;
    private int SourceWidth => _source?.Width ?? 0;
    private int SourceHeight => _source?.Height ?? 0;
    private double Scale => _rect.Side > 0 ? Frame / _rect.Side : 0;
    public double MinZoom => CoverCrop.MinZoom;
    public double MaxZoom => CoverCrop.MaxZoom;
    public bool IsUpscaled => CoverCrop.IsUpscaled(_rect);
    public bool IsOpen => _source != null;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value)) ((AsyncRelayCommand)ApplyCommand).NotifyCanExecuteChanged();
        }
    }

    public double Zoom
    {
        get => _zoom;
        set
        {
            if (!SetProperty(ref _zoom, CoverCrop.ClampZoom(value))) return;
            (_offsetX, _offsetY) = CoverCrop.ClampOffset(SourceWidth, SourceHeight, _zoom, _offsetX, _offsetY);
            UpdateRect();
        }
    }

    public ICommand ApplyCommand { get; }
    public ICommand CancelCommand { get; }

    /// <summary>Opens the step on a picture, centred and showing its whole short side.</summary>
    public void Begin(CoverImage source)
    {
        _source = source;
        _offsetX = _offsetY = 0;
        _zoom = CoverCrop.MinZoom;
        OnPropertyChanged(nameof(Zoom));
        RaiseSource();
        UpdateRect();
        _logger.Info(AppLogCategory.Project, $"Cover crop opened. size={source.Width}x{source.Height}.");
    }

    public void PanBy(double dragX, double dragY)
    {
        if (_source == null) return;
        (_offsetX, _offsetY) = CoverCrop.Pan(SourceWidth, SourceHeight, _zoom, _offsetX, _offsetY, dragX, dragY, Frame);
        UpdateRect();
    }

    public void ZoomBy(double notches) => Zoom = _zoom * Math.Pow(ZoomPerNotch, notches);

    private async Task ApplyAsync()
    {
        if (_source is not { } source) return;
        IsBusy = true;
        try
        {
            var rect = _rect;
            var png = await Task.Run(() => _images.CropToPng(source, rect));
            _logger.Info(AppLogCategory.Project,
                $"Cover cropped. square={rect.Side:0}px at ({rect.X:0},{rect.Y:0}) of {source.Width}x{source.Height}, upscaled={CoverCrop.IsUpscaled(rect)}.");
            Close(png);
        }
        catch (Exception ex)
        {
            _logger.Warning(AppLogCategory.Project, "Cropping the cover failed; the cover is unchanged.", ex);
            Close(null);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Close(byte[]? png)
    {
        _source = null;
        RaiseSource();
        UpdateRect();
        Finished?.Invoke(png);
    }

    private void RaiseSource()
    {
        OnPropertyChanged(nameof(SourceBytes));
        OnPropertyChanged(nameof(IsOpen));
        ((AsyncRelayCommand)ApplyCommand).NotifyCanExecuteChanged();
    }

    private void UpdateRect()
    {
        _rect = CoverCrop.Rect(SourceWidth, SourceHeight, _zoom, _offsetX, _offsetY);
        OnPropertyChanged(nameof(ImageLeft));
        OnPropertyChanged(nameof(ImageTop));
        OnPropertyChanged(nameof(ImageWidth));
        OnPropertyChanged(nameof(ImageHeight));
        OnPropertyChanged(nameof(IsUpscaled));
    }
}
