using DotCharter.Services.Ai.Match;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Tests.Services.Audio.Dsp.Tones;

/// <summary>Clips made in code for the game-tone tests, and simple gear: a low-pass and a hard drive.</summary>
internal static class GameToneClips
{
    public const int Rate = 48_000;

    /// <summary>Eight plucked notes of six partials each, half a second apart, at DI level.</summary>
    public static float[] Plucks(double seconds = 4)
    {
        var length = (int)(seconds * Rate);
        var mono = new float[length];
        int[] steps = [0, 3, 5, 7, 10, 7, 5, 3];
        for (var n = 0; n * Rate / 2 < length; n++)
        {
            var hz = 110 * Math.Pow(2, steps[n % steps.Length] / 12.0);
            for (var i = n * Rate / 2; i < length; i++)
            {
                var t = (i - n * Rate / 2) / (double)Rate;
                var env = Math.Exp(-t * 3);
                double v = 0;
                for (var h = 1; h <= 6; h++) v += Math.Sin(2 * Math.PI * hz * h * t) / h;
                mono[i] += (float)(0.15 * env * v);
            }
        }

        return mono;
    }

    /// <summary>Two one-pole low-passes at <paramref name="hz" />: takes the top end down.</summary>
    public static float[] LowPass(float[] x, double hz = 700)
    {
        var y = (float[])x.Clone();
        var k = (float)(1 - Math.Exp(-2 * Math.PI * hz / Rate));
        for (var pass = 0; pass < 2; pass++)
        {
            var s = 0f;
            for (var i = 0; i < y.Length; i++) y[i] = s += k * (y[i] - s);
        }

        return y;
    }

    /// <summary>A hard drive: lots of gain into a soft clipper.</summary>
    public static float[] Drive(float[] x) => [.. x.Select(v => 0.5f * MathF.Tanh(30f * v))];

    public static float[] Scale(float[] x, float gain) => [.. x.Select(v => v * gain)];

    /// <summary>One of the real game takes in <c>Fixtures/</c>: a 16-bit mono PCM WAV, the samples of its data chunk.</summary>
    public static float[] ReadFixture(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Services", "Audio", "Dsp", "Tones", "Fixtures", name);
        var bytes = File.ReadAllBytes(path);
        var at = 12;
        while (at + 8 <= bytes.Length)
        {
            var size = BitConverter.ToInt32(bytes, at + 4);
            if (bytes[at] == 'd' && bytes[at + 1] == 'a' && bytes[at + 2] == 't' && bytes[at + 3] == 'a')
                return [.. Enumerable.Range(0, size / 2).Select(i => BitConverter.ToInt16(bytes, at + 8 + 2 * i) / 32768f)];
            at += 8 + size + (size & 1);
        }

        throw new InvalidDataException($"{path} has no data chunk");
    }
}

/// <summary>A game renderer that never touches a game: <see cref="Play" /> makes the take from the clip.</summary>
internal sealed class FakeGameToneRenderer : IGameToneRenderer
{
    public string? Refusal { get; set; }

    public Func<float[], float[]> Play { get; set; } = x => x;

    public int Connects { get; private set; }

    public List<RsTone> Rendered { get; } = [];

    public int SampleRate => GameToneClips.Rate;

    public GameRenderAvailability Availability() => new(Refusal);

    public Task<GameRenderAvailability> ConnectAsync(CancellationToken ct)
    {
        Connects++;
        return Task.FromResult(Availability());
    }

    /// <summary>Refusals the next renders answer, one per render, before renders play.</summary>
    public Queue<string> RenderRefusals { get; } = new();

    /// <summary>How the game is once a wait for it is over (null: ready).</summary>
    public string? RefusalAfterWait { get; set; }

    public int Waits { get; private set; }

    public Task<GameRenderAvailability> WaitUntilReadyAsync(TimeSpan limit, CancellationToken ct)
    {
        Waits++;
        Refusal = RefusalAfterWait;
        return Task.FromResult(Availability());
    }

    public Task<IReadOnlyList<GameRenderResult>> RenderAsync(float[] di, IReadOnlyList<RsTone> tones, CancellationToken ct)
    {
        Rendered.AddRange(tones);
        if (RenderRefusals.TryDequeue(out var refused))
            return Task.FromResult<IReadOnlyList<GameRenderResult>>([.. tones.Select(_ => GameRenderResult.Refused(refused))]);
        // As the real one: the take is the clip plus the quarter second of tail.
        var take = new float[di.Length + GameToneClips.Rate / 4];
        Play(di).CopyTo(take, 0);
        return Task.FromResult<IReadOnlyList<GameRenderResult>>([.. tones.Select(_ => new GameRenderResult(take, null))]);
    }
}

/// <summary>An offline rig host that runs the given process over each render in place.</summary>
internal sealed class FuncRigHost(Func<DcRigPreset, float[], float[]> process) : IOfflineRigHost
{
    public List<DcRigPreset> Rigs { get; } = [];

    public bool IsAvailable => true;

    public string Describe() => "fake";

    public void Render(DcRigPreset rig, float[] left, float[] right, int sampleRate)
    {
        if (rig.Modules.Count == 0) return;
        Rigs.Add(rig);
        process(rig, left).CopyTo(left, 0);
        process(rig, right).CopyTo(right, 0);
    }

    public void Dispose()
    {
    }
}
