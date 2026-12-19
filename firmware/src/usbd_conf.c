/**
  ******************************************************************************
  * @file    usbd_conf.c
  * @brief   USB Device 库底层移植: HAL PCD <-> USBD_LL
  *
  *  外设: USB2 OTG_FS (PA11/PA12), 全速 12Mbps
  *  时钟: PLL3Q = 480MHz VCO / 10 = 48MHz
  *         (HSE 25MHz /5 = 5MHz, x96 = 480MHz)
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "usbd_core.h"
#include "usbd_cdc.h"
#include "usbd_desc.h"
#include "usbd_conf.h"
#include "main.h"

/* Private variables ---------------------------------------------------------*/

/* 句柄实体在 usb_cdc.c 里定义 */
extern USBD_HandleTypeDef hUsbDeviceFS;

PCD_HandleTypeDef  hpcd_USB_OTG_FS;

/* Private functions ---------------------------------------------------------*/

/**
  * @brief  HAL 状态 -> USBD 状态
  */
static USBD_StatusTypeDef USBD_Get_USBD_Status(HAL_StatusTypeDef status)
{
  return (status == HAL_OK) ? USBD_OK : USBD_FAIL;
}

/* Exported functions --------------------------------------------------------*/

/**
  * @brief  USB 外设时钟 + 引脚 + 中断 (HAL_PCD_Init 里回调)
  */
void HAL_PCD_MspInit(PCD_HandleTypeDef *pcdHandle)
{
  if (pcdHandle->Instance == USB_OTG_FS)
  {
    GPIO_InitTypeDef         gpio = {0};
    RCC_PeriphCLKInitTypeDef PeriphClkInit = {0};

    /* --- USB 48MHz 时钟: PLL3Q = 960/2=VCO 480MHz ... /10 = 48MHz --- */
    PeriphClkInit.PeriphClockSelection = RCC_PERIPHCLK_USB;

    PeriphClkInit.PLL3.PLL3M      = 5;                     /* 25MHz / 5 = 5MHz */
    PeriphClkInit.PLL3.PLL3N      = 96;                    /* VCO = 480MHz */
    PeriphClkInit.PLL3.PLL3P      = 2;                     /* 240MHz (未用) */
    PeriphClkInit.PLL3.PLL3Q      = 10;                    /* 48MHz -> USB */
    PeriphClkInit.PLL3.PLL3R      = 4;                     /* 120MHz (未用) */
    PeriphClkInit.PLL3.PLL3RGE    = RCC_PLL3VCIRANGE_2;    /* 参考 4~8MHz */
    PeriphClkInit.PLL3.PLL3VCOSEL = RCC_PLL3VCOWIDE;
    PeriphClkInit.PLL3.PLL3FRACN  = 0;

    PeriphClkInit.UsbClockSelection = RCC_USBCLKSOURCE_PLL3;
    if (HAL_RCCEx_PeriphCLKConfig(&PeriphClkInit) != HAL_OK)
    {
      Error_Handler();
    }

    /* --- PA11 = DM, PA12 = DP --- */
    __HAL_RCC_GPIOA_CLK_ENABLE();

    gpio.Pin       = USB_DM_PIN | USB_DP_PIN;
    gpio.Mode      = GPIO_MODE_AF_PP;
    gpio.Pull      = GPIO_NOPULL;
    gpio.Speed     = GPIO_SPEED_FREQ_VERY_HIGH;
    gpio.Alternate = USB_OTG_AF;
    HAL_GPIO_Init(USB_OTG_PORT, &gpio);

    /* --- 外设时钟 + VBUS 检测 --- */
    __HAL_RCC_USB2_OTG_FS_CLK_ENABLE();
    HAL_PWREx_EnableUSBVoltageDetector();

    /* --- 中断 --- */
    HAL_NVIC_SetPriority(OTG_FS_IRQn, 5, 0);
    HAL_NVIC_EnableIRQ(OTG_FS_IRQn);
  }
}

/**
  * @brief  USB 反初始化
  */
void HAL_PCD_MspDeInit(PCD_HandleTypeDef *pcdHandle)
{
  if (pcdHandle->Instance == USB_OTG_FS)
  {
    __HAL_RCC_USB2_OTG_FS_CLK_DISABLE();
    HAL_GPIO_DeInit(USB_OTG_PORT, USB_DM_PIN | USB_DP_PIN);
    HAL_NVIC_DisableIRQ(OTG_FS_IRQn);
  }
}

/* -------------------------------------------------------------------------- */
/* USBD_LL_* : USBD 库要求实现的底层接口                                       */
/* -------------------------------------------------------------------------- */

/**
  * @brief  初始化 PCD
  */
