using System.Diagnostics;
using System.Text;
using AmbilightControl.Models;
using AmbilightControl.Services;
using NAudio.Wave;

namespace AmbilightControl.Tools;

/// <summary>
/// 前端声音流水线自检（不初始化 WPF，Session 0 也能跑）：
/// 合成音频块 → FFT/频谱 → 效果映射/组帧 → 交给串口（模拟），统计 T1→T2 / T2→T3 / T1→T3。
/// 同时校验格式转换、按实际采样率计算 bin、FFT 点数即时切换与无音频端点时的降级。
/// </summary>
public static class LatencySelfTest
{
    public static string Run()
    {
        var log = new StringBuilder();
        log.AppendLine("AmbilightControl 前端声音流水线 / 延时自检（合成数据）");
        log.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        log.AppendLine("口径：T1 音频回调拿到数据 → T2 FFT 完成 → T3 帧交给串口；不含串口传输、固件 5.6ms 与 LED 输出。");
        log.AppendLine();

        bool pass = true;
        pass &= TestFormatConversion(log);
        pass &= TestLargeBlock(log);
        pass &= TestFrequencyBinning(log);
        pass &= TestLowFrequencyMapping(log);
        pass &= TestFftSwitch(log);
        pass &= TestSyntheticPipeline(log);
        pass &= TestDeviceDegradation(log);

        log.AppendLine();
        log.AppendLine("RESULT: " + (pass ? "PASS" : "FAIL"));
        string path = Path.Combine(Path.GetTempPath(), "AmbilightControl-latencytest.log");
        File.WriteAllText(path, log.ToString());
        Console.WriteLine(log.ToString());
        return path;
    }

    private static bool TestFormatConversion(StringBuilder log)
    {
        bool pass = true;
        const int frames = 100;

        var floatFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        byte[] floatBuffer = new byte[frames * floatFormat.BlockAlign];
        for (int i = 0; i < frames; i++)
        {
            BitConverter.GetBytes(0.5f).CopyTo(floatBuffer, i * 8);
            BitConverter.GetBytes(0.25f).CopyTo(floatBuffer, (i * 8) + 4);
        }

        var mono = new float[frames];
        bool ok = AudioSampleConverter.TryConvertToMono(floatBuffer, floatBuffer.Length, floatFormat, mono, out int count, out string? error);
        pass &= ok && count == frames && Math.Abs(mono[frames - 1] - 0.375f) < 0.001f;
        float float32Value = mono[frames - 1];

        var pcm16 = new WaveFormat(48000, 16, 1);
        byte[] pcm16Buffer = new byte[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            BitConverter.GetBytes((short)16384).CopyTo(pcm16Buffer, i * 2);
        }

        ok = AudioSampleConverter.TryConvertToMono(pcm16Buffer, pcm16Buffer.Length, pcm16, mono, out count, out error);
        pass &= ok && count == frames && Math.Abs(mono[frames - 1] - 0.5f) < 0.001f;

        var pcm24 = new WaveFormat(48000, 24, 2);
        byte[] pcm24Buffer = new byte[frames * 6];
        for (int i = 0; i < frames; i++)
        {
            int offset = i * 6;
            pcm24Buffer[offset] = 0x00;
            pcm24Buffer[offset + 1] = 0x00;
            pcm24Buffer[offset + 2] = 0x40; // +0.5
            pcm24Buffer[offset + 3] = 0x00;
            pcm24Buffer[offset + 4] = 0x00;
            pcm24Buffer[offset + 5] = 0xE0; // -0.25
        }

        ok = AudioSampleConverter.TryConvertToMono(pcm24Buffer, pcm24Buffer.Length, pcm24, mono, out count, out error);
        pass &= ok && count == frames && Math.Abs(mono[frames - 1] - 0.125f) < 0.001f;

        var pcm32 = new WaveFormat(48000, 32, 2);
        byte[] pcm32Buffer = new byte[frames * 8];
        for (int i = 0; i < frames; i++)
        {
            BitConverter.GetBytes(1073741824).CopyTo(pcm32Buffer, i * 8);          // +0.5
            BitConverter.GetBytes(-536870912).CopyTo(pcm32Buffer, (i * 8) + 4);  // -0.25
        }

        ok = AudioSampleConverter.TryConvertToMono(pcm32Buffer, pcm32Buffer.Length, pcm32, mono, out count, out error);
        pass &= ok && count == frames && Math.Abs(mono[frames - 1] - 0.125f) < 0.001f;

        var pcm8 = new WaveFormat(8000, 8, 1);
        bool unsupported = AudioSampleConverter.TryConvertToMono(new byte[10], 10, pcm8, new float[10], out _, out string? unsupportedError);
        pass &= !unsupported && unsupportedError is not null;

        log.AppendLine($"格式转换（单声道/立体声）：float32 立体声平均→{Math.Round(float32Value, 3)}、PCM16 单声道、PCM24 立体声、PCM32 立体声均通过；8-bit 不支持会报错 = {(pass ? "✔" : "✘")}");
        return pass;
    }

