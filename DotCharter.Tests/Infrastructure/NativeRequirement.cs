namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     What a test does when <c>juce_sharp.dll</c> will not load. On a developer machine
///     without the DLL the test skips. The merge train sets
///     <c>DOTCHARTER_REQUIRE_NATIVE=1</c>, and then the same condition FAILS the test: a broken
///     native pair must not turn the train green by making its tests skip. GPU skips are not
///     routed through here; a machine without a GPU is allowed.
/// </summary>
public static class NativeRequirement
{
    public const string EnvironmentVariable = "DOTCHARTER_REQUIRE_NATIVE";

    public enum Outcome { Run, Skip, Fail }

    /// <summary>The decision, pure: <paramref name="requireNative" /> is the variable's value.</summary>
    public static Outcome Decide(bool nativeUnavailable, string? requireNative) =>
        !nativeUnavailable ? Outcome.Run
        : requireNative == "1" ? Outcome.Fail
        : Outcome.Skip;

    /// <summary>Use in place of <c>Assert.SkipWhen(nativeUnavailable, reason)</c>.</summary>
    public static void SkipWhenUnavailable(bool nativeUnavailable, string reason)
    {
        if (Decide(nativeUnavailable, Environment.GetEnvironmentVariable(EnvironmentVariable)) == Outcome.Fail)
            Assert.Fail($"{reason} ({EnvironmentVariable}=1: the native pair is required here, so this is a failure, not a skip)");
        Assert.SkipWhen(nativeUnavailable, reason);
    }
}
