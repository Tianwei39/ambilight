# 电视氛围灯 PC 控制端（AmbilightControl）

用 C# / .NET 8 / WPF 从零实现的“电视氛围灯”上位机：抓取主显示器画面、系统声音或麦克风声音，实时映射到两路共 352 颗 RGB 灯珠，通过串口按 1061 字节协议帧以 60fps 下发给灯带控制器。

界面基于 **WPF-UI（lepo.co Fluent）**：深色 FluentWindow、左侧 NavigationView、蓝紫氛围主题色、卡片式页面、托盘常驻 + 原生 Win32 右键菜单。

---

## 功能

- **屏幕采样**：DXGI Desktop Duplication 抓主显示器，D3D11 着色器（8×8 盒式平均）降采样到 **160×90**，再按灯带布局对 352 颗灯珠逐段取平均色。
- **声音采样与频谱**：NAudio `WasapiLoopbackCapture` 抓系统回环，`WasapiCapture` 抓麦克风，也可两路混合；**FFT 点数 512/1024/2048**（Hann 窗、跳步为窗长一半，默认 2048），**频率范围 20–500 / 1000–20000 Hz 可调**，**频段数 16/32/64**，**对数/线性分布**与 **attack/release 平滑时间常数**；频段按 FFT bin 边界划分，每个频段至少覆盖 1 个 bin，低分辨率自动收紧并在 UI 提示。总电平（RMS，dBFS）+ 低频能量简易节拍检测。FFT bin 按设备实际采样率计算，单声道/立体声都先混成单声道。
- **音源与设备**：声音页可选“系统输出（回环）/ 麦克风 / 混合（回环 + 麦克风）”，回环设备与录音设备可分别选择并持久化；录音设备留空时优先匹配名称含 `EM-01` 的测量麦克风，找不到再退回系统默认录音设备。
- **前端软件延时**：用 `Stopwatch` 打点 T1 音频回调拿到数据 → T2 FFT 完成 → T3 帧交给串口，滚动统计均值/峰值；声音页有延时小面板，状态栏显示总软件延时均值。**不含串口传输、固件 5.6ms 与 LED 输出**。
- **三种模式**：屏幕模式 / 声音模式 / 混合模式（屏幕底色 × 声音增益，节拍可增亮）。
- **串口发帧**：`System.IO.Ports` 自动枚举 COM 口，按协议组帧，60fps 定时发送，统计发送帧率、帧数、错误数与累计流量。
- **无设备可用**：未连接串口时界面照常工作；可打开“无设备模拟发送”统计帧数，屏幕/声音预览与参数调节不受影响。
- **界面**：连接 / 屏幕 / 声音 / 设置四页；声音页顶部整行实时频谱（高 300）+ 下方 3 列（音频状态 / 音源 / 律动参数 + 延时），屏幕页主两栏 + 底部“捕获不可用时”说明；自绘 LED 预览控件与可变段数频谱控件（16/32/64 自适应）；底部实时状态栏。
- **托盘**：原生右键菜单（显示/隐藏主窗口、开始/停止发送、退出），双击托盘图标显示窗口，关闭按钮可最小化到托盘。
- **配置持久化**：`%APPDATA%\AmbilightControl\config.json`，修改自动保存，支持重新加载与恢复默认。
- **协议自检**：`--selftest` 校验 CRC-8/ATM 标准向量与帧结构；`--simtest` 以 60fps 模拟发送 120 帧；`--latencytest` 用合成音频跑前端流水线并统计 T1→T2 / T2→T3 / T1→T3。

---

## 环境与依赖

- Windows 10 / 11（x64），.NET 8 SDK（开发机为 8.0.428）
- 主要 NuGet 依赖：

| 包 | 版本 | 用途 |
|---|---|---|
| WPF-UI | 3.0.5 | Fluent 主题、FluentWindow、NavigationView、控件样式 |
| CommunityToolkit.Mvvm | 8.4.2 | `[ObservableProperty]` / `[RelayCommand]` |
| NAudio | 2.2.1 | WASAPI 回环 / 录音采集 |
| System.IO.Ports | 8.0.0 | 串口枚举与发送 |
| Vortice.Direct3D11 | 3.6.2 | D3D11 设备、纹理、着色器 |
| Vortice.DXGI | 3.6.2 | Desktop Duplication、显示输出枚举 |
| Vortice.D3DCompiler | 3.6.2 | 运行时编译 HLSL 降采样着色器 |

