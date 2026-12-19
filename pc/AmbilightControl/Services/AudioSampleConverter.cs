using NAudio.Wave;

namespace AmbilightControl.Services;

/// <summary>
/// 把 WASAPI 回调交来的字节流统一成单声道 float（-1..1）。
/// 支持 32-bit IEEE float（含 Extensible）、16/24/32-bit PCM，单声道/多声道都按均值混成单声道。
/// </summary>
public static class AudioSampleConverter
{
    /// <summary>
    /// 解码一块音频。返回 false 时 error 给出不支持的原因；buffer 为空等无数据情形返回 true 且 frames=0。
    /// </summary>
    public static bool TryConvertToMono(
        byte[] buffer,
        int bytesRecorded,
        WaveFormat format,
        float[] destination,
        out int frames,
        out string? error)
    {
        frames = 0;
        error = null;

        if (format is null)
        {
            error = "音频格式为空";
            return false;
        }

        if (buffer is null || bytesRecorded <= 0)
        {
            return true;
        }

        int channels = format.Channels;
        int blockAlign = format.BlockAlign;
        if (channels <= 0 || blockAlign <= 0)
        {
            error = "音频格式无效";
            return false;
        }

        int usable = Math.Min(bytesRecorded, buffer.Length);
        int frameCount = usable / blockAlign;
        if (frameCount <= 0)
        {
            return true;
        }

        if (destination.Length < frameCount)
        {
            error = "解码缓冲区不足";
            return false;
        }

        int bits = format.BitsPerSample;

        if (bits == 32 && (format.Encoding == WaveFormatEncoding.IeeeFloat || format.Encoding == WaveFormatEncoding.Extensible))
        {
            for (int frame = 0; frame < frameCount; frame++)
            {
                int offset = frame * blockAlign;
                float sum = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    sum += BitConverter.ToSingle(buffer, offset + (channel * 4));
                }

                destination[frame] = sum / channels;
            }
        }
        else if (bits == 16 && format.Encoding == WaveFormatEncoding.Pcm)
        {
            for (int frame = 0; frame < frameCount; frame++)
            {
                int offset = frame * blockAlign;
                float sum = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    sum += BitConverter.ToInt16(buffer, offset + (channel * 2)) / 32768f;
                }

                destination[frame] = sum / channels;
            }
        }
        else if (bits == 24 && format.Encoding == WaveFormatEncoding.Pcm)
        {
            for (int frame = 0; frame < frameCount; frame++)
            {
                int offset = frame * blockAlign;
                float sum = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    int sampleOffset = offset + (channel * 3);
                    int value = buffer[sampleOffset] | (buffer[sampleOffset + 1] << 8) | (buffer[sampleOffset + 2] << 16);
                    if ((value & 0x800000) != 0)
                    {
                        value |= unchecked((int)0xFF000000);
                    }

                    sum += value / 8388608f;
                }

                destination[frame] = sum / channels;
            }
        }
        else if (bits == 32 && format.Encoding == WaveFormatEncoding.Pcm)
        {
            for (int frame = 0; frame < frameCount; frame++)
            {
                int offset = frame * blockAlign;
                float sum = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    sum += BitConverter.ToInt32(buffer, offset + (channel * 4)) / 2147483648f;
                }

                destination[frame] = sum / channels;
            }
        }
        else
        {
            error = $"不支持的音频格式：{format.Encoding} / {bits} bit";
            return false;
        }

        frames = frameCount;
        return true;
    }
}
