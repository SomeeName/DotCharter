using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests;

/// <summary>The chord-naming policy tests hand to services and importers: naming on, the defaults.</summary>
internal static class TestChordNaming
{
    public static IChordNamingPolicy Policy => FixedChordNamingPolicy.Default;
}
