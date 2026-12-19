/**
  ******************************************************************************
  * @file    usb_cdc.c
  * @brief   USB CDC 实现: USBD 初始化 + 收发环形缓冲 + printf 重定向
  *
  *  设计:
  *    * RX: USB 中断里往 s_rx_ring 里塞, 主循环 usb_cdc_read() 取
  *    * TX: 主循环 usb_cdc_write() 进 s_tx_ring, usb_cdc_task() 一次搬
  *          最多 512 字节到 s_tx_pkt 再交给 USBD_CDC_TransmitPacket(),
  *          完成后由 CDC_TransmitCplt_FS 清忙标志
  *    * 未枚举时 TX 直接丢弃, 避免上位机接上时收到一堆旧数据
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "usb_cdc.h"
#include "usbd_core.h"
#include "usbd_cdc.h"
#include "usbd_conf.h"
#include "usbd_desc.h"
#include "usbd_cdc_if.h"

#include <string.h>

/* Private define ------------------------------------------------------------*/

#define USB_CDC_RX_RING_SIZE    4096U
#define USB_CDC_TX_RING_SIZE    2048U
#define USB_CDC_TX_PKT_SIZE     512U

/* Exported variables --------------------------------------------------------*/

USBD_HandleTypeDef hUsbDeviceFS;

/* Private variables ---------------------------------------------------------*/

static uint8_t           s_rx_ring[USB_CDC_RX_RING_SIZE];
static volatile uint32_t s_rx_head;
static volatile uint32_t s_rx_tail;

static uint8_t           s_tx_ring[USB_CDC_TX_RING_SIZE];
static volatile uint32_t s_tx_head;
static volatile uint32_t s_tx_tail;

static uint8_t           s_tx_pkt[USB_CDC_TX_PKT_SIZE] __attribute__((aligned(4)));
static volatile uint8_t  s_tx_busy;

static volatile uint32_t s_dropped;

/* Private functions ---------------------------------------------------------*/

/**
  * @brief  环形缓冲可用字节数
  */
static uint32_t ring_count(uint32_t head, uint32_t tail, uint32_t size)
{
  return (head + size - tail) % size;
}

/* Exported functions --------------------------------------------------------*/

/**
  * @brief  初始化并启动 USB 设备
  */
void usb_cdc_init(void)
{
  s_rx_head = 0U;
  s_rx_tail = 0U;
  s_tx_head = 0U;
  s_tx_tail = 0U;
  s_tx_busy = 0U;
  s_dropped = 0U;

  /* id = 0: 全速设备 (老版本库里的 DEVICE_FS) */
  (void)USBD_Init(&hUsbDeviceFS, &FS_Desc, 0U);
  (void)USBD_RegisterClass(&hUsbDeviceFS, &USBD_CDC);
  (void)USBD_CDC_RegisterInterface(&hUsbDeviceFS, &USBD_Interface_fops_FS);
  (void)USBD_Start(&hUsbDeviceFS);
}

/**
  * @brief  主机是否已配置 (枚举完成)
  */
uint8_t usb_cdc_connected(void)
{
  return (uint8_t)(hUsbDeviceFS.dev_state == USBD_STATE_CONFIGURED);
}

/**
  * @brief  USB 收到数据 (中断上下文调用)
  */
void usb_cdc_on_rx(const uint8_t *data, uint32_t len)
{
  for (uint32_t i = 0; i < len; i++)
  {
    uint32_t next = (s_rx_head + 1U) % USB_CDC_RX_RING_SIZE;

    if (next == s_rx_tail)
    {
      s_dropped++;                       /* RX 满, 丢 */
      break;
    }

    s_rx_ring[s_rx_head] = data[i];
    s_rx_head            = next;
  }
}

/**
  * @brief  读取收到的数据
  */
uint32_t usb_cdc_read(uint8_t *dst, uint32_t max)
{
  uint32_t n = 0U;

  if ((dst == NULL) || (max == 0U))
  {
    return 0U;
  }

  while ((n < max) && (s_rx_tail != s_rx_head))
  {
    dst[n++] = s_rx_ring[s_rx_tail];
    s_rx_tail = (s_rx_tail + 1U) % USB_CDC_RX_RING_SIZE;
  }

  return n;
}

/**
  * @brief  写数据到发送环形缓冲
  */
uint32_t usb_cdc_write(const uint8_t *src, uint32_t len)
{
  uint32_t written = 0U;

  if ((src == NULL) || (len == 0U))
  {
    return 0U;
  }

  while (written < len)
  {
    uint32_t next = (s_tx_head + 1U) % USB_CDC_TX_RING_SIZE;

    if (next == s_tx_tail)
    {
      s_dropped++;                       /* TX 满, 丢 */
      break;
    }

    s_tx_ring[s_tx_head] = src[written];
    s_tx_head            = next;
    written++;
  }

  return written;
}

/**
  * @brief  发送完成回调 (中断上下文调用)
  */
void usb_cdc_on_tx_complete(void)
{
  s_tx_busy = 0U;
}

/**
  * @brief  把环形缓冲里的数据搬给 USB
  */
void usb_cdc_task(void)
{
  uint32_t avail;
  uint32_t n;

  if (usb_cdc_connected() == 0U)
  {
    /* 没枚举完成: 丢掉积压, 免得上电日志回头一股脑发出来 */
    s_tx_tail = s_tx_head;
    s_tx_busy = 0U;
    return;
  }

  if (s_tx_busy != 0U)
  {
    return;
  }

  avail = ring_count(s_tx_head, s_tx_tail, USB_CDC_TX_RING_SIZE);
  if (avail == 0U)
  {
    return;
  }

  n = (avail > USB_CDC_TX_PKT_SIZE) ? USB_CDC_TX_PKT_SIZE : avail;

  for (uint32_t i = 0; i < n; i++)
  {
    s_tx_pkt[i] = s_tx_ring[s_tx_tail];
    s_tx_tail   = (s_tx_tail + 1U) % USB_CDC_TX_RING_SIZE;
  }

  s_tx_busy = 1U;
  (void)USBD_CDC_SetTxBuffer(&hUsbDeviceFS, s_tx_pkt, n);

  if (USBD_CDC_TransmitPacket(&hUsbDeviceFS) != USBD_OK)
  {
    s_tx_busy = 0U;
  }
}

/* -------------------------------------------------------------------------- */
/* printf 重定向: 把 stdout 指到 USB CDC                                       */
/*                                                                             */
/* 注意: printf 是同步调用, 只是把数据丢进 2KB 环形缓冲, 不阻塞主循环.         */
/*       未枚举完成时数据会被 usb_cdc_task() 丢掉.                             */
/* -------------------------------------------------------------------------- */

int _write(int file, char *ptr, int len)
{
  (void)file;

  if ((ptr == NULL) || (len <= 0))
  {
    return 0;
  }

  return (int)usb_cdc_write((const uint8_t *)ptr, (uint32_t)len);
}
