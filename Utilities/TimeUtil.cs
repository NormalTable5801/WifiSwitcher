using System;

namespace WifiSwitcher.Utilities;

public static class TimeUtil
{
    /// <summary>
    /// 解析 HH:mm，同时兼容中文全角冒号。
    /// </summary>
    public static bool TryParseTime(string? value, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim().Replace('：', ':');
        var parts = normalized.Split(':');
        if (parts.Length != 2)
        {
            return false;
        }

        if (!int.TryParse(parts[0], out hour) || !int.TryParse(parts[1], out minute))
        {
            return false;
        }

        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
    }
}