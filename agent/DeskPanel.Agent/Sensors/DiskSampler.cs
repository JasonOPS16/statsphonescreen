using System.Globalization;
using System.Management;
using DeskPanel.Agent.Protocol;
using LibreHardwareMonitor.Hardware;

namespace DeskPanel.Agent.Sensors;

/// <summary>
/// Per-drive usage and throughput.
///
/// The protocol reports drive letters, because that is what the user recognises, but
/// throughput is a property of the physical disk. So the two come from different places:
/// capacity from <see cref="DriveInfo"/>, which needs no elevation and is always right, and
/// read/write rates from the LibreHardwareMonitor storage device backing that letter, found
/// through the partition table. When the mapping or the driver is unavailable the rates are
/// null and the usage figures still work.
/// </summary>
public sealed class DiskSampler
{
    private readonly Dictionary<string, int> _letterToDiskNumber;

    public DiskSampler()
    {
        _letterToDiskNumber = MapLettersToDisks();
    }

    public IReadOnlyList<string> Names() => Volumes().Select(d => Label(d)).ToList();

    public IReadOnlyList<DiskSnap> Sample(IEnumerable<IHardware> hardware)
    {
        List<IHardware> storage = hardware
            .Where(h => h.HardwareType == HardwareType.Storage)
            .ToList();

        var snaps = new List<DiskSnap>();
        foreach (DriveInfo drive in Volumes())
        {
            IHardware? device = FindDevice(storage, drive);

            snaps.Add(new DiskSnap(
                Label(drive),
                ReadThroughput(device, "Read Rate", "Read"),
                ReadThroughput(device, "Write Rate", "Write"),
                UsedPercent(drive)));
        }

        return snaps;
    }

    /// <summary>Fixed drives with a letter and a real size; empty card readers are skipped.</summary>
    private static List<DriveInfo> Volumes()
    {
        var drives = new List<DriveInfo>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady && drive.DriveType == DriveType.Fixed && drive.TotalSize > 0)
                {
                    drives.Add(drive);
                }
            }
            catch (IOException)
            {
                // A drive can become unavailable between enumeration and inspection.
            }
        }

        return drives;
    }

    private static string Label(DriveInfo drive) => drive.Name.TrimEnd('\\');

    private static double? UsedPercent(DriveInfo drive)
    {
        try
        {
            if (drive.TotalSize <= 0)
            {
                return null;
            }

            double used = drive.TotalSize - drive.TotalFreeSpace;
            return Math.Clamp(used / drive.TotalSize * 100.0, 0, 100);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private IHardware? FindDevice(List<IHardware> storage, DriveInfo drive)
    {
        string letter = drive.Name[..1].ToUpperInvariant();
        if (!_letterToDiskNumber.TryGetValue(letter, out int diskNumber))
        {
            return null;
        }

        return storage.FirstOrDefault(h => DeviceIndex(h) == diskNumber);
    }

    /// <summary>
    /// LHM identifies a storage device as <c>/nvme/0</c>, <c>/hdd/1</c> and so on, where the
    /// trailing number is the physical disk number the partition table also uses.
    /// </summary>
    private static int? DeviceIndex(IHardware hardware)
    {
        string identifier = hardware.Identifier.ToString();
        int slash = identifier.LastIndexOf('/');
        if (slash < 0 || slash == identifier.Length - 1)
        {
            return null;
        }

        return int.TryParse(
            identifier[(slash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)
            ? index
            : null;
    }

    private static double? ReadThroughput(IHardware? device, params string[] roleHints)
    {
        if (device is null)
        {
            return null;
        }

        ISensor? sensor = SensorMap.Pick(
            [device], HardwareType.Storage, SensorType.Throughput, roleHints);
        return sensor?.Value;
    }

    private static Dictionary<string, int> MapLettersToDisks()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"\\.\root\Microsoft\Windows\Storage",
                "SELECT DriveLetter, DiskNumber FROM MSFT_Partition");

            foreach (ManagementBaseObject partition in searcher.Get())
            {
                using (partition)
                {
                    if (partition["DriveLetter"] is not char letter || letter == '\0')
                    {
                        continue;
                    }

                    if (partition["DiskNumber"] is not uint diskNumber)
                    {
                        continue;
                    }

                    map[letter.ToString()] = (int)diskNumber;
                }
            }
        }
        catch (ManagementException)
        {
            // Storage WMI is unavailable; throughput stays null and usage still works.
        }

        return map;
    }
}