    private static bool TestLargeBlock(StringBuilder log)
    {
        bool pass = true;
        const int frames = 100_000;
        WaveFormat format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        byte[] bytes = new byte[frames * format.BlockAlign];
        for (int i = 0; i < frames; i++)
        {
            BitConverter.GetBytes(0.25f).CopyTo(bytes, i * 8);
            BitConverter.GetBytes(0.75f).CopyTo(bytes, (i * 8) + 4);
        }

        var mono = new float[frames];
        bool decoded = AudioSampleConverter.TryConvertToMono(bytes, bytes.Length, format, mono, out int count, out string? error);
        pass &= decoded && count == frames && Math.Abs(mono[frames - 1] - 0.5f) < 0.001f;

        var analyzer = new AudioSpectrumAnalyzer();
        analyzer.ConfigureStream(48000);
        analyzer.FftSize = 2048;
        var bigBlock = new float[48000];
        for (int i = 0; i < bigBlock.Length; i++)
        {
            bigBlock[i] = (float)(0.4 * Math.Sin(2.0 * Math.PI * 440.0 * i / 48000.0));
        }

        analyzer.Push(bigBlock, Stopwatch.GetTimestamp());
        bool hasSpectrum = analyzer.TryGetLatest(out AudioSpectrum? spectrum) && spectrum is not null;
        pass &= hasSpectrum;

        log.AppendLine($"大块处理：float32 立体声 {frames} 帧（{bytes.Length} 字节）解码通过；48,000 帧单块送入分析器并产出频谱 = {(pass ? "✔" : "✘")}");

        if (!decoded && error is not null)
        {
            log.AppendLine("  解码错误：" + error);
        }

        return pass;
    }

