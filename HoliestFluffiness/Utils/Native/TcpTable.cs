using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;

namespace HoliestFluffiness;

// This process's TCP connections from the IP helper table. Local reads only.
internal static class TcpTable
{
    internal const int StateEstablished = 5;

    // Created is a FILETIME, only good for comparing which connection is newer
    internal readonly record struct Tcp4Row(int State, IPAddress Remote, int RemotePort, int LocalPort,
                                           uint LocalAddrRaw, uint LocalPortRaw, uint RemoteAddrRaw, uint RemotePortRaw,
                                           long Created);

    // Ports are stored in network byte order in the low 16 bits
    private static int Port(uint raw) => (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));

    internal static List<Tcp4Row> ReadTcp4(uint pid)
    {
        var list = new List<Tcp4Row>();
        var (p, n) = Read(AF_INET, TCP_TABLE_OWNER_MODULE_ALL);
        if (p == 0) return list;
        try
        {
            // MIB_TCPROW_OWNER_MODULE: state, localAddr, localPort, remoteAddr, remotePort, pid (6 x DWORD),
            // created (LONGLONG), module info[16]. The 64-bit fields also push the first row to offset 8.
            for (var i = 0; i < n; i++)
            {
                var row = p + 8 + i * 160;
                if ((uint)Marshal.ReadInt32(row, 20) != pid) continue;
                var st = (uint)Marshal.ReadInt32(row, 0);
                if (st == 2) continue; // listening sockets have no peer
                uint la = (uint)Marshal.ReadInt32(row, 4),  lp = (uint)Marshal.ReadInt32(row, 8);
                uint ra = (uint)Marshal.ReadInt32(row, 12), rp = (uint)Marshal.ReadInt32(row, 16);
                list.Add(new Tcp4Row((int)st, new IPAddress(ra), Port(rp), Port(lp), la, lp, ra, rp,
                                     Marshal.ReadInt64(row, 24)));
            }
        }
        finally { Marshal.FreeHGlobal(p); }
        return list;
    }

    internal static List<(int State, string Remote, int RemotePort, int LocalPort)> ReadTcp6(uint pid)
    {
        var list = new List<(int, string, int, int)>();
        var (p, n) = Read(AF_INET6, TCP_TABLE_OWNER_PID_ALL);
        if (p == 0) return list;
        try
        {
            // MIB_TCP6ROW_OWNER_PID: localAddr[16], localScope, localPort, remoteAddr[16], remoteScope, remotePort, state, pid
            for (var i = 0; i < n; i++)
            {
                var row = p + 4 + i * 56;
                if ((uint)Marshal.ReadInt32(row, 52) != pid) continue;
                var st = Marshal.ReadInt32(row, 48);
                if (st == 2) continue;
                var addr = new byte[16];
                Marshal.Copy(row + 24, addr, 0, 16);
                list.Add((st, new IPAddress(addr).ToString(),
                          Port((uint)Marshal.ReadInt32(row, 44)), Port((uint)Marshal.ReadInt32(row, 20))));
            }
        }
        finally { Marshal.FreeHGlobal(p); }
        return list;
    }

    // Returns the table buffer (caller frees) and its row count, or (0, 0)
    private static (nint Buf, int Rows) Read(int af, int tableClass)
    {
        var size = 0;
        GetExtendedTcpTable(0, ref size, false, af, tableClass, 0);
        if (size <= 0) return (0, 0);
        size += 4096; // the table can grow between the two calls
        var buf = Marshal.AllocHGlobal(size);
        if (GetExtendedTcpTable(buf, ref size, false, af, tableClass, 0) != 0)
        {
            Marshal.FreeHGlobal(buf);
            return (0, 0);
        }
        return (buf, Marshal.ReadInt32(buf));
    }

    private const int AF_INET = 2, AF_INET6 = 23, TCP_TABLE_OWNER_PID_ALL = 5, TCP_TABLE_OWNER_MODULE_ALL = 8;

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(nint table, ref int size, bool order, int af, int tableClass, uint reserved);
}
