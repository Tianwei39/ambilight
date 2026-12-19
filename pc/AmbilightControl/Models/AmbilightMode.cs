namespace AmbilightControl.Models;

/// <summary>氛围灯工作模式。</summary>
public enum AmbilightMode
{
    /// <summary>仅屏幕取色。</summary>
    Screen = 0,

    /// <summary>仅声音频谱。</summary>
    Sound = 1,

    /// <summary>屏幕取色 + 声音律动混合。</summary>
    Mixed = 2,

    /// <summary>自动：放视频 → 屏幕取色；放音乐 → 频谱；否则 → 麦克风总电平。</summary>
    Auto = 3,

    /// <summary>麦克风总电平竖条（左自下而上、右自上而下，青→紫→红）。</summary>
    Microphone = 4,

    /// <summary>整条低亮度呼吸灯（亮度呼吸 + 色相轮换）。</summary>
    Breath = 5,
}
