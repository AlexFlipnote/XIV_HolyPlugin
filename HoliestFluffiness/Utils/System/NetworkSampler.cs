using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace HoliestFluffiness;

internal sealed class ConnRow
{
    public string Remote = "";
    public int    RemotePort;
    public int    LocalPort;
    public string State = "";
    public string Hint  = "";
    public bool   V6;
    public double InPerSec = double.NaN, OutPerSec = double.NaN;
}

internal sealed class NetSnapshot
{
    public double SysDown, SysUp;                              // bytes/s across active adapters, every process
    public double GameDown = double.NaN, GameUp = double.NaN;  // summed per-connection, needs admin
    public bool   PerConnAvailable;
    public List<ConnRow> Conns = [];
}

// System throughput from the adapters, plus the game's own TCP connections. Windows only hands out
// per-connection byte counts (TCP EStats) to elevated processes; without admin the list has no bytes.
// Purely local reads: no lookups, nothing is sent.
internal sealed class NetworkSampler
{
    private long lastSysIn = -1, lastSysOut = -1;
    private readonly Dictionary<string, (ulong In, ulong Out)> lastConn = new();
    private readonly HashSet<string> enabled = new();
    private bool estatsDenied;

    public NetSnapshot Sample(uint pid, double secs)
    {
        var snap = new NetSnapshot();

        long sysIn = 0, sysOut = 0;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var st = ni.GetIPStatistics();
                sysIn  += st.BytesReceived;
                sysOut += st.BytesSent;
            }
            catch { /* adapter vanished mid-enumeration */ }
        }
        if (lastSysIn >= 0 && secs > 0)
        {
            snap.SysDown = Math.Max(0, (sysIn - lastSysIn) / secs);
            snap.SysUp   = Math.Max(0, (sysOut - lastSysOut) / secs);
        }
        lastSysIn = sysIn; lastSysOut = sysOut;

        var seen = new HashSet<string>();
        double gIn = 0, gOut = 0;
        var any = false;
        foreach (var row in TcpTable.ReadTcp4(pid))
        {
            var c = new ConnRow
            {
                Remote = row.Remote.ToString(), RemotePort = row.RemotePort, LocalPort = row.LocalPort,
                State  = StateName(row.State), Hint = PortHint(row.RemotePort),
            };
            var key = $"{c.Remote}:{c.RemotePort}/{c.LocalPort}";
            seen.Add(key);

            if (!estatsDenied && row.State == TcpTable.StateEstablished && TryEStats(row, key, out var bin, out var bout))
            {
                if (lastConn.TryGetValue(key, out var prev) && secs > 0)
                {
                    c.InPerSec  = (bin - prev.In) / secs;
                    c.OutPerSec = (bout - prev.Out) / secs;
                    gIn += c.InPerSec; gOut += c.OutPerSec; any = true;
                }
                lastConn[key] = (bin, bout);
            }
            snap.Conns.Add(c);
        }
        foreach (var r in TcpTable.ReadTcp6(pid))
        {
            snap.Conns.Add(new ConnRow
            {
                Remote = r.Remote, RemotePort = r.RemotePort, LocalPort = r.LocalPort,
                State  = StateName(r.State), Hint = PortHint(r.RemotePort), V6 = true,
            });
        }

        foreach (var k in lastConn.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            lastConn.Remove(k);
            enabled.Remove(k);
        }

        snap.PerConnAvailable = !estatsDenied;
        if (any) { snap.GameDown = gIn; snap.GameUp = gOut; }
        return snap;
    }

    // 443 is HTTPS from Dalamud, plugins or the launcher
    private static string PortHint(int port) => GameConstants.GamePortLabel(port) ?? port switch
    {
        443 => "HTTPS",
        80  => "HTTP",
        _   => "",
    };

    private static string StateName(int s) => s switch
    {
        1 => "Closed",   2 => "Listen",   3 => "SynSent",   4 => "SynRcvd", 5 => "Established",
        6 => "FinWait1", 7 => "FinWait2", 8 => "CloseWait", 9 => "Closing", 10 => "LastAck",
        11 => "TimeWait", 12 => "DeleteTcb", _ => s.ToString(),
    };

    private unsafe bool TryEStats(TcpTable.Tcp4Row r, string key, out ulong bytesIn, out ulong bytesOut)
    {
        bytesIn = bytesOut = 0;
        var mib = new MIB_TCPROW
        {
            dwState      = (uint)r.State,
            dwLocalAddr  = r.LocalAddrRaw,  dwLocalPort  = r.LocalPortRaw,
            dwRemoteAddr = r.RemoteAddrRaw, dwRemotePort = r.RemotePortRaw,
        };

        if (!enabled.Contains(key))
        {
            byte on = 1;
            var err = SetPerTcpConnectionEStats(ref mib, TcpConnectionEstatsData, &on, 0, 1, 0);
            if (err == 5) { estatsDenied = true; return false; } // ERROR_ACCESS_DENIED: not elevated
            if (err != 0) return false;
            enabled.Add(key);
        }

        // TCP_ESTATS_DATA_ROD_v0 starts with DataBytesOut, DataSegsOut, DataBytesIn (all ULONG64)
        var rod = stackalloc byte[128];
        if (GetPerTcpConnectionEStats(ref mib, TcpConnectionEstatsData, null, 0, 0, null, 0, 0, rod, 0, 128) != 0)
            return false;
        bytesOut = *(ulong*)rod;
        bytesIn  = *(ulong*)(rod + 16);
        return true;
    }

    private const int TcpConnectionEstatsData = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW { public uint dwState, dwLocalAddr, dwLocalPort, dwRemoteAddr, dwRemotePort; }

    [DllImport("iphlpapi.dll")]
    private static extern unsafe uint SetPerTcpConnectionEStats(ref MIB_TCPROW row, int type, byte* rw, uint rwVersion, uint rwSize, uint offset);

    [DllImport("iphlpapi.dll")]
    private static extern unsafe uint GetPerTcpConnectionEStats(ref MIB_TCPROW row, int type, byte* rw, uint rwVersion, uint rwSize,
                                                                byte* ros, uint rosVersion, uint rosSize, byte* rod, uint rodVersion, uint rodSize);
}
