/**
  ******************************************************************************
  * @file    usb_cdc.h
  * @brief   USB CDC (OTG_FS 虚拟串口) 高层接口
  *
  *  PC 侧看到的是一个 COM 口, 波特率随便填 (USB CDC 不受波特率影响).
  ******************************************************************************
  */

#ifndef __AMBILIGHT_USB_CDC_H
#define __AMBILIGHT_USB_CDC_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include <stdint.h>

/* Exported functions --------------------------------------------------------*/

/**
  * @brief  初始化 USBD 栈并启动设备 (枚举由中断驱动)
  */
void usb_cdc_init(void);

/**
  * @brief  主循环里调用: 把待发数据分批塞给 USB
  */
void usb_cdc_task(void);

/**
  * @brief  读走收到的数据
  * @return 实际读到的字节数 (0 = 没数据)
  */
uint32_t usb_cdc_read(uint8_t *dst, uint32_t max);

/**
  * @brief  写数据 (进环形缓冲, 真正发送由 usb_cdc_task 完成)
  * @return 实际写入的字节数
  */
uint32_t usb_cdc_write(const uint8_t *src, uint32_t len);

/**
  * @brief  主机是否已经配置好 (可以发数据)
  */
uint8_t usb_cdc_connected(void);

/* 下面两个由 usbd_cdc_if.c 在中断里调用 ---------------------------------*/

void usb_cdc_on_rx(const uint8_t *data, uint32_t len);
void usb_cdc_on_tx_complete(void);

#ifdef __cplusplus
}
#endif

#endif /* __AMBILIGHT_USB_CDC_H */
