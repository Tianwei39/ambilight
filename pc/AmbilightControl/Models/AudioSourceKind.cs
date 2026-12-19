namespace AmbilightControl.Models;

/// <summary>声音采集音源：系统输出回环、麦克风，或两者混合后的单声道流。</summary>
public enum AudioSourceKind
{
    /// <summary>WASAPI 系统回环（抓系统播放的声音）。</summary>
    Loopback = 0,

    /// <summary>WASAPI 录音设备（默认自动优先匹配名称含 EM-01 的测量麦克风）。</summary>
    Microphone = 1,

    /// <summary>回环与麦克风同时采集，按时间对齐后平均混合成单声道再分析。</summary>
    Mix = 2,
}
