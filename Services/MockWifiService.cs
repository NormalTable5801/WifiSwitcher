using System;
using System.Threading;
using System.Threading.Tasks;
using WifiSwitcher.Models;

namespace WifiSwitcher.Services;

/// <summary>
/// Linux/非 Windows 开发环境的模拟实现。不会执行真实 Wi-Fi 切换，方便在 Ubuntu 上调试界面和流程。
/// 如果热点 SSID 包含 fail（不区分大小写），第一次连接会故意失败，用于测试“重试”弹窗。
/// </summary>
public sealed class MockWifiService : IWifiService
{
    private string? _currentSsid;
    private bool _failedOnce;

    public MockWifiService(string? initialSsid = "CampusWiFi")
    {
        _currentSsid = initialSsid;
    }

    public bool IsSimulated => true;

    public string? DetectInterfaceName()
    {
        return "WLAN";
    }

    public Task<string?> GetCurrentSsidAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_currentSsid);
    }

    public async Task<WifiSwitchResult> SwitchToHotspotAsync(
        AppSettings settings,
        Action<string> log,
        CancellationToken cancellationToken = default)
    {
        try
        {
            log("[模拟] 当前是非 Windows 开发环境，不会真正执行 Wi-Fi 切换。");

            var current = _currentSsid;
            log($"[模拟] 当前 Wi-Fi：{current ?? "未连接"}");

            if (string.Equals(current, settings.HotspotSsid, StringComparison.Ordinal))
            {
                log($"[模拟] 已经连接目标热点 {settings.HotspotSsid}，无需切换。");
                return WifiSwitchResult.Ok($"已连接 {settings.HotspotSsid}");
            }

            var shouldFail = settings.HotspotSsid.Contains("fail", StringComparison.OrdinalIgnoreCase)
                || settings.HotspotProfile.Contains("fail", StringComparison.OrdinalIgnoreCase);
            if (shouldFail && !_failedOnce)
            {
                _failedOnce = true;
                log("[模拟] 首次连接失败，再次重试会成功。");
                await Task.Delay(900, cancellationToken).ConfigureAwait(false);
                var timeout = Math.Clamp(settings.TimeoutSeconds, 5, 300);
                return WifiSwitchResult.Fail(
                    $"等待 {timeout} 秒仍未连接到 {settings.HotspotSsid}，当前是：{current ?? "未连接"}。");
            }

            if (!string.IsNullOrWhiteSpace(settings.CampusSsid)
                && string.Equals(current, settings.CampusSsid, StringComparison.Ordinal))
            {
                log($"[模拟] 断开校园网：{settings.CampusSsid}");
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                _currentSsid = null;
            }
            else
            {
                log("[模拟] 当前不是校园网，直接尝试切换热点。");
            }

            log($"[模拟] 连接热点：{settings.HotspotSsid}（配置文件：{settings.HotspotProfile}）");
            await Task.Delay(900, cancellationToken).ConfigureAwait(false);
            _currentSsid = settings.HotspotSsid;
            log($"[模拟] 已连接到热点：{settings.HotspotSsid}");
            return WifiSwitchResult.Ok($"已连接 {settings.HotspotSsid}");
        }
        catch (OperationCanceledException)
        {
            return WifiSwitchResult.Cancel();
        }
    }
}