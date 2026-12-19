/**
  ******************************************************************************
  * @file    update.c
  * @brief   在线升级实现 (双 bank 写 + 选项字节切换)
  ******************************************************************************
  */

#include "update.h"
#include "main.h"

#include <string.h>

#define UPD_BANK_BASE      0x08100000UL     /* 未运行的 bank 永远映射在这里 */
#define UPD_SECTOR_SIZE    0x20000UL        /* 128KB */
#define UPD_BANK_SIZE      0x100000UL       /* 1MB */
#define UPD_WORD_SIZE      32UL             /* H7 flash word = 256 bit */

typedef struct
{
  uint8_t  active;        /* 升级进行中 */
  uint8_t  err;           /* 出错标志 */
  uint8_t  bank;          /* 目标物理 bank: FLASH_BANK_1 / FLASH_BANK_2 */
  uint32_t size;          /* 目标镜像长度 */
  uint32_t crc_expected;  /* 目标 CRC32 */
  uint32_t crc;           /* 累计 CRC32 (初值 0xFFFFFFFF) */
  uint32_t received;      /* 已接收字节数 */
  uint32_t word_len;      /* 当前 flash word 缓冲里已有的字节数 */
  uint8_t  word[UPD_WORD_SIZE] __attribute__((aligned(32)));
} update_ctx_t;

static update_ctx_t s_ctx;

/* -------------------------------------------------------------------------- */

/**
  * @brief  CRC32 (反射, poly 0xEDB88320, 初值 0xFFFFFFFF, 结果取反) — 和 zlib.crc32 一致
  */
static uint32_t crc32_update(uint32_t crc, const uint8_t *p, uint32_t len)
{
  for (uint32_t i = 0; i < len; i++)
  {
    crc ^= p[i];
    for (uint32_t b = 0; b < 8u; b++)
    {
      if ((crc & 1u) != 0u)
      {
        crc = (crc >> 1) ^ 0xEDB88320u;
      }
      else
      {
        crc >>= 1;
      }
    }
  }

  return crc;
}

/**
  * @brief  清 flash 错误标志
  */
static void flash_clear_errors(void)
{
  __HAL_FLASH_CLEAR_FLAG(FLASH_FLAG_ALL_ERRORS_BANK1);
  __HAL_FLASH_CLEAR_FLAG(FLASH_FLAG_ALL_ERRORS_BANK2);
}

/**
  * @brief  烧写一个 32 字节 flash word
  *
  *  不用 HAL_FLASH_Program: H7 的 HAL 是按地址区间选 bank 寄存器
  *  (0x080xxxxx -> CR1, 0x081xxxxx -> CR2), 但开了 SWAP_BANK 之后
  *  物理 bank 和地址区间是反的, 会选错 bank 导致 PGSERR。这里按
  *  s_ctx.bank(物理 bank) 自己置 PG 位, 地址仍然写 0x08100000 窗口.
  */
static int program_word(uint32_t addr, uint8_t *data)
{
  volatile uint32_t *dst = (volatile uint32_t *)(uintptr_t)addr;
  const uint32_t    *src = (const uint32_t *)(const void *)data;
  uint32_t bsy_flag = (s_ctx.bank == FLASH_BANK_1) ? FLASH_FLAG_QW_BANK1 : FLASH_FLAG_QW_BANK2;
  uint32_t t0;

  flash_clear_errors();

  if (s_ctx.bank == FLASH_BANK_1)
  {
    SET_BIT(FLASH->CR1, FLASH_CR_PG);
  }
  else
  {
    SET_BIT(FLASH->CR2, FLASH_CR_PG);
  }

  __ISB();
  __DSB();

  for (uint32_t i = 0u; i < 8u; i++)
  {
    dst[i] = src[i];
  }

  __ISB();
  __DSB();

  t0 = HAL_GetTick();

  while (__HAL_FLASH_GET_FLAG(bsy_flag))
  {
    if ((HAL_GetTick() - t0) > 50u)   /* 50ms 足够一个 flash word */
    {
      if (s_ctx.bank == FLASH_BANK_1) { CLEAR_BIT(FLASH->CR1, FLASH_CR_PG); }
      else                             { CLEAR_BIT(FLASH->CR2, FLASH_CR_PG); }
      return -1;
    }
  }

  {
    uint32_t err = (s_ctx.bank == FLASH_BANK_1)
                   ? (FLASH->SR1 & FLASH_FLAG_ALL_ERRORS_BANK1)
                   : (FLASH->SR2 & (FLASH_FLAG_ALL_ERRORS_BANK2 & 0x7FFFFFFFU));

    if (err != 0u)
    {
      __HAL_FLASH_CLEAR_FLAG(err);
      if (s_ctx.bank == FLASH_BANK_1) { CLEAR_BIT(FLASH->CR1, FLASH_CR_PG); }
      else                             { CLEAR_BIT(FLASH->CR2, FLASH_CR_PG); }
      return -1;
    }
  }

  if (s_ctx.bank == FLASH_BANK_1)
  {
    CLEAR_BIT(FLASH->CR1, FLASH_CR_PG);
  }
  else
  {
    CLEAR_BIT(FLASH->CR2, FLASH_CR_PG);
  }

  return 0;
}

/* -------------------------------------------------------------------------- */

