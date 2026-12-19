/**
  ******************************************************************************
  * @file    usbd_conf.h
  * @brief   USB Device 库配置 (STM32_USB_Device_Library 用)
  *
  *  只跑 CDC (虚拟串口), 单接口单配置, 全速, 总线供电.
  ******************************************************************************
  */

#ifndef __USBD_CONF_H
#define __USBD_CONF_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "stm32h7xx_hal.h"

/* Exported constants --------------------------------------------------------*/

#define USBD_MAX_NUM_INTERFACES        1U
#define USBD_MAX_NUM_CONFIGURATION     1U
#define USBD_MAX_SUPPORTED_CLASS       1U
#define USBD_MAX_STR_DESC_SIZ          0x200U
#define USBD_DEBUG_LEVEL               0U
#define USBD_SELF_POWERED              0U

/* 不用 LPM / BOS / 自定义字符串 */
#define USBD_LPM_ENABLED               0
#define USBD_CLASS_BOS_ENABLED         0
#define USBD_CLASS_USER_STRING_DESC    0

/* 内存管理: 静态分配, 避免在中断里 malloc */
#define USBD_malloc                    (void *)USBD_static_malloc
#define USBD_free                      USBD_static_free
#define USBD_memset                    memset
#define USBD_memcpy                    memcpy
#define USBD_Delay                     HAL_Delay

/* 日志 (骨架里全关) */
#define USBD_UsrLog(...)               do {} while (0)
#define USBD_ErrLog(...)               do {} while (0)
#define USBD_DbgLog(...)               do {} while (0)

/* Exported functions --------------------------------------------------------*/

void *USBD_static_malloc(uint32_t size);
void  USBD_static_free(void *p);

#ifdef __cplusplus
}
#endif

#endif /* __USBD_CONF_H */