> 项目同时启用 `UseWPF` 与 `UseWindowsForms`（托盘 NotifyIcon 与原生菜单），因此关闭了隐式 using，统一在 `GlobalUsings.cs` 中导入，避免 `Application` / `Color` / `Brush` 等类型冲突。

---

## 构建与运行

```bat
cd C:\Users\Administrator\ambilight_pc
C:\Users\Administrator\dotnet\dotnet.exe build AmbilightControl.sln -c Release
```

构建产物：

```
AmbilightControl\bin\Release\net8.0-windows\AmbilightControl.exe
```

启动方式（任选其一）：

```bat
:: 方式一：run.cmd（已内置 DOTNET_ROOT 指向用户目录的 .NET）
C:\Users\Administrator\ambilight_pc\run.cmd

:: 方式二：用 dotnet 宿主直接启动 dll
C:\Users\Administrator\dotnet\dotnet.exe C:\Users\Administrator\ambilight_pc\AmbilightControl\bin\Release\net8.0-windows\AmbilightControl.dll

:: 方式三：直接双击 exe（若系统没有注册 .NET 安装位置，请先设置环境变量）
set DOTNET_ROOT=C:\Users\Administrator\dotnet
AmbilightControl.exe
```

> 本机的 .NET 8 安装在 `C:\Users\Administrator\dotnet`（用户目录、非系统级安装）。直接双击 exe 时 apphost 可能找不到运行时并卡在隐藏提示框，用 `run.cmd` 或设置 `DOTNET_ROOT` 即可。

### 自检命令（不初始化 WPF，无桌面会话也能跑）

```bat
AmbilightControl.exe --selftest
AmbilightControl.exe --simtest
AmbilightControl.exe --latencytest
```

结果写入：

- `%TEMP%\AmbilightControl-selftest.log`
- `%TEMP%\AmbilightControl-simtest.log`
- `%TEMP%\AmbilightControl-latencytest.log`

可在“连接”页点击 **运行协议自检** 直接查看同样的结果。

---

## 目录结构

```
AmbilightControl.sln
AmbilightControl/
├─ App.xaml / App.xaml.cs          # 主题、托盘、启动/退出流程
├─ Program.cs                      # 入口：--selftest/--simtest 或启动 WPF
├─ MainWindow.xaml(.cs)            # FluentWindow + NavigationView + 状态栏
├─ GlobalUsings.cs                 # 全局 using（规避 WPF/WinForms 冲突）
├─ Models/
│  ├─ AppConfig.cs                 # 配置模型（JSON 持久化）
│  ├─ AmbilightMode.cs             # 屏幕 / 声音 / 混合
│  ├─ LedLayout.cs                 # 352 颗灯珠布局常量
│  ├─ ColorFrame.cs                # 一帧两路 RGB 数据
│  ├─ AudioSpectrum.cs             # 可变段数频谱 + 电平 + 节拍 + T1/T2 时间戳
│  ├─ SpectrumScale.cs             # 频段分布：对数 / 线性
│  ├─ AudioSourceKind.cs           # 回环 / 麦克风 / 混合
│  └─ AudioDeviceOption.cs         # 音源设备下拉项
├─ Services/
│  ├─ FrameProtocol.cs             # 1061 字节协议帧与 CRC-8/ATM
│  ├─ SerialService.cs             # 串口枚举、打开/关闭、发送统计、模拟发送
│  ├─ ScreenCaptureService.cs      # DXGI Desktop Duplication + GPU 降采样
│  ├─ LedSampler.cs                # 160×90 → 176+176 平均色
│  ├─ AudioAnalysisService.cs      # WASAPI 回环/麦克风/混合采集 + 设备选择
│  ├─ AudioSpectrumAnalyzer.cs     # 可调 FFT + 可变段数频谱/映射/平滑（纯处理）
│  ├─ AudioSampleConverter.cs      # float/PCM 字节 → 单声道 float
│  ├─ AudioDeviceService.cs        # 播放/录音端点枚举
│  ├─ LatencyTracker.cs            # T1–T3 滚动均值/峰值统计
│  ├─ SpectrumText.cs              # 频谱参数说明/提示文案
│  ├─ SoundColorMapper.cs          # 频谱 → 两路灯带颜色
│  ├─ AmbilightEngine.cs           # 60fps 出帧、平滑、亮度/伽马、预览
│  ├─ ConfigService.cs             # config.json 读写（含损坏备份）
│  ├─ PageService.cs               # NavigationView 页面工厂
│  ├─ TrayIconService.cs           # 托盘图标 + 原生右键菜单
│  ├─ AppHost.cs                   # 服务容器与生命周期
│  └─ Fft.cs                       # radix-2 迭代 FFT
├─ ViewModels/                     # Main / Connection / Screen / Sound / Settings
├─ Views/                          # 四个页面 XAML
├─ Controls/
│  ├─ LedPreviewControl.cs         # 四边灯珠 + 采样带 + 缩略图预览
│  └─ SpectrumControl.cs           # 可变段数频谱条 + 频率轴 + 电平表 + 节拍指示
├─ Converters/                     # InverseBooleanConverter
├─ Tools/                          # ProtocolSelfTest / SimulationSelfTest / LatencySelfTest
└─ app.manifest                    # PerMonitorV2 DPI
```

