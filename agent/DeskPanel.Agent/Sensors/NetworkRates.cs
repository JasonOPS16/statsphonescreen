using System.Diagnostics;
using System.Net.NetworkInformation;

namespace DeskPanel.Agent.Sensors;

/// <summary>
/// Network throughput from <see cref="NetworkInterface"/> byte counters.
///
/// Not from LibreHardwareMonitor: its list is dominated by filter-driver pseudo-interfaces
/// (36 on the development host, things like "Wi-Fi-WFP Native MAC Layer LightWeight Filter-0000")
/// which double-count the same traffic. Only interfaces that are up, non-loopback and
/// non-tunnel are summed.
///
/// Rates are differenced against the real elapsed time rather than the nominal 1 s tick, so a
/// late sample reports the right rate instead of an inflated one.
/// </summary>
public sealed class NetworkRates
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private long _lastReceived;
    private long _lastSent;
    private TimeSpan _lastAt;
    private bool _primed;

    /// <summary>
    /// Bytes per second since the previous call, or null on the first call and whenever the
    /// counters cannot be differenced sensibly.
    /// </summary>
    public (double? DownBps, double? UpBps) Sample()
    {
        (long received, long sent) = ReadCounters();
        TimeSpan now = _clock.Elapsed;

        if (!_primed)
        {
            _primed = true;
            (_lastReceived, _lastSent, _lastAt) = (received, sent, now);
            return (null, null);
        }

        double seconds = (now - _lastAt).TotalSeconds;
        long deltaDown = received - _lastReceived;
        long deltaUp = sent - _lastSent;

        (_lastReceived, _lastSent, _lastAt) = (received, sent, now);

        // A negative delta means a counter wrapped or an interface disappeared between samples;
        // a zero interval means two samples landed in the same tick. Either way the honest
        // answer is "unknown", not a negative or absurd rate.
        if (seconds <= 0 || deltaDown < 0 || deltaUp < 0)
        {
            return (null, null);
        }

        return (deltaDown / seconds, deltaUp / seconds);
    }

    private static (long Received, long Sent) ReadCounters()
    {
        long received = 0;
        long sent = 0;

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!IsRealInterface(nic))
            {
                continue;
            }

            try
            {
                IPInterfaceStatistics stats = nic.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
            }
            catch (NetworkInformationException)
            {
                // An interface can vanish between enumeration and the stats read.
            }
        }

        return (received, sent);
    }

    private static bool IsRealInterface(NetworkInterface nic) =>
        nic.OperationalStatus == OperationalStatus.Up &&
        nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
        nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel;
}
