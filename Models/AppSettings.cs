using System;

namespace WifiSwitcher.Models;

/// <summary>
/// 用户配置。保存在 %APPDATA%\WifiSwitcher\settings.json（Linux 为 ~/.config/WifiSwitcher/settings.json）。
/// </summary>
public sealed class AppSettings
{
    /// <summary>Wi-Fi 接口名，例如 WLAN 或 Wi-Fi。</summary>
    public string InterfaceName { get; set; } = "WLAN";

    /// <summary>校园网 SSID。</summary>
    public string CampusSsid { get; set; } = "CampusWiFi";

    /// <summary>手机热点在 Windows 中的配置文件名称，不一定等于 SSID。</summary>
    public string HotspotProfile { get; set; } = "MyPhone";

    /// <summary>手机热点 SSID。</summary>
    public string HotspotSsid { get; set; } = "MyPhone";

    /// <summary>每天触发时间，格式 HH:mm。</summary>
    public string TriggerTime { get; set; } = "23:30";

    /// <summary>触发前多少分钟弹出“开手机热点”提醒；0 表示关闭提醒。</summary>
    public int ReminderMinutes { get; set; } = 5;

    /// <summary>等待热点连接成功的秒数。</summary>
    public int TimeoutSeconds { get; set; } = 25;

    /// <summary>是否每天重复；false 表示触发一次后停止定时。</summary>
    public bool RepeatDaily { get; set; } = true;

    /// <summary>是否写入当前用户开机自启。</summary>
    public bool AutoStart { get; set; }

    /// <summary>程序启动后是否自动开始定时。</summary>
    public bool AutoStartScheduler { get; set; } = true;

    public AppSettings Clone() => new()
    {
        InterfaceName = InterfaceName,
        CampusSsid = CampusSsid,
        HotspotProfile = HotspotProfile,
        HotspotSsid = HotspotSsid,
        TriggerTime = TriggerTime,
        ReminderMinutes = ReminderMinutes,
        TimeoutSeconds = TimeoutSeconds,
        RepeatDaily = RepeatDaily,
        AutoStart = AutoStart,
        AutoStartScheduler = AutoStartScheduler,
    };
}