    private static bool TestFrequencyBinning(StringBuilder log)
    {
        bool binPass = true;
        (int Rate, int Fft, int Expected)[] cases =
        {
            (48000, 2048, 43),
            (44100, 2048, 46),
            (48000, 1024, 21),
            (44100, 1024, 23),
            (32000, 512, 16),
            (16000, 512, 32),
        };

        var parts = new List<string>();
        foreach ((int rate, int fft, int expected) in cases)
        {
            int bin = AudioSpectrumAnalyzer.FrequencyToBin(1000.0, fft, rate);
            binPass &= bin == expected;
            parts.Add($"{rate / 1000.0:F1}k/{fft}→{bin}");
        }

        log.AppendLine("1000 Hz 对应 bin（按实际采样率）：" + string.Join("，", parts) + " = " + (binPass ? "✔" : "✘"));

        bool bandPass = true;

        (int Rate, int Fft)[] bandCases =
        {
            (48000, 2048),
            (44100, 2048),
            (44100, 1024),
            (48000, 512),
        };

        var bandParts = new List<string>();
        foreach ((int rate, int fft) in bandCases)
        {
            var analyzer = new AudioSpectrumAnalyzer();
            analyzer.ConfigureStream(rate);
            analyzer.FftSize = fft;
            analyzer.TryGetBandForFrequency(1000.0, out int expectedBand);

            var block = new float[rate / 100];
            int total = 0;
            for (int b = 0; b < 100; b++)
            {
                for (int i = 0; i < block.Length; i++, total++)
                {
                    block[i] = (float)(0.5 * Math.Sin(2.0 * Math.PI * 1000.0 * total / rate));
                }

                analyzer.Push(block, Stopwatch.GetTimestamp());
            }

            analyzer.TryGetLatest(out AudioSpectrum? spectrum);
            int dominant = -1;
            if (spectrum is not null)
            {
                float max = -1f;
                for (int b = 0; b < spectrum.Bands.Length; b++)
                {
                    if (spectrum.Bands[b] > max)
                    {
                        max = spectrum.Bands[b];
                        dominant = b;
                    }
                }
            }

            bool bandOk = spectrum is not null && expectedBand >= 0 && Math.Abs(dominant - expectedBand) <= 1;
            bandPass &= bandOk;
            bandParts.Add($"{rate / 1000.0:F1}k/{fft}→{dominant}(期望{expectedBand})");
        }

        log.AppendLine("1 kHz 正弦主频段（默认 32 段对数频谱）：" + string.Join("，", bandParts) + " = " + (bandPass ? "✔" : "✘"));
        return binPass && bandPass;
    }

    private static bool TestLowFrequencyMapping(StringBuilder log)
    {
        bool pass = true;
        double[] frequencies = { 60.0, 100.0, 200.0 };
        int[] fftSizes = { 2048, 1024, 512 };

        foreach (int fft in fftSizes)
        {
            var dominantBands = new List<int>();
            var dominantValues = new List<float>();
            var mappedBands = new List<int>();
            var mappedValues = new List<float>();

            foreach (double frequency in frequencies)
            {
                var analyzer = new AudioSpectrumAnalyzer();
                analyzer.ConfigureStream(48000);
                analyzer.FftSize = fft;
                analyzer.TryGetBandForFrequency(frequency, out int mappedBand);
                mappedBands.Add(mappedBand);

                var block = new float[480];
                int total = 0;
                for (int b = 0; b < 100; b++)
                {
                    for (int i = 0; i < block.Length; i++, total++)
                    {
                        // 用较小幅度避免 dB 映射饱和到 1.0，才能看出频段读数差异。
                        block[i] = (float)(0.02 * Math.Sin(2.0 * Math.PI * frequency * total / 48000.0));
                    }

                    analyzer.Push(block, Stopwatch.GetTimestamp());
                }

                analyzer.TryGetLatest(out AudioSpectrum? spectrum);
                int dominant = -1;
                float max = 0f;
                float mappedValue = 0f;
                if (spectrum is not null)
                {
                    max = -1f;
                    for (int b = 0; b < spectrum.Bands.Length; b++)
                    {
                        if (spectrum.Bands[b] > max)
                        {
                            max = spectrum.Bands[b];
                            dominant = b;
                        }
                    }

                    if (mappedBand >= 0 && mappedBand < spectrum.Bands.Length)
                    {
                        mappedValue = spectrum.Bands[mappedBand];
                    }
                }

                dominantBands.Add(dominant);
                dominantValues.Add(max);
                mappedValues.Add(mappedValue);
            }

            bool distinct = dominantBands.Distinct().Count() == 3;
            bool mappedDistinct = mappedBands.Distinct().Count() == 3;
            bool mappedValueDistinct = mappedValues.Distinct().Count() >= 2;
            if (fft == 2048)
            {
                pass &= distinct && mappedDistinct;
            }
            else if (fft == 1024)
            {
                pass &= mappedDistinct && mappedValueDistinct;
            }

            log.AppendLine(
                $"低频正弦映射（48k/{fft}点，bin {48000.0 / fft:0.##} Hz）：60Hz→段{mappedBands[0]}(主段{dominantBands[0]}, 映射值{mappedValues[0]:F3}, 主值{dominantValues[0]:F3})，100Hz→段{mappedBands[1]}(主段{dominantBands[1]}, 映射值{mappedValues[1]:F3}, 主值{dominantValues[1]:F3})，200Hz→段{mappedBands[2]}(主段{dominantBands[2]}, 映射值{mappedValues[2]:F3}, 主值{dominantValues[2]:F3}) → 段区分={distinct}");

            if (!distinct)
            {
                log.AppendLine("  （当前 FFT 点数下 60/100 Hz 受 bin 宽限制落入同一主段；UI 会提示提高 FFT 点数或降低采样率）");
            }
        }

        var hintAnalyzer = new AudioSpectrumAnalyzer();
        hintAnalyzer.ConfigureSpectrum(40, 16000, SpectrumScale.Logarithmic, 64, 30, 120);
        hintAnalyzer.ConfigureStream(384000);
        hintAnalyzer.FftSize = 512;
        string hint = SpectrumText.BuildHint(
            hintAnalyzer.BandCount,
            hintAnalyzer.RequestedBandCount,
            hintAnalyzer.MinFrequency,
            hintAnalyzer.MaxFrequency,
            hintAnalyzer.EffectiveMinFrequency,
            hintAnalyzer.EffectiveMaxFrequency,
            hintAnalyzer.MaxUsableFrequency,
            hintAnalyzer.BinWidthHz);
        bool hintOk = hintAnalyzer.BandCount < hintAnalyzer.RequestedBandCount
                      && hint.Contains("提高 FFT 点数", StringComparison.Ordinal);
        pass &= hintOk;
        log.AppendLine($"自适应提示（384k/512 点/配置 64 段）：实际 {hintAnalyzer.BandCount} 段、bin {hintAnalyzer.BinWidthHz:F1} Hz → {hint}（{hintOk}）");

        return pass;
    }

