/**
  ******************************************************************************
  * @file    main.h
  * @brief   板级定义: 引脚、外设句柄、公共声明
  *          TV 氛围灯控制器 / STM32H743VIT6
  ******************************************************************************
  *
  * 引脚分配 (暂定, 按实际接线在 main.c 的 MX_GPIO_Init / MX_TIM2_Init 里改):
  *
  *   WS2812 CH_A  (176 颗: 上方 113 + 右边 63, 从左上角出发)
  *       TIM2_CH1 = PA0  (AF1)   -> 数据
  *       5V / GND 按灯带功率另接
  *
  *   WS2812 CH_B  (176 颗: 左侧 63 + 下方 113, 从左上角出发)
  *       TIM5_CH2 = PA1  (AF2)   -> 数据
  *       (不能和 CH_A 共用 TIM2_UP 的 DMA 请求: 一个 DMAMUX 请求只能给一个通道)
  *
  *   USB CDC (OTG_FS, 全速 12Mbps, 与 PC 通信)
  *       PA11 = USB_DM (AF10)
  *       PA12 = USB_DP (AF10)
  *
  ******************************************************************************
  */

#ifndef __MAIN_H
#define __MAIN_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include "stm32h7xx_hal.h"

/* Exported constants --------------------------------------------------------*/

/* 灯带 PWM 输出 ------------------------------------------------------------*/
#define WS2812_CH_A_PORT        GPIOA
#define WS2812_CH_A_PIN         GPIO_PIN_0
#define WS2812_CH_A_AF          GPIO_AF1_TIM2

#define WS2812_CH_B_PORT        GPIOA
#define WS2812_CH_B_PIN         GPIO_PIN_1
#define WS2812_CH_B_AF          GPIO_AF2_TIM5

/* USB OTG_FS ---------------------------------------------------------------*/
#define USB_OTG_PORT            GPIOA
#define USB_DM_PIN              GPIO_PIN_11
#define USB_DP_PIN              GPIO_PIN_12
#define USB_OTG_AF              GPIO_AF10_OTG2_FS

/* Exported variables --------------------------------------------------------*/

extern TIM_HandleTypeDef htim2;
extern TIM_HandleTypeDef htim5;

extern DMA_HandleTypeDef hdma_tim2_ch1;   /* TIM2_UP -> TIM2->CCR1 (CH_A) */
extern DMA_HandleTypeDef hdma_tim5;       /* TIM5_UP -> TIM5->CCR2 (CH_B) */
extern SPI_HandleTypeDef hspi1;           /* CH_A: SPI1 MOSI PB5 */
extern SPI_HandleTypeDef hspi3;           /* CH_B: SPI3 MOSI PC12 */
extern DMA_HandleTypeDef hdma_spi1_tx;    /* SPI1_TX */
extern DMA_HandleTypeDef hdma_spi3_tx;    /* SPI3_TX */

/* Exported functions --------------------------------------------------------*/

void Error_Handler(void);

#ifdef __cplusplus
}
#endif

#endif /* __MAIN_H */
