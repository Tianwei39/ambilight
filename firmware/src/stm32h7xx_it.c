/**
  ******************************************************************************
  * @file    stm32h7xx_it.c
  * @brief   中断服务函数: SysTick / DMA1 Stream2-3 (TIM2_UP) / USB OTG_FS
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "main.h"
#include "ws2812.h"
#include "stm32h7xx_it.h"

/* Exported variables --------------------------------------------------------*/

extern PCD_HandleTypeDef  hpcd_USB_OTG_FS;
extern DMA_HandleTypeDef  hdma_tim2_ch1;   /* TIM2_UP -> CCR1 (CH_A) */
extern DMA_HandleTypeDef  hdma_tim5;       /* TIM5_UP -> CCR2 (CH_B) */
extern DMA_HandleTypeDef  hdma_spi1_tx;    /* SPI1_TX -> DMA1 Stream2 */
extern DMA_HandleTypeDef  hdma_spi3_tx;    /* SPI3_TX -> DMA1 Stream3 */

/* Cortex-M7 内核异常 --------------------------------------------------------*/

void NMI_Handler(void)
{
  for (;;)
  {
  }
}

void HardFault_Handler(void)
{
  /* 出错就停住, 等调试器; 可以用 J-Link 看 PC/LR 定位 */
  for (;;)
  {
  }
}

void MemManage_Handler(void)
{
  for (;;)
  {
  }
}

void BusFault_Handler(void)
{
  for (;;)
  {
  }
}

void UsageFault_Handler(void)
{
  for (;;)
  {
  }
}

void SVC_Handler(void)
{
}

void DebugMon_Handler(void)
{
}

void PendSV_Handler(void)
{
}

/**
  * @brief  SysTick: HAL 的 1ms 时基
  */
void SysTick_Handler(void)
{
  HAL_IncTick();
}

/* 外设中断 ----------------------------------------------------------------*/

/**
  * @brief  TIM2_UP -> CCR1 DMA (CH_A)
  */
void DMA1_Stream2_IRQHandler(void)
{
  HAL_DMA_IRQHandler(&hdma_spi1_tx);
}

/**
  * @brief  TIM5_UP -> CCR2 DMA (CH_B)
  */
void DMA1_Stream3_IRQHandler(void)
{
  HAL_DMA_IRQHandler(&hdma_spi3_tx);
}

/**
  * @brief  USB OTG_FS (虚拟串口)
  */
void SPI1_IRQHandler(void)
{
  HAL_SPI_IRQHandler(&hspi1);
}

void SPI3_IRQHandler(void)
{
  HAL_SPI_IRQHandler(&hspi3);
}

void OTG_FS_IRQHandler(void)
{
  HAL_PCD_IRQHandler(&hpcd_USB_OTG_FS);
}
