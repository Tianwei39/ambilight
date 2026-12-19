/**
  ******************************************************************************
  * @file    usbd_cdc_if.c
  * @brief   CDC 类回调: 把 USB 收发接到 usb_cdc.c 的环形缓冲
  *
  *  USB 收到的数据 -> usb_cdc_on_rx() -> 主循环里的帧解析
  *  主循环要发的数据 -> usb_cdc_task() -> USBD_CDC_TransmitPacket()
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "usbd_cdc_if.h"
#include "usb_cdc.h"
#include "usbd_conf.h"

#include <stdint.h>

/* Private define ------------------------------------------------------------*/

#define APP_RX_DATA_SIZE   128U   /* CDC OUT 单包最大 64B, 留一倍余量 */
#define APP_TX_DATA_SIZE   512U

/* Exported variables --------------------------------------------------------*/

extern USBD_HandleTypeDef hUsbDeviceFS;

/* Private variables ---------------------------------------------------------*/

static uint8_t UserRxBufferFS[APP_RX_DATA_SIZE];
static uint8_t UserTxBufferFS[APP_TX_DATA_SIZE];

/* Private function prototypes -----------------------------------------------*/

static int8_t CDC_Init_FS(void);
static int8_t CDC_DeInit_FS(void);
static int8_t CDC_Control_FS(uint8_t cmd, uint8_t *pbuf, uint16_t length);
static int8_t CDC_Receive_FS(uint8_t *pbuf, uint32_t *len);
static int8_t CDC_TransmitCplt_FS(uint8_t *pbuf, uint32_t *len, uint8_t epnum);

/* Exported variables --------------------------------------------------------*/

USBD_CDC_ItfTypeDef USBD_Interface_fops_FS =
{
  CDC_Init_FS,
  CDC_DeInit_FS,
  CDC_Control_FS,
  CDC_Receive_FS,
  CDC_TransmitCplt_FS
};

/* Private functions ---------------------------------------------------------*/

/**
  * @brief  配置后初始化: 挂上收发缓冲
  */
static int8_t CDC_Init_FS(void)
{
  (void)USBD_CDC_SetTxBuffer(&hUsbDeviceFS, UserTxBufferFS, 0U);
  (void)USBD_CDC_SetRxBuffer(&hUsbDeviceFS, UserRxBufferFS);
  return (int8_t)USBD_OK;
}

/**
  * @brief  去配置
  */
static int8_t CDC_DeInit_FS(void)
{
  return (int8_t)USBD_OK;
}

/* 虚拟串口的线路编码: 主机查询时给出 115200-8-N-1, 设置时存下来 */
static uint8_t s_line_coding[7] = { 0x00U, 0xC2U, 0x01U, 0x00U, 0x00U, 0x00U, 0x08U };

/**
  * @brief  类请求: 行控制 (GET/SET_LINE_CODING)
  */
static int8_t CDC_Control_FS(uint8_t cmd, uint8_t *pbuf, uint16_t length)
{
  switch (cmd)
  {
    case CDC_SET_LINE_CODING:
      if ((pbuf != NULL) && (length >= 7U))
      {
        for (uint32_t i = 0U; i < 7U; i++)
        {
          s_line_coding[i] = pbuf[i];
        }
      }
      break;

    case CDC_GET_LINE_CODING:
      if ((pbuf != NULL) && (length >= 7U))
      {
        for (uint32_t i = 0U; i < 7U; i++)
        {
          pbuf[i] = s_line_coding[i];
        }
      }
      break;

    default:
      break;
  }

  return (int8_t)USBD_OK;
}

/**
  * @brief  收到一包数据 (中断上下文)
  */
static int8_t CDC_Receive_FS(uint8_t *pbuf, uint32_t *len)
{
  usb_cdc_on_rx(pbuf, *len);

  /* 重新挂接收 */
  (void)USBD_CDC_SetRxBuffer(&hUsbDeviceFS, UserRxBufferFS);
  (void)USBD_CDC_ReceivePacket(&hUsbDeviceFS);

  return (int8_t)USBD_OK;
}

/**
  * @brief  发送完成 (中断上下文), 通知上层可以发下一包
  */
static int8_t CDC_TransmitCplt_FS(uint8_t *pbuf, uint32_t *len, uint8_t epnum)
{
  (void)pbuf;
  (void)len;
  (void)epnum;

  usb_cdc_on_tx_complete();
  return (int8_t)USBD_OK;
}
