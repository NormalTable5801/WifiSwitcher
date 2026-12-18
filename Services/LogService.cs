using System;
using System.IO;

namespace WifiSwitcher.Services;

/// <summary>
/// 线程安全的日志服务：同时写文件和通知 UI。
/// </summary>
public sealed class LogService
{
    private readonly object _fileGate = new();
    private readonly string _logPath;

    public LogService(string logPath)
    {
        _logPath = logPath;
        try
        {
            var dir = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // 日志超过 2 MB 时滚动一次，避免文件无限增长。
            if (File.Exists(logPath) && new FileInfo(logPath).Length > 2 * 1024 * 1024)
            {
                var oldPath = logPath + ".old";
                if (File.Exists(oldPath))
                {
                    File.Delete(oldPath);
                }

                File.Move(logPath, oldPath);
            }
        }
        catch
        {
            // 日志目录创建失败不应影响主流程。
        }
    }

    public event Action<string>? EntryAdded;

    public void Add(string message)
    {
        var now = DateTime.Now;
        var uiLine = $"[{now:HH:mm:ss}] {message}";
        var fileLine = $"[{now:yyyy-MM-dd HH:mm:ss}] {message}";

        lock (_fileGate)
        {
            try
            {
                File.AppendAllText(_logPath, fileLine + Environment.NewLine);
            }
            catch
            {
                // 日志写失败不影响切换。
            }
        }

        EntryAdded?.Invoke(uiLine);
    }
}