/**
  ******************************************************************************
  * @file    main.c
  * @brief   TV 氛围灯控制器 —— 主程序
  *
  *  硬件: STM32H743VIT6 核心板 (Boring Tech / 25MHz HSE)
  *
  *  功能:
  *    1) 时钟: HSE 25MHz -> PLL1(960MHz VCO) -> SYSCLK 480MHz / AXI 480 / AHB 240 / APB 120
  *       TIM2 时钟 = APB1 x2 = 240MHz
  *    2) 两路 WS2812 (各 176 颗) 由 TIM2 CH1/CH2 PWM + DMA 驱动, 800kHz 位流
  *    3) USB OTG_FS (PA11/PA12) 虚拟串口, 收 PC 发来的帧
  *    4) 帧协议: 0xA5 | len_lo len_hi | payload | crc8 | 0x5A
  *    5) 2 秒没有有效帧就自动跑彩虹 + 流光 demo
  *
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "main.h"
#include "ws2812.h"
#include "protocol.h"
#include "usb_cdc.h"
#include "demo.h"
#include "update.h"

#include <stdio.h>
#include <string.h>

/* 固件版本, 开机和 INFO 命令里都会报 */
#define FW_VERSION "v77"

/* Private variables ---------------------------------------------------------*/

TIM_HandleTypeDef htim2;        /* 旧 PWM: CH1 = PA0 -> CH_A (SPI 版未用) */
TIM_HandleTypeDef htim5;        /* 旧 PWM: CH2 = PA1 -> CH_B (SPI 版未用) */

DMA_HandleTypeDef hdma_tim2_ch1;  /* TIM2_UP -> TIM2->CCR1 (旧) */
DMA_HandleTypeDef hdma_tim5;      /* TIM5_UP -> TIM5->CCR2 (旧) */

SPI_HandleTypeDef hspi1;          /* CH_A: PB5 = SPI1_MOSI */
SPI_HandleTypeDef hspi3;          /* CH_B: PC12 = SPI3_MOSI */
DMA_HandleTypeDef hdma_spi1_tx;   /* SPI1_TX -> DMA1 Stream2 */
DMA_HandleTypeDef hdma_spi3_tx;   /* SPI3_TX -> DMA1 Stream3 */

static proto_parser_t s_parser;          /* 帧解析器 */
static uint8_t        s_frame_pending;   /* 收到有效帧, 等灯带空闲后下发 */
static uint8_t        s_output_enabled = 1u; /* 1=正常输出, 0=关灯静默(忽略数据帧) */

/* Private function prototypes -----------------------------------------------*/

static void SystemClock_Config(void);
static void MX_GPIO_Init(void);
static void MX_DMA_Init(void);
static void MX_TIM2_Init(void);
static void MX_TIM5_Init(void);
static void MX_SPI1_Init(void);
static void MX_SPI3_Init(void);
static void RGB_Init(void);
static void print_info(void);
static void RGB_Set(uint8_t r, uint8_t g, uint8_t b);

/* Private functions ---------------------------------------------------------*/

/**
  * @brief  程序入口
  */
