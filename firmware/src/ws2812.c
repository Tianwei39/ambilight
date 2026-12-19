/**
  ******************************************************************************
  * @file    ws2812.c
  * @brief   两路 WS2812 驱动 — SPI + DMA 版 (每路一个 SPI, 只用 MOSI 出位流)
  *
  *   CH_A: SPI1 MOSI = PB5  (AF5)   DMA1 Stream2, DMA_REQUEST_SPI1_TX
  *   CH_B: SPI3 MOSI = PC12 (AF6)   DMA1 Stream3, DMA_REQUEST_SPI3_TX
  *
  *   SPI 时钟: PLL1Q = 120MHz, 32 分频 -> 3.75MHz (一个 SPI 位 0.2667us)
  *   WS2812 位用 5 个 SPI 位拼:
  *        '0' -> 11000   (高 2 位 = 0.533us)
  *        '1' -> 11100   (高 3 位 = 0.800us)
  *    位周期 = 5 / 3.75MHz = 1.333us
  *    一帧 = 148 * 24 * 5 = 17760 位 = 2220 字节, 约 4.74ms
  *
  *   更新: SPI 时钟改为 2.4MHz (PLL1Q 9.6MHz /4), 3 位编码:
  *        '0' -> 100 (高 0.4us)
  *        '1' -> 110 (高 0.8us)
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "ws2812.h"
#include "main.h"

#include <string.h>

/* Private define ------------------------------------------------------------*/

#define WS2812_SPI_BITS_PER_BIT   3u
#define WS2812_SPI_BYTES_PER_CH   ((WS2812_BITS_PER_CH * WS2812_SPI_BITS_PER_BIT + 3u + 7u) / 8u)  /* +3: 帧头 3 个 0 位 */

#define WS2812_SPI_PAT_ZERO       0x4u    /* 100 -> 高 0.4us */
#define WS2812_SPI_PAT_ONE        0x6u    /* 110 -> 高 0.8us */

#define WS2812_ST_IDLE     0u
#define WS2812_ST_TX       1u
#define WS2812_ST_HOLD     2u

#define WS2812_CH_MASK_ALL ((uint8_t)((1u << WS2812_CH_A) | (1u << WS2812_CH_B)))

/* Private variables ---------------------------------------------------------*/

static uint8_t s_rgb[WS2812_FRAME_BYTES] __attribute__((aligned(32)));
static uint8_t s_spibuf[WS2812_CHANNELS][WS2812_SPI_BYTES_PER_CH] __attribute__((aligned(32)));

static SPI_HandleTypeDef *s_spi[WS2812_CHANNELS];
static DMA_HandleTypeDef *s_dma[WS2812_CHANNELS];

static volatile uint8_t  s_state;
static volatile uint8_t  s_dma_mask;
static volatile uint8_t  s_frame_done;
static volatile uint32_t s_frames;
static volatile uint32_t s_dma_tc;
static volatile uint32_t s_dma_err;
static volatile uint32_t s_t_start;
static volatile uint32_t s_last_dur_us;
static volatile uint32_t s_last_show_tick;
static volatile uint32_t s_gap_max_ms;

static uint8_t           s_dwt_ok;
static volatile uint32_t s_hold_deadline;
static volatile uint32_t s_hold_tick;

/* 诊断: TIM3_CH1(PA6) 输入捕获 (线接 OUT_A) */

/* Private functions ---------------------------------------------------------*/

/**
  * @brief  打开 DWT 周期计数器
  */
static void dwt_init(void)
{
  volatile uint32_t i;

  CoreDebug->DEMCR |= CoreDebug_DEMCR_TRCENA_Msk;
  DWT->CYCCNT = 0u;
  DWT->CTRL |= DWT_CTRL_CYCCNTENA_Msk;

  for (i = 0u; i < 64u; i++)
  {
  }

  s_dwt_ok = (DWT->CYCCNT != 0u) ? 1u : 0u;
}

/**
  * @brief  当前 DWT 周期数
  */
static uint32_t dwt_now(void)
{
  return DWT->CYCCNT;
}

