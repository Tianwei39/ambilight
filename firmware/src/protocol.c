/**
  ******************************************************************************
  * @file    protocol.c
  * @brief   帧解析 + CRC8
  ******************************************************************************
  */

/* Includes ------------------------------------------------------------------*/
#include "protocol.h"

#include <stddef.h>   /* NULL */
#include <string.h>

/* Private functions ---------------------------------------------------------*/

/**
  * @brief  CRC8 单字节更新 (poly 0x07, MSB first, 不反射)
  */
static uint8_t crc8_update(uint8_t crc, uint8_t byte)
{
  crc ^= byte;

  for (uint8_t i = 0; i < 8u; i++)
  {
    if ((crc & 0x80u) != 0u)
    {
      crc = (uint8_t)((crc << 1) ^ 0x07u);
    }
    else
    {
      crc = (uint8_t)(crc << 1);
    }
  }

  return crc;
}

/* Exported functions --------------------------------------------------------*/

/**
  * @brief  CRC8: 多项式 0x07, 初值 0x00, 不反射, 不取反
  */
uint8_t proto_crc8(const uint8_t *data, uint32_t len)
{
  uint8_t crc = 0x00u;

  for (uint32_t i = 0; i < len; i++)
  {
    crc = crc8_update(crc, data[i]);
  }

  return crc;
}

/**
  * @brief  初始化解析器
  */
void proto_init(proto_parser_t *p, uint8_t *buf, uint16_t size)
{
  p->state     = PROTO_ST_WAIT_SOF;
  p->len       = 0u;
  p->idx       = 0u;
  p->expect    = size;
  p->buf_size  = size;
  p->crc_calc  = 0u;
  p->crc_recv  = 0u;
  p->buf       = buf;
  p->is_cmd    = 0u;
  p->cmd_len   = 0u;
  p->cmd_ready = 0u;
  p->frames    = 0u;
  p->errors    = 0u;
  memset(p->cmd, 0, sizeof(p->cmd));
}

/**
  * @brief  喂一个字节, 状态机推进
  *
  *  长度不对 / 帧尾不对 / CRC 不对 -> 丢弃并回到找帧头状态,
  *  因为总是从 0xA5 重新同步, 不会卡死.
  */
uint8_t proto_feed(proto_parser_t *p, uint8_t byte)
{
  switch (p->state)
  {
    case PROTO_ST_WAIT_SOF:
      if (byte == PROTO_SOF)
      {
        p->state    = PROTO_ST_LEN_LO;
        p->crc_calc = 0u;
        p->len      = 0u;
        p->idx      = 0u;
      }
      break;

    case PROTO_ST_LEN_LO:
      p->len      = byte;
      p->crc_calc = crc8_update(0u, byte);
      p->state    = PROTO_ST_LEN_HI;
      break;

    case PROTO_ST_LEN_HI:
      p->len     |= (uint16_t)((uint16_t)byte << 8);
      p->crc_calc = crc8_update(p->crc_calc, byte);

      if (p->len == 0u)
      {
        p->errors++;
        p->state = PROTO_ST_WAIT_SOF;
      }
      else if (p->len == p->expect)          /* 灯带数据帧 */
      {
        p->is_cmd = 0u;
        p->idx    = 0u;
        p->state  = PROTO_ST_PAYLOAD;
      }
      else if (p->len <= PROTO_CMD_MAX)      /* 命令帧 */
      {
        p->is_cmd  = 1u;
        p->cmd_len = (uint8_t)p->len;
        p->idx     = 0u;
        p->state   = PROTO_ST_PAYLOAD;
      }
      else                                   /* 其它长度整帧丢弃 */
      {
        p->errors++;
        p->state = PROTO_ST_WAIT_SOF;
      }
      break;

    case PROTO_ST_PAYLOAD:
      if (p->is_cmd != 0u)
      {
        p->cmd[p->idx] = byte;
      }
      else if (p->buf != NULL)
      {
        p->buf[p->idx] = byte;
      }
      p->idx++;
      p->crc_calc = crc8_update(p->crc_calc, byte);

      if (p->idx >= p->len)
      {
        p->state = PROTO_ST_CRC;
      }
      break;

    case PROTO_ST_CRC:
      p->crc_recv = byte;
      p->state    = PROTO_ST_EOF;
      break;

    case PROTO_ST_EOF:
      p->state = PROTO_ST_WAIT_SOF;
      if ((byte == PROTO_EOF) && (p->crc_recv == p->crc_calc))
      {
        if (p->is_cmd != 0u)
        {
          p->cmd_ready = 1u;
          return 2u;
        }

        p->frames++;
        return 1u;
      }
      p->errors++;
      break;

    default:
      p->state = PROTO_ST_WAIT_SOF;
      break;
  }

  return 0u;
}

/**
  * @brief  复位解析器状态 (丢弃没接收完的半帧)
  */
void proto_reset(proto_parser_t *p)
{
  p->state    = PROTO_ST_WAIT_SOF;
  p->len      = 0u;
  p->idx      = 0u;
  p->crc_calc = 0u;
  p->crc_recv = 0u;
  p->is_cmd   = 0u;
  p->cmd_ready = 0u;
}

/**
  * @brief  取走命令帧内容
  */
uint8_t proto_take_cmd(proto_parser_t *p, uint8_t *out)
{
  uint8_t len = 0u;

  if (p->cmd_ready != 0u)
  {
    len = p->cmd_len;

    if (out != NULL)
    {
      memcpy(out, p->cmd, len);
    }

    p->cmd_ready = 0u;
  }

  return len;
}
