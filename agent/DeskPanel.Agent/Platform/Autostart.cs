using System.Diagnostics;
using System.Text;

namespace DeskPanel.Agent.Platform;

/// <summary>
/// Registers the agent to start when you log in, elevated and without a prompt.
///
/// A scheduled task rather than a Startup shortcut or a Run key, because the agent needs
/// administrator rights for CPU temperature, clock and power. A shortcut would raise a UAC
/// prompt on every single boot; a task registered once with the highest available privileges
/// runs silently from then on.
///
/// This is the one part of the agent that changes anything on the machine, and it only ever
/// runs because somebody clicked "Start at login" in the tray. The read-only rule the rest
/// of the agent follows is about the network surface: no request from the phone, authorised
/// or otherwise, can reach this.
/// </summary>
public static class Autostart
{
    public const string TaskName = "DeskPanel Agent";

    /// <summary>Whether the logon task exists. Says nothing about where it points.</summary>
    public static bool IsEnabled() => Run(["/Query", "/TN", TaskName]).ExitCode == 0;

    /// <summary>
    /// Registers, or re-registers, the task against the running executable.
    /// </summary>
    /// <remarks>
    /// Always overwrites. The common reason to click this when it is already on is that the
    /// exe moved, and silently keeping a task that points at a path which no longer exists
    /// would be the least helpful possible response.
    /// </remarks>
    public static void Enable()
    {
        string exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Cannot determine the agent's own path.");

        string xmlPath = Path.Combine(Path.GetTempPath(), $"deskpanel-task-{Guid.NewGuid():n}.xml");

        try
        {
            // Unicode with a BOM: schtasks /XML rejects anything else.
            File.WriteAllText(xmlPath, TaskXml(exe), new UnicodeEncoding(false, true));

            Result result = Run(["/Create", "/TN", TaskName, "/XML", xmlPath, "/F"]);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(Explain(result));
            }
        }
        finally
        {
            try
            {
                File.Delete(xmlPath);
            }
            catch (IOException)
            {
            }
        }
    }

    public static void Disable()
    {
        Result result = Run(["/Delete", "/TN", TaskName, "/F"]);

        // Deleting a task that was already gone is the outcome the caller wanted.
        if (result.ExitCode != 0 && IsEnabled())
        {
            throw new InvalidOperationException(Explain(result));
        }
    }

    private static string Explain(Result result)
    {
        string message = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        message = message.Trim();

        if (message.Length == 0)
        {
            message = $"schtasks exited with {result.ExitCode}.";
        }

        return Elevation.IsElevated
            ? message
            : message + "\n\nThe agent is not running as administrator, which is required to "
                      + "register a task that starts elevated.";
    }

    /// <summary>
    /// The task definition.
    /// </summary>
    /// <remarks>
    /// Two settings matter more than they look. <c>DisallowStartIfOnBatteries</c> defaults to
    /// true, which on a laptop means the panel silently fails to start whenever the machine
    /// boots unplugged. <c>ExecutionTimeLimit</c> defaults to three days, after which the
    /// task would be killed; this agent is meant to run until the machine is turned off.
    /// </remarks>
    private static string TaskXml(string exePath)
    {
        string user = $"{Environment.UserDomainName}\\{Environment.UserName}";

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Serves PC stats to a USB-connected phone panel.</Description>
                <URI>\{TaskName}</URI>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{Escape(user)}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{Escape(user)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{Escape(exePath)}</Command>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static string Escape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private readonly record struct Result(int ExitCode, string Output, string Error);

    private static Result Run(string[] arguments)
    {
        ProcessStartInfo info = new("schtasks.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using Process? process = Process.Start(info);
            if (process is null)
            {
                return new Result(-1, string.Empty, "Could not start schtasks.exe.");
            }

            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();

            return new Result(process.ExitCode, output, error);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new Result(-1, string.Empty, ex.Message);
        }
    }
}
