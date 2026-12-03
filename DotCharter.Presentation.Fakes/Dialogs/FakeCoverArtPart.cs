using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Session.CoverArt;

namespace DotCharter.Presentation.Fakes.Dialogs;

/// <summary>A services-free <see cref="ICoverArtPart" />: a cover or none, and optionally the crop step open.</summary>
public sealed class FakeCoverArtPart : ICoverArtPart
{
    public FakeCoverArtPart(byte[]? png = null, FakeCoverCropPart? crop = null)
    {
        Png = png;
        IsCropping = crop != null;
        Crop = crop ?? new FakeCoverCropPart(null, 0, 0);
    }

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

    public byte[]? Png { get; }
    public bool HasCover => Png != null;
    public bool IsCropping { get; }
    public ICoverCropPart Crop { get; }
    public ICommand PickCommand { get; } = new RelayCommand(() => { });
    public ICommand RemoveCommand { get; } = new RelayCommand(() => { });
    public bool CanTake(string? path) => CoverImages.IsImageFile(path);
    public Task TakeFileAsync(string path) => Task.CompletedTask;
}

/// <summary>The crop step frozen part-way: a non-square picture, zoomed in and moved off centre.</summary>
public sealed class FakeCoverCropPart : ICoverCropPart
{
    public FakeCoverCropPart(byte[]? source, int width, int height, double zoom = 1, double offsetX = 0, double offsetY = 0)
    {
        SourceBytes = source;
        Zoom = zoom;
        var rect = CoverCrop.Rect(width, height, zoom, offsetX, offsetY);
        IsUpscaled = CoverCrop.IsUpscaled(rect);
        var scale = rect.Side > 0 ? FrameSize / rect.Side : 0;
        (ImageLeft, ImageTop, ImageWidth, ImageHeight) = (-rect.X * scale, -rect.Y * scale, width * scale, height * scale);
    }

    /// <summary>A 48 × 32 checked gradient: wider than tall, and small enough to show the soft-result note.</summary>
    public static FakeCoverCropPart MidCrop() => new(WidePng, 48, 32, 1.4, 6, -2);

