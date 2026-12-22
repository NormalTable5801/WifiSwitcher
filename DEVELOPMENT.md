# 开发与构建说明

面向想修改代码、重新打包或在 Ubuntu 上调试的开发者。普通使用请看 [README.md](README.md)。

## 技术栈

- C# / .NET 10
- Avalonia 12.2.2（Fluent2 主题）
- CommunityToolkit.Mvvm 8.4.2

## 项目结构

```text
WifiSwitcher/
├── App.axaml / App.axaml.cs        # 主题、托盘图标与菜单、退出流程
├── Program.cs                      # 入口、单实例 Mutex、唤醒已有窗口
├── Models/
│   ├── AppSettings.cs              # 用户配置模型
│   └── WifiSwitchResult.cs         # 切换结果
├── Services/
│   ├── WindowsWifiService.cs       # Windows：调用原生 WLAN API 读取/断开/连接
│   ├── NativeWlanApi.cs            # wlanapi.dll P/Invoke 封装
│   ├── WlanEventLogReader.cs       # 从 WLAN-AutoConfig 事件日志读取当前 SSID
│   ├── MockWifiService.cs          # Linux 模拟实现（可模拟失败后重试）
│   ├── WindowsAutoStartService.cs  # HKCU Run 开机自启
│   ├── SettingsService.cs          # JSON 配置读写
│   └── LogService.cs               # 文件日志 + UI 通知
├── Utilities/TimeUtil.cs           # HH:mm 解析
├── ViewModels/MainViewModel.cs     # 调度、命令、状态、重试对话框流程
├── Views/MainWindow.axaml(.cs)     # 主窗口，关闭时隐藏到托盘
├── Views/RetryDialog.axaml(.cs)    # 失败提醒弹窗
├── Views/HotspotReminderWindow.axaml(.cs) # 触发前“开手机热点”轻提醒（不抢焦点）
├── Assets/                         # 应用图标（ICO/PNG）
├── docs/                           # README 截图
├── build-windows.sh                # Ubuntu 上一键发布 Windows 单文件
└── DEVELOPMENT.md
```

## 在 Ubuntu 上开发

只需要安装 **.NET 10 SDK**，不需要 Windows 或 Wine。

```bash
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$HOME/.dotnet:$PATH"

cd WifiSwitcher
dotnet restore
dotnet build -c Debug
dotnet run
```

在 Linux 上程序会自动使用 `MockWifiService`，不会执行真实 Wi-Fi 切换，但界面、定时、保存设置、失败弹窗和重试流程都能正常测试。

模拟失败的方法：

- 把热点 SSID 填成包含 `fail` 的名称（例如 `MyPhone-fail`）。
- 第一次尝试会失败并弹出重试框；点击“重试”后会模拟成功。
- 在 Windows 上也可以设置环境变量 `WIFI_SWITCHER_FORCE_MOCK=1` 强制使用模拟模式。

## 发布 Windows 单文件 exe

默认发布**框架依赖单文件**（约 30 MB），目标电脑需要安装 .NET 10 运行时：

```bash
cd WifiSwitcher
./build-windows.sh
```

等价命令：

```bash
dotnet publish WifiSwitcher.csproj -c Release -r win-x64 \
  --self-contained false \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:PublishTrimmed=false \
  -p:DebugType=None -p:DebugSymbols=false \
  -o dist/win-x64
```

产物：`dist/win-x64/WifiSwitcher.exe`（PE32+ Windows GUI，x64，框架依赖单文件）。

> 发布目录里会附带 `libSkiaSharp.pdb`、`libHarfBuzzSharp.pdb` 等原生调试符号（约 100 MB），`build-windows.sh` 会自动删除它们；它们不影响运行。
>
> 如果确实需要拷到没装 .NET 的电脑上运行，把 `--self-contained false` 改成 `--self-contained true`，产物约 100 MB。

## 运行机制

- 配置路径：Windows `%APPDATA%\WifiSwitcher\settings.json`；Linux `~/.config/WifiSwitcher/settings.json`。
- 日志路径：配置目录下的 `switcher.log`，超过 2 MB 滚动为 `switcher.log.old`。
- 开机自启：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名 `WifiHotspotSwitcher`，命令为 `"程序路径" --minimized`。
- 单实例：命名 `Mutex` 阻止重复启动；Windows 上第二个实例通过命名 `EventWaitHandle` 唤醒已有窗口。
- 定时：`DispatcherTimer` 每 500 ms 检查一次；触发时间前运行则按时执行，睡眠唤醒后 10 分钟内补触发。
- 提前提醒：到达“触发时间 − 提前提醒分钟数”（默认 5 分钟，`ReminderMinutes` 可在设置中改，0 为关闭）时，在屏幕右下角弹出 `HotspotReminderWindow`：`ShowActivated="False"`，Windows 下再设置 `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`，不抢当前窗口焦点，约 20 秒自动关闭；每个触发周期只提醒一次。
- 失败重试：`TriggerSwitchAsync` 在失败时循环调用 `ShowRetryDialogAsync`，用户选择重试就重新执行完整切换流程，选择取消则结束本次。
- Wi-Fi 切换：直接调用 Windows 原生 WLAN API（`wlanapi.dll`）：`WlanEnumInterfaces` 枚举无线网卡，`WlanGetProfileList` 读取已保存配置，`WlanDisconnect` 断开校园网，`WlanConnect` 连接热点，并轮询不受位置限制的 `WlanQueryInterface(wlan_intf_opcode_interface_state)` 等待连接成功。
- 当前 SSID：读取系统事件日志 `Microsoft-Windows-WLAN-AutoConfig/Operational` 最新一条 8001（连接成功，含 SSID）或 8003（已断开）事件，避免调用受位置权限限制的 `wlan_intf_opcode_current_connection` 查询。
- 无线网卡：启动和保存时通过系统网络接口列表自动识别无线网卡（排除 Wi-Fi Direct 虚拟适配器），再映射到 WLAN API 的接口 GUID，无需手动填写接口名。
- 热点配置：连接前用 `WlanGetProfileList` 自动匹配已保存的配置文件（优先同名 SSID，其次旧配置名与 `SSID 2`），无需手动填写配置文件名称。
- 隐私与兼容性：不调用 `netsh`，不需要位置权限，也不依赖 netsh 的本地化文本输出。
- 外观：浅色 / 深色主题随系统切换（`App.axaml` 中的 `ThemeDictionaries`）。
- 界面日志最新在上，使用 `SelectableTextBlock` 显示，支持选择和复制。

## 已知限制

- 真实 Wi-Fi 操作仅支持 Windows 10/11 x64，使用系统 `wlanapi.dll` 与 WLAN-AutoConfig 事件日志。
- 当前 SSID 依赖 WLAN-AutoConfig/Operational 事件日志可读；日志被禁用或清空时可能显示“未连接”，但不影响连接/断开操作。
- 目标热点必须已经在 Windows 中保存过配置文件。
- 本程序不是 Windows 服务：托盘图标和弹窗必须运行在当前登录用户的桌面会话中。
