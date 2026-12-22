using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WifiSwitcher.Models;
using WifiSwitcher.Services;
using WifiSwitcher.Utilities;
using WifiSwitcher.Views;

namespace WifiSwitcher.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private const int MissedGraceSeconds = 600;
    private const int MaxLogLength = 24000;

    private readonly SettingsService _settingsService;
    private readonly LogService _log;
    private readonly IWifiService _wifiService;
    private readonly IAutoStartService _autoStartService;
    private readonly DispatcherTimer _timer;

    private AppSettings _settings;
    private Window? _ownerWindow;
    private DateTime? _nextRun;
    private DateTime? _reminderShownFor;
    private HotspotReminderWindow? _reminderWindow;
    private bool _switchInProgress;

    public MainViewModel()
    {
        _settingsService = new SettingsService();
        _log = new LogService(_settingsService.LogPath);
        _settings = _settingsService.Load();
        _wifiService = WifiServiceFactory.Create();
        _autoStartService = AutoStartServiceFactory.Create();

        _log.EntryAdded += OnLogEntryAdded;

        // 自动识别无线网卡，普通用户不需要、也不应该手动关心接口名。
        var detectedInterface = _wifiService.DetectInterfaceName();
        if (!string.IsNullOrWhiteSpace(detectedInterface))
        {
            _settings.InterfaceName = detectedInterface;
        }

        LoadFormFromSettings(_settings);

        IsAutoStartSupported = _autoStartService.IsSupported;
        PlatformText = _wifiService.IsSimulated
            ? "运行平台：非 Windows（模拟 Wi-Fi）"
            : "运行平台：Windows（原生 WLAN API）";

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _timer.Tick += OnTimerTick;
        _timer.Start();

        IsSchedulerEnabled = _settings.AutoStartScheduler;
        if (IsSchedulerEnabled)
        {
            _nextRun = null;
            _log.Add("定时已启动。");
        }
        else
        {
            _log.Add("定时未启动。");
        }

        RefreshStatusTexts();

        _log.Add($"配置目录：{_settingsService.ConfigDirectory}");
        _log.Add(_wifiService.IsSimulated
            ? "当前为 Linux/模拟模式：界面和流程可测试，但不会执行真实 Wi-Fi 切换。"
            : "当前为 Windows 模式：将调用 Windows WLAN API 操作 Wi-Fi。");
        _log.Add(string.IsNullOrWhiteSpace(detectedInterface)
            ? $"未能自动识别无线网卡，继续使用：{InterfaceName}"
            : $"已自动识别无线网卡：{InterfaceName}");

        _ = RefreshCurrentWifiInternalAsync();
        _ = SyncAutoStartStateAsync();
    }

    public event Action? ExitRequested;

    [ObservableProperty]
    public partial string InterfaceName { get; set; } = "WLAN";

    [ObservableProperty]
    public partial string CampusSsid { get; set; } = "CampusWiFi";

    [ObservableProperty]
    public partial string HotspotSsid { get; set; } = "MyPhone";

    [ObservableProperty]
    public partial string TriggerTime { get; set; } = "23:30";

    [ObservableProperty]
    public partial string ReminderMinutesText { get; set; } = "5";

    [ObservableProperty]
    public partial string TimeoutSecondsText { get; set; } = "25";

    [ObservableProperty]
    public partial bool RepeatDaily { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoStart { get; set; }

    [ObservableProperty]
    public partial bool AutoStartScheduler { get; set; } = true;

    [ObservableProperty]
    public partial bool IsAutoStartSupported { get; set; }

    [ObservableProperty]
    public partial bool IsSchedulerEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string BusyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CurrentWifiText { get; set; } = "当前 Wi-Fi：读取中...";

    /// <summary>只包含当前 Wi-Fi 名称，用于状态区的大字显示。</summary>
    [ObservableProperty]
    public partial string CurrentWifiName { get; set; } = "读取中...";

    [ObservableProperty]
    public partial string SchedulerStateText { get; set; } = "已停止";

    [ObservableProperty]
    public partial string NextRunDisplay { get; set; } = "--";

    [ObservableProperty]
    public partial string NextRunText { get; set; } = "下次触发：--";

    [ObservableProperty]
    public partial string NextReminderDisplay { get; set; } = "--";

    [ObservableProperty]
    public partial string SchedulerStatusText { get; set; } = "定时状态：已停止";

    [ObservableProperty]
    public partial string BadgeText { get; set; } = "定时已停止";

    [ObservableProperty]
    public partial string PlatformText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ValidationMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LogText { get; set; } = string.Empty;

    public void AttachWindow(Window window)
    {
        _ownerWindow = window;
    }

    public void StartSchedulerFromTray()
    {
        _ = StartScheduler();
    }

    public void StopSchedulerFromTray()
    {
        StopScheduler();
    }

    public Task SwitchNowFromTrayAsync()
    {
        return TestSwitchAsync();
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (!TryReadForm(out var settings))
        {
            _log.Add("保存失败：" + ValidationMessage);
            return;
        }

        if (!await SyncAutoStartAndSaveAsync(settings))
        {
            return;
        }

        _log.Add("设置已保存。");

        if (IsSchedulerEnabled)
        {
            _nextRun = null;
            _log.Add("定时时间已重新计算。");
        }

        RefreshStatusTexts();
    }

    [RelayCommand]
    private async Task TestSwitchAsync()
    {
        if (_switchInProgress)
        {
            _log.Add("上一次切换仍在进行，忽略本次手动测试。");
            return;
        }

        if (!TryReadForm(out var settings))
        {
            _log.Add("测试切换失败：" + ValidationMessage);
            return;
        }

        if (!await SyncAutoStartAndSaveAsync(settings))
        {
            _log.Add("测试切换失败：设置保存失败。");
            return;
        }

        await TriggerSwitchAsync("手动测试");
    }

    [RelayCommand]
    private async Task StartScheduler()
    {
        if (!TryReadForm(out var settings))
        {
            _log.Add("启动定时失败：" + ValidationMessage);
            return;
        }

        if (!await SyncAutoStartAndSaveAsync(settings))
        {
            _log.Add("启动定时失败：设置保存失败。");
            return;
        }

        IsSchedulerEnabled = true;
        _nextRun = null;
        _log.Add("定时已启动。");
        RefreshStatusTexts();
    }

    [RelayCommand]
    private void StopScheduler()
    {
        IsSchedulerEnabled = false;
        _nextRun = null;
        CloseReminderWindow();
        _log.Add("定时已停止。");
        RefreshStatusTexts();
    }

    [RelayCommand]
    private async Task RefreshCurrentWifiAsync()
    {
        await RefreshCurrentWifiInternalAsync();
    }

    [RelayCommand]
    private void Exit()
    {
        _timer.Stop();
        CloseReminderWindow();
        _log.EntryAdded -= OnLogEntryAdded;
        ExitRequested?.Invoke();
    }

    private async Task<bool> SyncAutoStartAndSaveAsync(AppSettings settings)
    {
        try
        {
            if (_autoStartService.IsSupported)
            {
                // 每次保存都重写一次启动命令，确保程序移动位置后注册表路径也会更新。
                await _autoStartService.SetEnabledAsync(settings.AutoStart);
            }

            _settingsService.Save(settings);
            _settings = settings;
            ValidationMessage = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            ValidationMessage = "保存设置失败：" + ex.Message;
            _log.Add("保存设置失败：" + ex.Message);
            return false;
        }
    }

    private void LoadFormFromSettings(AppSettings settings)
    {
        InterfaceName = settings.InterfaceName;
        CampusSsid = settings.CampusSsid;
        HotspotSsid = settings.HotspotSsid;
        TriggerTime = settings.TriggerTime;
        ReminderMinutesText = settings.ReminderMinutes.ToString();
        TimeoutSecondsText = settings.TimeoutSeconds.ToString();
        RepeatDaily = settings.RepeatDaily;
        AutoStart = settings.AutoStart;
        AutoStartScheduler = settings.AutoStartScheduler;
    }

    private bool TryReadForm(out AppSettings settings)
    {
        settings = new AppSettings();

        var hotspotSsid = HotspotSsid.Trim();

        // 接口名不再由用户填写：每次保存时重新识别一次，识别失败则沿用上次的值。
        var interfaceName = _wifiService.DetectInterfaceName();
        if (string.IsNullOrWhiteSpace(interfaceName))
        {
            interfaceName = InterfaceName.Trim();
        }

        if (string.IsNullOrWhiteSpace(interfaceName))
        {
            interfaceName = "WLAN";
        }

        if (string.IsNullOrWhiteSpace(hotspotSsid))
        {
            ValidationMessage = "热点 SSID 不能为空。";
            return false;
        }

        if (!string.Equals(InterfaceName, interfaceName, StringComparison.Ordinal))
        {
            InterfaceName = interfaceName;
        }

        if (!TimeUtil.TryParseTime(TriggerTime, out _, out _))
        {
            ValidationMessage = "触发时间格式应为 HH:MM，例如 23:30。";
            return false;
        }

        if (!int.TryParse(ReminderMinutesText.Trim(), out var reminderMinutes)
            || reminderMinutes < 0
            || reminderMinutes > 120)
        {
            ValidationMessage = "提前提醒分钟数应为 0–120 的整数（0 表示关闭提醒）。";
            return false;
        }

        if (!int.TryParse(TimeoutSecondsText.Trim(), out var timeout)
            || timeout < 5
            || timeout > 300)
        {
            ValidationMessage = "连接等待秒数应为 5–300 的整数。";
            return false;
        }

        settings = new AppSettings
        {
            InterfaceName = interfaceName,
            CampusSsid = CampusSsid.Trim(),
            // 配置文件名称不再单独填写：默认与热点 SSID 相同，
            // Windows 实际使用的配置名由 WindowsWifiService 在连接前从已保存列表里自动匹配。
            HotspotProfile = hotspotSsid,
            HotspotSsid = hotspotSsid,
            TriggerTime = TriggerTime.Trim().Replace('：', ':'),
            ReminderMinutes = reminderMinutes,
            TimeoutSeconds = timeout,
            RepeatDaily = RepeatDaily,
            AutoStart = AutoStart,
            AutoStartScheduler = AutoStartScheduler,
        };

        ValidationMessage = string.Empty;
        return true;
    }

    private async Task SyncAutoStartStateAsync()
    {
        if (!_autoStartService.IsSupported)
        {
            return;
        }

        try
        {
            var enabled = await _autoStartService.IsEnabledAsync();
            AutoStart = enabled;
        }
        catch
        {
            // 读取失败保持配置值。
        }
    }

    private async Task RefreshCurrentWifiInternalAsync()
    {
        try
        {
            var ssid = await _wifiService.GetCurrentSsidAsync();
            var name = string.IsNullOrWhiteSpace(ssid) ? "未连接" : ssid;
            CurrentWifiName = name;
            CurrentWifiText = $"当前 Wi-Fi：{name}";
        }
        catch (Exception ex)
        {
            CurrentWifiName = "读取失败";
            CurrentWifiText = "当前 Wi-Fi：读取失败";
            _log.Add("读取当前 Wi-Fi 失败：" + ex.Message);
        }
    }

    private async Task TriggerSwitchAsync(string reason)
    {
        if (_switchInProgress)
        {
            _log.Add($"上一次切换仍在进行，忽略本次请求（{reason}）。");
            return;
        }

        _switchInProgress = true;
        IsBusy = true;
        BusyText = "正在切换 Wi-Fi...";
        BadgeText = "正在切换...";
        _log.Add($"===== 开始切换：{reason} =====");

        try
        {
            var settings = _settings.Clone();
            var result = await _wifiService.SwitchToHotspotAsync(settings, _log.Add);

            while (!result.Success && !result.Cancelled)
            {
                _log.Add("切换失败：" + result.Message);

                var retry = await ShowRetryDialogAsync(result.Message);
                if (!retry)
                {
                    _log.Add("用户取消本次切换。");
                    break;
                }

                _log.Add("用户点击重试，重新尝试连接热点...");
                result = await _wifiService.SwitchToHotspotAsync(settings, _log.Add);
            }

            if (result.Success)
            {
                _log.Add("切换成功：" + result.Message);
            }
            else if (result.Cancelled)
            {
                _log.Add("切换已取消。");
            }
        }
        catch (Exception ex)
        {
            _log.Add("切换过程异常：" + ex.Message);
        }
        finally
        {
            _switchInProgress = false;
            IsBusy = false;
            BusyText = string.Empty;
            await RefreshCurrentWifiInternalAsync();
            RefreshStatusTexts();
        }
    }

    private async Task<bool> ShowRetryDialogAsync(string message)
    {
        if (_ownerWindow is null)
        {
            _log.Add("没有可用的主窗口，无法显示重试提示。");
            return false;
        }

        try
        {
            if (!_ownerWindow.IsVisible)
            {
                _ownerWindow.Show();
            }

            if (_ownerWindow.WindowState == WindowState.Minimized)
            {
                _ownerWindow.WindowState = WindowState.Normal;
            }

            _ownerWindow.Activate();
            var dialog = new RetryDialog(message);
            return await dialog.ShowDialog<bool>(_ownerWindow);
        }
        catch (Exception ex)
        {
            _log.Add("显示重试提示失败：" + ex.Message);
            return false;
        }
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (!IsSchedulerEnabled)
        {
            if (_nextRun is not null)
            {
                _nextRun = null;
            }

            RefreshStatusTexts();
            return;
        }

        var now = DateTime.Now;
        _nextRun ??= ComputeNextRun(now);
        RefreshStatusTexts(now);

        if (now < _nextRun.Value)
        {
            TryShowHotspotReminder(now, _nextRun.Value);
            return;
        }

        var late = (now - _nextRun.Value).TotalSeconds;
        if (late <= MissedGraceSeconds)
        {
            _ = TriggerSwitchAsync("定时触发");
        }
        else
        {
            _log.Add($"错过触发时间 {late:F0} 秒，已跳过本次触发。");
        }

        if (_settings.RepeatDaily)
        {
            _nextRun = ComputeNextRun(DateTime.Now);
        }
        else
        {
            IsSchedulerEnabled = false;
            _nextRun = null;
            _log.Add("本次为一次性定时，已停止定时。");
        }

        RefreshStatusTexts();
    }

    private DateTime ComputeNextRun(DateTime now)
    {
        if (!TimeUtil.TryParseTime(_settings.TriggerTime, out var hour, out var minute))
        {
            hour = 23;
            minute = 30;
        }

        var target = now.Date.AddHours(hour).AddMinutes(minute);
        if (target <= now)
        {
            target = target.AddDays(1);
        }

        return target;
    }

    private void RefreshStatusTexts(DateTime? nowOverride = null)
    {
        if (!IsSchedulerEnabled)
        {
            SchedulerStatusText = "定时状态：已停止";
            SchedulerStateText = "已停止";
            NextRunText = "下次触发：--";
            NextRunDisplay = "--";
            NextReminderDisplay = "--";
            BadgeText = IsBusy ? "正在切换..." : "定时已停止";
            return;
        }

        SchedulerStatusText = "定时状态：运行中";
        SchedulerStateText = "运行中";
        BadgeText = IsBusy ? "正在切换..." : "定时运行中";

        if (_nextRun is null)
        {
            NextRunText = "下次触发：计算中...";
            NextRunDisplay = "计算中...";
            NextReminderDisplay = _settings.ReminderMinutes > 0 ? "计算中..." : "已关闭";
        }
        else
        {
            var next = _nextRun.Value.ToString("yyyy-MM-dd HH:mm:ss");
            NextRunText = "下次触发：" + next;
            NextRunDisplay = next;

            if (_settings.ReminderMinutes <= 0)
            {
                NextReminderDisplay = "已关闭";
            }
            else
            {
                var remindAt = _nextRun.Value.AddMinutes(-_settings.ReminderMinutes);
                var now = nowOverride ?? DateTime.Now;
                NextReminderDisplay = _reminderShownFor == _nextRun.Value && now >= remindAt
                    ? $"已提醒（{remindAt:HH:mm}）"
                    : remindAt.ToString("yyyy-MM-dd HH:mm:ss");
            }
        }
    }

    /// <summary>
    /// 到达“触发前 N 分钟”时弹出一次不抢焦点的开热点提醒。
    /// </summary>
    private void TryShowHotspotReminder(DateTime now, DateTime nextRun)
    {
        var minutes = _settings.ReminderMinutes;
        if (minutes <= 0)
        {
            return;
        }

        var remindAt = nextRun.AddMinutes(-minutes);
        if (now < remindAt || _reminderShownFor == nextRun)
        {
            return;
        }

        _reminderShownFor = nextRun;
        ShowHotspotReminder(nextRun, minutes);
    }

    private void ShowHotspotReminder(DateTime nextRun, int minutes)
    {
        var trigger = nextRun.ToString("HH:mm");
        var hotspotSsid = string.IsNullOrWhiteSpace(_settings.HotspotSsid)
            ? HotspotSsid
            : _settings.HotspotSsid;

        _log.Add($"提前提醒：约 {minutes} 分钟后（{trigger}）将切换到手机热点 {hotspotSsid}，已弹出提醒。");

        try
        {
            CloseReminderWindow();

            var window = new HotspotReminderWindow(trigger, hotspotSsid, minutes);
            _reminderWindow = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_reminderWindow, window))
                {
                    _reminderWindow = null;
                }
            };
            window.Show();
        }
        catch (Exception ex)
        {
            _log.Add("显示开热点提醒失败：" + ex.Message);
        }
    }

    private void CloseReminderWindow()
    {
        if (_reminderWindow is null)
        {
            return;
        }

        try
        {
            _reminderWindow.Close();
        }
        catch
        {
            // 提醒窗口可能已被用户关闭，忽略即可。
        }

        _reminderWindow = null;
    }

    private void OnLogEntryAdded(string line)
    {
        Dispatcher.UIThread.Post(() =>
        {
            // 最新日志放在最上面，避免日志变长后用户只看到最早的内容。
            var text = line + Environment.NewLine + LogText;
            if (text.Length > MaxLogLength)
            {
                text = text[..MaxLogLength];
            }

            LogText = text;
        });
    }
}