    public static byte[] WidePng { get; } = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAADAAAAAgCAIAAADbtmxLAAAMWUlEQVR42hXWsetxDQDF8WexmCwmi8VkMVlMFouFFHUoyXAHUgyUZLjDVeoOlGS4A6UoSjHcgbrF8J0sJovFZDFZTN7fe/6Cz3A6nX//MvJl5M8okFEwo1BG4YwiGUUzxDLEMyQyJDOkMqQzZDPkMyplVMnIyKieUTOjTka9jMwMgwx2hnGGaQYnwyLDKsM2o31GbkanjM4ZkdE1o1tG9wyPDM8MrwzvDJ8M3wy/DP/+5eTLyZ9TIKdgTqGcwjlFcormiOWI50jkSOZI5UjnyObI51TKqZKTkVM9p2ZOnZx6OZk5BjnsHOMc0xxOjkWOVY5tTvuc3JxOOZ1zIqdrTrec7jkeOZ45XjneOT45vjl+uT9QQb6C/AUFCgoWFCooXFCkoGiBWIF4gUSBZIFUgXSBbIF8QaWCKgUZBdULahbUKahXkFlgUMAuMC4wLeAUWBRYFdgWtC/ILehU0LkgCroWdCvoXuBR4FngVeBd4FPgW+BX+AMV5SvKX1SgqGBRoaLCRUWKihaJFYkXSRRJFkkVSRfJFskXVSqqUpRRVL2oZlGdonpFmUUGRewi4yLTIk6RRZFVkW1R+6Lcok5FnYuiqGtRt6LuRR5FnkVeRd5FPkW+RX7FP1BZvrL8ZQXKCpYVKitcVqSsaJlYmXiZRJlkmVSZdJlsmXxZpbIqZRll1ctqltUpq1eWWWZQxi4zLjMt45RZlFmV2Za1L8st61TWuSzKupZ1K+te5lHmWeZV5l3mU+Zb5lf+A1Xlq8pfVaCqYFWhqsJVRaqKVolViVdJVElWSVVJV8lWyVdVqqpSlVFVvapmVZ2qelWZVQZV7CrjKtMqTpVFlVWVbVX7qtyqTlWdq6Kqa1W3qu5VHlWeVV5V3lU+Vb5VftU/kCGfIb+hgKGgoZChsKGIoahBzCBukDBIGqQM0gZZg7yhkqGKIcNQ3VDTUMdQz5BpMDCwDcYGUwPHYGGwMtga2htyDZ0MnQ1h6GroZuhu8DB4GrwM3gYfg6/Bz/gD1eSryV9ToKZgTaGawjVFaorWiNWI10jUSNZI1UjXyNbI11SqqVKTUVO9pmZNnZp6NZk1BjXsGuMa0xpOjUWNVY1tTfua3JpONZ1roqZrTbea7jUeNZ41XjXeNT41vjV+tT9QA18Df4NAg2CDUINwg0iDaEOxhuINJRpKNpRqKN1QtqF8g1KDSgOjQb1Bs0GnQa+B2dCgIbuhcUPThpyGFg2tGto22DdwG5wanBvQ4Nrg1uDe0KOhZ0Ovht4NfRr6NvRr6N+/Fr4W/haBFsEWoRbhFpEW0ZZiLcVbSrSUbCnVUrqlbEv5FqUWlRZGi3qLZotOi14Ls6VBS3ZL45amLTktLVpatbRtsW/htji1OLegxbXFrcW9pUdLz5ZeLb1b+rT0benX+gO18bXxtwm0CbYJtQm3ibSJthVrK95Woq1kW6m20m1l28q3KbWptDHa1Ns023Ta9NqYbQ3astsatzVty2lr0daqrW2bfRu3zanNuQ1trm1ube5tPdp6tvVq693Wp61vW7/2H6iLr4u/S6BLsEuoS7hLpEu0q1hX8a4SXSW7SnWV7irbVb5LqUuli9Gl3qXZpdOl18XsatCV3dW4q2lXTleLrlZdbbvsu7hdTl3OXehy7XLrcu/q0dWzq1dX764+XX27+nX/QH18ffx9An2CfUJ9wn0ifaJ9xfqK95XoK9lXqq90X9m+8n1KfSp9jD71Ps0+nT69PmZfg77svsZ9Tfty+lr0tepr22ffx+1z6nPuQ59rn1ufe1+Pvp59vfp69/Xp69vXr/8HMvGZ+E0CJkGTkEnYJGISNRUzFTeVMJU0lTKVNpU1lTcpmVRMDJO6SdOkY9IzMU0NTNmmxqamphxTC1MrU1uTvYlrcjI5m2ByNbmZ3E09TD1NvUy9TX1MfU39zD+Qhc/CbxGwCFqELMIWEYuopZiluKWEpaSllKW0paylvEXJomJhWNQtmhYdi56FaWlgybY0tjS15FhaWFpZ2lrsLVyLk8XZAourxc3ibulh6WnpZelt6WPpa+ln/YGG+Ib4hwSGBIeEhoSHRIZEh4oNFR8qMVRyqNRQ6aGyQ+WHlIZUhhhD6kOaQzpDekPMoQZD2UONh5oO5Qy1GGo11HbIfog75DTkPIQh1yG3IfehHkM9h3oN9R7qM9R3qN/wD2TLZ8tvK2AraCtkK2wrYitqE7OJ2yRskjYpm7RN1iZvq2SrYsuwVbfVtNWx1bNl2gxsbJuxzdTGsVnYrGy2tva2XFsnW2db2Lrautm62zxsnjYvm7fNx+Zr87P/hnEk30j+kQIjBUcKjRQeKTJSdERsRHxEYkRyRGpEekR2RH6k0kiVkYyR6iM1R+qM1BvJHDEYYY8Yj5iOcEYsRqxGbEfaj+SOdBrpPBIjXUe6jXQf8RjxHPEa8R7xGfEd8Rv9gSbyTeSfKDBRcKLQROGJIhNFJ8QmxCckJiQnpCakJ2Qn5CcqTVSZyJioPlFzos5EvYnMCYMJ9oTxhOkEZ8JiwmrCdqL9RO5Ep4nOEzHRdaLbRPcJjwnPCa8J7wmfCd8Jv8kfaCbfTP6ZAjMFZwrNFJ4pMlN0RmxGfEZiRnJGakZ6RnZGfqbSTJWZjJnqMzVn6szUm8mcMZhhzxjPmM5wZixmrGZsZ9rP5M50muk8EzNdZ7rNdJ/xmPGc8ZrxnvGZ8Z3xm/2BHPkc+R0FHAUdhRyFHUUcRR1iDnGHhEPSIeWQdsg65B2VHFUcGY7qjpqOOo56jkyHgYPtMHaYOjgOC4eVw9bR3pHr6OTo7AhHV0c3R3eHh8PT4eXwdvg4fB1+zh9oLt9c/rkCcwXnCs0VnisyV3RObE58TmJOck5qTnpOdk5+rtJclbmMuepzNefqzNWby5wzmGPPGc+ZznHmLOas5mzn2s/lznWa6zwXc13nus11n/OY85zzmvOe85nznfOb/4GW8i3lXyqwVHCp0FLhpSJLRZfElsSXJJYkl6SWpJdkl+SXKi1VWcpYqr5Uc6nOUr2lzCWDJfaS8ZLpEmfJYslqyXap/VLuUqelzkux1HWp21L3JY8lzyWvJe8lnyXfJb/lH2gt31r+tQJrBdcKrRVeK7JWdE1sTXxNYk1yTWpNek12TX6t0lqVtYy16ms11+qs1VvLXDNYY68Zr5mucdYs1qzWbNfar+WudVrrvBZrXde6rXVf81jzXPNa817zWfNd81v/gTb4Nvg3BDYEN4Q2hDdENkQ3im0U3yixUXKj1EbpjbIb5TeUNlQ2GBvqG5obOht6G8yNBhvZG403mm7kbLTYaLXRdsN+g7vhtOG8gQ3XDbcN940eGz03em303uiz0Xej3+ZvGHf4dvh3BHYEd4R2hHdEdkR3iu0U3ymxU3Kn1E7pnbI75XeUdlR2GDvqO5o7Ojt6O8ydBjvZO413mu7k7LTYabXTdsd+h7vjtOO8gx3XHbcd950eOz13eu303umz03en3+4PdMB3wH8gcCB4IHQgfCByIHpQ7KD4QYmDkgelDkoflD0of6B0oHLAOFA/0DzQOdA7YB40OMg+aHzQ9CDnoMVBq4O2B/YH3AOnA+cDHLgeuB24H/Q46HnQ66D3QZ+Dvgf9Dn8gF5+L3yXgEnQJuYRdIi5RVzFXcVcJV0lXKVdpV1lXeZeSS8XFcKm7NF06Lj0X09XAle1q7GrqynG1cLVytXXZu7guJ5ezCy5Xl5vL3dXD1dPVy9Xb1cfV19XP/QMd8R3xHwkcCR4JHQkfiRyJHhU7Kn5U4qjkUamj0kdlj8ofKR2pHDGO1I80j3SO9I6YRw2Oso8aHzU9yjlqcdTqqO2R/RH3yOnI+QhHrkduR+5HPY56HvU66n3U56jvUb/jH8jD5+H3CHgEPUIeYY+IR9RTzFPcU8JT0lPKU9pT1lPeo+RR8TA86h5Nj45Hz8P0NPBkexp7mnpyPC08rTxtPfYersfJ4+yBx9Xj5nH39PD09PTy9Pb08fT19PP+QBd8F/wXAheCF0IXwhciF6IXxS6KX5S4KHlR6qL0RdmL8hdKFyoXjAv1C80LnQu9C+ZFg4vsi8YXTS9yLlpctLpoe2F/wb1wunC+wIXrhduF+0WPi54XvS56X/S56HvR7/IHAh/4IQBBCEEYIhBFMRRHCZREKZRGWZSHElTAgDo0oQO9/5+gBshGYzRFDlqgFdrC/v/mcIIz/+cKN7ijB3qiF3qjD/qiH/oPKpal2J3UWIoAAAAASUVORK5CYII=");

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

    public byte[]? SourceBytes { get; }
    public double FrameSize => 252;
    public double ImageLeft { get; }
    public double ImageTop { get; }
    public double ImageWidth { get; }
    public double ImageHeight { get; }
    public double Zoom { get; set; }
    public double MinZoom => CoverCrop.MinZoom;
    public double MaxZoom => CoverCrop.MaxZoom;
    public bool IsUpscaled { get; }
    public bool IsBusy => false;
    public void PanBy(double dragX, double dragY) { }
    public void ZoomBy(double notches) { }
    public ICommand ApplyCommand { get; } = new RelayCommand(() => { });
    public ICommand CancelCommand { get; } = new RelayCommand(() => { });
}
