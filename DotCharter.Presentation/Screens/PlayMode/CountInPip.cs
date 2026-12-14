// One beat pip under the count-in figure: at 3 the first is lit, at 1 all of them.

namespace DotCharter.Presentation.Screens.PlayMode;

public sealed record CountInPip(bool IsLit)
{
    public const int Steps = 3;

    public static IReadOnlyList<CountInPip> Build(int countdownValue)
    {
        var pips = new CountInPip[Steps];
        for (var i = 0; i < Steps; i++)
            pips[i] = new CountInPip(countdownValue <= Steps - i);
        return pips;
    }
}
