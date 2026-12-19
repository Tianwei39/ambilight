namespace AmbilightControl.Models;

/// <summary>一次音频分析结果：可变段数的频谱、总电平、低频能量与节拍标记。</summary>
public sealed class AudioSpectrum
{
    /// <summary>未指定时的默认频段数。</summary>
    public const int DefaultBandCount = 32;

    public AudioSpectrum(int bandCount = DefaultBandCount)
    {
        if (bandCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bandCount));
        }

        Bands = new float[bandCount];
    }

    public int BandCount => Bands.Length;

    public float[] Bands { get; }

    /// <summary>总电平，0..1。</summary>
    public float Level { get; set; }

    /// <summary>低频能量，0..1。</summary>
    public float Bass { get; set; }

    /// <summary>本帧是否检测到节拍。</summary>
    public bool Beat { get; set; }

    public float BeatStrength { get; set; }

    /// <summary>T1：音频回调拿到这批数据时的 Stopwatch 时间戳。</summary>
    public long CapturedTimestamp { get; set; }

    /// <summary>T2：对应 FFT/频谱分析完成时的 Stopwatch 时间戳。</summary>
    public long AnalyzedTimestamp { get; set; }

    public AudioSpectrum Clone()
    {
        var copy = new AudioSpectrum(Bands.Length)
        {
            Level = Level,
            Bass = Bass,
            Beat = Beat,
            BeatStrength = BeatStrength,
            CapturedTimestamp = CapturedTimestamp,
            AnalyzedTimestamp = AnalyzedTimestamp,
        };

        Bands.CopyTo(copy.Bands, 0);
        return copy;
    }
}
