using Microsoft.Win32;

namespace DeskPanel.Agent.Platform;

/// <summary>
/// Whether the kernel driver that LibreHardwareMonitor needs for on-die CPU sensors is present.
///
/// LHM 0.9.x reads Intel MSRs through PawnIO, not the old WinRing0: it ships the PawnIO
/// modules (<c>IntelMSR.bin</c> and friends) but not the driver, which is installed separately
/// and is signed and HVCI-compatible. Without it, CPU temperature and clock read null and CPU
/// package power reads a misleading 0 W, no matter how elevated the process is — so "sensor is
/// null" is a driver question as often as an elevation one.
/// </summary>
internal static class KernelDriver
{
    private const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\PawnIO";

    public static bool IsPawnIoInstalled
    {
        get
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(ServiceKey);
                return key is not null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Unreadable is not the same as absent; say nothing rather than mislead.
                return false;
            }
        }
    }

    /// <summary>Why on-die CPU sensors may be missing, or null when nothing is obviously wrong.</summary>
    public static string? DiagnoseMissingCpuSensors()
    {
        if (!IsPawnIoInstalled)
        {
            return "PawnIO is not installed. LibreHardwareMonitor reads Intel MSRs through it, so "
                 + "CPU temperature and clock will be null and CPU package power will read 0 W. "
                 + "Install it with: winget install namazso.PawnIO";
        }

        if (!Elevation.IsElevated)
        {
            return "Not running as administrator. PawnIO is installed, but the driver cannot be "
                 + "opened without elevation, so on-die CPU sensors will be null.";
        }

        return null;
    }
}
