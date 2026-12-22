using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace WifiSwitcher.Views;

/// <summary>
/// “开手机热点”轻提醒：右下角浮出，不激活窗口、不抢焦点，约 20 秒后自动关闭。
/// </summary>
public partial class HotspotReminderWindow : Window
{
    private const int AutoCloseSeconds = 20;
    private const double EdgeMargin = 16;

    private readonly DispatcherTimer _autoCloseTimer;

    public HotspotReminderWindow()
    {
        InitializeComponent();
        _autoCloseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(AutoCloseSeconds),
        };
        _autoCloseTimer.Tick += (_, _) => Close();
        Opened += OnReminderOpened;
        SizeChanged += (_, _) => PositionToBottomRight();
        Closed += (_, _) => _autoCloseTimer.Stop();
    }

    public HotspotReminderWindow(string triggerTime, string hotspotSsid, int minutesBefore) : this()
    {
        MessageText.Text = $"{triggerTime} 将自动切换到手机热点 {hotspotSsid}，请提前打开手机热点（约 {minutesBefore} 分钟后切换）。";
    }

    private void OnReminderOpened(object? sender, EventArgs e)
    {
        DisableActivationOnWindows();
        // SizeToContent 的最终尺寸要等布局完成后才确定，稍后再贴到右下角。
        Dispatcher.UIThread.Post(PositionToBottomRight, DispatcherPriority.Loaded);
        _autoCloseTimer.Start();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void PositionToBottomRight()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null)
        {
            return;
        }

        var area = screen.WorkingArea;
        var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var width = Bounds.Width > 0 ? Bounds.Width : Width;
        var height = Bounds.Height > 0 ? Bounds.Height : 160;

        var widthPx = (int)Math.Round(width * scaling);
        var heightPx = (int)Math.Round(height * scaling);
        var marginPx = (int)Math.Round(EdgeMargin * scaling);

        var x = area.X + area.Width - widthPx - marginPx;
        var y = area.Y + area.Height - heightPx - marginPx;
        Position = new PixelPoint(x, y);
    }

    /// <summary>
    /// Windows 下额外设置 WS_EX_NOACTIVATE 与 WS_EX_TOOLWINDOW，
    /// 确保弹窗出现时不夺取当前窗口焦点，也不出现在任务栏。
    /// </summary>
    private void DisableActivationOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var handle = TryGetPlatformHandle()?.Handle;
            if (handle is null || handle == IntPtr.Zero)
            {
                return;
            }

            var exStyle = GetWindowLongPtr(handle.Value, GwlExStyle);
            var newStyle = exStyle.ToInt64() | WsExNoActivate | WsExToolWindow;
            SetWindowLongPtr(handle.Value, GwlExStyle, new IntPtr(newStyle));

            // 再次以“不激活”的方式置顶显示，避免 SetWindowLongPtr 触发重绘时抢焦点。
            SetWindowPos(handle.Value, HwndTopmost, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
        }
        catch
        {
            // 非关键路径：ShowActivated=False 已能避免激活，这里失败不影响提醒显示。
        }
    }

    private const int GwlExStyle = -20;
    private const long WsExNoActivate = 0x08000000L;
    private const long WsExToolWindow = 0x00000080L;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint uFlags);
}