    private static bool TestFftSwitch(StringBuilder log)
    {
        var analyzer = new AudioSpectrumAnalyzer();
        analyzer.ConfigureStream(48000);
        int produced = 0;
        analyzer.SpectrumUpdated += (_, _) => Interlocked.Increment(ref produced);
        bool pass = true;
        var block = new float[480];

        foreach (int size in new[] { 512, 1024, 2048, 1024 })
        {
            analyzer.FftSize = size;
            pass &= analyzer.FftSize == size;
            int before = produced;
            for (int b = 0; b < 60; b++)
            {
                for (int i = 0; i < block.Length; i++)
                {
                    block[i] = (float)(0.4 * Math.Sin(2.0 * Math.PI * 440.0 * ((b * block.Length) + i) / 48000.0));
                }

                analyzer.Push(block, Stopwatch.GetTimestamp());
            }

            pass &= produced > before;
            analyzer.TryGetLatest(out AudioSpectrum? spectrum);
            pass &= spectrum is not null;
        }

        log.AppendLine($"FFT 点数即时切换 512→1024→2048→1024：持续产出频谱={(pass ? "✔" : "✘")}（累计 {produced} 帧）");
        log.AppendLine("48 kHz 下窗长/更新间隔：512→10.7/5.3 ms，1024→21.3/10.7 ms，2048→42.7/21.3 ms（窗长不计入 T1→T3）");
        return pass;
    }

    private static bool TestSyntheticPipeline(StringBuilder log)
    {
        const int sampleRate = 48000;
        const int blockSamples = 480;
        const int fftSize = 2048;

        var tracker = new LatencyTracker();
        var analyzer = new AudioSpectrumAnalyzer(tracker);
        analyzer.ConfigureStream(sampleRate);
        analyzer.FftSize = fftSize;

        using var serial = new SerialService { SimulationEnabled = true };
        var compose = new ColorFrame();
        var output = new ColorFrame();
        var previous = new ColorFrame();
        var lut = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            lut[i] = ColorMath.ApplyLevel((byte)i, 1.0, 1.0);
        }

