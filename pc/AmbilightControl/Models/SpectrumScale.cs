namespace AmbilightControl.Models;

/// <summary>频谱频段在频率轴上的分布方式。</summary>
public enum SpectrumScale
{
    /// <summary>对数分布：低频段窄、高频段宽。</summary>
    Logarithmic = 0,

    /// <summary>线性分布：每段频率宽度相同。</summary>
    Linear = 1,
}
