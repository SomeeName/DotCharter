using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>
///     #1532 point 7 on the Sound view model alone: without the Apply step every edit is handed to the source the moment
///     it is made, one Apply each; a first fret digit a second one could join waits for it (or for the join time), so
///     "12" is one Apply; the Frets code and Fix all are one Apply however many strings they touch; the staged bar never
///     shows; and "All N uses" is a switch the next edits follow.
/// </summary>
public sealed class InspectorSoundImmediateTests
{
    private readonly JoinClock _clock = new();

    /// <summary>A clock that moves only when told; its timers fire when it passes their time.</summary>
    private sealed class JoinClock : TimeProvider
    {
        private readonly List<(DateTimeOffset Due, TimerCallback Callback, object? State, Timer Handle)> _timers = [];
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var handle = new Timer();
            _timers.Add((_now + dueTime, callback, state, handle));
            return handle;
        }

        public void Advance(TimeSpan by)
        {
            _now += by;
            foreach (var timer in _timers.Where(t => t.Due <= _now && !t.Handle.Disposed).ToList())
            {
                timer.Handle.Dispose();
                timer.Callback(timer.State);
            }
        }

        public sealed class Timer : ITimer
        {
            public bool Disposed { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period) => false;

            public void Dispose() => Disposed = true;

            public ValueTask DisposeAsync()
            {
                Disposed = true;
                return ValueTask.CompletedTask;
            }
        }
    }

    private InspectorSoundViewModel New(FakeInspectorSoundSource source)
    {
        source.StagesEdits = false;
        return new InspectorSoundViewModel(source, FakeLocalization.KeysOnly(), _clock);
    }

    [Fact]
    public void EachEdit_IsAppliedAtOnce_AsItsOwnApply()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        var played = Enumerable.Range(0, source.Current.Strings.Count).First(i => source.Current.Strings[i].Fret is > 0);

        vm.SelectStringCommand.Execute(played);
        vm.SetMuteCommand.Execute((int)MuteType.Palm);
        vm.SetCellCommand.Execute(new SoundCellPick(PendingFields.Accent, played, 1));

        Assert.Equal(2, source.Applied.Count);
        Assert.Single(source.Applied[0]);
        Assert.Equal(MuteType.Palm, (MuteType)source.Current.Strings[played].Mute);
        Assert.True(source.Current.Strings[played].Techniques.Accent);
        Assert.False(vm.HasPending);
        Assert.False(vm.ShowsStagedBar);
    }

    [Fact]
    public void TypingTwelve_IsOneApply_AndAFirstDigitAloneIsWrittenOnceTheJoinTimePasses()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        vm.SelectStringCommand.Execute(2);

        vm.HandleKey(SoundKey.Digit, 1);
        Assert.Empty(source.Applied);
        vm.HandleKey(SoundKey.Digit, 2);

        Assert.Single(source.Applied);
        Assert.Equal(12, source.Current.Strings[2].Fret);

        vm.HandleKey(SoundKey.Digit, 1);
        Assert.Single(source.Applied);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, source.Applied.Count);
        Assert.Equal(1, source.Current.Strings[2].Fret);
    }

    [Fact]
    public void ADigitNoSecondOneCanJoin_IsWrittenAtOnce()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        vm.SelectStringCommand.Execute(2);

        vm.HandleKey(SoundKey.Digit, 7);

        Assert.Single(source.Applied);
        Assert.Equal(7, source.Current.Strings[2].Fret);
    }

    [Fact]
    public void TheFretsCode_IsOneApply()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        var frets = source.Current.Strings.Select(s => s.Fret).ToList();
        var changed = frets.Select(f => f is { } v ? v + 2 : (int?)null).ToList();

        vm.Shape.TypeFretsCommand.Execute(InspectorSoundShape.CodeOf(changed));

        Assert.Single(source.Applied);
        Assert.Equal(changed, source.Current.Strings.Select(s => s.Fret).ToList());
    }

    [Fact]
    public void AllUses_IsASwitch_TheNextEditsFollow()
    {
        var source = FakeInspectorSoundSource.Chord();
        source.Show(source.Current with { Uses = 3 });
        var vm = New(source);
        var played = Enumerable.Range(0, source.Current.Strings.Count).First(i => source.Current.Strings[i].Fret is > 0);
        Assert.True(vm.Footer.ShowsAllUses);

        vm.Footer.ToggleAllUsesCommand.Execute(null);
        vm.SetCellCommand.Execute(new SoundCellPick(PendingFields.Vibrato, played, 1));

        Assert.Single(source.AppliedToEveryUse);
        Assert.Empty(source.Applied);
    }

    [Fact]
    public void WithStaging_NothingIsAppliedUntilApply()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        source.StagesEdits = true;
        var played = Enumerable.Range(0, source.Current.Strings.Count).First(i => source.Current.Strings[i].Fret is > 0);

        vm.SetCellCommand.Execute(new SoundCellPick(PendingFields.Vibrato, played, 1));

        Assert.Empty(source.Applied);
        Assert.True(vm.ShowsStagedBar);
        vm.ApplyStayCommand.Execute(null);
        Assert.Single(source.Applied);
    }
}