int main(void)
{
  uint8_t  chunk[64];
  uint32_t n;
  uint8_t  update_mode = 0u;
  uint32_t last_rx_tick = 0u;

  /* MCU 初始化: Flash 预取 / SysTick 1ms / NVIC 分组 */
  HAL_Init();

  /* SYSCFG 时钟: HAL 的 EXTI/PCD 唤醒要用 (H7 的 PWR 接口时钟常开, 无单独使能位) */
  __HAL_RCC_SYSCFG_CLK_ENABLE();

  /* 1. 时钟: 480MHz (TIM2 240MHz) */
  SystemClock_Config();

  /* 2. 外设 */
  MX_GPIO_Init();       /* PA0=TIM2_CH1(A) / PA1=TIM5_CH2(B) 复用输出 */
  MX_DMA_Init();        /* DMA1 Stream2/3 中断 */
  MX_SPI1_Init();       /* CH_A: SPI1 (PB5 MOSI) + DMA1 Stream2 */
  MX_SPI3_Init();       /* CH_B: SPI3 (PC12 MOSI) + DMA1 Stream3 */

  /* 3. WS2812 驱动 */
  ws2812_init(&hspi1, &hdma_spi1_tx, &hspi3, &hdma_spi3_tx);
  ws2812_clear();
  (void)ws2812_show();  /* 上电先把灯带刷黑, 避免残留随机颜色 */

  /* 4. 帧协议: 解析目标 = WS2812 帧缓冲 (A 528B + B 528B, 共 1056B) */
  proto_init(&s_parser, ws2812_frame(), WS2812_FRAME_BYTES);

  /* 5. USB CDC (OTG_FS) */
  usb_cdc_init();

  /* 6. 无数据演示 */
  demo_init();

  /* 7. 板载 RGB 灯 (PC0=红, PC1=绿, PC2=蓝, 低电平点亮) */
  RGB_Init();

  printf("\r\n[ambilight] STM32H743 @ %lu MHz, 2x%u WS2812 (SPI+DMA 2.4MHz), USB CDC ready fw=%s\r\n",
         (unsigned long)(HAL_RCC_GetSysClockFreq() / 1000000UL), (unsigned)WS2812_LEDS_PER_CH, FW_VERSION);
  print_info();

  for (;;)
  {
    /* ---- 在线升级: 直接接收原始固件镜像 ---- */
    if (update_mode != 0u)
    {
      usb_cdc_task();
      n = usb_cdc_read(chunk, sizeof(chunk));

      if (n > 0u)
      {
        int fed = update_feed(chunk, n);

        if (fed < 0)
        {
          printf("\r\n[upd] FAILED (err=%u)\r\n", (unsigned)update_failed());
          update_mode = 0u;
        }
        else if (fed > 0)
        {
          printf("\r\n[upd] image complete, verifying...\r\n");

          if (update_finish() != 0)
          {
            printf("[upd] FAILED\r\n");
          }

          update_mode = 0u;
        }
      }

      continue;
    }

    /* ---- USB TX 回填 ---- */
    usb_cdc_task();

    /* ---- 收 PC 帧 ---- */
    n = usb_cdc_read(chunk, sizeof(chunk));

    if (n > 0u)
    {
      last_rx_tick = HAL_GetTick();
    }

    for (uint32_t i = 0; i < n; i++)
    {
      uint8_t r = proto_feed(&s_parser, chunk[i]);

      if (r == 1u)
      {
        if (s_output_enabled)
        {
          /* 校验通过: 帧已写进 ws2812 的 RGB 缓冲, 标记待刷新 */
          s_frame_pending = 1;
          demo_note_frame();
        }
        else
        {
          /* 静默(关灯): 忽略数据帧, 保持全黑 */
          memset(ws2812_frame(), 0, WS2812_FRAME_BYTES);
        }
      }
      else if (r == 2u)
      {
        uint8_t cmd[PROTO_CMD_MAX];
        uint8_t clen = proto_take_cmd(&s_parser, cmd);

        if ((clen >= 9u) && (cmd[0] == PROTO_CMD_UPDATE))
        {
          uint32_t size = (uint32_t)cmd[1] | ((uint32_t)cmd[2] << 8) |
                          ((uint32_t)cmd[3] << 16) | ((uint32_t)cmd[4] << 24);
          uint32_t crc  = (uint32_t)cmd[5] | ((uint32_t)cmd[6] << 8) |
                          ((uint32_t)cmd[7] << 16) | ((uint32_t)cmd[8] << 24);

          printf("\r\n[upd] start: %lu bytes, crc32=0x%08lX\r\n",
                 (unsigned long)size, (unsigned long)crc);

          update_begin(size, crc);

          if ((update_active() != 0u) && (update_failed() == 0u))
          {
            update_mode = 1u;
            printf("UPD-READY\r\n");
          }
          else
          {
            printf("UPD-ERR %u\r\n", (unsigned)update_failed());
          }
        }
        else if ((clen >= 1u) && (cmd[0] == PROTO_CMD_INFO))
        {
          print_info();
        }
        else if ((clen >= 2u) && (cmd[0] == PROTO_CMD_OUTPUT))
        {
          s_output_enabled = (cmd[1] != 0u) ? 1u : 0u;

          if (s_output_enabled == 0u)
          {
            memset(ws2812_frame(), 0, WS2812_FRAME_BYTES);
          }

          s_frame_pending = 1;
          demo_note_frame();
          printf("\r\n[out] %s\r\n", s_output_enabled ? "on" : "off");
        }
      }
    }

    /* ---- 半帧超时: 100ms 没新数据就丢弃, 重新找 0xA5 帧头 ----
     * (上位机中途停发/被杀, 会留下半帧, 超时后自动恢复, 不会把后面的命令吞掉) */
    if ((s_parser.state != PROTO_ST_WAIT_SOF) && ((HAL_GetTick() - last_rx_tick) > 100u))
    {
      proto_reset(&s_parser);
    }

    /* ---- 刷新灯带 (忙则等下一轮, 不阻塞主循环) ---- */
    if (s_frame_pending && !ws2812_busy())
    {
      if (ws2812_show() == 0)
      {
        s_frame_pending = 0;
      }
    }

    /* ---- 板载 RGB 测试: 红→绿→蓝→灭 循环 ---- */
    {
      static uint32_t last_tick;
      static uint8_t  step;
      uint32_t now = HAL_GetTick();

      if ((now - last_tick) >= 120u)
      {
        last_tick = now;

        switch (step)
        {
          case 0: RGB_Set(1, 0, 0); break;   /* 红 */
          case 1: RGB_Set(0, 1, 0); break;   /* 绿 */
          case 2: RGB_Set(0, 0, 1); break;   /* 蓝 */
          default: RGB_Set(0, 0, 0); break;  /* 灭 */
        }

        step = (uint8_t)((step + 1u) & 3u);
      }
    }

    /* ---- 2 秒没数据就跑 demo（静默时不许亮） ---- */
    if (s_output_enabled)
    {
      demo_tick();
    }
  }
}

