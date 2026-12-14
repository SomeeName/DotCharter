using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Infrastructure.Input;
using DotCharter.UI.Input;

namespace DotCharter.Tests.UI.Input;

/// <summary>
///     <see cref="GetReadyKeyRouter" />: the Get Ready screen's printed shortcuts
///     reach its two commands, and nothing else is claimed. No Avalonia.
/// </summary>
public sealed class GetReadyKeyRouterTests
{
    private sealed class KeySource : IKeyGestureSource
    {
        public event EventHandler<ScreenKeyEventArgs>? KeyPressed;

        public ScreenKeyEventArgs Press(ScreenKey key, bool textInputFocused = false)
        {
            var args = new ScreenKeyEventArgs(key, textInputFocused);
            KeyPressed?.Invoke(this, args);
            return args;
        }
    }

    private sealed class Rig
    {
        public int Starts;
        public int Tuners;
        public bool CanHandle = true;
        public bool CanStart = true;
        public readonly KeySource Keys = new();

        public Rig()
        {
            var router = new GetReadyKeyRouter(() => CanHandle,
                new RelayCommand(() => Starts++, () => CanStart), new RelayCommand(() => Tuners++));
            router.Attach(Keys);
            Router = router;
        }

        public GetReadyKeyRouter Router { get; }
    }

    [Fact]
    public void Enter_Starts_AndT_OpensTheTuner()
    {
        var rig = new Rig();

        Assert.True(rig.Keys.Press(ScreenKey.Enter).Handled);
        Assert.True(rig.Keys.Press(ScreenKey.T).Handled);

        Assert.Equal(1, rig.Starts);
        Assert.Equal(1, rig.Tuners);
    }

    [Fact]
    public void Escape_IsLeftToTheShell()
    {
        var rig = new Rig();

        Assert.False(rig.Keys.Press(ScreenKey.Escape).Handled);
        Assert.Equal(0, rig.Starts + rig.Tuners);
    }

    [Fact]
    public void NothingIsClaimed_WhileTheScreenCannotTakeKeys_OrTheCommandCannotRun()
    {
        var rig = new Rig { CanHandle = false };
        Assert.False(rig.Keys.Press(ScreenKey.Enter).Handled);

        rig.CanHandle = true;
        rig.CanStart = false;
        Assert.False(rig.Keys.Press(ScreenKey.Enter).Handled);

        Assert.Equal(0, rig.Starts);
    }

    [Fact]
    public void Detach_StopsListening()
    {
        var rig = new Rig();
        rig.Router.Detach(rig.Keys);

        Assert.False(rig.Keys.Press(ScreenKey.Enter).Handled);
        Assert.Equal(0, rig.Starts);
    }
}
