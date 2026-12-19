/**
  ******************************************************************************
  * @file    demo.c
  * @brief   彩虹渐变 + 流光演示动画
  *
  *  颜色: 色相沿灯带铺开, 每帧整体偏移, 看起来像彩虹在流动
  *  流光: 每路一颗高亮白点带着拖尾往前跑, 两路错开
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "demo.h"
#include "ws2812.h"
#include "stm32h7xx_hal.h"

/* Private variables ---------------------------------------------------------*/

static uint32_t s_last_frame;    /* 最后一次收到有效帧的时刻 */
static uint32_t s_last_render;   /* 最后一次渲染 demo 的时刻 */
static uint8_t  s_hue_phase;     /* 整体色相偏移 */
static uint16_t s_flow_pos;      /* 流光位置 */

/* Private functions ---------------------------------------------------------*/

/**
  * @brief  HSV -> RGB, h 为 0..255 的色相, s/v 为 0..255
  */
static void hsv2rgb(uint8_t h, uint8_t s, uint8_t v,
                    uint8_t *r, uint8_t *g, uint8_t *b)
{
  uint8_t region = (uint8_t)(h / 43u);            /* 0..5 */
  uint8_t rem    = (uint8_t)((h - (uint8_t)(region * 43u)) * 6u);  /* 0..255 */

  uint8_t p = (uint8_t)(((uint16_t)v * (255u - s)) / 255u);
  uint8_t q = (uint8_t)(((uint16_t)v * (255u - (((uint16_t)s * rem) / 255u))) / 255u);
  uint8_t t = (uint8_t)(((uint16_t)v * (255u - (((uint16_t)s * (255u - rem)) / 255u))) / 255u);

  switch (region)
  {
    case 0u:  *r = v; *g = t; *b = p; break;
    case 1u:  *r = q; *g = v; *b = p; break;
    case 2u:  *r = p; *g = v; *b = t; break;
    case 3u:  *r = p; *g = q; *b = v; break;
    case 4u:  *r = t; *g = p; *b = v; break;
    default:  *r = v; *g = p; *b = q; break;
  }
}

/**
  * @brief  往白色方向混 w/255
  */
static uint8_t mix_white(uint8_t c, uint8_t w)
{
  return (uint8_t)(c + (((uint16_t)(255u - c) * w) / 255u));
}

/**
  * @brief  渲染一帧演示
  */
static void render(void)
{
  /* 结构测试: CH_A 上沿 111(白)+左沿 77(黄); CH_B 右沿 77(蓝)+下沿 111(红) */
  for (uint8_t ch = 0; ch < WS2812_CHANNELS; ch++)
  {
    for (uint16_t i = 0; i < WS2812_LEDS_PER_CH; i++)
    {
      if (ch == WS2812_CH_A)
      {
        if (i < 111u)
        {
          ws2812_set_pixel(ch, i, 255u, 255u, 255u);   /* 上沿 111 白 */
        }
        else
        {
          ws2812_set_pixel(ch, i, 255u, 255u, 0u);     /* 左沿 77 黄 */
        }
      }
      else
      {
        if (i < 77u)
        {
          ws2812_set_pixel(ch, i, 0u, 0u, 255u);       /* 右沿 77 蓝 */
        }
        else
        {
          ws2812_set_pixel(ch, i, 255u, 0u, 0u);       /* 下沿 111 红 */
        }
      }
    }
  }
}

/**
  * @brief  初始化
  */
void demo_init(void)
{
  s_last_frame  = HAL_GetTick();
  s_last_render = 0u;
  s_hue_phase   = 0u;
  s_flow_pos    = 0u;
}

/**
  * @brief  收到有效帧: 重新计时
  */
void demo_note_frame(void)
{
  s_last_frame = HAL_GetTick();
}

/**
  * @brief  主循环调用
  */
void demo_tick(void)
{
  uint32_t now = HAL_GetTick();

  /* 有数据在跑, 不抢 */
  if ((now - s_last_frame) < DEMO_TIMEOUT_MS)
  {
    return;
  }

  /* 灯带还在发上一帧, 等下一轮 */
  if (ws2812_busy())
  {
    return;
  }

  /* 控制帧率 */
  if ((now - s_last_render) < DEMO_FRAME_MS)
  {
    return;
  }
  s_last_render = now;

  render();
  (void)ws2812_show();
}