        const double smoothing = 0.35;
        double alpha = 1.0 - smoothing;
        bool hasOutput = false;
        int spectra = 0;
        analyzer.SpectrumUpdated += (_, _) => Interlocked.Increment(ref spectra);

        var stop = new ManualResetEventSlim(false);
        Exception? audioError = null;
        var audioThread = new Thread(() =>
        {
            try
            {
                var block = new float[blockSamples];
                long start = Stopwatch.GetTimestamp();
                long producedBlocks = 0;
                while (!stop.IsSet)
                {
                    long due = start + (long)(producedBlocks * (blockSamples / (double)sampleRate) * Stopwatch.Frequency);
                    long now = Stopwatch.GetTimestamp();
                    if (now < due)
                    {
                        double remainMs = (due - now) * 1000.0 / Stopwatch.Frequency;
                        if (remainMs > 2.0)
                        {
                            Thread.Sleep((int)(remainMs - 1.0));
                        }
                        else
                        {
                            Thread.SpinWait(50);
                        }

                        continue;
                    }

                    for (int i = 0; i < blockSamples; i++)
                    {
                        double t = (producedBlocks * (double)blockSamples + i) / sampleRate;
                        double envelope = 0.55 + (0.45 * Math.Sin(2.0 * Math.PI * 2.0 * t));
                        double value = envelope * (
                            (0.55 * Math.Sin(2.0 * Math.PI * 60.0 * t))
                            + (0.30 * Math.Sin(2.0 * Math.PI * 440.0 * t))
                            + (0.25 * Math.Sin(2.0 * Math.PI * 1000.0 * t)));
                        block[i] = (float)Math.Clamp(value * 0.8, -1.0, 1.0);
                    }

                    analyzer.Push(block, Stopwatch.GetTimestamp());
                    producedBlocks++;
                }
            }
            catch (Exception ex)
            {
                audioError = ex;
            }
        })
        {
            IsBackground = true,
            Name = "LatencySelfTest Audio",
        };

        audioThread.Start();

        int frames = 0;
        long nextFrame = Stopwatch.GetTimestamp();
        long framePeriod = Math.Max(1, Stopwatch.Frequency / 60);
        long runUntil = Stopwatch.GetTimestamp() + (long)(3.0 * Stopwatch.Frequency);

        while (Stopwatch.GetTimestamp() < runUntil)
        {
            long now = Stopwatch.GetTimestamp();
            long remaining = nextFrame - now;
            if (remaining > 0)
            {
                double remainMs = remaining * 1000.0 / Stopwatch.Frequency;
                if (remainMs > 2.0)
                {
                    Thread.Sleep((int)(remainMs - 1.0));
                }
                else
                {
                    Thread.SpinWait(100);
                }

                continue;
            }

            if (analyzer.TryGetLatest(out AudioSpectrum? spectrum) && spectrum is not null)
            {
                SoundColorMapper.Render(spectrum, compose, 1.0);
                byte[] outputA = output.ChannelA;
                byte[] outputB = output.ChannelB;

                if (!hasOutput)
                {
                    for (int i = 0; i < outputA.Length; i++)
                    {
                        outputA[i] = lut[compose.ChannelA[i]];
                        outputB[i] = lut[compose.ChannelB[i]];
                    }

                    hasOutput = true;
                }
                else
                {
                    for (int i = 0; i < outputA.Length; i++)
                    {
                        int valueA = (int)Math.Round(previous.ChannelA[i] + ((compose.ChannelA[i] - previous.ChannelA[i]) * alpha));
                        int valueB = (int)Math.Round(previous.ChannelB[i] + ((compose.ChannelB[i] - previous.ChannelB[i]) * alpha));
                        outputA[i] = lut[Math.Clamp(valueA, 0, 255)];
                        outputB[i] = lut[Math.Clamp(valueB, 0, 255)];
                    }
                }

                output.Sequence++;
                previous.CopyFrom(output);

                long t3 = Stopwatch.GetTimestamp();
                serial.SendFrame(outputA, outputB);

                double framingMs = Stopwatch.GetElapsedTime(spectrum.AnalyzedTimestamp, t3).TotalMilliseconds;
                if (framingMs <= 500.0)
                {
                    tracker.RecordFraming(framingMs);
                    tracker.RecordTotal(Stopwatch.GetElapsedTime(spectrum.CapturedTimestamp, t3).TotalMilliseconds);
                }

                frames++;
            }

            nextFrame += framePeriod;
            if (nextFrame < Stopwatch.GetTimestamp())
            {
                nextFrame = Stopwatch.GetTimestamp() + framePeriod;
            }
        }