USBD_StatusTypeDef USBD_LL_Init(USBD_HandleTypeDef *pdev)
{
  hpcd_USB_OTG_FS.pData = pdev;
  pdev->pData           = &hpcd_USB_OTG_FS;

  hpcd_USB_OTG_FS.Instance                        = USB_OTG_FS;
  hpcd_USB_OTG_FS.Init.dev_endpoints              = 9;
  hpcd_USB_OTG_FS.Init.speed                      = PCD_SPEED_FULL;
  hpcd_USB_OTG_FS.Init.dma_enable                 = DISABLE;
  hpcd_USB_OTG_FS.Init.ep0_mps                    = USB_OTG_MAX_EP0_SIZE;
  hpcd_USB_OTG_FS.Init.phy_itface                 = PCD_PHY_EMBEDDED;
  hpcd_USB_OTG_FS.Init.Sof_enable                 = DISABLE;
  hpcd_USB_OTG_FS.Init.low_power_enable           = DISABLE;
  hpcd_USB_OTG_FS.Init.lpm_enable                 = DISABLE;
  hpcd_USB_OTG_FS.Init.battery_charging_enable    = DISABLE;
  hpcd_USB_OTG_FS.Init.vbus_sensing_enable        = DISABLE;
  hpcd_USB_OTG_FS.Init.use_dedicated_ep1          = DISABLE;
  hpcd_USB_OTG_FS.Init.use_external_vbus          = DISABLE;

  if (HAL_PCD_Init(&hpcd_USB_OTG_FS) != HAL_OK)
  {
    Error_Handler();
  }

  /* PMA FIFO 划分 (照 ST CDC 例程): Rx 128 + Ep0 64 + Ep1 128 = 320 x 4B = 1.25KB */
  HAL_PCDEx_SetRxFiFo(&hpcd_USB_OTG_FS, 0x80U);
  HAL_PCDEx_SetTxFiFo(&hpcd_USB_OTG_FS, 0U, 0x40U);
  HAL_PCDEx_SetTxFiFo(&hpcd_USB_OTG_FS, 1U, 0x80U);

  return USBD_OK;
}

/**
  * @brief  反初始化
  */
USBD_StatusTypeDef USBD_LL_DeInit(USBD_HandleTypeDef *pdev)
{
  return USBD_Get_USBD_Status(HAL_PCD_DeInit((PCD_HandleTypeDef *)pdev->pData));
}

/**
  * @brief  启动
  */
USBD_StatusTypeDef USBD_LL_Start(USBD_HandleTypeDef *pdev)
{
  return USBD_Get_USBD_Status(HAL_PCD_Start((PCD_HandleTypeDef *)pdev->pData));
}

/**
  * @brief  停止
  */
USBD_StatusTypeDef USBD_LL_Stop(USBD_HandleTypeDef *pdev)
{
  return USBD_Get_USBD_Status(HAL_PCD_Stop((PCD_HandleTypeDef *)pdev->pData));
}

/**
  * @brief  打开端点
  */
USBD_StatusTypeDef USBD_LL_OpenEP(USBD_HandleTypeDef *pdev, uint8_t ep_addr,
                                  uint8_t ep_type, uint16_t ep_mps)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return USBD_Get_USBD_Status(HAL_PCD_EP_Open(hpcd, ep_addr, ep_mps, ep_type));
}

/**
  * @brief  关闭端点
  */
USBD_StatusTypeDef USBD_LL_CloseEP(USBD_HandleTypeDef *pdev, uint8_t ep_addr)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return USBD_Get_USBD_Status(HAL_PCD_EP_Close(hpcd, ep_addr));
}

/**
  * @brief  清空端点 FIFO
  */
USBD_StatusTypeDef USBD_LL_FlushEP(USBD_HandleTypeDef *pdev, uint8_t ep_addr)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return USBD_Get_USBD_Status(HAL_PCD_EP_Flush(hpcd, ep_addr));
}

/**
  * @brief  端点 STALL
  */
USBD_StatusTypeDef USBD_LL_StallEP(USBD_HandleTypeDef *pdev, uint8_t ep_addr)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return USBD_Get_USBD_Status(HAL_PCD_EP_SetStall(hpcd, ep_addr));
}

/**
  * @brief  清除 STALL
  */
USBD_StatusTypeDef USBD_LL_ClearStallEP(USBD_HandleTypeDef *pdev, uint8_t ep_addr)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return USBD_Get_USBD_Status(HAL_PCD_EP_ClrStall(hpcd, ep_addr));
}

/**
  * @brief  端点是否 STALL
  */
uint8_t USBD_LL_IsStallEP(USBD_HandleTypeDef *pdev, uint8_t ep_addr)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  if ((ep_addr & 0x80u) == 0x80u)
  {
    return hpcd->IN_ep[ep_addr & 0x7Fu].is_stall;
  }

  return hpcd->OUT_ep[ep_addr & 0x7Fu].is_stall;
}

/**
  * @brief  设置 USB 地址
  */
USBD_StatusTypeDef USBD_LL_SetUSBAddress(USBD_HandleTypeDef *pdev, uint8_t dev_addr)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return USBD_Get_USBD_Status(HAL_PCD_SetAddress(hpcd, dev_addr));
}

