using System;
using System.Reflection;
using System.Threading;
using AmbilightControl.Models;
using AmbilightControl.Services;
using Vortice.D3DCompiler;
using Vortice.Direct3D;

internal static class Program
{
    private static int Main()
    {
        Console.WriteLine("Ambilight capture probe start");
        int exit = 0;

        // 1) 编译真实着色器源码（不依赖显示输出，Session 0 也可验证）。
        var shaderField = typeof(ScreenCaptureService).GetField("ShaderSource", BindingFlags.NonPublic | BindingFlags.Static);
        string shader = (string?)shaderField?.GetValue(null) ?? string.Empty;
        foreach (string entry in new[] { "VSMain", "PSMain" })
        {
            string profile = entry == "VSMain" ? "vs_5_0" : "ps_5_0";
            Blob? blob = null;
            Blob? error = null;
            var result = Compiler.Compile(shader, entry, "Ambilight.hlsl", profile, out blob, out error);
            try
            {
                Console.WriteLine($"shader {entry}: len={shader.Length} success={result.Success} code=0x{result.Code:X8} blob={(blob is null ? "<null>" : blob.AsBytes().Length.ToString())}");
                if (result.Failure)
                {
                    Console.WriteLine("  error: " + (error is null ? "<null>" : error.AsString()));
                    exit = 1;
                }
            }
            finally
            {
                blob?.Dispose();
                error?.Dispose();
            }
        }

        // 2) 采样器验证：纯色 + 左右分半。
        var uniform = new byte[160 * 90 * 4];
        for (int i = 0; i < uniform.Length; i += 4)
        {
            uniform[i] = 30;      // B
            uniform[i + 1] = 20;  // G
            uniform[i + 2] = 10;  // R
            uniform[i + 3] = 255;
        }

        var frame = new ColorFrame();
        LedSampler.Sample(uniform, 160, 90, 0.075, frame);
        bool uniformOk = frame.ChannelA[0] == 10 && frame.ChannelA[1] == 20 && frame.ChannelA[2] == 30
                         && frame.ChannelB[50 * 3] == 10 && frame.ChannelB[50 * 3 + 2] == 30;
        Console.WriteLine("sampler uniform color: " + (uniformOk ? "PASS" : $"FAIL A0={frame.ChannelA[0]},{frame.ChannelA[1]},{frame.ChannelA[2]}"));

        for (int y = 0; y < 90; y++)
        {
            for (int x = 0; x < 160; x++)
            {
                int i = ((y * 160) + x) * 4;
                if (x < 80)
                {
                    uniform[i] = 0; uniform[i + 1] = 0; uniform[i + 2] = 255;
                }
                else
                {
                    uniform[i] = 255; uniform[i + 1] = 0; uniform[i + 2] = 0;
                }
            }
        }

        LedSampler.Sample(uniform, 160, 90, 0.075, frame);
        bool orderOk = frame.ChannelA[0] == 255 && frame.ChannelA[1] == 0 && frame.ChannelA[2] == 0
                       && frame.ChannelA[112 * 3] == 0 && frame.ChannelA[112 * 3 + 2] == 255
                       && frame.ChannelA[113 * 3 + 2] == 255
                       && frame.ChannelB[0] == 255
                       && frame.ChannelB[(63 + 112) * 3 + 2] == 255;
        Console.WriteLine("sampler left/right order: " + (orderOk ? "PASS" : "FAIL")
                          + $" A0=({frame.ChannelA[0]},{frame.ChannelA[1]},{frame.ChannelA[2]}) A112=({frame.ChannelA[336]},{frame.ChannelA[337]},{frame.ChannelA[338]}) B175=({frame.ChannelB[525]},{frame.ChannelB[526]},{frame.ChannelB[527]})");

        if (!uniformOk || !orderOk) exit = 1;

        // 3) 尝试真实桌面捕获（Session 0 通常无输出，仅验证失败路径）。
        using var service = new ScreenCaptureService();
        int frames = 0;
        service.FrameReady += (_, e) =>
        {
            frames++;
            if (frames <= 3)
            {
                Console.WriteLine($"frame#{frames} size={e.DesktopWidth}x{e.DesktopHeight} A[0..2]={e.Frame.ChannelA[0]},{e.Frame.ChannelA[1]},{e.Frame.ChannelA[2]}");
            }
        };

        service.Start();
        Thread.Sleep(4000);
        Console.WriteLine($"status={service.Status}");
        Console.WriteLine($"frames={frames} captureFps={service.CaptureFps:F1} desktop={service.DesktopWidth}x{service.DesktopHeight}");
        Console.WriteLine($"lastError={service.LastError}");

        Console.WriteLine(exit == 0 ? "CAPTURE PROBE PASS" : "CAPTURE PROBE FAIL");
        return exit;
    }
}
