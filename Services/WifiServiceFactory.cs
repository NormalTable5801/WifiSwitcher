using System;
using WifiSwitcher.Services;

namespace WifiSwitcher.Services;

public static class WifiServiceFactory
{
    public static IWifiService Create()
    {
        var forceMock = string.Equals(
            Environment.GetEnvironmentVariable("WIFI_SWITCHER_FORCE_MOCK"),
            "1",
            StringComparison.OrdinalIgnoreCase);

        return OperatingSystem.IsWindows() && !forceMock
            ? new WindowsWifiService()
            : new MockWifiService();
    }
}