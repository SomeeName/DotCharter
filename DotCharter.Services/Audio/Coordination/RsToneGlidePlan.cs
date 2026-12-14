using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     The steps a live tone takes from where the last apply left its trailing gain
///     (and its amp chain's output trim) to its measured level in the current maps:
///     at most <c>stepDb</c> per step, 1 to 96 steps. Each step is an ordinary apply
///     of the same chain with one gain value changed, and the gain module ramps each
///     across a block. Pure: the coordinator's apply worker walks it.
/// </summary>
internal readonly record struct RsToneGlidePlan(float Start, float End, float? AmpFrom, float AmpMove, int Steps)
{
    /// <summary>The plan, or null when there is nothing to glide (no gain on either
    /// side, or a move under 0.05 dB) and the tone is simply applied.</summary>
    public static RsToneGlidePlan? For(DcRigPreset target, float? appliedGainDb, float? appliedAmpLevelDb, float stepDb)
    {
        var to = RsToneLevelling.TrailingGainDb(target);
        var ampTo = RsToneLevelling.AmpLevelDb(target);
        var ampMove = ampTo is { } at && appliedAmpLevelDb is { } af ? at - af : 0f;
        if (to is not { } end || appliedGainDb is not { } start ||
            (MathF.Abs(end - start) < 0.05f && MathF.Abs(ampMove) < 0.05f))
        {
            return null;
        }

        var steps = Math.Clamp((int)MathF.Ceiling(MathF.Max(MathF.Abs(end - start), MathF.Abs(ampMove)) / stepDb), 1, 96);
        return new RsToneGlidePlan(start, end, appliedAmpLevelDb, ampMove, steps);
    }

    /// <summary>The trailing gain after step <paramref name="i" /> (1-based); the last is exactly <see cref="End" />.</summary>
    public float GainAt(int i) => i == Steps ? End : Start + (End - Start) * i / Steps;

    /// <summary>The amp chain's output trim after step <paramref name="i" />.</summary>
    public float AmpAt(int i) => AmpFrom!.Value + AmpMove * i / Steps;

    /// <summary>The rig to apply at step <paramref name="i" />: the target itself on the last.</summary>
    public DcRigPreset PresetAt(DcRigPreset target, int i)
    {
        if (i == Steps) return target;
        var step = RsToneLevelling.WithTrailingGain(target, GainAt(i));
        return AmpMove != 0f ? RsToneLevelling.WithAmpLevel(step, AmpAt(i)) : step;
    }
}
