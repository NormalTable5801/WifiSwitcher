using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace WifiSwitcher.Services;

internal enum WlanInterfaceState
{
    NotReady = 0,
    Connected = 1,
    AdHocNetworkFormed = 2,
    Disconnecting = 3,
    Disconnected = 4,
    Associating = 5,
    Discovering = 6,
    Authenticating = 7,
}

internal sealed record WlanInterface(Guid Id, string Description, WlanInterfaceState State);

internal sealed class WlanApiException : Exception
{
    public WlanApiException(uint errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    public uint ErrorCode { get; }
}

/// <summary>
/// 直接调用 Windows 原生 WLAN API（wlanapi.dll）。
/// 连接/断开/枚举接口/列出配置/查询接口状态这些接口不受位置权限限制，
/// 因此不需要用户开启位置服务，也不依赖 netsh 的本地化文本输出。
/// </summary>
[SupportedOSPlatform("windows")]
internal static class NativeWlanApi
{
    private const uint WlanClientVersion = 2; // Windows Vista 及以上
    private const int ErrorSuccess = 0;

    private const int WlanConnectionModeProfile = 0;
    private const int Dot11BssTypeInfrastructure = 1;

    private enum WlanIntfOpcode
    {
        InterfaceState = 6,
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;

        public WlanInterfaceState isState;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_PROFILE_INFO
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;

        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_PARAMETERS
    {
        public int wlanConnectionMode;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string strProfile;

        public IntPtr pDot11Ssid;
        public IntPtr pDesiredBssidList;
        public int dot11BssType;
        public uint dwFlags;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(
        uint dwClientVersion,
        IntPtr pReserved,
        out uint pdwNegotiatedVersion,
        out IntPtr phClientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr pMemory);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(
        IntPtr hClientHandle,
        IntPtr pReserved,
        out IntPtr ppInterfaceList);

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanGetProfileList(
        IntPtr hClientHandle,
        ref Guid pInterfaceGuid,
        IntPtr pReserved,
        out IntPtr ppProfileList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(
        IntPtr hClientHandle,
        ref Guid pInterfaceGuid,
        WlanIntfOpcode OpCode,
        IntPtr pReserved,
        out uint pdwDataSize,
        out IntPtr ppData,
        IntPtr pWlanOpcodeValueType);

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanConnect(
        IntPtr hClientHandle,
        ref Guid pInterfaceGuid,
        ref WLAN_CONNECTION_PARAMETERS pConnectionParameters,
        IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanDisconnect(
        IntPtr hClientHandle,
        ref Guid pInterfaceGuid,
        IntPtr pReserved);

    public static IReadOnlyList<WlanInterface> EnumerateInterfaces()
    {
        using var client = ClientHandle.Open();

        var code = WlanEnumInterfaces(client.Handle, IntPtr.Zero, out var listPtr);
        if (code != ErrorSuccess)
        {
            throw CreateException(code, "枚举无线网卡失败");
        }

        try
        {
            var count = Marshal.ReadInt32(listPtr);
            var headerSize = sizeof(int) * 2;
            var itemSize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();
            var result = new List<WlanInterface>(Math.Max(0, count));

            for (var i = 0; i < count; i++)
            {
                var itemPtr = IntPtr.Add(listPtr, headerSize + i * itemSize);
                var info = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(itemPtr);
                result.Add(new WlanInterface(
                    info.InterfaceGuid,
                    CleanFixedString(info.strInterfaceDescription),
                    info.isState));
            }

            return result;
        }
        finally
        {
            WlanFreeMemory(listPtr);
        }
    }

    public static IReadOnlyList<string> GetProfileNames(Guid interfaceGuid)
    {
        using var client = ClientHandle.Open();

        var code = WlanGetProfileList(client.Handle, ref interfaceGuid, IntPtr.Zero, out var listPtr);
        if (code != ErrorSuccess)
        {
            throw CreateException(code, "读取已保存的 Wi-Fi 配置失败");
        }

        try
        {
            var count = Marshal.ReadInt32(listPtr);
            var headerSize = sizeof(int) * 2;
            var itemSize = Marshal.SizeOf<WLAN_PROFILE_INFO>();
            var result = new List<string>(Math.Max(0, count));

            for (var i = 0; i < count; i++)
            {
                var itemPtr = IntPtr.Add(listPtr, headerSize + i * itemSize);
                var info = Marshal.PtrToStructure<WLAN_PROFILE_INFO>(itemPtr);
                var name = CleanFixedString(info.strProfileName);
                if (name.Length > 0)
                {
                    result.Add(name);
                }
            }

            return result;
        }
        finally
        {
            WlanFreeMemory(listPtr);
        }
    }

    public static WlanInterfaceState GetInterfaceState(Guid interfaceGuid)
    {
        using var client = ClientHandle.Open();

        var code = WlanQueryInterface(
            client.Handle,
            ref interfaceGuid,
            WlanIntfOpcode.InterfaceState,
            IntPtr.Zero,
            out var dataSize,
            out var dataPtr,
            IntPtr.Zero);

        if (code != ErrorSuccess)
        {
            throw CreateException(code, "读取无线网卡状态失败");
        }

        try
        {
            if (dataSize < sizeof(int))
            {
                throw new WlanApiException(code, "读取无线网卡状态失败：返回数据长度异常。");
            }

            return (WlanInterfaceState)Marshal.ReadInt32(dataPtr);
        }
        finally
        {
            WlanFreeMemory(dataPtr);
        }
    }

    public static uint Connect(Guid interfaceGuid, string profileName, string? ssid)
    {
        using var client = ClientHandle.Open();

        var ssidPtr = IntPtr.Zero;
        try
        {
            if (!string.IsNullOrEmpty(ssid))
            {
                var ssidBytes = Encoding.UTF8.GetBytes(ssid);
                if (ssidBytes.Length is > 0 and <= 32)
                {
                    // DOT11_SSID: ULONG uSSIDLength + UCHAR ucSSID[32]
                    ssidPtr = Marshal.AllocHGlobal(36);
                    for (var i = 0; i < 36; i++)
                    {
                        Marshal.WriteByte(ssidPtr, i, 0);
                    }

                    Marshal.WriteInt32(ssidPtr, ssidBytes.Length);
                    Marshal.Copy(ssidBytes, 0, IntPtr.Add(ssidPtr, 4), ssidBytes.Length);
                }
            }

            var parameters = new WLAN_CONNECTION_PARAMETERS
            {
                wlanConnectionMode = WlanConnectionModeProfile,
                strProfile = profileName,
                pDot11Ssid = ssidPtr,
                pDesiredBssidList = IntPtr.Zero,
                dot11BssType = Dot11BssTypeInfrastructure,
                dwFlags = 0,
            };

            return WlanConnect(client.Handle, ref interfaceGuid, ref parameters, IntPtr.Zero);
        }
        finally
        {
            if (ssidPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(ssidPtr);
            }
        }
    }

    public static uint Disconnect(Guid interfaceGuid)
    {
        using var client = ClientHandle.Open();
        return WlanDisconnect(client.Handle, ref interfaceGuid, IntPtr.Zero);
    }

    public static string DescribeError(uint errorCode)
    {
        return errorCode switch
        {
            0 => "成功",
            5 => "访问被拒绝（错误 5：可能是 Wi-Fi 配置文件权限或系统策略限制）",
            87 => "参数错误（错误 87）",
            1062 => "WLAN AutoConfig 服务（wlansvc）未运行（错误 1062）",
            1168 => "找不到指定的 Wi-Fi 配置文件（错误 1168）",
            _ => $"{new Win32Exception((int)errorCode).Message}（错误 {errorCode}）",
        };
    }

    private static WlanApiException CreateException(uint errorCode, string action)
    {
        return new WlanApiException(errorCode, $"{action}：{DescribeError(errorCode)}");
    }

    private static string CleanFixedString(string? value)
    {
        return string.IsNullOrEmpty(value) ? string.Empty : value.TrimEnd('\0').Trim();
    }

    private sealed class ClientHandle : IDisposable
    {
        private ClientHandle(IntPtr handle)
        {
            Handle = handle;
        }

        public IntPtr Handle { get; }

        public static ClientHandle Open()
        {
            var code = WlanOpenHandle(WlanClientVersion, IntPtr.Zero, out _, out var handle);
            if (code != ErrorSuccess)
            {
                throw CreateException(code, "无法连接 Windows WLAN 服务");
            }

            return new ClientHandle(handle);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                WlanCloseHandle(Handle, IntPtr.Zero);
            }
        }
    }
}