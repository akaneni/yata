using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using Yata.Helpers;

namespace Yata.Services;

public sealed record NetworkSpeedReading(
    long DownloadBytesPerSec,
    long UploadBytesPerSec,
    IReadOnlyList<string> ActiveAdapters)
{
    public string FormatDownload(NetworkSpeedUnitMode unit) => $"↓ {FormatRate(DownloadBytesPerSec, unit)}";
    public string FormatUpload(NetworkSpeedUnitMode unit) => $"↑ {FormatRate(UploadBytesPerSec, unit)}";

    public static string FormatRate(long bytesPerSec, NetworkSpeedUnitMode unit)
    {
        bytesPerSec = Math.Max(0, bytesPerSec);
        return unit switch
        {
            NetworkSpeedUnitMode.BitsAuto => FormatBitsAuto(bytesPerSec * 8.0),
            NetworkSpeedUnitMode.FixedMBs => $"{bytesPerSec / (1024.0 * 1024.0):0.0} MB/s",
            NetworkSpeedUnitMode.FixedMbps => $"{(bytesPerSec * 8.0) / 1_000_000.0:0.0} Mbps",
            _ => FormatBytesAuto(bytesPerSec),
        };
    }

    private static string FormatBytesAuto(double bytesPerSec)
    {
        if (bytesPerSec < 1024)
            return $"{bytesPerSec:0} B/s";
        double kb = bytesPerSec / 1024.0;
        if (kb < 1024)
            return kb >= 100 ? $"{kb:0} KB/s" : $"{kb:0.#} KB/s";
        double mb = kb / 1024.0;
        if (mb < 1024)
            return mb >= 100 ? $"{mb:0} MB/s" : $"{mb:0.0} MB/s";
        double gb = mb / 1024.0;
        return $"{gb:0.00} GB/s";
    }

    private static string FormatBitsAuto(double bitsPerSec)
    {
        if (bitsPerSec < 1000)
            return $"{bitsPerSec:0} bps";
        double kbps = bitsPerSec / 1000.0;
        if (kbps < 1000)
            return kbps >= 100 ? $"{kbps:0} Kbps" : $"{kbps:0.#} Kbps";
        double mbps = kbps / 1000.0;
        if (mbps < 1000)
            return mbps >= 100 ? $"{mbps:0} Mbps" : $"{mbps:0.0} Mbps";
        double gbps = mbps / 1000.0;
        return $"{gbps:0.00} Gbps";
    }
}

/// <summary>
/// Watches all available network adapters in real time (500 ms sampling + OS network-change events)
/// and tracks per-adapter byte deltas so hot-plugged adapters or VPNs never cause counter spikes.
/// </summary>
public sealed class NetworkSpeedService : IDisposable
{
    private readonly record struct AdapterCounters(long Rx, long Tx, long Timestamp);

    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(500);

    private readonly object _lock = new();
    private readonly Dictionary<string, AdapterCounters> _counters = new(StringComparer.Ordinal);
    private Timer? _timer;
    private bool _watchingEvents;

    public NetworkSpeedReading Current { get; private set; } = new(0, 0, Array.Empty<string>());

    public event Action? Changed;

    public void Start()
    {
        lock (_lock)
        {
            if (_timer != null)
                return;

            if (!_watchingEvents)
            {
                NetworkChange.NetworkAvailabilityChanged += OnNetworkTopologyChanged;
                NetworkChange.NetworkAddressChanged += OnNetworkTopologyChanged;
                _watchingEvents = true;
            }

            Sample();
            _timer = new Timer(_ => Sample(), null, SampleInterval, SampleInterval);
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
            _counters.Clear();

            if (_watchingEvents)
            {
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkTopologyChanged;
                NetworkChange.NetworkAddressChanged -= OnNetworkTopologyChanged;
                _watchingEvents = false;
            }
        }
    }

    public void Dispose() => Stop();

    private void OnNetworkTopologyChanged(object? sender, EventArgs e) => Sample();

    private void Sample()
    {
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            long now = Stopwatch.GetTimestamp();

            double totalDownBytesPerSec = 0;
            double totalUpBytesPerSec = 0;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var activeNames = new List<string>();

            lock (_lock)
            {
                foreach (var nic in interfaces)
                {
                    if (nic.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;

                    long rx, tx;
                    try
                    {
                        var stats = nic.GetIPStatistics();
                        rx = stats.BytesReceived;
                        tx = stats.BytesSent;
                    }
                    catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
                    {
                        // Skip individual virtual/miniport adapters that do not expose IP statistics.
                        continue;
                    }

                    seenIds.Add(nic.Id);
                    if (!string.IsNullOrWhiteSpace(nic.Name))
                        activeNames.Add(nic.Name);

                    if (_counters.TryGetValue(nic.Id, out var prev) && rx >= prev.Rx && tx >= prev.Tx)
                    {
                        double elapsed = Stopwatch.GetElapsedTime(prev.Timestamp, now).TotalSeconds;
                        if (elapsed > 0.05)
                        {
                            totalDownBytesPerSec += (rx - prev.Rx) / elapsed;
                            totalUpBytesPerSec += (tx - prev.Tx) / elapsed;
                        }
                    }

                    _counters[nic.Id] = new AdapterCounters(rx, tx, now);
                }

                // Prune disconnected adapters so reconnecting later starts with a clean baseline.
                foreach (var staleId in _counters.Keys.Where(id => !seenIds.Contains(id)).ToList())
                    _counters.Remove(staleId);

                activeNames.Sort(StringComparer.CurrentCultureIgnoreCase);
                var next = new NetworkSpeedReading(
                    (long)Math.Round(totalDownBytesPerSec),
                    (long)Math.Round(totalUpBytesPerSec),
                    activeNames);

                if (next.DownloadBytesPerSec == Current.DownloadBytesPerSec &&
                    next.UploadBytesPerSec == Current.UploadBytesPerSec &&
                    next.ActiveAdapters.SequenceEqual(Current.ActiveAdapters))
                {
                    return;
                }

                Current = next;
            }

            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            Log.Warn("network-speed", "Falha ao ler estatísticas dos adaptadores de rede", ex);
        }
    }
}