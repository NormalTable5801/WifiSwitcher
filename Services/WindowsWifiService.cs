using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using WifiSwitcher.Models;

namespace WifiSwitcher.Services;

/// <summary>
/// Windows 实现：直接调用原生 WLAN API 读取/切换 Wi-Fi，当前 SSID 从 WLAN-AutoConfig
/// 事件日志读取。不使用受位置权限限制的 API，也不依赖 netsh。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsWifiService : IWifiService
{
    public bool IsSimulated => false;

    public string? DetectInterfaceName()
    {
        var candidate = FindPhysicalWirelessInterface();
        return string.IsNullOrWhiteSpace(candidate?.Name) ? null : candidate.Name.Trim();
    }

    private static NetworkInterface? FindPhysicalWirelessInterface()
    {
        try
        {
            // 优先正在工作的物理无线网卡，排除 Microsoft Wi-Fi Direct 虚拟适配器（如“本地连接* 1”）。
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                .Where(n => !IsVirtualAdapterName(n.Name))
                .OrderByDescending(n => n.OperationalStatus == OperationalStatus.Up)
                .ThenByDescending(n => n.Speed)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static bool IsVirtualAdapterName(string name)
    {
        return name.StartsWith("本地连接*", StringComparison.Ordinal)
            || name.StartsWith("Local Area Connection*", StringComparison.OrdinalIgnoreCase);
    }

    public Task<string?> GetCurrentSsidAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var wlanInterface = ResolveTargetInterface(string.Empty);
            if (wlanInterface is null)
            {
                return Task.FromResult<string?>(null);
            }

            return Task.FromResult(WlanEventLogReader.TryGetCurrentSsid(wlanInterface.Id));
        }
        catch
        {
            return Task.FromResult<string?>(null);
        }
    }

    public async Task<WifiSwitchResult> SwitchToHotspotAsync(
        AppSettings settings,
        Action<string> log,
        CancellationToken cancellationToken = default)
    {
        var hotspotSsid = settings.HotspotSsid.Trim();
        var campusSsid = settings.CampusSsid.Trim();
        var timeout = Math.Clamp(settings.TimeoutSeconds, 5, 300);

        if (string.IsNullOrWhiteSpace(hotspotSsid))
        {
            return WifiSwitchResult.Fail("请先填写热点 SSID。");
        }

        try
        {
            var wlanInterface = ResolveTargetInterface(settings.InterfaceName.Trim());
            if (wlanInterface is null)
            {
                return WifiSwitchResult.Fail("未找到可用的无线网卡，请确认 WLAN AutoConfig 服务（wlansvc）正在运行。");
            }

            IReadOnlyList<string> savedProfiles;
            try
            {
                savedProfiles = NativeWlanApi.GetProfileNames(wlanInterface.Id);
            }
            catch (WlanApiException ex)
            {
                log($"读取已保存的 Wi-Fi 配置失败：{ex.Message}");
                savedProfiles = Array.Empty<string>();
            }

            var hotspotProfile = ResolveHotspotProfile(
                savedProfiles,
                settings.HotspotProfile.Trim(),
                hotspotSsid);

            if (savedProfiles.Count > 0
                && !savedProfiles.Any(p => string.Equals(p, hotspotProfile, StringComparison.OrdinalIgnoreCase)))
            {
                return WifiSwitchResult.Fail(
                    $"未在系统已保存的 Wi-Fi 配置中找到热点“{hotspotSsid}”。请先手动连接一次该热点，然后再试。");
            }

            var current = GetCurrentSsid(wlanInterface.Id);
            log($"当前 Wi-Fi：{current ?? "未连接"}");

            if (string.Equals(current, hotspotSsid, StringComparison.Ordinal))
            {
                log($"已经连接目标热点 {hotspotSsid}，无需切换。");
                return WifiSwitchResult.Ok($"已连接 {hotspotSsid}");
            }

            if (!string.IsNullOrWhiteSpace(campusSsid)
                && string.Equals(current, campusSsid, StringComparison.Ordinal))
            {
                log($"检测到校园网 {campusSsid}，正在断开...");
                var disconnectCode = NativeWlanApi.Disconnect(wlanInterface.Id);
                if (disconnectCode != 0)
                {
                    log($"断开命令返回异常：{NativeWlanApi.DescribeError(disconnectCode)}");
                }

                await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                log("当前不是校园网，直接尝试切换热点。");
            }

            log($"正在连接热点：{hotspotSsid}（配置文件：{hotspotProfile}）");
            var connectCode = NativeWlanApi.Connect(wlanInterface.Id, hotspotProfile, hotspotSsid);
            if (connectCode != 0)
            {
                return WifiSwitchResult.Fail($"连接热点失败：{NativeWlanApi.DescribeError(connectCode)}");
            }

            var deadline = DateTime.UtcNow.AddSeconds(timeout);
            var lastState = WlanInterfaceState.NotReady;
            string? lastSsid = current;

            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(1200, cancellationToken).ConfigureAwait(false);

                try
                {
                    lastState = NativeWlanApi.GetInterfaceState(wlanInterface.Id);
                }
                catch
                {
                    // 查询状态偶发失败时继续等待下一轮。
                }

                lastSsid = WlanEventLogReader.TryGetCurrentSsid(wlanInterface.Id);
                if (string.Equals(lastSsid, hotspotSsid, StringComparison.Ordinal)
                    && lastState == WlanInterfaceState.Connected)
                {
                    log($"已成功连接到热点：{hotspotSsid}");
                    return WifiSwitchResult.Ok($"已连接 {hotspotSsid}");
                }
            }

            var currentText = lastSsid ?? DescribeState(lastState);
            return WifiSwitchResult.Fail(
                $"等待 {timeout} 秒仍未连接到 {hotspotSsid}，当前是：{currentText}。");
        }
        catch (OperationCanceledException)
        {
            return WifiSwitchResult.Cancel();
        }
        catch (WlanApiException ex)
        {
            return WifiSwitchResult.Fail($"访问 Windows WLAN 服务失败：{ex.Message}");
        }
        catch (Exception ex)
        {
            return WifiSwitchResult.Fail($"切换过程出错：{ex.Message}");
        }
    }

    private static string? GetCurrentSsid(Guid interfaceGuid)
    {
        try
        {
            return WlanEventLogReader.TryGetCurrentSsid(interfaceGuid);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 找到设置里对应的无线网卡（映射到 WLAN API 的接口 GUID）。
    /// 接口名来自系统网卡名称；匹配不到时回退到自动识别出的物理无线网卡。
    /// </summary>
    private static WlanInterface? ResolveTargetInterface(string interfaceName)
    {
        var wlanInterfaces = NativeWlanApi.EnumerateInterfaces();
        if (wlanInterfaces.Count == 0)
        {
            return null;
        }

        var nicById = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            .Select(n => (Nic: n, Guid: TryParseNicGuid(n)))
            .Where(x => x.Guid is not null)
            .ToList();

        if (!string.IsNullOrWhiteSpace(interfaceName))
        {
            var namedNic = nicById.FirstOrDefault(
                x => string.Equals(x.Nic.Name.Trim(), interfaceName, StringComparison.OrdinalIgnoreCase));
            if (namedNic.Guid is not null)
            {
                var match = wlanInterfaces.FirstOrDefault(
                    w => w.Id == namedNic.Guid.Value);
                if (match is not null)
                {
                    return match;
                }
            }
        }

        var physical = FindPhysicalWirelessInterface();
        if (physical is not null)
        {
            var physicalGuid = TryParseNicGuid(physical);
            if (physicalGuid is not null)
            {
                var match = wlanInterfaces.FirstOrDefault(w => w.Id == physicalGuid.Value);
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return wlanInterfaces[0];
    }

    private static Guid? TryParseNicGuid(NetworkInterface networkInterface)
    {
        return Guid.TryParse(networkInterface.Id, out var guid) ? guid : null;
    }

    /// <summary>
    /// 从 Windows 已保存的 Wi-Fi 配置里找出热点对应的配置文件名称。
    /// 用户只需要填热点 SSID：同名配置优先；找不到时兼容旧配置里单独保存的名称或 "SSID 2" 这类重名配置。
    /// </summary>
    private static string ResolveHotspotProfile(
        IReadOnlyList<string> savedProfiles,
        string configuredProfile,
        string hotspotSsid)
    {
        if (savedProfiles.Count == 0)
        {
            return string.IsNullOrWhiteSpace(configuredProfile) ? hotspotSsid : configuredProfile;
        }

        // 1. 与热点 SSID 完全同名的配置（最常见）。
        var exactSsid = savedProfiles.FirstOrDefault(
            p => string.Equals(p, hotspotSsid, StringComparison.OrdinalIgnoreCase));
        if (exactSsid is not null)
        {
            return exactSsid;
        }

        // 2. 兼容旧配置里单独填写过、且系统里确实存在的名称（例如手动改过名）。
        if (!string.IsNullOrWhiteSpace(configuredProfile))
        {
            var configured = savedProfiles.FirstOrDefault(
                p => string.Equals(p, configuredProfile, StringComparison.OrdinalIgnoreCase));
            if (configured is not null)
            {
                return configured;
            }
        }

        // 3. Windows 遇到重名配置时会生成 “SSID 2”“SSID 3” 之类的名字。
        var derived = savedProfiles
            .Where(p => p.StartsWith(hotspotSsid + " ", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Length)
            .FirstOrDefault();

        return derived ?? (string.IsNullOrWhiteSpace(configuredProfile) ? hotspotSsid : configuredProfile);
    }

    private static string DescribeState(WlanInterfaceState state)
    {
        return state switch
        {
            WlanInterfaceState.Connected => "已连接",
            WlanInterfaceState.Disconnected => "未连接",
            WlanInterfaceState.Disconnecting => "正在断开",
            WlanInterfaceState.Associating => "正在关联 Wi-Fi",
            WlanInterfaceState.Authenticating => "正在认证",
            WlanInterfaceState.Discovering => "正在搜索网络",
            WlanInterfaceState.AdHocNetworkFormed => "临时网络已连接",
            _ => "网卡未就绪",
        };
    }
}