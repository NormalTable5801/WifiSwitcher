using System;

namespace WifiSwitcher.Services;

public static class AutoStartServiceFactory
{
    public static IAutoStartService Create()
    {
        return OperatingSystem.IsWindows()
            ? new WindowsAutoStartService()
            : new NoopAutoStartService();
    }
}