        stop.Set();
        audioThread.Join(2000);

        LatencySnapshot snapshot = tracker.Snapshot();
        log.AppendLine("合成流水线（48 kHz / 2048 FFT / 10 ms 音频块 / 60fps 出帧，约 3 秒）：");
        log.AppendLine($"  频谱更新 {spectra} 帧 · 出帧 {frames} 帧 · 模拟发送 {serial.SimulatedFrames} 帧 · 错误 {serial.ErrorCount}");
        log.AppendLine($"  T1→T2 FFT/处理：均值 {snapshot.Fft.AverageMs:F2} ms / 峰值 {snapshot.Fft.MaxMs:F2} ms（{snapshot.Fft.Count} 样本）");
        log.AppendLine($"  T2→T3 组帧/调度：均值 {snapshot.Framing.AverageMs:F2} ms / 峰值 {snapshot.Framing.MaxMs:F2} ms（{snapshot.Framing.Count} 样本）");
        log.AppendLine($"  T1→T3 总软件延时：均值 {snapshot.Total.AverageMs:F2} ms / 峰值 {snapshot.Total.MaxMs:F2} ms（{snapshot.Total.Count} 样本）");
        log.AppendLine($"  说明：T2→T3 含等待下一次出帧时隙（60fps 平均约 8.3 ms），这是真实流水线的一部分；串口写入与固件时间未计入。");

        bool pass = audioError is null
                    && serial.ErrorCount == 0
                    && frames > 100
                    && snapshot.Fft.Count > 50
                    && snapshot.Framing.Count > 50
                    && snapshot.Total.Count > 50
                    && snapshot.Fft.AverageMs < 20.0
                    && snapshot.Total.AverageMs < 100.0;

        if (audioError is not null)
        {
            log.AppendLine("  合成音频线程异常：" + audioError.GetType().Name + ": " + audioError.Message);
        }

        log.AppendLine("  合成流水线结果：" + (pass ? "✔" : "✘"));
        return pass;
    }

    private static bool TestDeviceDegradation(StringBuilder log)
    {
        bool pass = true;
        log.AppendLine("真实设备检查（有桌面会话时实际采集约 1.2 秒；无端点/设备禁用时显示原因且不崩溃）：");
        string[] bufferErrorMarkers =
        {
            "解码缓冲区不足",
            "音频回调块异常过大",
            "重采样缓冲超限",
            "混合缓冲超限",
        };

        foreach (AudioSourceKind source in new[] { AudioSourceKind.Loopback, AudioSourceKind.Microphone, AudioSourceKind.Mix })
        {
            try
            {
                using var audio = new AudioAnalysisService(new LatencyTracker()) { Source = source };
                audio.Start();
                Thread.Sleep(1200);
                bool running = audio.IsRunning;
                string status = audio.Status;
                log.AppendLine($"  {source}: running={running} · device={audio.DeviceName} · {status}");

                if (string.IsNullOrWhiteSpace(status))
                {
                    pass = false;
                }

                foreach (string marker in bufferErrorMarkers)
                {
                    if (status.Contains(marker, StringComparison.Ordinal))
                    {
                        pass = false;
                        log.AppendLine($"    -> 命中异常标记：{marker}");
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                log.AppendLine($"  {source}: 异常 {ex.GetType().Name}: {ex.Message}");
                pass = false;
            }
        }

        log.AppendLine("  设备检查结果：" + (pass ? "✔" : "✘"));
        return pass;
    }
}