/**
  * @brief  板载 RGB 灯初始化: PC0/PC1/PC2 推挽输出, 高电平灭
  */
static void RGB_Init(void)
{
  GPIO_InitTypeDef g = {0};

  __HAL_RCC_GPIOC_CLK_ENABLE();

  g.Pin   = GPIO_PIN_0 | GPIO_PIN_1 | GPIO_PIN_2;
  g.Mode  = GPIO_MODE_OUTPUT_PP;
  g.Pull  = GPIO_NOPULL;
  g.Speed = GPIO_SPEED_FREQ_LOW;
  HAL_GPIO_Init(GPIOC, &g);

  /* 低电平点亮: 先全部拉高 = 灭 */
  HAL_GPIO_WritePin(GPIOC, GPIO_PIN_0 | GPIO_PIN_1 | GPIO_PIN_2, GPIO_PIN_SET);
}

/**
  * @brief  板载 RGB 灯: 1=亮 0=灭 (低电平点亮)
  */
static void RGB_Set(uint8_t r, uint8_t g, uint8_t b)
{
  HAL_GPIO_WritePin(GPIOC, GPIO_PIN_0, r ? GPIO_PIN_RESET : GPIO_PIN_SET);
  HAL_GPIO_WritePin(GPIOC, GPIO_PIN_1, g ? GPIO_PIN_RESET : GPIO_PIN_SET);
  HAL_GPIO_WritePin(GPIOC, GPIO_PIN_2, b ? GPIO_PIN_RESET : GPIO_PIN_SET);
}

/**
  * @brief  打印固件版本和 bank swap 状态
  */
static void print_info(void)
{
  FLASH_OBProgramInitTypeDef ob;

  memset(&ob, 0, sizeof(ob));
  HAL_FLASHEx_OBGetConfig(&ob);

  {
    uint32_t tc = 0u, er = 0u;

    ws2812_dma_stats(&tc, &er);

    printf("[info] fw=%s swap=%u st=%u tc=%lu ec=%lu fr=%lu dur=%lu p0=%02X%02X%02X\r\n", FW_VERSION,
           ((ob.USERConfig & FLASH_OPTSR_SWAP_BANK_OPT) != 0u) ? 1u : 0u,
           (unsigned)ws2812_state(), (unsigned long)tc, (unsigned long)er,
           (unsigned long)ws2812_frames(), (unsigned long)ws2812_last_duration_us(),
           ws2812_frame()[0], ws2812_frame()[1], ws2812_frame()[2]);
  }
}

/**
  * @brief  系统时钟配置
  *
  *  HSE 25MHz
  *    PLL1: 25/5 = 5MHz (ref)  x192 = 960MHz (VCO wide)  /2 = 480MHz (SYSCLK)
  *          PLL1Q = 960/8  = 120MHz  (本工程 SPI 已不用, 保留作其它外设内核时钟)
  *    AXI(CPU) 480MHz / AHCLK 240MHz / APB1..4 120MHz
  *    TIM2 时钟 = APB1 x2 = 240MHz  (APB1 分频不为 1 时定时器时钟自动 x2)
  *
  *  说明:
  *    - 480MHz 需要 VOS0 (内核电压最高档), 所以先切 VOS0 再开 PLL
  *    - 480MHz@VOS0 的 Flash 等待周期取 4WS (H743 rev.V 数据手册: VOS0 480MHz -> 4WS)
  *      若换芯片批次, 按参考手册核对 FLASH_LATENCY
  *    - D-Cache 不开: 保证 DMA 缓冲一致; 本工程带宽需求很低, 无影响
  */
