namespace AmbilightControl.Services;

/// <summary>频谱参数的显示文案（频率格式化、自适应提示）。</summary>
public static class SpectrumText
{
    public static string FormatFrequency(double hz)
        => hz >= 1000.0 ? $"{hz / 1000.0:0.##} kHz" : $"{hz:0.#} Hz";

    public static string FormatRange(double minHz, double maxHz)
        => FormatFrequency(minHz) + "–" + FormatFrequency(maxHz);

    /// <summary>
    /// 生成频段映射的提示：最小频段受 bin 宽限制、频段数被迫减少、最高频受 Nyquist 限制等。
    /// </summary>
    public static string BuildHint(
        int effectiveBandCount,
        int requestedBandCount,
        double minHz,
        double maxHz,
        double effectiveMinHz,
        double effectiveMaxHz,
        double maxUsableHz,
        double binWidthHz)
    {
        var parts = new List<string>();

        if (effectiveBandCount < requestedBandCount)
        {
            parts.Add($"当前分辨率仅够分成 {effectiveBandCount} 段（配置 {requestedBandCount} 段），请提高 FFT 点数或降低频段数");
        }

        if (effectiveMinHz > minHz + 0.5)
        {
            parts.Add($"最低有效频点约 {effectiveMinHz:0.#} Hz（配置 {minHz:0.#} Hz，受 bin 宽 {binWidthHz:0.##} Hz 限制）");
        }

        if (maxHz > maxUsableHz + 0.5)
        {
            parts.Add($"最高有效频点约 {effectiveMaxHz:0.#} Hz（配置 {maxHz:0.#} Hz，受采样率/Nyquist 限制）");
        }

        if (parts.Count == 0)
        {
            parts.Add("频段按 FFT bin 划分，每个频段至少覆盖 1 个 bin");
        }
        else
        {
            parts.Add("需要更细的低频分辨率时请提高 FFT 点数或降低采样率");
        }

        return string.Join("；", parts);
    }
}
