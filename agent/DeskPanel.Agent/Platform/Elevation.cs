using System.Security.Principal;

namespace DeskPanel.Agent.Platform;

/// <summary>
/// LibreHardwareMonitor loads a kernel driver to reach the CPU's on-die sensors. Without
/// administrator rights that driver never loads and CPU temperature and package power read
/// null while everything else keeps working, so a null temperature is an elevation question
/// before it is a code question.
/// </summary>
internal static class Elevation
{
    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
