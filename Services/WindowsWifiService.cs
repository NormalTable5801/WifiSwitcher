using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using WifiSwitcher.Models;

namespace WifiSwitcher.Services;

/// <summary>
/// Windows 实现：调用 netsh wlan 读取/切换 Wi-Fi。
/// </summary>
public sealed class WindowsWifiService : IWifiService
{
    private static readonly Regex SsidRegex = new(
        @"^\s*SSID\s*:\s*(.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex ProfileRegex = new(
        @"^\s*(?:All User Profile|所有用户配置文件)\s*:\s*(.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    static WindowsWifiService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public bool IsSimulated => false;

    public string? DetectInterfaceName()
    {
        try
        {
            // 优先正在工作的物理无线网卡，排除 Microsoft Wi-Fi Direct 虚拟适配器（如“本地连接* 1”）。
            var candidate = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                .Where(n => !IsVirtualAdapterName(n.Name))
                .OrderByDescending(n => n.OperationalStatus == OperationalStatus.Up)
                .ThenByDescending(n => n.Speed)
                .FirstOrDefault();

            return string.IsNullOrWhiteSpace(candidate?.Name) ? null : candidate.Name.Trim();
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

    /// <summary>
    /// 从 Windows 已保存的 Wi-Fi 配置里找出热点对应的配置文件名称。
    /// 用户只需要填热点 SSID：同名配置优先；找不到时兼容旧配置里单独保存的名称或 "SSID 2" 这类重名配置。
    /// </summary>
    private static async Task<string> ResolveHotspotProfileAsync(
        string configuredProfile,
        string hotspotSsid,
        CancellationToken cancellationToken)
    {
        var (code, output) = await RunNetshAsync(
            new[] { "wlan", "show", "profiles" },
            cancellationToken).ConfigureAwait(false);

        var savedProfiles = code == 0
            ? ProfileRegex.Matches(output).Select(m => m.Groups[1].Value.Trim()).Where(p => p.Length > 0).ToList()
            : new List<string>();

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

    public async Task<string?> GetCurrentSsidAsync(CancellationToken cancellationToken = default)
    {
        var (code, output) = await RunNetshAsync(
            new[] { "wlan", "show", "interfaces" },
            cancellationToken).ConfigureAwait(false);

        if (code != 0)
        {
            return null;
        }

        var match = SsidRegex.Match(output);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    public async Task<WifiSwitchResult> SwitchToHotspotAsync(
        AppSettings settings,
        Action<string> log,
        CancellationToken cancellationToken = default)
    {
        var interfaceName = settings.InterfaceName.Trim();
        if (string.IsNullOrWhiteSpace(interfaceName))
        {
            interfaceName = DetectInterfaceName() ?? "WLAN";
        }

        var campusSsid = settings.CampusSsid.Trim();
        var hotspotSsid = settings.HotspotSsid.Trim();
        var timeout = Math.Clamp(settings.TimeoutSeconds, 5, 300);

        if (string.IsNullOrWhiteSpace(hotspotSsid))
        {
            return WifiSwitchResult.Fail("请先填写热点 SSID。");
        }

        var hotspotProfile = await ResolveHotspotProfileAsync(
            settings.HotspotProfile.Trim(),
            hotspotSsid,
            cancellationToken).ConfigureAwait(false);

        try
        {
            var current = await GetCurrentSsidAsync(cancellationToken).ConfigureAwait(false);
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
                var (disconnectCode, disconnectOutput) = await RunNetshAsync(
                    new[] { "wlan", "disconnect", $"interface={interfaceName}" },
                    cancellationToken).ConfigureAwait(false);

                if (disconnectCode != 0)
                {
                    log($"断开命令返回异常：{Truncate(disconnectOutput, 200)}");
                }

                await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                log("当前不是校园网，直接尝试切换热点。");
            }

            log($"正在连接热点：{hotspotSsid}（配置文件：{hotspotProfile}）");
            var (connectCode, connectOutput) = await RunNetshAsync(
                new[]
                {
                    "wlan",
                    "connect",
                    $"name={hotspotProfile}",
                    $"ssid={hotspotSsid}",
                    $"interface={interfaceName}",
                },
                cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(connectOutput))
            {
                log("netsh 返回：" + Truncate(string.Join(" ", connectOutput.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), 300));
            }

            if (connectCode != 0)
            {
                return WifiSwitchResult.Fail($"连接命令执行失败：{Truncate(connectOutput, 300)}");
            }

            var deadline = DateTime.UtcNow.AddSeconds(timeout);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(1200, cancellationToken).ConfigureAwait(false);
                var nowSsid = await GetCurrentSsidAsync(cancellationToken).ConfigureAwait(false);
                if (string.Equals(nowSsid, hotspotSsid, StringComparison.Ordinal))
                {
                    log($"已成功连接到热点：{hotspotSsid}");
                    return WifiSwitchResult.Ok($"已连接 {hotspotSsid}");
                }
            }

            var lastSsid = await GetCurrentSsidAsync(cancellationToken).ConfigureAwait(false);
            return WifiSwitchResult.Fail(
                $"等待 {timeout} 秒仍未连接到 {hotspotSsid}，当前是：{lastSsid ?? "未连接"}。");
        }
        catch (OperationCanceledException)
        {
            return WifiSwitchResult.Cancel();
        }
        catch (Exception ex)
        {
            return WifiSwitchResult.Fail($"切换过程出错：{ex.Message}");
        }
    }

    private static async Task<(int Code, string Output)> RunNetshAsync(
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "netsh",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = GetConsoleEncoding(),
            StandardErrorEncoding = GetConsoleEncoding(),
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                return (1, "无法启动 netsh。");
            }
        }
        catch (Exception ex)
        {
            return (1, ex.Message);
        }

        var stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // 忽略终止失败。
            }

            throw;
        }

        var stdOut = await stdOutTask.ConfigureAwait(false);
        var stdErr = await stdErrTask.ConfigureAwait(false);

        var combined = string.Join(
            Environment.NewLine,
            new[] { stdOut, stdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));

        return (process.ExitCode, combined.Trim());
    }

    [DllImport("kernel32.dll")]
    private static extern int GetOEMCP();

    private static Encoding GetConsoleEncoding()
    {
        try
        {
            // 用系统 OEM 代码页解码 netsh 输出，而不是跟随用户“区域格式”设置，
            // 否则系统是中文、区域格式设成英文时可能把中文 SSID 解码坏。
            return Encoding.GetEncoding(GetOEMCP());
        }
        catch
        {
            try
            {
                return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            }
            catch
            {
                return Encoding.UTF8;
            }
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength] + "...";
    }
}