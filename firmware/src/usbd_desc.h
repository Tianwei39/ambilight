/**
  ******************************************************************************
  * @file    usbd_desc.h
  * @brief   USB 描述符 (全速 CDC 虚拟串口)
  ******************************************************************************
  */

#ifndef __USBD_DESC_H
#define __USBD_DESC_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include "usbd_def.h"

/* Exported constants --------------------------------------------------------*/

#define USB_SIZ_STRING_SERIAL   0x1A   /* 12 字节 UID -> 24 个 ASCII 字符 */

/* Exported variables --------------------------------------------------------*/

extern USBD_DescriptorsTypeDef FS_Desc;

#ifdef __cplusplus
}
#endif

#endif /* __USBD_DESC_H */
