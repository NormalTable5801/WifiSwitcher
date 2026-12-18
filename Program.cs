using Avalonia;
using System;
using System.Threading;
using Avalonia.Threading;

namespace WifiSwitcher;

sealed class Program
{
    private const string MutexName = "WifiHotspotSwitcher.SingleInstance";
    private const string ShowEventName = "WifiHotspotSwitcher.ShowWindow";

    private static Mutex? _instanceMutex;
    private static EventWaitHandle? _showEvent;

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        var createdNew = true;
        try
        {
            _instanceMutex = new Mutex(true, MutexName, out createdNew);
        }
        catch
        {
            // 单实例检测失败时仍然允许启动，避免因为系统限制导致程序完全打不开。
        }

        if (!createdNew)
        {
            // 已有实例在运行：通知它把主窗口显示出来，然后本实例直接退出。
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    using var showEvent = EventWaitHandle.OpenExisting(ShowEventName);
                    showEvent.Set();
                }
                catch
                {
                    // 旧实例可能还没创建事件，忽略即可。
                }
            }

            return;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                var listener = new Thread(ListenForShowSignal)
                {
                    IsBackground = true,
                    Name = "WifiSwitcher.ShowWindowListener",
                };
                listener.Start();
            }
            catch
            {
                // 无法创建唤醒事件不影响主功能。
            }
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        GC.KeepAlive(_instanceMutex);
        GC.KeepAlive(_showEvent);
    }

    private static void ListenForShowSignal()
    {
        var showEvent = _showEvent;
        if (showEvent is null)
        {
            return;
        }

        while (true)
        {
            try
            {
                if (!showEvent.WaitOne())
                {
                    continue;
                }

                Dispatcher.UIThread.Post(() => (Application.Current as App)?.ShowMainWindow());
            }
            catch
            {
                break;
            }
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}