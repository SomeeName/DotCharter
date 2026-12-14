using System.Reflection;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Sync;

namespace DotCharter.Tests.Presentation.Editor;

/// <summary>
///     A maintenance interface that records each verb it is asked for and answers it with a done result (or a task or sync outcome carrying one) whose key is
///     the verb's name, so a status line read through <c>FakeLocalization.KeysOnly</c> names the verb that ran.
/// </summary>
public class RecordingMaintenance : DispatchProxy
{
    public List<string> Calls { get; } = [];

    public Action? OnCall { get; set; }

    public static (T Maintenance, RecordingMaintenance Recorder) Create<T>() where T : class
    {
        var maintenance = Create<T, RecordingMaintenance>();
        return (maintenance, (RecordingMaintenance)(object)maintenance);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod!.Name;
        var call = args is { Length: > 0 } ? $"{name}({string.Join(",", args)})" : name;
        Calls.Add(call);
        OnCall?.Invoke();
        var done = CommandResult.Done(call);
        if (targetMethod.ReturnType == typeof(CommandResult)) return done;
        if (targetMethod.ReturnType == typeof(Task<CommandResult>)) return Task.FromResult(done);
        return targetMethod.ReturnType == typeof(ArrangementSyncOutcome) ? new ArrangementSyncOutcome(ArrangementSyncSummary.Empty, done) : null;
    }
}
