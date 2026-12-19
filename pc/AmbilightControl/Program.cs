using System;
using AmbilightControl.Tools;

namespace AmbilightControl;

/// <summary>
/// 进程入口：--selftest / --simtest / --latencytest 走纯控制台路径（不初始化 WPF），
/// 这样无桌面会话也能验证协议、发送与声音前端的处理耗时；正常启动才创建 Application。
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            try
            {
                string mode = args[0].Trim().ToLowerInvariant();
                if (mode is "--selftest" or "-t")
                {
                    ProtocolSelfTest.Run();
                    return 0;
                }

                if (mode is "--simtest")
                {
                    SimulationSelfTest.Run();
                    return 0;
                }

                if (mode is "--latencytest")
                {
                    string path = LatencySelfTest.Run();
                    return File.ReadAllText(path).Contains("RESULT: PASS") ? 0 : 1;
                }
            }
            catch (Exception)
            {
                return 1;
            }
        }

        var application = new App();
        application.InitializeComponent();
        return application.Run();
    }
}