static void SystemClock_Config(void)
{
  RCC_OscInitTypeDef       RCC_OscInitStruct = {0};
  RCC_ClkInitTypeDef       RCC_ClkInitStruct = {0};

  /* --- 电源: 内置 LDO + VOS0 --- */
  if (HAL_PWREx_ConfigSupply(PWR_LDO_SUPPLY) != HAL_OK)
  {
    Error_Handler();
  }

  __HAL_PWR_VOLTAGESCALING_CONFIG(PWR_REGULATOR_VOLTAGE_SCALE0);
  while (__HAL_PWR_GET_FLAG(PWR_FLAG_VOSRDY) == 0U)
  {
    /* 等 VOS 切换完成 */
  }

  /* --- HSE + PLL1 --- */
  RCC_OscInitStruct.OscillatorType      = RCC_OSCILLATORTYPE_HSE | RCC_OSCILLATORTYPE_HSI;
  RCC_OscInitStruct.HSEState            = RCC_HSE_ON;          /* 25MHz 晶振 */
  RCC_OscInitStruct.HSIState            = RCC_HSI_ON;
  RCC_OscInitStruct.HSICalibrationValue = RCC_HSICALIBRATION_DEFAULT;

  RCC_OscInitStruct.PLL.PLLState   = RCC_PLL_ON;
  RCC_OscInitStruct.PLL.PLLSource  = RCC_PLLSOURCE_HSE;
  RCC_OscInitStruct.PLL.PLLM       = 5;                    /* 25MHz / 5 = 5MHz */
  RCC_OscInitStruct.PLL.PLLN       = 192;                  /* VCO = 5MHz x 192 = 960MHz */
  RCC_OscInitStruct.PLL.PLLP       = 2;                    /* 960 / 2 = 480MHz -> SYSCLK */
  RCC_OscInitStruct.PLL.PLLQ       = 100;                  /* 960 / 100 = 9.6MHz -> SPI123 内核, /4 = 2.4MHz */
  RCC_OscInitStruct.PLL.PLLR       = 2;                    /* 960 / 2 = 480MHz (未用) */
  RCC_OscInitStruct.PLL.PLLRGE     = RCC_PLL1VCIRANGE_2;   /* 参考时钟 4~8MHz */
  RCC_OscInitStruct.PLL.PLLVCOSEL  = RCC_PLL1VCOWIDE;      /* VCO 192~960MHz */
  RCC_OscInitStruct.PLL.PLLFRACN   = 0;

  if (HAL_RCC_OscConfig(&RCC_OscInitStruct) != HAL_OK)
  {
    Error_Handler();
  }

  /* --- 总线分频 --- */
  RCC_ClkInitStruct.ClockType      = RCC_CLOCKTYPE_HCLK     | RCC_CLOCKTYPE_SYSCLK |
                                     RCC_CLOCKTYPE_PCLK1    | RCC_CLOCKTYPE_PCLK2  |
                                     RCC_CLOCKTYPE_D1PCLK1  | RCC_CLOCKTYPE_D3PCLK1;
  RCC_ClkInitStruct.SYSCLKSource   = RCC_SYSCLKSOURCE_PLLCLK;
  RCC_ClkInitStruct.SYSCLKDivider  = RCC_SYSCLK_DIV1;     /* AXI/CPU = 480MHz */
  RCC_ClkInitStruct.AHBCLKDivider  = RCC_HCLK_DIV2;       /* HCLK     = 240MHz */
  RCC_ClkInitStruct.APB3CLKDivider = RCC_APB3_DIV2;       /* APB3     = 120MHz */
  RCC_ClkInitStruct.APB1CLKDivider = RCC_APB1_DIV2;       /* APB1     = 120MHz -> TIM2 240MHz */
  RCC_ClkInitStruct.APB2CLKDivider = RCC_APB2_DIV2;       /* APB2     = 120MHz */
  RCC_ClkInitStruct.APB4CLKDivider = RCC_APB4_DIV2;       /* APB4     = 120MHz */

  if (HAL_RCC_ClockConfig(&RCC_ClkInitStruct, FLASH_LATENCY_4) != HAL_OK)
  {
    Error_Handler();
  }
}

/**
  * @brief  GPIO: 两路 WS2812 的 PWM 输出脚
  */
