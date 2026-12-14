using System.Windows.Input;
using DotCharter.Services.Infrastructure.Input;

namespace DotCharter.UI.Input;

/// <summary>
///     The Get Ready screen's keyboard: turns the key presses its hosting view
///     publishes into the screen's two commands. A plain class with no Avalonia
///     in it; <c>PlayModeViewModel</c> builds it and forwards
///     <c>AttachKeySource</c> / <c>DetachKeySource</c> to it.
/// </summary>
public sealed class GetReadyKeyRouter
{
    private readonly Func<bool> _canHandle;
    private readonly ICommand _start;
    private readonly ICommand _tuner;

    /// <param name="canHandle">False while an overlay owns the keyboard or another screen shows.</param>
    /// <param name="start">What Start means (the tuning check's confirm).</param>
    /// <param name="tuner">What Tuner means.</param>
    public GetReadyKeyRouter(Func<bool> canHandle, ICommand start, ICommand tuner)
    {
        _canHandle = canHandle;
        _start = start;
        _tuner = tuner;
    }

    /// <summary>
    ///     Takes the screen's key presses from <paramref name="keys" />. A screen
    ///     hosted from two places attaches both hosts' sources;
    ///     <see cref="Detach" /> undoes one.
    /// </summary>
    public void Attach(IKeyGestureSource keys) => keys.KeyPressed += OnKey;

    public void Detach(IKeyGestureSource keys) => keys.KeyPressed -= OnKey;

    /// <summary>
    ///     The printed shortcuts, from the SAME list the strip is drawn from
    ///     (<see cref="GetReadyKeys" />). Escape is deliberately not claimed here:
    ///     the app has one Escape chain, in the shell, and claiming it here would
    ///     navigate back twice.
    /// </summary>
    private void OnKey(object? sender, ScreenKeyEventArgs e)
    {
        if (e.Handled || !_canHandle()) return;

        var action = GetReadyKeys.Resolve(e.Key, e.TextInputFocused);
        if (!GetReadyKeys.IsClaimedByTheScreen(action)) return;

        var command = action switch
        {
            GetReadyKeyAction.Start => _start,
            GetReadyKeyAction.Tuner => _tuner,
            _ => null,
        };
        if (command == null || !command.CanExecute(null)) return;

        command.Execute(null);
        e.Handled = true;
    }
}
