namespace DotCharter.Services.Export.DynamicDifficulty;

/// <summary>
///     A package arrangement that needs generated difficulty levels could not get them. A <c>.psarc</c>
///     is never written without dynamic difficulty, so the whole build stops. The package builder's
///     per-arrangement catch does not swallow this one.
/// </summary>
public sealed class DynamicDifficultyUnavailableException(string arrangementName, Exception inner)
    : Exception($"The package was not written: the difficulty levels of arrangement '{arrangementName}' could not be generated ({inner.Message}).", inner)
{
    public string ArrangementName { get; } = arrangementName;
}
