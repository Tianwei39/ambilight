/**
  ******************************************************************************
  * @file    ws2812.h
  * @brief   两路 WS2812 灯带驱动 (TIM2 两通道 PWM + DMA, 800kHz 位流)
  *
  *  灯带拓扑 (每路 176 颗, 从左上角出发):
  *    CH_A: 上方 113 + 右边 63        -> TIM2_CH1 = PA0 (AF1)
  *    CH_B: 左侧 63 + 下方 113        -> TIM2_CH2 = PA1 (AF1)
  *
  *  数据格式 (与 PC 端约定的 payload, 先 A 后 B, 每颗 RGB 三字节):
  *    frame[0 .. 527]    = CH_A 的 176 颗 * RGB
  *    frame[528 .. 1055] = CH_B 的 176 颗 * RGB
  *
  *  驱动原理:
  *    TIM2 时钟 240MHz (APB1 120MHz x2), PSC=0, ARR=300-1
  *    -> 计数频率 800kHz, 位周期 1.25us (WS2812B 标准时序)
  *    PWM mode 1: CNT < CCR 输出高
  *      '0' -> CCR = 96  -> 高 0.4us
  *      '1' -> CCR = 192 -> 高 0.8us
  *    每个更新事件触发一次 DMA: TIM2_UP -> CCR1 (CH_A), TIM5_UP -> CCR2 (CH_B),
  *    两路各自独立, 每帧 5.3ms + 280us 复位.
  ******************************************************************************
  */

#ifndef __WS2812_H
#define __WS2812_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include <stdint.h>
#include "stm32h7xx_hal.h"

/* Exported constants --------------------------------------------------------*/

#define WS2812_CHANNELS        2u
#define WS2812_LEDS_PER_CH     188u
#define WS2812_BYTES_PER_LED   3u    /* R, G, B */

/* 一帧的原始 RGB 数据: 2 * 176 * 3 = 1056 字节 */
#define WS2812_FRAME_BYTES     (WS2812_CHANNELS * WS2812_LEDS_PER_CH * WS2812_BYTES_PER_LED)

/* PWM 时序参数 (TIM2 时钟 240MHz) */
#define WS2812_PWM_ARR         299u    /* ARR = 300-1 -> 240MHz/300 = 800kHz, 1.25us/位 */
#define WS2812_CCR_ZERO        96u     /* '0' 高电平 96/240MHz  = 0.4us */
#define WS2812_CCR_ONE         192u    /* '1' 高电平 192/240MHz = 0.8us */
#define WS2812_RESET_US        280u    /* 帧末尾低电平复位 (WS2812B 要求 >= 50us, 取 280us) */

#define WS2812_BITS_PER_LED    24u
#define WS2812_BITS_PER_CH     (WS2812_LEDS_PER_CH * WS2812_BITS_PER_LED)   /* 4224 */

/* 每个通道的 uint16 位流长度: 4224 个数据位 + 2 个补零
 * 为什么补 2 个: CCR 有预装载, 第 m 个更新事件写入的位要到第 m+1 个周期才生效,
 * 所以数据位前有 1 个周期空档, 末尾必须再补 2 个周期, 才能保证最后一位完整
 * 移出之后才产生 DMA 传输完成 (TC) 中断. */
#define WS2812_PWM_TAIL        2u
#define WS2812_PWM_BUF_SIZE    (WS2812_BITS_PER_CH + WS2812_PWM_TAIL)       /* 4226 */

#define WS2812_CH_A            0u
#define WS2812_CH_B            1u

/* Exported functions --------------------------------------------------------*/

/**
  * @brief  初始化 (SPI 版): CH_A = SPI1(PB5 MOSI), CH_B = SPI3(PC12 MOSI)
  * @param  spi_a   CH_A 的 SPI (SPI1)
  * @param  dma_a   CH_A 的 TX DMA (DMA1 Stream2, SPI1_TX)
  * @param  spi_b   CH_B 的 SPI (SPI3)
  * @param  dma_b   CH_B 的 TX DMA (DMA1 Stream3, SPI3_TX)
  */
void ws2812_init(SPI_HandleTypeDef *spi_a, DMA_HandleTypeDef *dma_a,
                 SPI_HandleTypeDef *spi_b, DMA_HandleTypeDef *dma_b);

/**
  * @brief  拿到原始 RGB 帧缓冲 (1056 字节, A 段在前)
  *         协议解析器直接把 payload 写到这里
  */
uint8_t *ws2812_frame(void);

/**
  * @brief  整帧清黑
  */
void ws2812_clear(void);

/**
  * @brief  设置单颗灯颜色 (写的是原始 RGB 帧缓冲, 需要再调 ws2812_show 才生效)
  */
void ws2812_set_pixel(uint8_t ch, uint16_t idx, uint8_t r, uint8_t g, uint8_t b);

/**
  * @brief  把当前帧编码成 PWM 位流, 先装好两路 DMA, 再启动一次 TIM2
  *         两路从同一个更新事件开始, 天然同步
  * @return 0 = 已启动; -1 = 上一帧还没发完
  */
int ws2812_show(void);

/**
  * @brief  是否还在发送 / 复位等待中 (任一通道未完成即为忙)
  */
uint8_t ws2812_busy(void);

/**
  * @brief  取走 "整帧完成" 标志 (两路 DMA 完成 + 280us 低电平复位之后才置位)
  * @return 1 = 自上次调用以来有一帧完整发完
  */
uint8_t ws2812_take_frame_done(void);

/**
  * @brief  已经完整发出的帧数 (统计用)
  */
uint32_t ws2812_frames(void);

/* 统计接口 -----------------------------------------------------------------*/
void ws2812_dma_stats(uint32_t *tc, uint32_t *err);
uint8_t ws2812_state(void);
uint32_t ws2812_last_duration_us(void);
uint32_t ws2812_gap_max_ms(void);



#ifdef __cplusplus
}
#endif

#endif /* __WS2812_H */