---

## 使用说明

1. **连接**：选择 COM 口与波特率（默认 921600），点“连接”。未检测到串口时可打开“无设备模拟发送”调试界面；点“运行协议自检”可验证 CRC 与帧结构。
2. **屏幕**：查看桌面缩略图与四边灯珠实时预览；虚线高亮框为采样带。可调“采样带厚度”和“帧间平滑”。采集状态显示分辨率与采集帧率。
3. **声音**：顶部整行是实时频谱（可调段数/范围/分布，横轴标频率范围，左上角显示 FFT 点数与 bin 宽）；下方三列依次是“音频状态”“音源”“律动参数 + 前端软件延时”。频谱可调灵敏度、节拍阈值、是否节拍闪光。音源卡可选“系统输出（回环）/ 麦克风 / 混合（回环 + 麦克风）”，分别选择回环设备与录音设备，修改后立即重启采集并写入 `config.json`；录音设备选“自动选择（优先 EM-01）”时优先匹配名称含 EM-01 的测量麦克风，找不到再退回默认录音设备。FFT 点数、最低/最高频率、频段分布、频段数、attack/release 平滑在“设置 → 频谱”里调整，修改立即生效，并在下方显示当前有效频段/最低有效频点/频率分辨率提示。延时卡显示 T1→T2 FFT/处理、T2→T3 组帧/调度、T1→T3 总软件延时（最近 120 次的均值/峰值），可清零；状态栏也显示总软件延时均值。
4. **设置**：亮度、伽马、目标帧率（30/60/90/120）、工作模式、频谱（FFT 点数 512/1024/2048、频率范围、频段分布/数量、attack/release）、自动重连、关闭到托盘、启动最小化；可立即保存/重新加载/恢复默认/打开配置目录。
5. **托盘**：右键菜单“显示/隐藏主窗口”“开始/停止发送”“退出”；左键双击显示窗口。

> 修改亮度、伽马、模式、帧率后立即生效；滑块类参数延迟约 0.7s 合并写入磁盘。

---

## 声音采集与前端延时

### 音源与设备

| 音源 | 采集方式 | 说明 |
|---|---|---|
| 系统输出（回环） | `WasapiLoopbackCapture` | 抓系统正在播放的声音 |
| 麦克风 | `WasapiCapture` | 抓录音设备；设备留空时优先处于 Active 的名称含 `EM-01` 的录音设备，找不到再用系统默认录音设备 |
| 混合（回环 + 麦克风） | 两路同时采集 | 各自混成单声道、重采样到较高采样率后按时间对齐取平均；两路都到齐才进入 FFT |

