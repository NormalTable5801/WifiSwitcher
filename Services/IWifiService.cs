using System;
using System.Threading;
using System.Threading.Tasks;
using WifiSwitcher.Models;

namespace WifiSwitcher.Services;

public interface IWifiService
{
    /// <summary>true 表示当前是非 Windows 开发环境，只模拟切换。</summary>
    bool IsSimulated { get; }

    /// <summary>自动识别系统里的无线网卡连接名称（如 WLAN）；识别不到时返回 null。</summary>
    string? DetectInterfaceName();

    Task<string?> GetCurrentSsidAsync(CancellationToken cancellationToken = default);

    Task<WifiSwitchResult> SwitchToHotspotAsync(
        AppSettings settings,
        Action<string> log,
        CancellationToken cancellationToken = default);
}