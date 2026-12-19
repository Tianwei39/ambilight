/**
  ******************************************************************************
  * @file    update.h
  * @brief   在线升级: 把收到的固件写入另一个 Flash bank, 校验后切换启动 bank
  *
  *  STM32H743 内部 Flash 2MB, 双 bank (各 1MB, 每扇区 128KB):
  *    bank1: 0x08000000 - 0x080FFFFF (物理 bank1)
  *    bank2: 0x08100000 - 0x081FFFFF (物理 bank2)
  *  当前运行的 bank 永远映射在 0x08000000 (启动地址),
  *  另一个 bank 永远映射在 0x08100000 —— 升级时就写 0x08100000。
  *  写完后翻转选项字节 SWAP_BANK, 下一次复位就从新 bank 启动。
  ******************************************************************************
  */

#ifndef __UPDATE_H
#define __UPDATE_H

#ifdef __cplusplus
extern "C" {
#endif

#include <stdint.h>

/** 开始升级: 擦除目标 bank, 记录镜像长度和期望的 CRC32 */
void update_begin(uint32_t total_size, uint32_t crc32_expect);

/** 喂入镜像字节; 返回 1 表示已收满 */
int  update_feed(const uint8_t *data, uint32_t len);

/** 收满后调用: 校验 CRC32, 通过则切换启动 bank 并复位; 失败返回 -1 */
int  update_finish(void);

/** 是否处于升级中 */
uint8_t update_active(void);

/** 是否出错 (擦除/编程/校验失败) */
uint8_t update_failed(void);

/** 已接收字节数 */
uint32_t update_received(void);

#ifdef __cplusplus
}
#endif

#endif /* __UPDATE_H */
