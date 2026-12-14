using System.Text.Json;

namespace DotCharter.Tests.Services.Configuration;

/// <summary>The 3D fingering overlay is on for a new config ; a saved choice stays.</summary>
public sealed class AppConfigFingeringDefaultTests
{
    [Fact]
    public void ANewConfig_ShowsThe3DFingering() => Assert.True(new AppConfig().Show3DFingering);

    [Fact]
    public void AConfigWithoutTheField_LoadsOn() =>
        Assert.True(JsonSerializer.Deserialize<AppConfig>("{}")!.Show3DFingering);

    [Fact]
    public void ASavedOff_StaysOff() =>
        Assert.False(JsonSerializer.Deserialize<AppConfig>("{\"Show3DFingering\":false}")!.Show3DFingering);
}
