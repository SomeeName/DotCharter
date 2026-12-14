using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotCharter.Tone.Audio;

/// <summary>A present Windows sound device as Plug and Play lists it.</summary>
public sealed record PnpAudioDevice(string InstanceId, string FriendlyName, string Manufacturer);

/// <summary>
/// The software version of unplugging the audio interface: restart its USB
/// device through Windows. Offered only after the watchdog could not reopen a
/// stuck device, and run only when the user clicks, because it needs one
/// Windows admin prompt.
/// </summary>
public interface IAudioDeviceRestarter
{
    /// <summary>The present USB sound device that matches the configured output device, or null when none or several match.</summary>
    Task<PnpAudioDevice?> FindAsync(RigConfig config, CancellationToken cancellationToken = default);

    /// <summary>Restarts <paramref name="device"/> with an admin prompt. False when the user declined or the restart failed.</summary>
    Task<bool> RestartAsync(PnpAudioDevice device, CancellationToken cancellationToken = default);
}

/// <summary>
/// The pure half of the device restart: which device to restart, whether to
/// offer it, and the two command lines. Nothing here starts a process.
/// </summary>
public static partial class AudioDeviceRestartPlan
{
    // Words every interface name carries; they say nothing about WHICH interface.
    private static readonly HashSet<string> GenericWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "asio", "usb", "audio", "driver", "device", "speakers", "speaker", "lautsprecher", "output", "input",
        "line", "wdm", "the", "and", "out", "in", "high", "definition", "digital", "interface",
    };

    /// <summary>The configured output device's name for the configured driver.</summary>
    public static string ConfiguredDeviceName(RigConfig config) =>
        config.AudioDriver.Equals("ASIO", StringComparison.OrdinalIgnoreCase)
            ? config.AsioOutputDeviceName ?? string.Empty
            : config.WasapiOutputDeviceName ?? string.Empty;

    /// <summary>
    /// A Plug and Play instance id of a USB device, and nothing else: letters,
    /// digits and the few separators Windows uses. The id goes onto an elevated
    /// command line, so anything else (quotes, spaces) is refused.
    /// </summary>
    public static bool IsSafeInstanceId(string? instanceId) =>
        instanceId is { Length: > 4 and <= 200 }
        && instanceId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)
        && SafeInstanceId().IsMatch(instanceId);

    /// <summary>
    /// The one USB sound device whose name or maker shares the most words with
    /// the configured device name ("Focusrite USB ASIO" finds the Focusrite).
    /// Null when nothing matches or two devices match equally well: restarting
    /// the wrong device is worse than offering nothing.
    /// </summary>
    public static PnpAudioDevice? PickDevice(string configuredName, IEnumerable<PnpAudioDevice> present)
    {
        var words = Words(configuredName).Where(w => !GenericWords.Contains(w)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) return null;
        var scored = present
            .Where(d => IsSafeInstanceId(d.InstanceId))
            .DistinctBy(d => d.InstanceId, StringComparer.OrdinalIgnoreCase)
            .Select(d => (Device: d, Score: Words(d.FriendlyName + " " + d.Manufacturer)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count(words.Contains)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ToList();
        if (scored.Count == 0) return null;
        if (scored.Count > 1 && scored[1].Score == scored[0].Score) return null;
        return scored[0].Device;
    }

    /// <summary>The restart is offered only while the device is lost, the watchdog gave up, and one device was found.</summary>
    public static bool ShouldOffer(bool deviceLost, bool recoveryGaveUp, PnpAudioDevice? target) =>
        deviceLost && recoveryGaveUp && target is not null && IsSafeInstanceId(target.InstanceId);

    /// <summary>Lists the present sound devices as JSON, without admin rights and without a window.</summary>
    public static ProcessStartInfo BuildQuery(string systemDirectory) => new()
    {
        FileName = Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
        ArgumentList =
        {
            "-NoProfile", "-NonInteractive", "-Command",
            "[Console]::OutputEncoding = [Text.Encoding]::UTF8; " +
            "ConvertTo-Json -Compress -InputObject @(Get-PnpDevice -PresentOnly -Class MEDIA | " +
            "Select-Object InstanceId,FriendlyName,Manufacturer)",
        },
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        // Device names can carry non-ASCII; the script switches its output to UTF-8.
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
        WindowStyle = ProcessWindowStyle.Hidden,
    };

    /// <summary>
    /// <c>pnputil /restart-device "&lt;id&gt;"</c>, elevated through the Windows
    /// admin prompt, with no console window. Throws on an id that is not a safe
    /// USB instance id.
    /// </summary>
    public static ProcessStartInfo BuildRestart(string instanceId, string systemDirectory)
    {
        if (!IsSafeInstanceId(instanceId))
            throw new ArgumentException("Not a USB device instance id.", nameof(instanceId));
        return new ProcessStartInfo
        {
            FileName = Path.Combine(systemDirectory, "pnputil.exe"),
            Arguments = $"/restart-device \"{instanceId}\"",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
    }

    /// <summary>Reads the query's JSON; anything it cannot read is skipped.</summary>
    public static IReadOnlyList<PnpAudioDevice> ParseQuery(string json)
    {
        var devices = new List<PnpAudioDevice>();
        if (string.IsNullOrWhiteSpace(json)) return devices;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var items = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : [doc.RootElement];
            foreach (var item in items.Where(i => i.ValueKind == JsonValueKind.Object))
            {
                var id = Text(item, "InstanceId");
                if (id.Length > 0) devices.Add(new PnpAudioDevice(id, Text(item, "FriendlyName"), Text(item, "Manufacturer")));
            }
        }
        catch (JsonException)
        {
            // Not JSON (PowerShell printed an error instead): no devices.
        }
        return devices;
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static IEnumerable<string> Words(string? text) =>
        WordPattern().Matches(text ?? string.Empty).Select(m => m.Value).Where(w => w.Length >= 3);

    [GeneratedRegex(@"^[A-Za-z0-9_&.#{}\\-]+$")]
    private static partial Regex SafeInstanceId();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordPattern();
}

/// <summary>
/// Runs <see cref="AudioDeviceRestartPlan"/>'s commands: the query hidden and
/// without admin rights, the restart through one admin prompt.
/// </summary>
public sealed class PnpUtilAudioDeviceRestarter(IAppLogger? logger) : IAudioDeviceRestarter
{
    private const int CancelledByUser = 1223;
    private static readonly TimeSpan QueryBudget = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RestartBudget = TimeSpan.FromSeconds(60);

    public async Task<PnpAudioDevice?> FindAsync(RigConfig config, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var name = AudioDeviceRestartPlan.ConfiguredDeviceName(config);
        try
        {
            using var process = Process.Start(AudioDeviceRestartPlan.BuildQuery(Environment.SystemDirectory));
            if (process is null) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(QueryBudget);
            var json = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            _ = await process.StandardError.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var device = AudioDeviceRestartPlan.PickDevice(name, AudioDeviceRestartPlan.ParseQuery(json));
            logger?.Info(AppLogCategory.Audio, device is null
                ? $"Audio device restart: no single USB sound device matches '{name}'; not offering a restart."
                : $"Audio device restart: '{name}' is the USB device '{device.FriendlyName}' ({device.InstanceId}).");
            return device;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or OperationCanceledException or IOException)
        {
            logger?.Warning(AppLogCategory.Audio, "Audio device restart: could not list the sound devices.", ex);
            return null;
        }
    }

    public async Task<bool> RestartAsync(PnpAudioDevice device, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows()) return false;
        logger?.Info(AppLogCategory.Audio, $"Audio device restart: restarting '{device.FriendlyName}' ({device.InstanceId}).");
        try
        {
            using var process = Process.Start(AudioDeviceRestartPlan.BuildRestart(device.InstanceId, Environment.SystemDirectory));
            if (process is null) return false;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RestartBudget);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            logger?.Info(AppLogCategory.Audio, $"Audio device restart: pnputil exited with {process.ExitCode}.");
            return process.ExitCode == 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == CancelledByUser)
        {
            logger?.Info(AppLogCategory.Audio, "Audio device restart: the admin prompt was declined.");
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            logger?.Warning(AppLogCategory.Audio, "Audio device restart failed.", ex);
            return false;
        }
    }
}
