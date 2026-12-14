using DotCharter.UI;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.UI;

/// <summary>
///     The composition root's area slices are static classes beside <c>App</c> (#1757), not
///     App partials. Each one must register its own area on an EMPTY collection, so a
///     registration that drifts into the wrong slice, or a slice that stops registering its
///     anchor service, fails here and not only in the whole-graph test. The second test pins
///     the ORDER <c>App.ConfigureServices</c> calls them in: <c>IArrangementRule</c> and
///     <c>IEditorTool</c> reach their consumers as one <c>IEnumerable</c> in registration order.
/// </summary>
public sealed class AppCompositionSliceTests
{
    private static readonly (string Slice, string Anchor, ServiceLifetime Lifetime)[] AnchorRows =
    [
        ("Audio", "IAudioPlaybackService", ServiceLifetime.Singleton),
        ("Editing", "IStrictCollisionService", ServiceLifetime.Singleton),
        ("Validation", "IArrangementValidationService", ServiceLifetime.Singleton),
        ("Gameplay", "IPlayerProfileService", ServiceLifetime.Singleton),
        ("Online", "IGitHubAuthService", ServiceLifetime.Singleton),
        ("Ai", "IAiSecretStore", ServiceLifetime.Singleton),
        ("Match", "IToneFeatureExtractor", ServiceLifetime.Singleton),
        ("State", "ProjectState", ServiceLifetime.Singleton),
        ("ViewModel", "StemSeparationViewModel", ServiceLifetime.Singleton),
    ];

    public static TheoryData<string, string, ServiceLifetime> Anchors
    {
        get
        {
            var data = new TheoryData<string, string, ServiceLifetime>();
            foreach (var (slice, anchor, lifetime) in AnchorRows) data.Add(slice, anchor, lifetime);
            return data;
        }
    }

    private static void AddSlice(string slice, IServiceCollection services)
    {
        switch (slice)
        {
            case "Audio": AppAudioServices.AddAudioServices(services); break;
            case "Editing": AppEditingServices.AddEditingServices(services); break;
            case "Validation": AppValidationServices.AddValidationServices(services); break;
            case "Gameplay": AppGameplayServices.AddGameplayServices(services); break;
            case "Online": AppOnlineServices.AddOnlineServices(services); break;
            case "Ai": AppAiServices.AddAiServices(services); break;
            case "Match": AppMatchServices.AddMatchServices(services); break;
            case "State": AppStateServices.AddStateServices(services); break;
            case "ViewModel": AppViewModelServices.AddViewModelServices(services); break;
            default: throw new ArgumentOutOfRangeException(nameof(slice), slice, null);
        }
    }

    [Theory]
    [MemberData(nameof(Anchors))]
    public void EachSliceRegistersItsOwnAnchorOnAnEmptyCollection(string slice, string anchor, ServiceLifetime lifetime)
    {
        var services = new ServiceCollection();

        AddSlice(slice, services);

        Assert.Contains(services, d => !d.IsKeyedService && d.ServiceType.Name == anchor && d.Lifetime == lifetime);
    }

    [Fact]
    public void TheStateSliceRegistersTheChartSerializersAsKeyedTransients()
    {
        var services = new ServiceCollection();

        AppStateServices.AddStateServices(services);

        foreach (var key in new[] { "rscp", "xml" })
        {
            Assert.Contains(services, d => d.IsKeyedService && Equals(d.ServiceKey, key)
                && d.ServiceType.Name == "IChartSerializer" && d.Lifetime == ServiceLifetime.Transient);
        }
    }

    [Fact]
    public void ConfigureServicesCallsTheSlicesInTheirFixedOrder()
    {
        var services = new ServiceCollection();
        App.ConfigureServices(services, new JsonConfigurationService());
        var all = services.ToList();

        var positions = AnchorRows
            .Select(row => all.FindIndex(d => !d.IsKeyedService && d.ServiceType.Name == row.Anchor))
            .ToList();

        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order().ToList(), positions);
    }
}
