# 电视氛围灯 · Ambilight Control

STM32H743 + WS2812B 双通道电视氛围灯：PC 端（C# / WPF）抓取屏幕画面或音频，按 60 fps 经 USB CDC 下发颜色帧；
下位机（STM32H743）用 SPI + DMA 驱动两路 WS2812B，共 376 颗（每路 188 颗）。

完整说明书：网页版 [`docs/index.html`](docs/index.html)、Markdown 版 [`docs/说明书.md`](docs/说明书.md)、单文件版 `docs/说明书-单文件.html`（图片内嵌，离线可看）

## 目录

| 路径 | 内容 |
|---|---|
| `pc/` | 上位机（.NET 8 · WPF · WPF-UI · NAudio · Vortice DXGI/D3D11） |
| `pc/AmbilightControl/` | 上位机源码（Models / Services / ViewModels / Views / Controls） |
| `pc/_tests/` | 协议与模拟自检控制台 |
| `pc/_probe/` | 屏幕/音频采集探针 |
| `pc/README.md` | 上位机详细说明（可能比当前版本旧，以代码为准） |
| `firmware/` | 下位机（PlatformIO，STM32H743VIT6，HSE 25 MHz / 480 MHz / VOS0） |
| `tools/` | Windows 端构建、烧写、截图脚本 |

## 灯带布局

每路 188 颗，两路共 376 颗（MCU 装在电视右上角）：

- **CH_A**：上沿 111 颗（右→左）+ 左沿 77 颗（上→下）
- **CH_B**：右沿 77 颗（上→下）+ 下沿 111 颗（右→左）

## 串口协议

帧格式：`0xA5 | len_lo len_hi(LE) | payload | crc8 | 0x5A`

- `payload` = 188 × 2 × 3 = 1128 字节（CH_A 188 颗 + CH_B 188 颗，每颗 RGB 3 字节；固件编码时转成 WS2812 需要的 GRB）
- 整帧 1133 字节
- `crc8`：CRC-8/ATM（poly 0x07，init 0），覆盖 len + payload
- 命令：`0x01` UPDATE（下发帧）、`0x02` INFO（读版本信息）、`0x03` OUTPUT（`[0x03, on]`：1 = 恢复输出，0 = 关灯静默——固件清空灯带并忽略数据帧）
- 串口：115200 8N1，USB CDC

## 固件要点

- 两路 SPI + DMA：CH_A = SPI1 MOSI PB5（AF5），CH_B = SPI3 MOSI PC12（AF6）
- SPI 时钟 2.4 MHz，3 位编码（`0`=100、`1`=110）；帧头先塞 3 个 0 SPI 位，
  吸收 H7 SPI 使能后第一位被拉长的现象（否则第 1 颗灯永远读成 1 → 常绿）
- 每帧每路 `188*24*3 + 3` 个 SPI 位（1693 字节），`HAL_SPI_Transmit_DMA` 发送，两路完成后 280 µs 复位
- 双 bank 在线升级（`update.c`，写另一块 Flash，CRC32 校验后切 bank 重启）
- 开机 2 秒内无有效帧会先跑结构化 demo

## 上位机要点

- 模式：屏幕 / 声音（频谱、电平两种显示）/ 混合 / 自动 / 呼吸灯，每个模式一个页面 + 页面参数预设（每页 5 个）
- 屏幕取色：DXGI Desktop Duplication，上下/左右采样带厚度与黑边内收可调
- 音频：WASAPI 回环 / 麦克风 / 混合；FFT 512/1024/2048、频段 16/32/64、对数/线性、attack/release 可调
- 自动模式：系统媒体会话（GSMTC）判断视频/音乐，取不到时回退到画面变化与回环电平阈值
- 电平显示：最近 N 秒平均电平当参考点（可调时长与参考点），上/下沿从中间向两边扩散 + 左右竖条
- 呼吸灯：低亮度段逐帧变化、高亮度段放慢，误差扩散抖动，周期/峰值可调
- 配置保存到 `%APPDATA%\AmbilightControl\config.json`

## 构建

**上位机**（Windows，.NET 8 SDK）：

```powershell
cd pc\AmbilightControl
dotnet build -c Release
# 输出：bin\Release\net8.0-windows10.0.19041.0\AmbilightControl.exe（需要 Windows 10 1809+ / Windows SDK 投影）
```

**固件**（PlatformIO）：

```powershell
cd firmware
pio run
# 产物：.pio\build\devebox_h743vitx\firmware.bin
```

**烧写**：通过上位机「设置 → 固件升级」经 USB CDC 在线写入（`tools/run_upd_quiet.ps1` 是同一流程的命令行封装），
或 ST-Link / DFU 直接烧。

## 说明

- `pc/README.md` 里有些早期数字（如 352 颗 / 1061 字节）已过时，当前以代码与根 README 为准。
- 上位机目标框架是 `net8.0-windows10.0.19041.0`（用了 Windows 媒体会话 GSMTC），旧版 `net8.0-windows` 已废弃。
