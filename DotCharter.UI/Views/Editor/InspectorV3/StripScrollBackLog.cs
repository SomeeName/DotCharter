using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     Writes one log line when a strip's sideways scroll jumps back toward its start in a single step that the mouse
///     wheel did not cause (on the owner's machine, dragging the Song strip's scrollbar thumb sends the strip to
///     its far left, and no headless run shows it). The line says how far it jumped, whether the thumb was held, and the
///     call chain that set the new offset, so one drag in the real app names what moved it. At most one line every two
///     seconds; the lines held back in between are counted in the next one.
/// </summary>
internal sealed class StripScrollBackLog
{
    /// <summary>The smallest single backward step that counts as a jump: larger than a usual drag step.</summary>
    internal const double MinJump = 60;

    private const int MaxFrames = 16;
    private static readonly System.Reflection.Assembly PropertySystem = typeof(AvaloniaObject).Assembly;
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan WheelWindow = TimeSpan.FromMilliseconds(300);

    private readonly string _name;
    private readonly Action<string> _write;
    private readonly TimeProvider _clock;
    private long? _lastWheel;
    private long? _lastLine;
    private int _held;

    internal StripScrollBackLog(string name, Action<string> write, TimeProvider clock)
    {
        _name = name;
        _write = write;
        _clock = clock;
    }

    /// <summary>Where the app's lines go: the app log's Input category, set at startup (<c>AppStartupSequence</c>).</summary>
    public static Action<string>? Sink { get; set; }

    /// <summary>A log for <paramref name="name" /> that writes to <see cref="Sink" /> as it is when a line is written.</summary>
    internal static StripScrollBackLog ToSink(string name) => new(name, static line => Sink?.Invoke(line), TimeProvider.System);

    /// <summary>Watches <paramref name="strip" /> until the returned handle is disposed.</summary>
    internal IDisposable Watch(ScrollViewer strip)
    {
        void OnWheel(object? sender, PointerWheelEventArgs e) => _lastWheel = _clock.GetTimestamp();

        void OnOffset(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != ScrollViewer.OffsetProperty) return;
            var (from, to) = ((Vector)e.OldValue!, (Vector)e.NewValue!);
            Observe(from.X, to.X, strip.Viewport.Width, strip.Extent.Width, ThumbHeld(strip));
        }

        strip.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel, handledEventsToo: true);
        strip.PropertyChanged += OnOffset;
        return new Unhook(() =>
        {
            strip.RemoveHandler(InputElement.PointerWheelChangedEvent, OnWheel);
            strip.PropertyChanged -= OnOffset;
        });
    }

    /// <summary>One change of the strip's sideways offset. Logs it when it is a jump back the wheel did not make.</summary>
    internal void Observe(double from, double to, double viewport, double extent, bool thumbHeld)
    {
        if (!IsJumpBack(from, to)) return;
        if (_lastWheel is { } wheel && _clock.GetElapsedTime(wheel) < WheelWindow) return;
        if (_lastLine is { } line && _clock.GetElapsedTime(line) < Quiet)
        {
            _held++;
            return;
        }

        var held = _held > 0 ? string.Create(CultureInfo.InvariantCulture, $" ({_held} more held back)") : "";
        _lastLine = _clock.GetTimestamp();
        _held = 0;
        _write(string.Create(CultureInfo.InvariantCulture,
            $"{_name} scrolled back {from:0} -> {to:0} px (view {viewport:0}, content {extent:0}, thumb held {thumbHeld}){held}; set by: {CallChain()}"));
    }

    /// <summary>A single step back of at least <see cref="MinJump" /> px.</summary>
    internal static bool IsJumpBack(double from, double to) =>
        double.IsFinite(from) && double.IsFinite(to) && from - to >= MinJump;

    private static bool ThumbHeld(ScrollViewer strip) =>
        strip.GetVisualDescendants().OfType<Thumb>().Any(static t => t.Classes.Contains(":pressed"));

    /// <summary>
    ///     The callers that led to the change, innermost first, without this type's own frames, repeats or the property
    ///     system's plumbing (Avalonia.Base), so the control or app code that set the offset is near the front.
    /// </summary>
    private static string CallChain()
    {
        var text = new StringBuilder();
        var count = 0;
        string? previous = null;
        foreach (var frame in new StackTrace(1, false).GetFrames())
        {
            var method = frame.GetMethod();
            // A lambda's or local function's frame belongs to a generated nested type: name its outer type instead.
            var type = method?.DeclaringType;
            while (type is { Name: ['<', ..], DeclaringType: not null }) type = type.DeclaringType;
            if (type is null || type == typeof(StripScrollBackLog) || type.Assembly == PropertySystem) continue;
            var name = type.Name + "." + method!.Name;
            if (name == previous) continue;
            previous = name;
            if (text.Length > 0) text.Append(" < ");
            text.Append(name);
            if (++count == MaxFrames) break;
        }

        return text.ToString();
    }

    private sealed class Unhook(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
