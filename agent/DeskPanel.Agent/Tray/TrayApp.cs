using System.Diagnostics;
using DeskPanel.Agent.Config;
using DeskPanel.Agent.Diagnostics;
using DeskPanel.Agent.Platform;
using DeskPanel.Agent.Server;

namespace DeskPanel.Agent.Tray;

/// <summary>
/// The tray icon the agent lives in.
///
/// A desk panel is something you set up once and forget, so the agent has no window: it sits
/// in the notification area and the only questions it has to answer are "is it working" and
/// "how do I make it stop". Everything in the menu is read-only except the two things the
/// user explicitly clicks: starting at login, and quitting.
///
/// The status lines are built when the menu opens rather than on a timer. Nobody is watching
/// a closed menu, and a timer repainting a tray icon every second is exactly the kind of
/// background cost a panel like this should not have.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly SnapshotHub _hub;
    private readonly AgentStatus _status;
    private readonly FileLog _log;
    private readonly TokenStore _tokens;
    private readonly Action _quit;

    public TrayApp(SnapshotHub hub, AgentStatus status, FileLog log, TokenStore tokens, Action quit)
    {
        _hub = hub;
        _status = status;
        _log = log;
        _tokens = tokens;
        _quit = quit;

        ContextMenuStrip menu = new();
        menu.Opening += (_, _) => Rebuild(menu);

        _icon = new NotifyIcon
        {
            Icon = TrayIcons.Panel(),
            Text = "DeskPanel",
            Visible = true,
            ContextMenuStrip = menu,
        };

        // Double-clicking a tray icon conventionally opens the thing. There is no window to
        // open, so it shows the log, which is the nearest thing to "what is it doing".
        _icon.DoubleClick += (_, _) => OpenLog();
    }

    private void Rebuild(ContextMenuStrip menu)
    {
        menu.Items.Clear();

        foreach (string line in _status.Describe(_hub))
        {
            ToolStripMenuItem item = new(line) { Enabled = false };
            menu.Items.Add(item);
        }

        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem startAtLogin = new("Start at login")
        {
            Checked = Autostart.IsEnabled(),
            CheckOnClick = false,
        };
        startAtLogin.Click += (_, _) => ToggleAutostart();
        menu.Items.Add(startAtLogin);

        menu.Items.Add(new ToolStripMenuItem("Open log", null, (_, _) => OpenLog()));
        menu.Items.Add(new ToolStripMenuItem("Reset token…", null, (_, _) => ResetToken()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Quit", null, (_, _) => _quit()));
    }

    private void ToggleAutostart()
    {
        try
        {
            if (Autostart.IsEnabled())
            {
                Autostart.Disable();
            }
            else
            {
                Autostart.Enable();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Warn("Could not change the startup task", ex.Message);
        }
    }

    private void OpenLog()
    {
        if (_log.Failure is not null)
        {
            Warn("The log could not be written", _log.Failure);
            return;
        }

        string path = _log.CurrentFile;
        if (!File.Exists(path))
        {
            Warn("No log yet", $"Nothing has been written to {path} today.");
            return;
        }

        try
        {
            // Opens in whatever the user reads .log files with. UseShellExecute is what makes
            // this the shell's "open" verb rather than an attempt to execute the file.
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Warn("Could not open the log", ex.Message);
        }
    }

    private void ResetToken()
    {
        DialogResult answer = MessageBox.Show(
            "Mint a new token?\n\nEvery phone holding the old one stops connecting until the "
            + "agent hands it the new one, which happens the next time it is plugged in.",
            "DeskPanel",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning);

        if (answer != DialogResult.OK)
        {
            return;
        }

        try
        {
            _tokens.Reset();

            // Deliberately does not show the new token. Anything that can read it can read
            // the machine, and a dialog is the easiest place in the world to photograph.
            MessageBox.Show(
                "A new token was written. Replug the phone and the agent will hand it over.",
                "DeskPanel",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("Could not reset the token", ex.Message);
        }
    }

    private static void Warn(string title, string detail) =>
        MessageBox.Show(detail, $"DeskPanel — {title}", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Without this the icon lingers in the notification area until hovered over.
            _icon.Visible = false;
            _icon.Dispose();
        }

        base.Dispose(disposing);
    }
}