/**
  * @brief  IN 端点发数据
  */
USBD_StatusTypeDef USBD_LL_Transmit(USBD_HandleTypeDef *pdev, uint8_t ep_addr,
                                    uint8_t *pbuf, uint32_t size)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return USBD_Get_USBD_Status(HAL_PCD_EP_Transmit(hpcd, ep_addr, pbuf, size));
}

/**
  * @brief  OUT 端点准备收数据
  */
USBD_StatusTypeDef USBD_LL_PrepareReceive(USBD_HandleTypeDef *pdev, uint8_t ep_addr,
                                          uint8_t *pbuf, uint32_t size)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return USBD_Get_USBD_Status(HAL_PCD_EP_Receive(hpcd, ep_addr, pbuf, size));
}

/**
  * @brief  本包收到的字节数
  */
uint32_t USBD_LL_GetRxDataSize(USBD_HandleTypeDef *pdev, uint8_t ep_addr)
{
  PCD_HandleTypeDef *hpcd = (PCD_HandleTypeDef *)pdev->pData;

  return HAL_PCD_EP_GetRxCount(hpcd, ep_addr);
}

/**
  * @brief  延时 (库内部用)
  */
void USBD_LL_Delay(uint32_t Delay)
{
  HAL_Delay(Delay);
}

/**
  * @brief  测试模式 (不支持)
  */
USBD_StatusTypeDef USBD_LL_SetTestMode(USBD_HandleTypeDef *pdev, uint8_t testmode)
{
  (void)pdev;
  (void)testmode;
  return USBD_OK;
}

/* -------------------------------------------------------------------------- */
/* 静态内存分配 (USBD_malloc)                                                  */
/* -------------------------------------------------------------------------- */

void *USBD_static_malloc(uint32_t size)
{
  /* CDC 类句柄约 550 字节, 留足余量, 32 位对齐 */
  static uint32_t mem[((sizeof(USBD_CDC_HandleTypeDef) + 64u) / 4u) + 1u];

  (void)size;
  return mem;
}

void USBD_static_free(void *p)
{
  (void)p;
}

/* -------------------------------------------------------------------------- */
/* PCD 回调 -> USBD 库                                                         */
/* -------------------------------------------------------------------------- */

void HAL_PCD_SetupStageCallback(PCD_HandleTypeDef *hpcd)
{
  USBD_LL_SetupStage((USBD_HandleTypeDef *)hpcd->pData, (uint8_t *)hpcd->Setup);
}

void HAL_PCD_DataOutStageCallback(PCD_HandleTypeDef *hpcd, uint8_t epnum)
{
  USBD_LL_DataOutStage((USBD_HandleTypeDef *)hpcd->pData, epnum,
                       hpcd->OUT_ep[epnum].xfer_buff);
}

void HAL_PCD_DataInStageCallback(PCD_HandleTypeDef *hpcd, uint8_t epnum)
{
  USBD_LL_DataInStage((USBD_HandleTypeDef *)hpcd->pData, epnum,
                      hpcd->IN_ep[epnum].xfer_buff);
}

void HAL_PCD_SOFCallback(PCD_HandleTypeDef *hpcd)
{
  USBD_LL_SOF((USBD_HandleTypeDef *)hpcd->pData);
}

void HAL_PCD_ResetCallback(PCD_HandleTypeDef *hpcd)
{
  USBD_LL_SetSpeed((USBD_HandleTypeDef *)hpcd->pData, USBD_SPEED_FULL);
  USBD_LL_Reset((USBD_HandleTypeDef *)hpcd->pData);
}

void HAL_PCD_SuspendCallback(PCD_HandleTypeDef *hpcd)
{
  USBD_LL_Suspend((USBD_HandleTypeDef *)hpcd->pData);
}

void HAL_PCD_ResumeCallback(PCD_HandleTypeDef *hpcd)
{
  USBD_LL_Resume((USBD_HandleTypeDef *)hpcd->pData);
}

void HAL_PCD_ISOOUTIncompleteCallback(PCD_HandleTypeDef *hpcd, uint8_t epnum)
{
  USBD_LL_IsoOUTIncomplete((USBD_HandleTypeDef *)hpcd->pData, epnum);
}

void HAL_PCD_ISOINIncompleteCallback(PCD_HandleTypeDef *hpcd, uint8_t epnum)
{
  USBD_LL_IsoINIncomplete((USBD_HandleTypeDef *)hpcd->pData, epnum);
}

void HAL_PCD_ConnectCallback(PCD_HandleTypeDef *hpcd)
{
  USBD_LL_DevConnected((USBD_HandleTypeDef *)hpcd->pData);
}

void HAL_PCD_DisconnectCallback(PCD_HandleTypeDef *hpcd)
{
  USBD_LL_DevDisconnected((USBD_HandleTypeDef *)hpcd->pData);
}
