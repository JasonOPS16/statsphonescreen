using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace DeskPanel.Agent.Tray;

/// <summary>
/// The tray icon, drawn rather than shipped as a file.
///
/// A single-file build with no loose assets beside it is the whole point of how this is
/// published, and an icon is sixteen lines of drawing. It is a small screen on a stand,
/// which is what the thing in front of you actually is.
/// </summary>
internal static class TrayIcons
{
    /// <summary>Matches the panel's own accent so the tray and the phone agree.</summary>
    private static readonly Color Screen = Color.FromArgb(0x29, 0xB6, 0xF6);

    // DllImport rather than LibraryImport: the source generator that backs the newer
    // attribute requires AllowUnsafeBlocks, which is a lot of project-wide latitude to take
    // on for one call that frees one handle.
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    public static Icon Panel()
    {
        using Bitmap bitmap = new(32, 32);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // The screen.
            using (SolidBrush body = new(Screen))
            {
                g.FillRectangle(body, 5, 6, 22, 15);
            }

            // Its stand, so the silhouette reads as a panel rather than a plain rectangle at
            // the sixteen pixels the tray will actually draw it at.
            using (SolidBrush stand = new(Screen))
            {
                g.FillRectangle(stand, 14, 21, 4, 4);
                g.FillRectangle(stand, 9, 25, 14, 3);
            }

            // A darker band for the bezel, which keeps the shape legible on a light taskbar.
            using (SolidBrush inner = new(Color.FromArgb(0x10, 0x10, 0x10)))
            {
                g.FillRectangle(inner, 8, 9, 16, 9);
            }
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            // Clones onto managed memory so the handle can be released immediately rather
            // than leaking for the life of the process.
            using Icon unmanaged = Icon.FromHandle(handle);
            return (Icon)unmanaged.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }
}
