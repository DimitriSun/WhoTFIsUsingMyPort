using System.Net;
using System.Runtime.InteropServices;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core.Collectors;

/// <summary>
/// Windows IP Helper API 封装：GetExtendedTcpTable / GetExtendedUdpTable，
/// 直接拿到带 OwningPid 的连接表（TCPView 同款做法，无需解析 netstat）。
/// </summary>
internal static class NativeMethods
{
    public const int AfInet = 2;
    public const int AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;
    private const uint ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] RemoteAddr;
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdpRowOwnerPid
    {
        public uint LocalAddr;
        public uint LocalPort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;
        public uint OwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int TableClass, int Reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(IntPtr pUdpTable, ref int pdwSize, bool bOrder, int ulAf, int TableClass, int Reserved);

    public static List<ConnectionInfo> GetTcpConnections(int af)
    {
        var result = new List<ConnectionInfo>();
        int size = 0;
        uint ret = GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, TcpTableOwnerPidAll, 0);
        if (ret != ErrorInsufficientBuffer || size <= 0) return result;

        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            ret = GetExtendedTcpTable(ptr, ref size, false, af, TcpTableOwnerPidAll, 0);
            if (ret != 0) return result;
            int count = Marshal.ReadInt32(ptr);
            if (count <= 0) return result;

            int rowSize = af == AfInet ? Marshal.SizeOf<MibTcpRowOwnerPid>() : Marshal.SizeOf<MibTcp6RowOwnerPid>();
            IntPtr row = IntPtr.Add(ptr, 4);
            for (int i = 0; i < count; i++, row = IntPtr.Add(row, rowSize))
            {
                if (af == AfInet)
                {
                    var r = Marshal.PtrToStructure<MibTcpRowOwnerPid>(row);
                    result.Add(new ConnectionInfo(
                        Protocol.Tcp,
                        new IPAddress(r.LocalAddr),
                        SwapPort(r.LocalPort),
                        r.RemoteAddr == 0 ? null : new IPAddress(r.RemoteAddr),
                        r.RemotePort == 0 ? null : SwapPort(r.RemotePort),
                        TcpStateName((int)r.State),
                        (int)r.OwningPid,
                        false));
                }
                else
                {
                    var r = Marshal.PtrToStructure<MibTcp6RowOwnerPid>(row);
                    result.Add(new ConnectionInfo(
                        Protocol.Tcp,
                        new IPAddress(r.LocalAddr, r.LocalScopeId),
                        SwapPort(r.LocalPort),
                        IsZero(r.RemoteAddr) ? null : new IPAddress(r.RemoteAddr, r.RemoteScopeId),
                        r.RemotePort == 0 ? null : SwapPort(r.RemotePort),
                        TcpStateName((int)r.State),
                        (int)r.OwningPid,
                        true));
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        return result;
    }

    public static List<ListenerInfo> GetUdpListeners(int af)
    {
        var result = new List<ListenerInfo>();
        int size = 0;
        uint ret = GetExtendedUdpTable(IntPtr.Zero, ref size, false, af, UdpTableOwnerPid, 0);
        if (ret != ErrorInsufficientBuffer || size <= 0) return result;

        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            ret = GetExtendedUdpTable(ptr, ref size, false, af, UdpTableOwnerPid, 0);
            if (ret != 0) return result;
            int count = Marshal.ReadInt32(ptr);
            if (count <= 0) return result;

            int rowSize = af == AfInet ? Marshal.SizeOf<MibUdpRowOwnerPid>() : Marshal.SizeOf<MibUdp6RowOwnerPid>();
            IntPtr row = IntPtr.Add(ptr, 4);
            for (int i = 0; i < count; i++, row = IntPtr.Add(row, rowSize))
            {
                if (af == AfInet)
                {
                    var r = Marshal.PtrToStructure<MibUdpRowOwnerPid>(row);
                    result.Add(new ListenerInfo(Protocol.Udp, new IPAddress(r.LocalAddr), SwapPort(r.LocalPort), (int)r.OwningPid, false));
                }
                else
                {
                    var r = Marshal.PtrToStructure<MibUdp6RowOwnerPid>(row);
                    result.Add(new ListenerInfo(Protocol.Udp, new IPAddress(r.LocalAddr, r.LocalScopeId), SwapPort(r.LocalPort), (int)r.OwningPid, true));
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        return result;
    }

    /// <summary>MIB 端口为网络字节序（大端），转为小端整数。</summary>
    private static int SwapPort(uint p) => (ushort)(((p & 0xFF) << 8) | ((p >> 8) & 0xFF));

    private static bool IsZero(byte[] b)
    {
        foreach (var x in b) if (x != 0) return false;
        return true;
    }

    private static string TcpStateName(int state) => state switch
    {
        1 => "CLOSED",
        2 => "LISTEN",
        3 => "SYN_SENT",
        4 => "SYN_RCVD",
        5 => "ESTABLISHED",
        6 => "FIN_WAIT1",
        7 => "FIN_WAIT2",
        8 => "CLOSE_WAIT",
        9 => "CLOSING",
        10 => "LAST_ACK",
        11 => "TIME_WAIT",
        12 => "DELETE_TCB",
        _ => $"MIB({state})",
    };
}