/**
  * @brief  把一个通道的 RGB 数据编码成 SPI 位流 (GRB 顺序, 每位 -> 5 个 SPI 位)
  */
static void encode_channel(uint8_t ch)
{
  const uint8_t *src = &s_rgb[ch * WS2812_LEDS_PER_CH * WS2812_BYTES_PER_LED];
  uint8_t *dst = s_spibuf[ch];
  uint32_t acc = 0u;
  uint32_t nb  = 3u;   /* 帧头先塞 3 个 0 位: 吸收 H7 SPI 使能后第一位被拉长 */
  uint32_t o   = 0u;

  for (uint16_t i = 0u; i < WS2812_LEDS_PER_CH; i++)
  {
    uint8_t r = src[0];
    uint8_t g = src[1];
    uint8_t b = src[2];
    uint8_t seq[3];
    src += WS2812_BYTES_PER_LED;

    seq[0] = g;
    seq[1] = r;
    seq[2] = b;

    for (uint32_t s = 0u; s < 3u; s++)
    {
      for (int bit = 7; bit >= 0; bit--)
      {
        uint32_t pat = (((seq[s] >> bit) & 1u) != 0u) ? WS2812_SPI_PAT_ONE : WS2812_SPI_PAT_ZERO;

        acc = (acc << 3) | pat;
        nb += 3u;

        while (nb >= 8u)
        {
          nb -= 8u;
          dst[o++] = (uint8_t)((acc >> nb) & 0xFFu);
        }

        acc &= ((1u << nb) - 1u);
      }
    }
  }

  if (nb != 0u)
  {
    dst[o++] = (uint8_t)(acc << (8u - nb));
  }
}

/**
  * @brief  推进状态机: 280us 复位结束后置 "帧完成"
  */
static void ws2812_poll(void)
{
  if (s_state != WS2812_ST_HOLD)
  {
    return;
  }

  if (s_dwt_ok != 0u)
  {
    if ((int32_t)(dwt_now() - s_hold_deadline) < 0)
    {
      return;
    }
  }
  else
  {
    if ((HAL_GetTick() - s_hold_tick) < 1u)
    {
      return;
    }
  }

  s_state      = WS2812_ST_IDLE;
  s_frames++;
  s_frame_done = 1u;
}

/**
  * @brief  初始化
  */
void ws2812_init(SPI_HandleTypeDef *spi_a, DMA_HandleTypeDef *dma_a,
                 SPI_HandleTypeDef *spi_b, DMA_HandleTypeDef *dma_b)
{
  s_spi[WS2812_CH_A] = spi_a;
  s_spi[WS2812_CH_B] = spi_b;
  s_dma[WS2812_CH_A] = dma_a;
  s_dma[WS2812_CH_B] = dma_b;

  s_state         = WS2812_ST_IDLE;
  s_dma_mask      = 0u;
  s_frame_done    = 0u;
  s_frames        = 0u;
  s_dma_tc        = 0u;
  s_dma_err       = 0u;
  s_hold_tick     = 0u;
  s_last_show_tick = 0u;
  s_gap_max_ms    = 0u;

  memset(s_rgb, 0, sizeof(s_rgb));
  memset(s_spibuf, 0, sizeof(s_spibuf));

  dwt_init();
}


uint8_t *ws2812_frame(void)
{
  return s_rgb;
}

void ws2812_clear(void)
{
  memset(s_rgb, 0, sizeof(s_rgb));
}

void ws2812_set_pixel(uint8_t ch, uint16_t idx, uint8_t r, uint8_t g, uint8_t b)
{
  uint32_t off;

  if ((ch >= WS2812_CHANNELS) || (idx >= WS2812_LEDS_PER_CH))
  {
    return;
  }

  off = ((uint32_t)ch * WS2812_LEDS_PER_CH + idx) * WS2812_BYTES_PER_LED;
  s_rgb[off + 0u] = r;
  s_rgb[off + 1u] = g;
  s_rgb[off + 2u] = b;
}

/**
  * @brief  发一帧: 编码两路 -> 两个 SPI 各自 DMA 发出
  */
