using System;
using System.IO;
using AmbilightControl.Tools;

internal static class Program
{
    private static int Main()
    {
        string protocolLog = ProtocolSelfTest.Run();
        Console.WriteLine(File.ReadAllText(protocolLog));

        string simLog = SimulationSelfTest.Run();
        Console.WriteLine(File.ReadAllText(simLog));

        bool pass = File.ReadAllText(protocolLog).Contains("RESULT: PASS")
                    && File.ReadAllText(simLog).Contains("RESULT: PASS");
        Console.WriteLine(pass ? "ALL TESTS PASSED" : "TESTS FAILED");
        return pass ? 0 : 1;
    }
}
