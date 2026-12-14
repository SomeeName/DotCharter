using System.Diagnostics;
using DotCharter.Tone.Audio;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
/// The "Restart audio device" fallback: which USB device it restarts, when the
/// app offers it, and the exact command lines. Nothing here starts a process;
/// the restart itself needs an admin prompt and a real interface.
/// </summary>
public sealed class AudioDeviceRestartPlanTests
{
    private const string System32 = @"C:\Windows\System32";
    private const string FocusriteId = @"USB\VID_1235&PID_8210&MI_00\7&1A2B3C&0&0000";

    private static readonly PnpAudioDevice Focusrite = new(FocusriteId, "Focusrite USB Audio", "Focusrite");
    private static readonly PnpAudioDevice Realtek = new(@"HDAUDIO\FUNC_01&VEN_10EC&DEV_0897\4&2&0&0001", "Realtek High Definition Audio", "Realtek");
    private static readonly PnpAudioDevice Webcam = new(@"USB\VID_046D&PID_085C&MI_02\6&3&0&0002", "C922 Pro Stream Webcam", "Microsoft");

    [Fact]
    public void The_restart_is_pnputil_restart_device_elevated_with_the_quoted_id()
    {
        var start = AudioDeviceRestartPlan.BuildRestart(FocusriteId, System32);

        Assert.Equal(@"C:\Windows\System32\pnputil.exe", start.FileName);
        Assert.Equal($"/restart-device \"{FocusriteId}\"", start.Arguments);
        Assert.True(start.UseShellExecute, "the admin prompt needs the shell");
        Assert.Equal("runas", start.Verb);
        Assert.Equal(ProcessWindowStyle.Hidden, start.WindowStyle);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"HDAUDIO\FUNC_01&VEN_10EC\4&2")]
    [InlineData("USB\\VID_1235\" & calc.exe & \"")]
    [InlineData(@"USB\VID_1235 PID_8210")]
    [InlineData("USB\\VID_1235;whoami")]
    public void An_id_that_is_not_a_plain_USB_instance_id_is_never_put_on_the_command_line(string id)
    {
        Assert.False(AudioDeviceRestartPlan.IsSafeInstanceId(id));
        Assert.Throws<ArgumentException>(() => AudioDeviceRestartPlan.BuildRestart(id, System32));
    }

    [Fact]
    public void The_query_lists_present_sound_devices_without_a_window_or_admin_rights()
    {
        var start = AudioDeviceRestartPlan.BuildQuery(System32);

        Assert.EndsWith(@"WindowsPowerShell\v1.0\powershell.exe", start.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.False(start.UseShellExecute);
        Assert.True(start.CreateNoWindow);
        Assert.True(string.IsNullOrEmpty(start.Verb), "the query must not ask for admin rights");
        Assert.Contains(start.ArgumentList, a => a.Contains("Get-PnpDevice -PresentOnly -Class MEDIA", StringComparison.Ordinal));
    }

    [Fact]
    public void The_query_output_is_read_as_one_device_or_many()
    {
        var many = AudioDeviceRestartPlan.ParseQuery(
            """[{"InstanceId":"USB\\VID_1235&PID_8210&MI_00\\7&1A2B3C&0&0000","FriendlyName":"Focusrite USB Audio","Manufacturer":"Focusrite"},{"InstanceId":"X","FriendlyName":null}]""");
        Assert.Equal(2, many.Count);
        Assert.Equal(Focusrite, many[0]);

        var one = AudioDeviceRestartPlan.ParseQuery("""{"InstanceId":"USB\\A","FriendlyName":"B","Manufacturer":"C"}""");
        Assert.Equal(new PnpAudioDevice(@"USB\A", "B", "C"), Assert.Single(one));

        Assert.Empty(AudioDeviceRestartPlan.ParseQuery("Get-PnpDevice : not recognized"));
        Assert.Empty(AudioDeviceRestartPlan.ParseQuery(""));
    }

    [Theory]
    [InlineData("Focusrite USB ASIO")]
    [InlineData("Speakers (Focusrite USB Audio)")]
    public void The_configured_device_name_finds_its_USB_device(string configured) =>
        Assert.Equal(Focusrite, AudioDeviceRestartPlan.PickDevice(configured, [Realtek, Webcam, Focusrite]));

    [Fact]
    public void No_match_two_equal_matches_or_a_non_USB_device_offers_nothing()
    {
        // Only generic words: nothing says which interface.
        Assert.Null(AudioDeviceRestartPlan.PickDevice("USB Audio ASIO Driver", [Focusrite, Webcam]));
        // Two Focusrite interfaces: restarting the wrong one is worse than nothing.
        var second = Focusrite with { InstanceId = @"USB\VID_1235&PID_8211&MI_00\7&99&0&0000" };
        Assert.Null(AudioDeviceRestartPlan.PickDevice("Focusrite USB ASIO", [Focusrite, second]));
        // The onboard chip is not a USB device.
        Assert.Null(AudioDeviceRestartPlan.PickDevice("Realtek ASIO", [Realtek]));
    }

    [Fact]
    public void The_restart_is_offered_only_after_the_watchdog_gave_up_on_a_lost_device_it_could_name()
    {
        Assert.True(AudioDeviceRestartPlan.ShouldOffer(deviceLost: true, recoveryGaveUp: true, Focusrite));
        Assert.False(AudioDeviceRestartPlan.ShouldOffer(deviceLost: true, recoveryGaveUp: false, Focusrite));
        Assert.False(AudioDeviceRestartPlan.ShouldOffer(deviceLost: false, recoveryGaveUp: true, Focusrite));
        Assert.False(AudioDeviceRestartPlan.ShouldOffer(deviceLost: true, recoveryGaveUp: true, null));
        Assert.False(AudioDeviceRestartPlan.ShouldOffer(deviceLost: true, recoveryGaveUp: true, Realtek));
    }

    [Fact]
    public void The_configured_name_follows_the_driver()
    {
        var config = new RigConfig { AudioDriver = "ASIO", AsioOutputDeviceName = "Focusrite USB ASIO", WasapiOutputDeviceName = "Speakers (Realtek)" };
        Assert.Equal("Focusrite USB ASIO", AudioDeviceRestartPlan.ConfiguredDeviceName(config));
        config.AudioDriver = "WASAPI";
        Assert.Equal("Speakers (Realtek)", AudioDeviceRestartPlan.ConfiguredDeviceName(config));
    }
}