static void MX_GPIO_Init(void)
{
  GPIO_InitTypeDef GPIO_InitStruct = {0};

  __HAL_RCC_GPIOA_CLK_ENABLE();

  /* PA0 = TIM2_CH1 -> CH_A (下拉: timer 没起来/复位期间数据线保持低, 不让 WS2812 看到 float) */
  GPIO_InitStruct.Pin       = WS2812_CH_A_PIN;
  GPIO_InitStruct.Mode      = GPIO_MODE_AF_PP;
  GPIO_InitStruct.Pull      = GPIO_PULLDOWN;
  GPIO_InitStruct.Speed     = GPIO_SPEED_FREQ_VERY_HIGH;
  GPIO_InitStruct.Alternate = WS2812_CH_A_AF;
  HAL_GPIO_Init(WS2812_CH_A_PORT, &GPIO_InitStruct);

  /* PA1 = TIM2_CH2 -> CH_B (换到别的端口时记得加对应 GPIOx 时钟; 同 A 路下拉) */
  GPIO_InitStruct.Pin       = WS2812_CH_B_PIN;
  GPIO_InitStruct.Pull      = GPIO_PULLDOWN;
  GPIO_InitStruct.Alternate = WS2812_CH_B_AF;
  HAL_GPIO_Init(WS2812_CH_B_PORT, &GPIO_InitStruct);

  /* 注: 进复用后由 TIM2 驱动, 计数器没启动时 CCR=0, 输出保持低 (灯带复位态) */
}

/**
  * @brief  DMA1 时钟 + 两路 TIM2_UP DMA 流中断
  */
static void MX_DMA_Init(void)
{
  __HAL_RCC_DMA1_CLK_ENABLE();

  /* TIM2_UP -> CCR1 = DMA1 Stream2 (CH_A), TIM5_UP -> CCR2 = DMA1 Stream3 (CH_B) */
  HAL_NVIC_SetPriority(DMA1_Stream2_IRQn, 5, 0);
  HAL_NVIC_EnableIRQ(DMA1_Stream2_IRQn);

  HAL_NVIC_SetPriority(DMA1_Stream3_IRQn, 5, 0);
  HAL_NVIC_EnableIRQ(DMA1_Stream3_IRQn);
}

/**
  * @brief  TIM2: 800kHz PWM, CH1/CH2 输出 WS2812 位流
  *
  *  TIM2 时钟 240MHz, PSC = 0, ARR = 300-1 -> 240MHz/300 = 800kHz (1.25us/位)
  *  PWM mode 1: CNT < CCR 时输出高
  *      '0' -> CCR = 96  (0.4us)
  *      '1' -> CCR = 192 (0.8us)
  *    CCR 预装载由 HAL_TIM_PWM_ConfigChannel 自动打开,
  *    所以 DMA 写 CCR 后要在下一个更新事件才生效.
  */

/**
  * @brief  CH_A: SPI1 (MOSI = PB5, AF5) + DMA1 Stream2 (SPI1_TX) + Stream3 中断
  *         内核时钟 PLL1Q = 9.6MHz, /4 -> 2.4MHz
  */
static void MX_SPI1_Init(void)
{
  GPIO_InitTypeDef g = {0};

  __HAL_RCC_GPIOB_CLK_ENABLE();
  __HAL_RCC_SPI1_CLK_ENABLE();

  g.Mode      = GPIO_MODE_AF_PP;
  g.Pull      = GPIO_PULLDOWN;
  g.Speed     = GPIO_SPEED_FREQ_VERY_HIGH;
  g.Alternate = GPIO_AF5_SPI1;
  g.Pin       = GPIO_PIN_3 | GPIO_PIN_4 | GPIO_PIN_5;   /* SCK / MISO / MOSI */
  HAL_GPIO_Init(GPIOB, &g);

  hdma_spi1_tx.Instance                 = DMA1_Stream2;
  hdma_spi1_tx.Init.Request             = DMA_REQUEST_SPI1_TX;
  hdma_spi1_tx.Init.Direction           = DMA_MEMORY_TO_PERIPH;
  hdma_spi1_tx.Init.PeriphInc           = DMA_PINC_DISABLE;
  hdma_spi1_tx.Init.MemInc              = DMA_MINC_ENABLE;
  hdma_spi1_tx.Init.PeriphDataAlignment = DMA_PDATAALIGN_BYTE;
  hdma_spi1_tx.Init.MemDataAlignment    = DMA_MDATAALIGN_BYTE;
  hdma_spi1_tx.Init.Mode                = DMA_NORMAL;
  hdma_spi1_tx.Init.Priority            = DMA_PRIORITY_HIGH;
  hdma_spi1_tx.Init.FIFOMode            = DMA_FIFOMODE_DISABLE;
  if (HAL_DMA_Init(&hdma_spi1_tx) != HAL_OK)
  {
    Error_Handler();
  }

  hspi1.Instance                        = SPI1;
  hspi1.Init.Mode                       = SPI_MODE_MASTER;
  hspi1.Init.Direction                  = SPI_DIRECTION_2LINES_TXONLY;
  hspi1.Init.DataSize                   = SPI_DATASIZE_8BIT;
  hspi1.Init.CLKPolarity                = SPI_POLARITY_LOW;
  hspi1.Init.CLKPhase                   = SPI_PHASE_1EDGE;
  hspi1.Init.NSS                        = SPI_NSS_SOFT;
  hspi1.Init.BaudRatePrescaler          = SPI_BAUDRATEPRESCALER_4;
  hspi1.Init.FirstBit                   = SPI_FIRSTBIT_MSB;
  hspi1.Init.TIMode                     = SPI_TIMODE_DISABLE;
  hspi1.Init.CRCCalculation             = SPI_CRCCALCULATION_DISABLE;
  hspi1.Init.CRCPolynomial              = 7;
  hspi1.Init.CRCLength                  = SPI_CRC_LENGTH_DATASIZE;
  hspi1.Init.NSSPMode                   = SPI_NSS_PULSE_DISABLE;
  hspi1.Init.NSSPolarity                = SPI_NSS_POLARITY_LOW;
  hspi1.Init.FifoThreshold              = SPI_FIFO_THRESHOLD_01DATA;
  hspi1.Init.TxCRCInitializationPattern = SPI_CRC_INITIALIZATION_ALL_ZERO_PATTERN;
  hspi1.Init.RxCRCInitializationPattern = SPI_CRC_INITIALIZATION_ALL_ZERO_PATTERN;
  hspi1.Init.MasterSSIdleness           = SPI_MASTER_SS_IDLENESS_00CYCLE;
  hspi1.Init.MasterInterDataIdleness    = SPI_MASTER_INTERDATA_IDLENESS_00CYCLE;
  hspi1.Init.MasterReceiverAutoSusp     = SPI_MASTER_RX_AUTOSUSP_DISABLE;
  hspi1.Init.MasterKeepIOState          = SPI_MASTER_KEEP_IO_STATE_ENABLE;
  hspi1.Init.IOSwap                     = SPI_IO_SWAP_DISABLE;
  if (HAL_SPI_Init(&hspi1) != HAL_OK)
  {
    Error_Handler();
  }

  __HAL_LINKDMA(&hspi1, hdmatx, hdma_spi1_tx);

  HAL_NVIC_SetPriority(SPI1_IRQn, 5, 0);
  HAL_NVIC_EnableIRQ(SPI1_IRQn);
}