- 回环设备（播放设备）与录音设备都可在声音页下拉选择，保存在 `config.json` 的 `AudioLoopbackDeviceId` / `AudioMicrophoneDeviceId`；修改后立即重启采集。
- FFT 分析采样率取设备真实格式（单路就是该设备采样率，混合取两路较高者），不写死 48 kHz；单声道/立体声/多声道都会先平均成单声道。
- 无设备、无权限或格式不支持时，`Status` 会带上原因，界面继续运行不崩溃。Windows 的“隐私 → 麦克风”权限会表现为麦克风启动失败。
- 自动选择录音设备时枚举全部状态（NAudio 2.2.1 的 `DeviceState.All` = Active/Disabled/NotPresent/Unplugged）：EM-01 处于 Active 直接使用；EM-01 存在但未启用/未插入时明确报出状态（例如 `找到 EM-01，但设备未启用/未插入（状态 麦克风 (EM-01): Disabled（已禁用））`）并列出全部录音端点；完全没有 EM-01 才回退默认录音设备，没有默认设备时给出 Windows 输入/隐私权限提示。
- WASAPI 回调块大小由设备决定，可能远大于 100 ms（本机 SMSL USB AUDIO 回环在 384 kHz 下 100 ms 就是 38,400 帧）。采集层按需扩容解码（Mono）、重采样（Resample）与混合（Pending）缓冲；单块超过 2,000,000 帧（约 41 秒 @ 48 kHz）或缓冲超过上限才作为异常写进 `Status`，不会因大块报“解码缓冲区不足”。

### 频谱参数

| 参数 | 默认 | 可选/范围 | 说明 |
|---|---|---|---|
| FFT 点数 | 2048 | 512 / 1024 / 2048 | 决定 bin 宽 = 采样率 / 点数、窗长与更新间隔 |
| 最低频率 | 40 Hz | 20–500 Hz | 低于当前 bin 宽/首个可用 bin 时，最低频段按至少 1 个 bin 合并 |
| 最高频率 | 16000 Hz | 1000–20000 Hz | 超过当前采样率上限时按 Nyquist 自动收紧 |
| 频段分布 | 对数 | 对数 / 线性 | 对数低频段窄、高频段宽；线性每段频率宽度相同 |
| 频段数 | 32 | 16 / 32 / 64 | 分辨率不足时实际段数自动减少并提示 |
| 上升平滑（attack） | 30 ms | 0–500 ms | 频段能量上升的时间常数；0 为不平滑 |
| 回落平滑（release） | 120 ms | 0–2000 ms | 频段能量回落的时间常数；0 为不平滑 |

- 频段按 FFT bin 边界划分：先按 bin 宽确定可用 bin 区间，再按对数/线性分位点换算为 bin 边界，并强制相邻边界至少相差 1 个 bin（每个频段至少覆盖 1 个 bin），段内取 bin 幅度平均。
- 最低有效频点是第一个可用 bin 的中心频率，最高有效频点是最后一个可用 bin 的中心频率；配置超出当前 FFT/采样率范围时会自动收紧。
- 设置页与声音页都会显示实际有效频段数、最低有效频点、最高有效频点与 bin 宽；出现自动收紧或段数减少时，会提示“提高 FFT 点数或降低采样率”。
- 旧版最低几段共用同一个 bin 导致低频读数一致的问题由“每段至少 1 个 bin”修复：48 kHz/2048 点下，60/100/200 Hz 正弦分别落第 1/2/7 段（读数 0.615/0.627/0.613）；1024 点下为第 0/1/3 段；512 点（bin 93.75 Hz）下 60/100 Hz 会同段，UI 会提示使用更高 FFT 点数。
- 平滑系数按跳步时间换算：`alpha = 1 - exp(-hopMs / timeConstantMs)`，其中 hopMs = 跳步样本数 / 采样率；上升和回落分别使用 attack/release。

### FFT 点数与延迟

| FFT 点数 | 频率分辨率（48 kHz） | 窗长（48 kHz） | 频谱更新间隔（跳步=窗长一半） | 1000 Hz 对应 bin（48 kHz） |
|---|---|---|---|---|
| 512 | 93.75 Hz | 10.7 ms | 5.3 ms | 11 |
| 1024 | 46.88 Hz | 21.3 ms | 10.7 ms | 21 |
| 2048（默认） | 23.44 Hz | 42.7 ms | 21.3 ms | 43 |

- `bin = 频率 × FFT点数 / 实际采样率`；修改点数立即生效（不必重启采集），窗长与更新间隔也随之改变。
- 窗长越长，频率分辨率越高，但声音到频谱的历史窗口更长、律动响应更慢；想要更跟手可用 1024/512。
- FFT 窗长本身不计入 T1→T3：T1 是回调拿到这批样本的时刻，窗内更早的样本已经在音频数据里。要算“声音真实到灯带”的端到端延时，还要再加采集设备缓冲、窗长的一部分、串口传输与固件。

