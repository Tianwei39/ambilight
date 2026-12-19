/**
  ******************************************************************************
  * @file    usbd_cdc_if.h
  * @brief   CDC 类接口 (USBD_CDC_ItfTypeDef) 声明
  ******************************************************************************
  */

#ifndef __USBD_CDC_IF_H
#define __USBD_CDC_IF_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include "usbd_cdc.h"

/* Exported variables --------------------------------------------------------*/

extern USBD_CDC_ItfTypeDef USBD_Interface_fops_FS;

#ifdef __cplusplus
}
#endif

#endif /* __USBD_CDC_IF_H */
