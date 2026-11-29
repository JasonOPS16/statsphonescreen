using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using Microsoft.Extensions.Logging;

namespace DeskPanel.Agent.Adb;

/// <summary>
/// Finds an adb executable, downloading Google's platform-tools on first run if the machine
/// has none.
///
/// Order matters: an adb already on the machine is preferred over a downloaded copy, because
/// other tools (Android Studio, scrcpy) will restart the adb server with their own binary and
/// adb refuses to talk to a server of a different version. Sharing the user's adb avoids that
/// fight; the downloaded copy is only for a machine with no Android tooling at all.
/// </summary>
public sealed class AdbLocator(ILogger<AdbLocator> logger)
{
    private const string PlatformToolsUrl =
        "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";

    private static string DownloadRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeskPanel",
        "platform-tools");

    /// <summary>Every place an existing adb might be, in order of preference.</summary>
    public static IEnumerable<string> CandidatePaths()
    {
        foreach (string variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            string? root = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(root))
            {
                yield return Path.Combine(root, "platform-tools", "adb.exe");
            }
        }

        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Android", "Sdk", "platform-tools", "adb.exe");

        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Android", "android-sdk", "platform-tools", "adb.exe");

        yield return Path.Combine(DownloadRoot, "platform-tools", "adb.exe");
    }

    /// <summary>The adb on PATH, or null. Searched first so the user's own copy wins.</summary>
    public static string? FindOnPath()
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate;
            try
            {
                candidate = Path.Combine(directory.Trim('"'), "adb.exe");
            }
            catch (ArgumentException)
            {
                continue; // A malformed PATH entry.
            }

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>The first adb that exists, without downloading anything.</summary>
    public static string? FindExisting() =>
        FindOnPath() ?? CandidatePaths().FirstOrDefault(File.Exists);

    public async Task<string?> LocateAsync(CancellationToken cancel)
    {
        string? existing = FindExisting();
        if (existing is not null)
        {
            logger.LogInformation("Using adb at {Path}", existing);
            return existing;
        }

        logger.LogInformation("No adb found; downloading platform-tools");
        try
        {
            return await DownloadAsync(cancel);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
        {
            logger.LogError(ex, "Could not download platform-tools");
            return null;
        }
    }

    private async Task<string?> DownloadAsync(CancellationToken cancel)
    {
        Directory.CreateDirectory(DownloadRoot);
        string archive = Path.Combine(DownloadRoot, "platform-tools.zip");

        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
        await using (Stream response = await http.GetStreamAsync(PlatformToolsUrl, cancel))
        await using (FileStream file = File.Create(archive))
        {
            await response.CopyToAsync(file, cancel);
        }

        ZipFile.ExtractToDirectory(archive, DownloadRoot, overwriteFiles: true);
        File.Delete(archive);

        string adb = Path.Combine(DownloadRoot, "platform-tools", "adb.exe");
        if (!File.Exists(adb))
        {
            logger.LogError("platform-tools archive did not contain adb.exe");
            return null;
        }

        logger.LogInformation("Downloaded adb to {Path}", adb);
        return adb;
    }

    /// <summary>Version string for the log, so adb-version fights are diagnosable.</summary>
    public static async Task<string?> VersionAsync(string adbPath, CancellationToken cancel)
    {
        try
        {
            var startInfo = new ProcessStartInfo(adbPath, "version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            string output = await process.StandardOutput.ReadToEndAsync(cancel);
            await process.WaitForExitAsync(cancel);
            return output.Split('\n').FirstOrDefault()?.Trim();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