### 前端软件延时口径

T1、T2、T3 均用 `Stopwatch.GetTimestamp()`（QPC）打点：

| 时间戳 | 位置 | 含义 |
|---|---|---|
| T1 | `AudioAnalysisService.OnDataAvailable` 开头 | 音频回调拿到数据（混合模式取两路数据都到齐、进入分析的时刻） |
| T2 | `AudioSpectrumAnalyzer.Push` 内最后一次 FFT 完成 | 对应频谱/电平/节拍可用 |
| T3 | `AmbilightEngine.RenderOnce` 调用 `SerialService.SendFrame` 之前 | 帧交给串口发送 |

- 面板显示 `T1→T2 FFT/处理`、`T2→T3 组帧/调度`、`T1→T3 总软件延时` 的滚动均值/峰值，窗口为最近 120 次；状态栏显示总软件延时均值；可在声音页清零。
- **只算到“帧交给串口”为止**，不含 `SendFrame` 内部的串口传输、固件整帧移位 5.28 ms + 280 µs 复位 ≈ 5.6 ms，以及 LED 输出；这些需要在真机上验证。
- T2→T3 包含等待下一次出帧时隙：60 fps 引擎平均约 8.3 ms；当引擎在不产生新 FFT 的出帧里复用上一份频谱时，T2→T3 会随频谱“年龄”增大（最多约一个 FFT 更新周期，2048 点/48 kHz 约 21 ms）。这属于真实软件流水线的一部分。
- 音频停止或频谱超过 500 ms 未更新时，引擎不再记录该帧的延时，避免把过期数据算成尖峰。
- 混合模式额外包含两路采集缓冲的错位等待。
- 面板只在“声音模式/混合模式”实际消费频谱时更新；“屏幕模式”下没有音频路径，显示 `—` 属正常。

### 合成数据与真实设备实测

`--latencytest` 不初始化 WPF，用 48 kHz / 2048 点 / 10 ms 音频块 / 60 fps 出帧跑约 3 秒合成流水线；若当前会话有音频端点，还会实际启动回环/麦克风采集约 1.2 秒做真实设备检查：

| 阶段 | 滚动均值 | 滚动峰值 | 样本 |
|---|---|---|---|
| T1→T2 FFT/处理 | 0.13 ms | 1.94 ms | 120 |
| T2→T3 组帧/调度 | 16.80 ms | 32.01 ms | 120 |
| T1→T3 总软件延时 | 16.93 ms | 32.08 ms | 120 |

- 频谱更新 139 帧、出帧/模拟发送 176 帧、错误 0。
- 以上为本次标准 Release 构建（频谱参数/布局改造后）上的单次运行；调度抖动会使数值变化。多次运行均值大致：FFT 0.13–0.37 ms、组帧 16.6–18.0 ms、总延时 16.7–18.3 ms，峰值随系统负载变化。
- 真实设备（本次）：回环「扬声器 (SMSL USB AUDIO)」384000 Hz / 2 ch；麦克风「麦克风 (EM-01)」48000 Hz / 2 ch；混合两路同时启动（分析采样率取较高者 384000 Hz），均无“解码缓冲区不足”或缓冲超限。
- 该数据只代表 PC 处理与调度耗时；真实 WASAPI 采集的设备缓冲、FFT 窗长、串口传输和固件 5.6 ms 不在其中。
- 同一份自检还验证了格式转换（float32 立体声、PCM16 单声道、PCM24/PCM32 立体声）、100,000 帧大块解码与 48,000 帧单块送入分析器、按实际采样率算 bin（44.1 kHz/2048 → bin 46）、FFT 点数即时切换，以及无端点/设备禁用时回环/麦克风/混合均安全降级。

---

## 协议与接线对照

### 串口参数

- 波特率默认 **921600**，8 数据位，无校验，1 停止位，无流控。
- 打开串口时 DTR/RTS 保持关闭，避免 ESP32 之类控制器被自动复位。
- 60fps 时数据率 ≈ 63.7 KB/s，占 921600 bps 带宽约 69%。

### 帧格式（每帧 1061 字节）

