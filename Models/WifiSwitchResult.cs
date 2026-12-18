namespace WifiSwitcher.Models;

/// <summary>Wi-Fi 切换结果。</summary>
public sealed record WifiSwitchResult(bool Success, string Message, bool Cancelled = false)
{
    public static WifiSwitchResult Ok(string message) => new(true, message);

    public static WifiSwitchResult Fail(string message) => new(false, message);

    public static WifiSwitchResult Cancel(string message = "操作已取消。") => new(false, message, true);
}