using System;
using System.Diagnostics;
using System.Threading;
using AmbilightControl.Models;
using AmbilightControl.Services;

internal static class Program
{
    private static int Main()
    {
        Console.WriteLine("Ambilight audio probe start");

        // 1) FFT 单音测试：48kHz 下 1000Hz 正弦，峰值应落在 bin 42/43。
        const int sampleRate = 48000;
        const int fftSize = 2048;
        var real = new double[fftSize];
        var imaginary = new double[fftSize];
        for (int i = 0; i < fftSize; i++)
        {
            double window = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (fftSize - 1)));
            real[i] = (0.5 * Math.Sin(2.0 * Math.PI * 1000.0 * i / sampleRate)) * window;
        }

        var sw = Stopwatch.StartNew();
        Fft.Transform(real, imaginary);
        sw.Stop();

        int peakBin = 0;
        double peak = 0;
        for (int bin = 1; bin < fftSize / 2; bin++)
        {
            double magnitude = Math.Sqrt((real[bin] * real[bin]) + (imaginary[bin] * imaginary[bin]));
            if (magnitude > peak)
            {
                peak = magnitude;
                peakBin = bin;
            }
        }

        double expected = 1000.0 * fftSize / sampleRate;
        bool fftPass = Math.Abs(peakBin - expected) <= 1.0 && peak > 100;
        Console.WriteLine($"FFT 1000Hz: peakBin={peakBin} expected={expected:F1} peak={peak:F1} elapsed={sw.Elapsed.TotalMilliseconds:F2}ms => {(fftPass ? "PASS" : "FAIL")}");

        // 2) 声音映射：默认段数全部有值时两路都应出彩色，且 B 路镜像。
        var spectrum = new AudioSpectrum { Level = 0.55f, Bass = 0.5f, Beat = true };
        int bandCount = spectrum.Bands.Length;
        for (int i = 0; i < bandCount; i++)
        {
            spectrum.Bands[i] = 0.2f + (0.7f * i / (bandCount - 1));
        }

        var frame = new ColorFrame();
        SoundColorMapper.Render(spectrum, frame, 1.0);
        bool mapped = frame.ChannelA[0] + frame.ChannelA[1] + frame.ChannelA[2] > 0
                      && frame.ChannelB[0] + frame.ChannelB[1] + frame.ChannelB[2] > 0;
        bool mirrored = frame.ChannelA[0] != frame.ChannelB[0]
                        || frame.ChannelA[1] != frame.ChannelB[1]
                        || frame.ChannelA[2] != frame.ChannelB[2];
        bool mapPass = mapped && mirrored;
        Console.WriteLine("sound mapper: mapped=" + mapped + " mirrored=" + mirrored + " A0=(" + frame.ChannelA[0] + "," + frame.ChannelA[1] + "," + frame.ChannelA[2] + ") B0=(" + frame.ChannelB[0] + "," + frame.ChannelB[1] + "," + frame.ChannelB[2] + ") => " + (mapPass ? "PASS" : "FAIL"));

        // 3) 实际回环采集（Session 0 通常没有音频端点，仅验证失败路径）。
        using var audio = new AudioAnalysisService(new LatencyTracker());
        int updates = 0;
        audio.SpectrumUpdated += (_, spectrum) =>
        {
            updates++;
            if (updates <= 3)
            {
                Console.WriteLine($"spectrum#{updates} level={spectrum.Level:F2} bass={spectrum.Bass:F2} beat={spectrum.Beat} bands0-3={spectrum.Bands[0]:F2},{spectrum.Bands[1]:F2},{spectrum.Bands[2]:F2},{spectrum.Bands[3]:F2}");
            }
        };

        audio.Start();
        Thread.Sleep(2500);
        Console.WriteLine($"audio status={audio.Status}");
        Console.WriteLine($"audio running={audio.IsRunning} updates={updates} sampleRate={audio.SampleRate} channels={audio.Channels} level={audio.Level:F3}");

        Console.WriteLine(fftPass ? "AUDIO PROBE PASS" : "AUDIO PROBE FAIL");
        return fftPass ? 0 : 1;
    }
}