/**
  * @brief  CH_B: SPI3 (MOSI = PC12, AF6) + DMA1 Stream3 (SPI3_TX)
  */
static void MX_SPI3_Init(void)
{
  GPIO_InitTypeDef g = {0};

  __HAL_RCC_GPIOC_CLK_ENABLE();
  __HAL_RCC_SPI3_CLK_ENABLE();

  g.Mode      = GPIO_MODE_AF_PP;
  g.Pull      = GPIO_PULLDOWN;
  g.Speed     = GPIO_SPEED_FREQ_VERY_HIGH;
  g.Alternate = GPIO_AF6_SPI3;
  g.Pin       = GPIO_PIN_10 | GPIO_PIN_11 | GPIO_PIN_12; /* SCK / MISO / MOSI */
  HAL_GPIO_Init(GPIOC, &g);

  hdma_spi3_tx.Instance                 = DMA1_Stream3;
  hdma_spi3_tx.Init.Request             = DMA_REQUEST_SPI3_TX;
  hdma_spi3_tx.Init.Direction           = DMA_MEMORY_TO_PERIPH;
  hdma_spi3_tx.Init.PeriphInc           = DMA_PINC_DISABLE;
  hdma_spi3_tx.Init.MemInc              = DMA_MINC_ENABLE;
  hdma_spi3_tx.Init.PeriphDataAlignment = DMA_PDATAALIGN_BYTE;
  hdma_spi3_tx.Init.MemDataAlignment    = DMA_MDATAALIGN_BYTE;
  hdma_spi3_tx.Init.Mode                = DMA_NORMAL;
  hdma_spi3_tx.Init.Priority            = DMA_PRIORITY_HIGH;
  hdma_spi3_tx.Init.FIFOMode            = DMA_FIFOMODE_DISABLE;
  if (HAL_DMA_Init(&hdma_spi3_tx) != HAL_OK)
  {
    Error_Handler();
  }

  hspi3.Instance                        = SPI3;
  hspi3.Init.Mode                       = SPI_MODE_MASTER;
  hspi3.Init.Direction                  = SPI_DIRECTION_2LINES_TXONLY;
  hspi3.Init.DataSize                   = SPI_DATASIZE_8BIT;
  hspi3.Init.CLKPolarity                = SPI_POLARITY_LOW;
  hspi3.Init.CLKPhase                   = SPI_PHASE_1EDGE;
  hspi3.Init.NSS                        = SPI_NSS_SOFT;
  hspi3.Init.BaudRatePrescaler          = SPI_BAUDRATEPRESCALER_4;
  hspi3.Init.FirstBit                   = SPI_FIRSTBIT_MSB;
  hspi3.Init.TIMode                     = SPI_TIMODE_DISABLE;
  hspi3.Init.CRCCalculation             = SPI_CRCCALCULATION_DISABLE;
  hspi3.Init.CRCPolynomial              = 7;
  hspi3.Init.CRCLength                  = SPI_CRC_LENGTH_DATASIZE;
  hspi3.Init.NSSPMode                   = SPI_NSS_PULSE_DISABLE;
  hspi3.Init.NSSPolarity                = SPI_NSS_POLARITY_LOW;
  hspi3.Init.FifoThreshold              = SPI_FIFO_THRESHOLD_01DATA;
  hspi3.Init.TxCRCInitializationPattern = SPI_CRC_INITIALIZATION_ALL_ZERO_PATTERN;
  hspi3.Init.RxCRCInitializationPattern = SPI_CRC_INITIALIZATION_ALL_ZERO_PATTERN;
  hspi3.Init.MasterSSIdleness           = SPI_MASTER_SS_IDLENESS_00CYCLE;
  hspi3.Init.MasterInterDataIdleness    = SPI_MASTER_INTERDATA_IDLENESS_00CYCLE;
  hspi3.Init.MasterReceiverAutoSusp     = SPI_MASTER_RX_AUTOSUSP_DISABLE;
  hspi3.Init.MasterKeepIOState          = SPI_MASTER_KEEP_IO_STATE_ENABLE;
  hspi3.Init.IOSwap                     = SPI_IO_SWAP_DISABLE;
  if (HAL_SPI_Init(&hspi3) != HAL_OK)
  {
    Error_Handler();
  }

  __HAL_LINKDMA(&hspi3, hdmatx, hdma_spi3_tx);

  HAL_NVIC_SetPriority(SPI3_IRQn, 5, 0);
  HAL_NVIC_EnableIRQ(SPI3_IRQn);
}

