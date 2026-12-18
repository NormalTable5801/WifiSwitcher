using System;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace WifiSwitcher.Services;

/// <summary>
/// 写入 HKCU\Software\Microsoft\Windows\CurrentVersion\Run，实现当前用户开机自启，不需要管理员权限。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAutoStartService : IAutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WifiHotspotSwitcher";

    public bool IsSupported => true;

    public Task<bool> IsEnabledAsync()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return Task.FromResult(!string.IsNullOrWhiteSpace(value));
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public Task SetEnabledAsync(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                        ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);

        if (enabled)
        {
            key.SetValue(ValueName, BuildStartupCommand(), RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        return Task.CompletedTask;
    }

    private static string BuildStartupCommand()
    {
        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath))
        {
            throw new InvalidOperationException("无法获取当前程序路径。");
        }

        var processName = System.IO.Path.GetFileNameWithoutExtension(processPath);
        if (string.Equals(processName, "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            // 只有通过 `dotnet WifiSwitcher.dll` 运行时才会走这个分支；
            // 单文件 exe 的 ProcessPath 是 exe 本身，不会读取 Assembly.Location。
#pragma warning disable IL3000
            var entryAssembly = Assembly.GetEntryAssembly()?.Location;
#pragma warning restore IL3000
            if (!string.IsNullOrWhiteSpace(entryAssembly))
            {
                return $"\"{processPath}\" \"{entryAssembly}\" --minimized";
            }
        }

        return $"\"{processPath}\" --minimized";
    }
}