| 偏移 | 长度 | 内容 | 说明 |
|---|---|---|---|
| 0 | 1 | `0xA5` | 帧头 |
| 1 | 1 | `0x20` | 长度低字节 |
| 2 | 1 | `0x04` | 长度高字节（0x0420 = 1056） |
| 3 | 528 | CH_A payload | 176 颗 × (R,G,B) |
| 531 | 528 | CH_B payload | 176 颗 × (R,G,B) |
| 1059 | 1 | CRC8 | 覆盖 len_lo、len_hi、CH_A、CH_B |
| 1060 | 1 | `0x5A` | 帧尾 |

**CRC-8/ATM**：多项式 `0x07`，初值 `0x00`，输入不反射、输出不取反、异或值 `0x00`；标准校验向量 `"123456789"` → `0xF4`。

帧头样例（自检生成）：`A5 20 04 00 00 FF 01 02 FE ... EB 5A`。

### 灯珠顺序（CH_A / CH_B 与屏幕四边对照）

| 灯带位置 | 通道 | 通道内序号 | 对应屏幕边 | 方向 |
|---|---|---|---|---|
| 上边 113 颗 | CH_A | 0 – 112 | 顶部 | 左 → 右 |
| 右边 63 颗 | CH_A | 113 – 175 | 右侧 | 上 → 下 |
| 左边 63 颗 | CH_B | 0 – 62 | 左侧 | 上 → 下 |
| 下边 113 颗 | CH_B | 63 – 175 | 底部 | 左 → 右 |

合计 CH_A 176 颗、CH_B 176 颗，共 352 颗。

### “引脚”说明

本控制端只负责**串口协议与灯序**，不直接驱动 GPIO。控制器两路数据输出分别接两条灯带的信号输入端：

- 控制器 `CH_A` 数据输出 → 上边灯带首颗 → 沿右侧灯带末端（共 176 颗）
- 控制器 `CH_B` 数据输出 → 左边灯带首颗 → 沿下边灯带末端（共 176 颗）
- 两条灯带与控制器共地；长距离或 3.3V→5V 电平请按控制器手册加电平转换与限流电阻。
- 具体交给哪两个 GPIO、供电方案由**下位机固件/原理图**决定，不在本仓库范围内。若现场灯带起始端方向与上表相反，可调整固件中的灯序，或修改 `Services/LedSampler.cs` 里对应边的遍历方向。

---

## 配置说明

路径：`%APPDATA%\AmbilightControl\config.json`（JSON，枚举以字符串保存）。配置损坏时会重命名为 `config.json.bad` 并回退默认值。

| 字段 | 默认值 | 说明 |
|---|---|---|
| SerialPort | 空 | 上次使用的串口名 |
| BaudRate | 921600 | 串口波特率 |
| AutoReconnect | true | 自动重连（每 3 秒探测一次） |
| SimulateWhenDisconnected | true | 无设备时模拟发送并统计 |
| Brightness | 1.0 | 亮度倍率（0.2 – 2.0） |
| Gamma | 1.0 | 伽马（0.5 – 2.5） |
| TargetFps | 60 | 目标帧率（30/60/90/120） |
| Mode | Screen | Screen / Sound / Mixed |
| Smoothing | 0.35 | 帧间平滑系数（0 – 0.9） |
| EdgeBandRatio | 0.075 | 采样带厚度占屏幕比例 |
| SoundSensitivity | 1.0 | 声音模式灵敏度 |
| BeatThreshold | 1.35 | 节拍阈值倍数 |
| BeatFlash | true | 节拍增亮 |
| AudioSource | Loopback | 音源：Loopback / Microphone / Mix |
| AudioLoopbackDeviceId | 空 | 回环设备 Id，空=系统默认播放设备 |
| AudioMicrophoneDeviceId | 空 | 录音设备 Id，空=自动优先 EM-01，其次默认录音设备 |
| AudioFftSize | 2048 | FFT 点数：512 / 1024 / 2048，立即生效 |
| AudioMinFrequency | 40 | 频谱最低频率（20–500 Hz） |
| AudioMaxFrequency | 16000 | 频谱最高频率（1000–20000 Hz） |
| AudioSpectrumScale | Logarithmic | 频段分布：Logarithmic / Linear |
| AudioBandCount | 32 | 频段数：16 / 32 / 64 |
| AudioAttackMs | 30 | 频谱上升平滑时间常数（ms，0–500） |
| AudioReleaseMs | 120 | 频谱回落平滑时间常数（ms，0–2000） |
| MinimizeToTray | true | 关闭按钮最小化到托盘 |
| StartMinimized | false | 启动时直接驻留托盘 |