static void MX_TIM2_Init(void)
{
  TIM_OC_InitTypeDef sConfigOC = {0};

  htim2.Instance               = TIM2;
  htim2.Init.Prescaler         = 0;
  htim2.Init.CounterMode       = TIM_COUNTERMODE_UP;
  htim2.Init.Period            = WS2812_PWM_ARR;            /* 299 */
  htim2.Init.ClockDivision     = TIM_CLOCKDIVISION_DIV1;
  htim2.Init.RepetitionCounter = 0;
  htim2.Init.AutoReloadPreload = TIM_AUTORELOAD_PRELOAD_ENABLE;

  if (HAL_TIM_PWM_Init(&htim2) != HAL_OK)
  {
    Error_Handler();
  }

  sConfigOC.OCMode       = TIM_OCMODE_PWM1;
  sConfigOC.Pulse        = 0;                               /* 先输出低 */
  sConfigOC.OCPolarity   = TIM_OCPOLARITY_HIGH;
  sConfigOC.OCNPolarity  = TIM_OCNPOLARITY_HIGH;
  sConfigOC.OCFastMode   = TIM_OCFAST_DISABLE;
  sConfigOC.OCIdleState  = TIM_OCIDLESTATE_RESET;
  sConfigOC.OCNIdleState = TIM_OCNIDLESTATE_RESET;

  if (HAL_TIM_PWM_ConfigChannel(&htim2, &sConfigOC, TIM_CHANNEL_1) != HAL_OK)
  {
    Error_Handler();
  }
  if (HAL_TIM_PWM_ConfigChannel(&htim2, &sConfigOC, TIM_CHANNEL_2) != HAL_OK)
  {
    Error_Handler();
  }

  /* 打开"更新事件产生 DMA 请求" (TIM2_UP), CH_A 的 DMA 靠它触发 */
  __HAL_TIM_ENABLE_DMA(&htim2, TIM_DMA_UPDATE);
}

/**
  * @brief  TIM5: 800kHz PWM, CH2 (PA1) 输出 CH_B 的 WS2812 位流
  *
  *  和 TIM2 完全一样, 只是为了给 CH_B 一条独立的 DMA 请求 (TIM5_UP),
  *  因为 DMAMUX 一条请求线不能同时喂两个 DMA 通道.
  */
