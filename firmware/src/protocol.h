/**
  ******************************************************************************
  * @file    protocol.h
  * @brief   PC -> MCU 帧解析 (0xA5 | len_lo len_hi | payload | crc8 | 0x5A)
  *
  *  帧格式:
  *    +------+--------+--------+-------------------+------+------+
  *    | 0xA5 | len_lo | len_hi | payload (len 字节)| crc8 | 0x5A |
  *    +------+--------+--------+-------------------+------+------+
  *
  *    len     : payload 长度, 小端
  *              = 1056 (2 * 176 * 3) -> 灯带数据帧
  *              1..16                 -> 命令帧 (payload[0] = 命令号)
  *    payload : 数据帧 = 先 CH_A(176 颗 RGB) 后 CH_B(176 颗 RGB)
  *              命令帧 = [cmd, args...]
  *    crc8    : 对 len_lo, len_hi, payload 依次计算
  *              多项式 0x07, 初值 0x00, 不反射, 结果不取反 (CRC-8/ATM 同款)
  *    0x5A    : 帧尾
  *
  *  用法:
  *    收到串口字节就丢进 proto_feed():
  *      返回 1 -> 数据帧, payload 已写进构造时传入的缓冲区 (灯带 RGB)
  *      返回 2 -> 命令帧, 用 proto_take_cmd() 取走命令内容
  ******************************************************************************
  */

#ifndef __PROTOCOL_H
#define __PROTOCOL_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include <stdint.h>

/* Exported constants --------------------------------------------------------*/

#define PROTO_SOF               0xA5u
#define PROTO_EOF               0x5Au
#define PROTO_LEN_BYTES         2u
#define PROTO_OVERHEAD          5u    /* SOF + 2*len + CRC + EOF */
#define PROTO_CMD_MAX           16u   /* 命令帧 payload 最大长度 */

/* 命令号 */
#define PROTO_CMD_UPDATE        0x01u /* [0x01, size(4LE), crc32(4LE)] 进入在线升级 */
#define PROTO_CMD_INFO          0x02u /* 查询固件版本 / bank swap 状态 */
#define PROTO_CMD_OUTPUT        0x03u /* [0x03, on] 1=正常输出, 0=关灯静默(清空灯带并忽略数据帧) */

/* 解析状态 */
#define PROTO_ST_WAIT_SOF       0u
#define PROTO_ST_LEN_LO         1u
#define PROTO_ST_LEN_HI         2u
#define PROTO_ST_PAYLOAD        3u
#define PROTO_ST_CRC            4u
#define PROTO_ST_EOF            5u

/* Exported types ------------------------------------------------------------*/

typedef struct
{
  uint8_t  state;        /* 当前解析状态 */
  uint16_t len;          /* 本帧 payload 长度 */
  uint16_t idx;          /* 已收 payload 字节数 */
  uint16_t expect;       /* 期望长度 (= 缓冲区大小) */
  uint16_t buf_size;     /* 缓冲区大小 */
  uint8_t  crc_calc;     /* 累计 CRC */
  uint8_t  crc_recv;     /* 帧里带的 CRC */
  uint8_t *buf;          /* 数据帧 payload 目标缓冲区 */
  uint8_t  is_cmd;       /* 当前帧是命令帧 */
  uint8_t  cmd[PROTO_CMD_MAX]; /* 命令帧 payload */
  uint8_t  cmd_len;      /* 命令帧 payload 长度 */
  uint8_t  cmd_ready;    /* 收到一条命令, 等主循环取走 */
  uint32_t frames;       /* 成功数据帧计数 */
  uint32_t errors;       /* 出错帧计数 */
} proto_parser_t;

/* Exported functions --------------------------------------------------------*/

/**
  * @brief  初始化解析器
  * @param  p     解析器
  * @param  buf   payload 落点 (本工程 = ws2812_frame(), 1056 字节)
  * @param  size  缓冲区大小, 也就是期望的 payload 长度
  */
void proto_init(proto_parser_t *p, uint8_t *buf, uint16_t size);

/**
  * @brief  喂一个字节
  * @return 1 = 收到数据帧且校验通过 (payload 已就绪)
  *         2 = 收到命令帧且校验通过 (用 proto_take_cmd 取)
  *         0 = 继续
  */
uint8_t proto_feed(proto_parser_t *p, uint8_t byte);

/**
  * @brief  复位解析器状态 (帧接收中断后重新找帧头)
  */
void proto_reset(proto_parser_t *p);

/**
  * @brief  取走命令帧内容
  * @return 命令长度 (0 = 没有待处理命令)
  */
uint8_t proto_take_cmd(proto_parser_t *p, uint8_t *out);

/**
  * @brief  CRC8: 多项式 0x07, 初值 0x00
  */
uint8_t proto_crc8(const uint8_t *data, uint32_t len);

#ifdef __cplusplus
}
#endif

#endif /* __PROTOCOL_H */