---

## 实现要点

- **屏幕采样**：D3D11 设备只建一次；每帧用全屏三角形 + 像素着色器对桌面纹理做 8×8 盒式平均写入 160×90 渲染目标，再拷贝到 staging 纹理回读 57.6KB，CPU 仅做 352 颗灯珠的区域平均。桌面无变化时 `AcquireNextFrame` 超时跳过，引擎沿用上一帧；会话切换/分辨率变化时自动重建桌面复制。
- **声音分析**：回环/麦克风/混合数据统一解码为单声道 float，写入 16K 环形缓冲；FFT 点数 512/1024/2048 可运行时切换（Hann 窗、跳步为窗长一半）；频段数 16/32/64、频率范围、对数/线性分布、attack/release 平滑均可运行时切换；频段边界按实际采样率与 FFT bin 划分并强制每段至少 1 个 bin，段内取平均，幅度按 dB 映射 0–1；总电平为 RMS dBFS；节拍用前 6 段低频能量与最近约 1 秒均值比较。
- **采集与设备**：`AudioAnalysisService` 按音源创建 1 或 2 个 `IWaveIn`；录音设备留空时枚举 `DeviceState.All` 端点找名称含 `EM-01` 的 Active 设备，找到但状态不对会报明状态并列出所有录音端点，找不到才用默认端点；混合模式两路分别重采样到较高采样率、按 480 样本块对齐取平均后送入分析器。每个音源的 Mono/Resample/Pending 缓冲按回调块大小动态扩容，超过 2,000,000 帧（或重采样 8,000,000 帧）才作为异常上报。
- **延时统计**：`AudioSpectrumAnalyzer` 在 FFT 完成时写 T2，`AmbilightEngine` 在交给串口前写 T3，T1 由采集回调开头传入；`LatencyTracker` 保留最近 120 个样本的均值/峰值。只统计前端，不含串口传输与固件。
- **出帧**：独立线程 + `timeBeginPeriod(1)`，按目标帧率定时合成、平滑、查 LUT 应用亮度/伽马，再调用串口发送；预览事件节流到约 30fps。
- **无设备降级**：屏幕无输出/音频无端点/串口未连接都只影响对应链路，界面、预览、参数和模拟发送继续可用；状态栏与页面显示原因。
- **托盘**：`System.Windows.Forms.NotifyIcon` + `ContextMenuStrip`，图标启动时用 GDI+ 现场绘制（四边渐变灯带），退出时销毁 HICON。

---

## 常见问题

1. **屏幕页显示“没有找到可用的显示输出”**  
   SSH / Session 0 / 无交互桌面会话下 DXGI 枚举不到显示输出；登录本机桌面后重启应用即可。远程桌面断开后也可能触发，重新连接或重启程序恢复。
2. **声音页显示“音频采集不可用：回环不可用：找不到元素”**  
   当前会话没有可用的音频端点（常见于 SSH / Session 0 / 无桌面会话）。在登录的桌面会话中运行，或在“设置”里改用屏幕模式。
3. **麦克风不可用/显示找不到元素**  
   先确认系统“隐私 → 麦克风”允许桌面应用访问，确认 USB 麦克风已插好并在“声音 → 输入”里是活动设备；然后在声音页把音源切到“麦克风”，录音设备选“自动选择（优先 EM-01）”或具体设备，点“重启音频采集”。SSH / Session 0 会话本身没有音频端点，也会报找不到元素。如果状态显示“找到 EM-01，但设备未启用/未插入（状态 …）”，请按提示在“声音 → 输入”里启用该设备并设为默认；其他端点显示 NotPresent 说明设备当前未接入。状态里会列出全部录音端点的名称与状态，便于定位。
4. **串口打开失败**  
   检查 COM 口号、是否被其它程序占用、USB 转串口驱动是否正常；错误信息会显示在连接页的 InfoBar 中。
5. **双击 exe 没反应**  
   本机 .NET 在用户目录，请用 `run.cmd`，或先 `set DOTNET_ROOT=C:\Users\Administrator\dotnet`。
6. **托盘图标不显示**  
   确认任务栏通知区域未隐藏该图标；程序启动后托盘图标立即可见。
