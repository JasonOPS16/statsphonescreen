using DeskPanel.Agent.Adb;

namespace DeskPanel.Agent.Tests;

/// <summary>
/// Getting these formats wrong means the agent silently never sees the phone, so each shape
/// adb actually emits is pinned down.
/// </summary>
public class AdbDevicesTests
{
    [Fact]
    public void An_empty_payload_means_nothing_is_plugged_in()
    {
        Assert.Empty(AdbDevices.ParseTrackPayload(""));
        Assert.Empty(AdbDevices.ParseTrackPayload("\n"));
    }

    [Fact]
    public void Parses_a_single_ready_device()
    {
        IReadOnlyList<AdbDevice> devices = AdbDevices.ParseTrackPayload("emulator-5554\tdevice\n");

        AdbDevice device = Assert.Single(devices);
        Assert.Equal("emulator-5554", device.Serial);
        Assert.Equal(AdbDeviceState.Ready, device.State);
        Assert.True(device.IsUsable);
    }

    [Fact]
    public void Parses_several_devices_in_different_states()
    {
        IReadOnlyList<AdbDevice> devices = AdbDevices.ParseTrackPayload(
            "emulator-5554\tdevice\nR5CT10ABCDE\tunauthorized\n1A2B3C\toffline\n");

        Assert.Equal(3, devices.Count);
        Assert.Equal(AdbDeviceState.Ready, devices[0].State);
        Assert.Equal(AdbDeviceState.Unauthorized, devices[1].State);
        Assert.Equal(AdbDeviceState.Offline, devices[2].State);
        Assert.Single(devices, d => d.IsUsable);
    }

    [Theory]
    [InlineData("device", AdbDeviceState.Ready)]
    [InlineData("offline", AdbDeviceState.Offline)]
    [InlineData("unauthorized", AdbDeviceState.Unauthorized)]
    [InlineData("authorizing", AdbDeviceState.Authorizing)]
    [InlineData("bootloader", AdbDeviceState.Other)]
    [InlineData("recovery", AdbDeviceState.Other)]
    [InlineData("sideload", AdbDeviceState.Other)]
    [InlineData("DEVICE", AdbDeviceState.Ready)]
    public void Recognises_the_states_adb_reports(string text, AdbDeviceState expected)
    {
        Assert.Equal(expected, AdbDevices.ParseState(text));
    }

    [Fact]
    public void A_phone_awaiting_the_usb_debugging_prompt_is_not_usable()
    {
        // The plan calls this out: some phones revoke authorisation after 7 days, and the
        // agent must say so rather than retry forever against a device that cannot answer.
        IReadOnlyList<AdbDevice> devices =
            AdbDevices.ParseTrackPayload("R5CT10ABCDE\tunauthorized\n");

        Assert.False(Assert.Single(devices).IsUsable);
    }

    [Fact]
    public void Tolerates_space_separated_output_from_other_adb_versions()
    {
        IReadOnlyList<AdbDevice> devices =
            AdbDevices.ParseTrackPayload("emulator-5554   device\n");

        Assert.Equal(AdbDeviceState.Ready, Assert.Single(devices).State);
    }

    [Fact]
    public void Ignores_a_line_with_no_state()
    {
        Assert.Empty(AdbDevices.ParseTrackPayload("emulator-5554\n"));
    }

    [Theory]
    [InlineData("host-14 tcp:8765 tcp:8765\n")]
    [InlineData("(reverse) tcp:8765 tcp:8765\n")]
    [InlineData("host-1 tcp:1234 tcp:1234\nhost-2 tcp:8765 tcp:8765\n")]
    public void Finds_our_tunnel_in_reverse_list_output(string output)
    {
        Assert.True(AdbDevices.ReverseListHasPort(output, 8765));
    }

    [Theory]
    [InlineData("")]
    [InlineData("host-14 tcp:1234 tcp:1234\n")]
    [InlineData("host-14 tcp:8765 tcp:9999\n")]   // someone else's tunnel, one end on our port
    [InlineData("host-14 tcp:9999 tcp:8765\n")]
    [InlineData("tcp:8765\n")]
    public void Does_not_mistake_another_tunnel_for_ours(string output)
    {
        Assert.False(AdbDevices.ReverseListHasPort(output, 8765));
    }

    [Fact]
    public void Locates_the_adb_this_machine_already_has()
    {
        // The downloaded copy is a fallback; sharing the user's adb avoids the version fight
        // that happens when Android Studio restarts the server with its own binary.
        string? adb = AdbLocator.FindExisting();

        Assert.NotNull(adb);
        Assert.True(File.Exists(adb));
        Assert.EndsWith("adb.exe", adb, StringComparison.OrdinalIgnoreCase);
    }
}
