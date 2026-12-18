using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using WifiSwitcher.ViewModels;
using WifiSwitcher.Views;

namespace WifiSwitcher;

public partial class App : Application
{
    private TrayIcon? _trayIcon;
    private MainWindow? _mainWindow;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var viewModel = new MainViewModel();
            var mainWindow = new MainWindow
            {
                DataContext = viewModel,
            };
            viewModel.AttachWindow(mainWindow);
            desktop.MainWindow = mainWindow;
            _mainWindow = mainWindow;

            SetupTray(viewModel, mainWindow);

            viewModel.ExitRequested += () =>
            {
                mainWindow.AllowClose = true;
                _trayIcon?.Dispose();
                _trayIcon = null;
                desktop.Shutdown();
            };

            var startMinimized = Environment.GetCommandLineArgs()
                .Any(arg => string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

            if (!startMinimized)
            {
                mainWindow.Show();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>供第二实例唤醒：显示已隐藏的主窗口。</summary>
    public void ShowMainWindow()
    {
        _mainWindow?.ShowFromTray();
    }

    private void SetupTray(MainViewModel viewModel, MainWindow mainWindow)
    {
        var menu = new NativeMenu();

        var openItem = new NativeMenuItem("打开设置");
        openItem.Click += (_, _) => mainWindow.ShowFromTray();
        menu.Add(openItem);

        var switchItem = new NativeMenuItem("立即测试切换");
        switchItem.Click += async (_, _) => await viewModel.SwitchNowFromTrayAsync();
        menu.Add(switchItem);

        menu.Add(new NativeMenuItemSeparator());

        var startItem = new NativeMenuItem("开始定时");
        startItem.Click += (_, _) => viewModel.StartSchedulerFromTray();
        menu.Add(startItem);

        var stopItem = new NativeMenuItem("停止定时");
        stopItem.Click += (_, _) => viewModel.StopSchedulerFromTray();
        menu.Add(stopItem);

        menu.Add(new NativeMenuItemSeparator());

        var exitItem = new NativeMenuItem("退出");
        exitItem.Click += (_, _) => viewModel.ExitCommand.Execute(null);
        menu.Add(exitItem);

        var iconStream = AssetLoader.Open(new Uri("avares://WifiSwitcher/Assets/app-icon.ico"));
        var trayIcon = new TrayIcon
        {
            Icon = new WindowIcon(iconStream),
            ToolTipText = "Wi-Fi 定时切换助手",
            Menu = menu,
            IsVisible = true,
        };
        trayIcon.Clicked += (_, _) => mainWindow.ShowFromTray();

        var icons = new TrayIcons();
        icons.Add(trayIcon);
        TrayIcon.SetIcons(this, icons);
        _trayIcon = trayIcon;
    }
}