7. **构建出现 WFAC010 警告**  
   项目在 `app.manifest` 中保留 PerMonitorV2 DPI 声明并对该警告做了 `NoWarn`（WinForms 的 DPI 建议与 WPF 清单冲突），不影响构建结果。

---

## 已知限制

- 仅在 Windows 上构建与运行；需要 D3D11 与 WASAPI。
- HDR / 10bit 桌面下颜色按 D3D 纹理原始值读取，未做 HDR 色调映射。
- 屏幕捕获只回读 160×90 GPU 缩略图，不保存原始截图；采样带只覆盖屏幕四边，中心区域不参与取色。
- 声音节拍检测是基于低频能量的简易算法，不是音乐节拍跟踪器。
- 真实麦克风/回环的设备缓冲与声学链条未在 Session 0 实测；需要登录桌面会话后看声音页和延时面板。
- 固件整帧移位 5.28 ms + 280 µs 复位 ≈ 5.6 ms 不在 PC 控制端测量范围内，需上机验证；串口传输时间同样未计入前端延时。
- 混合模式为线性重采样/平均，不同采样率的两路存在插值误差；T1 取两路都到齐时刻，因此混合本身有额外等待。
- 延时面板统计含 60 fps 出帧调度与频谱复用等待，不是纯 DSP 计算时间。
- 原生右键菜单由 WinForms 提供（Win32 菜单），外观遵循系统主题。

---

## 自检记录（本机实测）

- CRC-8/ATM 标准向量 `123456789` = `0xF4` ✔
- 帧长 1061、长度字段 0x0420、A/B 顺序、CRC 位置、帧尾、逐字段破坏可检出 ✔
- 模拟发送 120 帧 ≈ 59.7fps、0 错误 ✔
- HLSL 顶点/像素着色器编译通过（VS 736B / PS 7552B）✔
- 采样器纯色/左右方向映射 ✔
- FFT 1000Hz 单音峰值落在 bin 43（理论 42.7），单次 2048 点 FFT 约 1ms ✔
- 频谱→灯带颜色映射（双路镜像）✔
- 无显示输出 / 无音频端点时错误路径正常降级，不崩溃 ✔
- `--latencytest` 合成流水线（48 kHz / 2048 点 / 60 fps，约 3 秒，本次标准 Release 构建）：T1→T2 均值 0.13 ms / 峰值 1.94 ms，T2→T3 均值 16.80 ms / 峰值 32.01 ms，T1→T3 总软件延时均值 16.93 ms / 峰值 32.08 ms；频谱更新 139 帧、出帧 176 帧、错误 0 ✔（多次运行均值范围：FFT 0.13–0.37 ms、组帧 16.6–18.0 ms、总延时 16.7–18.3 ms）
- 采样率相关 bin（44.1 kHz/2048 → bin 46）、1 kHz 主频段、FFT 点数即时切换 512→1024→2048→1024、格式转换（float32/PCM16/PCM24/PCM32，单声道/立体声）、100,000 帧大块解码 / 48,000 帧单块送入分析器通过 ✔
- 低频映射（48 kHz，默认 32 段对数）：2048 点下 60/100/200 Hz → 第 1/2/7 段（读数 0.615/0.627/0.613）；1024 点下 → 第 0/1/3 段；512 点（bin 93.75 Hz）下 60/100 Hz 同段，UI 提示提高 FFT 点数 ✔
- 自适应降段提示（384 kHz / 512 点 / 配置 64 段）：实际 21 段、bin 750 Hz，提示包含“提高 FFT 点数或降低频段数” ✔
- 桌面会话真实设备检查（`--latencytest` 内连续采集 1.2 秒，修复后标准 Release 构建）：回环「扬声器 (SMSL USB AUDIO)」384000 Hz / 2 ch、麦克风「麦克风 (EM-01)」48000 Hz / 2 ch、混合两路同时启动（384000 Hz 分析）均正常，无“解码缓冲区不足”或缓冲超限 ✔
- EM-01 未启用时，自动选麦会明确报 `找到 EM-01，但设备未启用/未插入（状态 麦克风 (EM-01): Disabled（已禁用））` 并列出全部录音端点；启用后回退逻辑不再触发 ✔
- 无音频端点时回环/麦克风/混合均返回明确原因并安全降级 ✔
