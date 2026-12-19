using System.Diagnostics;
using System.Text;
using AmbilightControl.Models;
using AmbilightControl.Services;

namespace AmbilightControl.Tools;

/// <summary>模拟发送自检：不开串口，按 60fps 生成并“发送”120 帧。</summary>
public static class SimulationSelfTest
{
    public static string Run()
    {
        var log = new StringBuilder();
        log.AppendLine("AmbilightControl 模拟发送自检");
        log.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

        using var serial = new SerialService { SimulationEnabled = true };
        var frame = new ColorFrame();
        var stopwatch = Stopwatch.StartNew();

        const int totalFrames = 120;
        for (int index = 0; index < totalFrames; index++)
        {
            TestPattern.Render(frame, index / 60.0);
            serial.SendFrame(frame.ChannelA, frame.ChannelB);

            double targetMs = (index + 1) * (1000.0 / 60.0);
            int sleep = (int)(targetMs - stopwatch.Elapsed.TotalMilliseconds);
            if (sleep > 0)
            {
                Thread.Sleep(sleep);
            }
        }

        stopwatch.Stop();
        double fps = totalFrames / stopwatch.Elapsed.TotalSeconds;

        bool passed = serial.SimulatedFrames == totalFrames && serial.ErrorCount == 0;
        log.AppendLine($"计划帧数：{totalFrames}");
        log.AppendLine($"模拟帧数：{serial.SimulatedFrames}");
        log.AppendLine($"错误数：{serial.ErrorCount}");
        log.AppendLine($"耗时：{stopwatch.Elapsed.TotalMilliseconds:F1} ms");
        log.AppendLine($"平均帧率：{fps:F1} fps");
        log.AppendLine("RESULT: " + (passed ? "PASS" : "FAIL"));

        string path = Path.Combine(Path.GetTempPath(), "AmbilightControl-simtest.log");
        File.WriteAllText(path, log.ToString());
        return path;
    }
}
