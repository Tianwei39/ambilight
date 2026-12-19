using System.Reflection;

static class ProbeWpf
{
    public static void Run()
    {
        var asm = Assembly.LoadFrom(@"C:\Users\Administrator\ambilight_pc\_probe\bin\Release\net8.0-windows\Wpf.Ui.dll");
        var t = asm.GetType("Wpf.Ui.IPageService")!;
        Console.WriteLine("### IPageService " + t.AssemblyQualifiedName);
        foreach (var m in t.GetMethods())
        {
            Console.WriteLine($"  {m.ReturnType.FullName} {m.Name}<{string.Join(",", m.GetGenericArguments().Select(g => g.Name + ":" + (g.GetGenericParameterConstraints().Length == 0 ? "none" : string.Join("&", g.GetGenericParameterConstraints().Select(c => c.FullName))) + " attrs=" + g.GenericParameterAttributes))}>({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})");
        }
    }
}
