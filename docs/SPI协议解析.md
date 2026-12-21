# SPI 驱动 WS2812 协议解析

对应固件：`firmware/src/ws2812.c` / `main.c`（SPI1→PB5 驱动 CH_A、SPI3→PC12 驱动 CH_B）

![SPI/WS2812 时序图](images/spi-timing.png)

*▲ 时序图：0 码 = SPI 位 `100`、1 码 = SPI 位 `110`，各位 0.4167 µs，一位 WS2812 = 3 个 SPI 位；帧头 3 个 0 位；每颗 24 位（G→R→B）*

## 1. WS2812 的时序要求

| 项 | 值 |
|---|---|
| 位速率 | 800 kHz（一位 1.25 µs） |
| 0 码 | 高 0.4 µs + 低 0.85 µs |
| 1 码 | 高 0.8 µs + 低 0.45 µs |
| 数据顺序 | 每颗 24 bit，**GRB**，每字节高位先出 |
| 复位 | 低电平 > 50 µs（本工程取 280 µs） |

## 2. SPI 怎么模拟

WS2812 靠**高电平持续时间**区分 0/1，SPI 不能直接发这种波形，但可以让**一个 WS2812 位由几个固定的 SPI 位拼出来**：

SPI 时钟 **2.4 MHz** → 1 个 SPI 位 = 1 / 2.4 MHz ≈ **0.4167 µs**，用 3 个 SPI 位拼一个 WS2812 位：

| WS2812 位 | SPI 位 | 高电平时间 | 总时长 |
|---|---|---|---|
| `0` | `100` | 0.417 µs | 1.25 µs |
| `1` | `110` | 0.833 µs | 1.25 µs |

代码里就是两个常量：

```c
#define WS2812_SPI_PAT_ZERO  0x4u   /* 100 -> 高 0.4us */
#define WS2812_SPI_PAT_ONE   0x6u   /* 110 -> 高 0.8us */
```

SPI 配置（`MX_SPI1_Init` / `MX_SPI3_Init`）：

- Master，2LINES TXONLY，8 位数据，**MSB first**
- CPOL = Low、CPHA = 1Edge（空闲低，第一位上升沿采样）
- NSS 软件，BaudRatePrescaler = /4（PLL1Q 9.6 MHz → 2.4 MHz）

## 3. 数据顺序与字节拼装

- 上位机发来的 payload 是 **RGB**，每颗 3 字节；
- 编码时重排成 WS2812 要的 **GRB**：

```c
seq[0] = g;
seq[1] = r;
seq[2] = b;
```

- 每个 bit 取 3 个 SPI 位（`100`/`110`），用 `acc` 累加器拼成 8 位字节输出；最后不足 8 位的部分左移补齐。

## 4. 帧头 3 个 0 位（关键坑）

STM32H7 的 SPI 在 **SPE 使能后、第一个 SCK 之前**会把 MOSI 拉出约 5 个 SCK 周期的高电平
（Zephyr issue #124204 说的就是这事）。

后果：第一个 WS2812 位被读成 1。而每颗灯珠的第一个字节是 **G**，所以**第一颗灯珠永远偏绿/常绿**，怎么改颜色都不对。

解决：`encode_channel()` 里 `nb` 初值给 3：

```c
uint32_t nb = 3u;   /* 帧头先塞 3 个 0 SPI 位 */
```

也就是先在帧头发 3 个 0 位（全低 1.25 µs）当垫片，把这截被拉长的电平吃掉。
灯带以第一个上升沿同步，帧整体后移 1.25 µs，不受影响。

## 5. 一帧多长、多久

每路 188 颗：

| 项 | 计算 | 结果 |
|---|---|---|
| WS2812 位 | 188 × 24 | 4512 位 |
| SPI 位 | 4512 × 3 | 13536 位 |
| + 帧头 | + 3 | 13539 位 |
| SPI 字节 | 13539 / 8 向上取整 | **1693 字节** |
| 发完时间 | 13544 / 2.4 MHz | **≈ 5.64 ms**（实测 `dur≈5653 µs`） |

两路并行 DMA（SPI1 + SPI3 同时发），整帧 ≈ 5.65 ms + 280 µs 复位 ≈ **5.9 ms**，60 fps（16.7 ms/帧）绰绰有余。

## 6. 发送流程（状态机）

```
ws2812_show()
  ├─ encode_channel(CH_A) / encode_channel(CH_B)   // RGB -> GRB -> SPI 位流
  ├─ s_dma_mask = 两路都置位
  ├─ HAL_SPI_Transmit_DMA(SPI1, s_spibuf[A], 1693)
  └─ HAL_SPI_Transmit_DMA(SPI3, s_spibuf[B], 1693)

HAL_SPI_TxCpltCallback(某一路)
  └─ 清掉该路 mask；两路都完成 -> 记录 dur，进 HOLD，DWT 计时 280 µs

ws2812_poll()
  └─ HOLD 到点 -> 回 IDLE，s_frames++
```

`ws2812_busy()` 在发送/HOLD 期间返回 1，主循环等空闲才发下一帧，不会覆盖正在发的缓冲。

## 7. 硬件/内存

| 通道 | SPI | 引脚 | DMA |
|---|---|---|---|
| CH_A | SPI1 | MOSI PB5（AF5；SCK PB3 / MISO PB4 也要配 AF） | DMA1 Stream2（DMAMUX：SPI1_TX） |
| CH_B | SPI3 | MOSI PC12（AF6；SCK PC10 / MISO PC11） | DMA1 Stream3（DMAMUX：SPI3_TX） |

- `s_rgb`（RGB 缓冲，2×188×3 = 1128 字节）和 `s_spibuf`（SPI 位流，2×1693 字节）放在 AXI SRAM（DMA1 可达），**D-Cache 未开**
- `MasterKeepIOState = ENABLE`，避免 SPI 控制期间引脚被改回普通 IO

## 8. 用逻辑分析仪怎么"解析"这段 SPI

抓 MOSI：

1. 找 SPI 时钟：**2.4 MHz**，每 8 个时钟是一个字节（MSB first）
2. 每 **3 个 SPI 位**是一组：`100` = WS2812 的 `0`，`110` = WS2812 的 `1`
3. 每 **24 组** = 1 颗灯珠 = 72 个 SPI 位 = 9 个 SPI 字节，字节序 **G、R、B**
4. 帧头最前面有 **3 个 0 SPI 位**（低 1.25 µs）——这是垫片，不是数据
5. 一帧 1693 字节 ≈ 5.64 ms，之后是 280 µs 的低电平复位

例：第一颗设成红色 R=255, G=0, B=0 → 实际发出去的是：
- G = 0x00 → 8 组 `100`
- R = 0xFF → 8 组 `110`
- B = 0x00 → 8 组 `100`

> 早先版本是 3.75 MHz、5 位编码（`0`=11000、`1`=11100，位周期 1.33 µs），为了更贴 WS2812 的 0.4/0.8 µs 和高亮时间余量，改成了现在 2.4 MHz 3 位编码（`0`=100、`1`=110）。
