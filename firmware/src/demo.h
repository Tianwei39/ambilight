/**
  ******************************************************************************
  * @file    demo.h
  * @brief   无数据时的自动演示 (彩虹渐变 + 流光)
  *
  *  超过 DEMO_TIMEOUT_MS (2 秒) 没收到有效帧, 就跑一个自娱自乐的动画,
  *  这样没有 PC 端程序也能看出灯带效果.
  ******************************************************************************
  */

#ifndef __DEMO_H
#define __DEMO_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include <stdint.h>

/* Exported constants --------------------------------------------------------*/

#define DEMO_TIMEOUT_MS   2000u   /* 2 秒无帧 -> 进 demo */
#define DEMO_FRAME_MS     20u     /* demo 刷新周期 (50fps) */
#define DEMO_OFF_MS       180000u /* 3 分钟无有效帧 -> 关灯静默 */
#define DEMO_FLOW_LEN     24u     /* 流光拖尾长度 (颗) */

/* Exported functions --------------------------------------------------------*/

/**
  * @brief  初始化, 从当前时刻开始计时
  */
void demo_init(void);

/**
  * @brief  收到有效帧时调用, 重新计时并停掉 demo
  */
void demo_note_frame(void);

/**
  * @brief  主循环里调用: 无数据且灯带空闲时渲染一帧 demo
  */
void demo_tick(void);

#ifdef __cplusplus
}
#endif

#endif /* __DEMO_H */