int ws2812_show(void)
{
  ws2812_poll();

  if (s_state != WS2812_ST_IDLE)
  {
    return -1;
  }

  if ((s_spi[WS2812_CH_A] == NULL) || (s_spi[WS2812_CH_B] == NULL) ||
      (s_dma[WS2812_CH_A] == NULL) || (s_dma[WS2812_CH_B] == NULL))
  {
    return -1;
  }

  {
    uint32_t now = HAL_GetTick();
    uint32_t d = now - s_last_show_tick;

    if ((d < 1000u) && (d > s_gap_max_ms)) { s_gap_max_ms = d; }
    s_last_show_tick = now;
  }

  encode_channel(WS2812_CH_A);
  encode_channel(WS2812_CH_B);

  __DSB();

  s_frame_done = 0u;
  s_dma_mask   = WS2812_CH_MASK_ALL;
  s_t_start    = DWT->CYCCNT;
  s_state      = WS2812_ST_TX;

  if (HAL_SPI_Transmit_DMA(s_spi[WS2812_CH_A], s_spibuf[WS2812_CH_A],
                           (uint16_t)WS2812_SPI_BYTES_PER_CH) != HAL_OK)
  {
    s_dma_mask = 0u;
    s_state    = WS2812_ST_IDLE;
    s_dma_err++;
    return -1;
  }

  if (HAL_SPI_Transmit_DMA(s_spi[WS2812_CH_B], s_spibuf[WS2812_CH_B],
                           (uint16_t)WS2812_SPI_BYTES_PER_CH) != HAL_OK)
  {
    s_dma_mask = 0u;
    s_state    = WS2812_ST_IDLE;
    s_dma_err++;
    return -1;
  }

  return 0;
}

/**
  * @brief  SPI 发送完成回调 (HAL 的弱函数, 这里覆盖)
  */
void HAL_SPI_TxCpltCallback(SPI_HandleTypeDef *hspi)
{
  uint8_t ch;

  if (hspi == s_spi[WS2812_CH_A])
  {
    ch = WS2812_CH_A;
  }
  else if (hspi == s_spi[WS2812_CH_B])
  {
    ch = WS2812_CH_B;
  }
  else
  {
    return;
  }

  s_dma_tc++;
  s_dma_mask &= (uint8_t)~(1u << ch);

  if (s_dma_mask == 0u)
  {
    s_last_dur_us   = (DWT->CYCCNT - s_t_start) / (SystemCoreClock / 1000000u);
    s_hold_tick     = HAL_GetTick();
    s_hold_deadline = dwt_now() + (WS2812_RESET_US * (SystemCoreClock / 1000000u));
    s_state         = WS2812_ST_HOLD;
  }
}

/**
  * @brief  SPI 出错回调
  */
void HAL_SPI_ErrorCallback(SPI_HandleTypeDef *hspi)
{
  if ((hspi != s_spi[WS2812_CH_A]) && (hspi != s_spi[WS2812_CH_B]))
  {
    return;
  }

  s_dma_err++;
  s_dma_mask = 0u;
  s_state    = WS2812_ST_IDLE;
}

/**
  * @brief  是否忙
  */
uint8_t ws2812_busy(void)
{
  ws2812_poll();
  return (uint8_t)(s_state != WS2812_ST_IDLE);
}

/**
  * @brief  取走 "整帧完成" 标志
  */
uint8_t ws2812_take_frame_done(void)
{
  uint32_t primask = __get_PRIMASK();
  uint8_t  done;

  ws2812_poll();

  __disable_irq();
  done         = s_frame_done;
  s_frame_done = 0u;
  if (primask == 0u)
  {
    __enable_irq();
  }

  return done;
}

void ws2812_dma_stats(uint32_t *tc, uint32_t *err)
{
  if (tc != NULL) { *tc = s_dma_tc; }
  if (err != NULL) { *err = s_dma_err; }
}

uint32_t ws2812_gap_max_ms(void)
{
  return s_gap_max_ms;
}

uint32_t ws2812_last_duration_us(void)
{
  return s_last_dur_us;
}

uint8_t ws2812_state(void)
{
  return s_state;
}

uint32_t ws2812_frames(void)
{
  return s_frames;
}