void update_begin(uint32_t total_size, uint32_t crc32_expect)
{
  FLASH_EraseInitTypeDef er;
  uint32_t               sector_error = 0U;
  uint32_t               nb_sectors;

  memset(&s_ctx, 0, sizeof(s_ctx));

  s_ctx.active       = 1u;
  s_ctx.size         = total_size;
  s_ctx.crc_expected = crc32_expect;
  s_ctx.crc          = 0xFFFFFFFFu;

  if ((total_size == 0u) || (total_size > UPD_BANK_SIZE))
  {
    s_ctx.err = 1u;
    return;
  }

  /* 目标永远是 0x08100000 那个"另一个 bank"。
   * 注意: STM32H7 的 FLASH bank 编号是跟着 SWAP_BANK 走的 —— 不管 swap 开没开,
   * FLASH_BANK_1 永远是 0x08000000 那边(正在跑的), FLASH_BANK_2 是 0x08100000 那边。
   * 之前按 swap 去选 bank, swap=1 时把正在运行的 bank 擦了, 一升级就死机。 */
  s_ctx.bank = FLASH_BANK_2;

  if (HAL_FLASH_Unlock() != HAL_OK)
  {
    s_ctx.err = 2u;
    return;
  }

  /* 选项字节寄存器也要解锁 (OPTLOCK), 否则 OBProgram 的写入会被忽略 */
  (void)HAL_FLASH_OB_Unlock();

  flash_clear_errors();

  nb_sectors = (total_size + UPD_SECTOR_SIZE - 1u) / UPD_SECTOR_SIZE;

  memset(&er, 0, sizeof(er));
  er.TypeErase    = FLASH_TYPEERASE_SECTORS;
  er.Banks        = s_ctx.bank;
  er.Sector       = 0U;
  er.NbSectors    = nb_sectors;
  er.VoltageRange = FLASH_VOLTAGE_RANGE_3;

  if (HAL_FLASHEx_Erase(&er, &sector_error) != HAL_OK)
  {
    s_ctx.err = 3u;
    HAL_FLASH_Lock();
  }
}

int update_feed(const uint8_t *data, uint32_t len)
{
  if ((s_ctx.active == 0u) || (s_ctx.err != 0u))
  {
    return -1;
  }

  for (uint32_t i = 0u; i < len; i++)
  {
    if (s_ctx.received >= s_ctx.size)
    {
      break;                               /* 多余的字节丢弃 */
    }

    s_ctx.word[s_ctx.word_len++] = data[i];
    s_ctx.crc = crc32_update(s_ctx.crc, &data[i], 1u);
    s_ctx.received++;

    if (s_ctx.word_len >= UPD_WORD_SIZE)
    {
      uint32_t addr = UPD_BANK_BASE + (s_ctx.received - UPD_WORD_SIZE);

      if (program_word(addr, s_ctx.word) != 0)
      {
        s_ctx.err = 4u;
        HAL_FLASH_Lock();
        return -1;
      }

      s_ctx.word_len = 0u;
    }
  }


  return (s_ctx.received >= s_ctx.size) ? 1 : 0;
}

int update_finish(void)
{
  FLASH_OBProgramInitTypeDef ob;
  uint32_t                   crc;

  if ((s_ctx.active == 0u) || (s_ctx.err != 0u))
  {
    s_ctx.active = 0u;
    return -1;
  }

  /* 尾部不足 32 字节: 用 0xFF 补齐再写 */
  if (s_ctx.word_len != 0u)
  {
    uint32_t addr;

    for (uint32_t i = s_ctx.word_len; i < UPD_WORD_SIZE; i++)
    {
      s_ctx.word[i] = 0xFFu;
    }

    addr = UPD_BANK_BASE + (s_ctx.received - s_ctx.word_len);

    if (program_word(addr, s_ctx.word) != 0)
    {
      s_ctx.err = 5u;
      HAL_FLASH_Lock();
      s_ctx.active = 0u;
      return -1;
    }
  }

  crc = s_ctx.crc ^ 0xFFFFFFFFu;

  if (crc != s_ctx.crc_expected)
  {
    HAL_FLASH_Lock();
    s_ctx.active = 0u;
    return -1;
  }

  /* 翻转 swap 选项位, 下次复位从新 bank 启动 */
  memset(&ob, 0, sizeof(ob));
  HAL_FLASHEx_OBGetConfig(&ob);

  ob.OptionType = OPTIONBYTE_USER;
  ob.USERType   = OB_USER_SWAP_BANK;
  ob.USERConfig ^= FLASH_OPTSR_SWAP_BANK_OPT;

  if (HAL_FLASHEx_OBProgram(&ob) != HAL_OK)
  {
    HAL_FLASH_Lock();
    s_ctx.active = 0u;
    return -1;
  }

  s_ctx.active = 0u;

  (void)HAL_FLASH_OB_Launch();  /* 启动选项字节重载 (正常会自动复位) */
  NVIC_SystemReset();           /* 保险: 没自动复位就手动复位 */

  return 0;
}

uint8_t update_active(void)
{
  return s_ctx.active;
}

uint8_t update_failed(void)
{
  return s_ctx.err;
}

uint32_t update_received(void)
{
  return s_ctx.received;
}