static void MX_TIM5_Init(void)
{
  TIM_OC_InitTypeDef sConfigOC = {0};

  htim5.Instance               = TIM5;
  htim5.Init.Prescaler         = 0;
  htim5.Init.CounterMode       = TIM_COUNTERMODE_UP;
  htim5.Init.Period            = WS2812_PWM_ARR;
  htim5.Init.ClockDivision     = TIM_CLOCKDIVISION_DIV1;
  htim5.Init.RepetitionCounter = 0;
  htim5.Init.AutoReloadPreload = TIM_AUTORELOAD_PRELOAD_ENABLE;

  if (HAL_TIM_PWM_Init(&htim5) != HAL_OK)
  {
    Error_Handler();
  }

  sConfigOC.OCMode       = TIM_OCMODE_PWM1;
  sConfigOC.Pulse        = 0;
  sConfigOC.OCPolarity   = TIM_OCPOLARITY_HIGH;
  sConfigOC.OCNPolarity  = TIM_OCNPOLARITY_HIGH;
  sConfigOC.OCFastMode   = TIM_OCFAST_DISABLE;
  sConfigOC.OCIdleState  = TIM_OCIDLESTATE_RESET;
  sConfigOC.OCNIdleState = TIM_OCNIDLESTATE_RESET;

  if (HAL_TIM_PWM_ConfigChannel(&htim5, &sConfigOC, TIM_CHANNEL_2) != HAL_OK)
  {
    Error_Handler();
  }

  /* CH_B 的 DMA 由 TIM5_UP 触发 */
  __HAL_TIM_ENABLE_DMA(&htim5, TIM_DMA_UPDATE);
}

/**
  * @brief  TIM2 MSP: 时钟 + DMA 绑定 (DMA1 Stream2/3, 触发源都是 TIM2_UP)
  */
void HAL_TIM_PWM_MspInit(TIM_HandleTypeDef *htim)
{
  if (htim->Instance == TIM2)
  {
    __HAL_RCC_TIM2_CLK_ENABLE();

    /* DMA1 Stream2: 内存 -> TIM2->CCR1 (CH_A) */
    hdma_tim2_ch1.Instance                 = DMA1_Stream2;
    hdma_tim2_ch1.Init.Request             = DMA_REQUEST_TIM2_UP;
    hdma_tim2_ch1.Init.Direction           = DMA_MEMORY_TO_PERIPH;
    hdma_tim2_ch1.Init.PeriphInc           = DMA_PINC_DISABLE;
    hdma_tim2_ch1.Init.MemInc              = DMA_MINC_ENABLE;
    hdma_tim2_ch1.Init.PeriphDataAlignment = DMA_PDATAALIGN_WORD;
    hdma_tim2_ch1.Init.MemDataAlignment    = DMA_MDATAALIGN_WORD;
    hdma_tim2_ch1.Init.Mode                = DMA_NORMAL;
    hdma_tim2_ch1.Init.Priority            = DMA_PRIORITY_VERY_HIGH;
    hdma_tim2_ch1.Init.FIFOMode            = DMA_FIFOMODE_DISABLE;
    if (HAL_DMA_Init(&hdma_tim2_ch1) != HAL_OK)
    {
      Error_Handler();
    }

  }

  if (htim->Instance == TIM5)
  {
    __HAL_RCC_TIM5_CLK_ENABLE();

    /* DMA1 Stream3: 内存 -> TIM5->CCR2 (CH_B)
     * 注意: 一个 DMAMUX 请求线不能同时给两个 DMA 通道用,
     * 所以 CH_A 用 TIM2_UP (Stream2), CH_B 必须换 TIM5_UP (Stream3) */
    hdma_tim5.Instance                 = DMA1_Stream3;
    hdma_tim5.Init.Request             = DMA_REQUEST_TIM5_UP;
    hdma_tim5.Init.Direction           = DMA_MEMORY_TO_PERIPH;
    hdma_tim5.Init.PeriphInc           = DMA_PINC_DISABLE;
    hdma_tim5.Init.MemInc              = DMA_MINC_ENABLE;
    hdma_tim5.Init.PeriphDataAlignment = DMA_PDATAALIGN_WORD;
    hdma_tim5.Init.MemDataAlignment    = DMA_MDATAALIGN_WORD;
    hdma_tim5.Init.Mode                = DMA_NORMAL;
    hdma_tim5.Init.Priority            = DMA_PRIORITY_VERY_HIGH;
    hdma_tim5.Init.FIFOMode            = DMA_FIFOMODE_DISABLE;
    if (HAL_DMA_Init(&hdma_tim5) != HAL_OK)
    {
      Error_Handler();
    }
  }
}

/**
  * @brief  出错: 停在这里等调试器
  */
void Error_Handler(void)
{
  __disable_irq();
  for (;;)
  {
  }
}

#ifdef USE_FULL_ASSERT
/**
  * @brief  assert 失败
  */
void assert_failed(uint8_t *file, uint32_t line)
{
  (void)file;
  (void)line;
  Error_Handler();
}
#endif /* USE_FULL_ASSERT */
