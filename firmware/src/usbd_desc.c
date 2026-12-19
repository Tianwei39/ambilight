/**
  ******************************************************************************
  * @file    usbd_desc.c
  * @brief   USB 描述符: 设备描述符 + 字符串描述符 (全速 CDC 虚拟串口)
  *
  *  VID/PID = 0x0483 / 0x5740 (ST 虚拟串口), Windows 10/11 会自动装 usbser.sys.
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "usbd_core.h"
#include "usbd_ctlreq.h"
#include "usbd_desc.h"
#include "usbd_conf.h"

/* USBD_GetString 在库里没有导出原型 */
extern void USBD_GetString(uint8_t *desc, uint8_t *unicode, uint16_t *len);

/* Private define ------------------------------------------------------------*/

#define USBD_VID                      0x0483U
#define USBD_PID                      0x5740U

#define USBD_LANGID_STRING            0x0409U   /* en-US */

#define USBD_MANUFACTURER_STRING      "Ambilight"
#define USBD_PRODUCT_FS_STRING        "TV Ambilight (STM32H743)"
#define USBD_CONFIGURATION_FS_STRING  "CDC Config"
#define USBD_INTERFACE_FS_STRING      "CDC Interface"

/* 序列号 = 96 位 UID 的 24 个十六进制字符 */
#define USBD_SERIAL_HEX_CHARS         24U

/* Private variables ---------------------------------------------------------*/

/* 字符串描述符临时缓冲 (一次只返回一个) */
static uint8_t USBD_StrDesc[USBD_MAX_STR_DESC_SIZ];

/* 设备描述符 */
static uint8_t USBD_DeviceDesc[USB_LEN_DEV_DESC] =
{
  0x12,                       /* bLength */
  USB_DESC_TYPE_DEVICE,       /* bDescriptorType */
  0x00, 0x02,                 /* bcdUSB 2.00 */
  0x02,                       /* bDeviceClass: CDC */
  0x00,                       /* bDeviceSubClass */
  0x00,                       /* bDeviceProtocol */
  USB_MAX_EP0_SIZE,           /* bMaxPacketSize0 = 64 */
  LOBYTE(USBD_VID), HIBYTE(USBD_VID),
  LOBYTE(USBD_PID), HIBYTE(USBD_PID),
  0x00, 0x02,                 /* bcdDevice 2.00 */
  USBD_IDX_MFC_STR,           /* iManufacturer */
  USBD_IDX_PRODUCT_STR,       /* iProduct */
  USBD_IDX_SERIAL_STR,        /* iSerialNumber */
  USBD_MAX_NUM_CONFIGURATION  /* bNumConfigurations */
};

/* 语言 ID */
static uint8_t USBD_LangIDDesc[USB_LEN_LANGID_STR_DESC] =
{
  USB_LEN_LANGID_STR_DESC,
  USB_DESC_TYPE_STRING,
  LOBYTE(USBD_LANGID_STRING),
  HIBYTE(USBD_LANGID_STRING)
};

/* Private function prototypes -----------------------------------------------*/

static uint8_t *USBD_DeviceDescriptor(USBD_SpeedTypeDef speed, uint16_t *length);
static uint8_t *USBD_LangIDStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length);
static uint8_t *USBD_ManufacturerStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length);
static uint8_t *USBD_ProductStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length);
static uint8_t *USBD_SerialStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length);
static uint8_t *USBD_ConfigStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length);
static uint8_t *USBD_InterfaceStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length);

/* Exported variables --------------------------------------------------------*/

USBD_DescriptorsTypeDef FS_Desc =
{
  USBD_DeviceDescriptor,
  USBD_LangIDStrDescriptor,
  USBD_ManufacturerStrDescriptor,
  USBD_ProductStrDescriptor,
  USBD_SerialStrDescriptor,
  USBD_ConfigStrDescriptor,
  USBD_InterfaceStrDescriptor,
};

/* Private functions ---------------------------------------------------------*/

/**
  * @brief  设备描述符
  */
static uint8_t *USBD_DeviceDescriptor(USBD_SpeedTypeDef speed, uint16_t *length)
{
  (void)speed;
  *length = (uint16_t)sizeof(USBD_DeviceDesc);
  return USBD_DeviceDesc;
}

/**
  * @brief  语言 ID
  */
static uint8_t *USBD_LangIDStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length)
{
  (void)speed;
  *length = (uint16_t)sizeof(USBD_LangIDDesc);
  return USBD_LangIDDesc;
}

/**
  * @brief  厂商字符串
  */
static uint8_t *USBD_ManufacturerStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length)
{
  (void)speed;
  USBD_GetString((uint8_t *)USBD_MANUFACTURER_STRING, USBD_StrDesc, length);
  return USBD_StrDesc;
}

/**
  * @brief  产品字符串
  */
static uint8_t *USBD_ProductStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length)
{
  (void)speed;
  USBD_GetString((uint8_t *)USBD_PRODUCT_FS_STRING, USBD_StrDesc, length);
  return USBD_StrDesc;
}

/**
  * @brief  序列号: 用芯片 96 位 UID 拼 24 个十六进制字符
  */
static uint8_t *USBD_SerialStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length)
{
  uint32_t uid[3];
  uint16_t idx = 2u;

  (void)speed;

  uid[0] = HAL_GetUIDw0();
  uid[1] = HAL_GetUIDw1();
  uid[2] = HAL_GetUIDw2();

  USBD_StrDesc[0] = (uint8_t)(2u + USBD_SERIAL_HEX_CHARS * 2u);   /* bLength = 2 + 24*2 = 50 */
  USBD_StrDesc[1] = USB_DESC_TYPE_STRING;

  for (uint32_t i = 0; i < 3u; i++)
  {
    for (int32_t sh = 28; sh >= 0; sh -= 4)
    {
      uint8_t nib = (uint8_t)((uid[i] >> (uint32_t)sh) & 0x0Fu);
      USBD_StrDesc[idx++] = (nib < 10u) ? (uint8_t)('0' + nib) : (uint8_t)('A' + nib - 10u);
      USBD_StrDesc[idx++] = 0u;
    }
  }

  *length = idx;
  return USBD_StrDesc;
}

/**
  * @brief  配置字符串
  */
static uint8_t *USBD_ConfigStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length)
{
  (void)speed;
  USBD_GetString((uint8_t *)USBD_CONFIGURATION_FS_STRING, USBD_StrDesc, length);
  return USBD_StrDesc;
}

/**
  * @brief  接口字符串
  */
static uint8_t *USBD_InterfaceStrDescriptor(USBD_SpeedTypeDef speed, uint16_t *length)
{
  (void)speed;
  USBD_GetString((uint8_t *)USBD_INTERFACE_FS_STRING, USBD_StrDesc, length);
  return USBD_StrDesc;
}
