using System;
using System.Reflection;

var asm = Assembly.LoadFrom(@"C:\Users\Administrator\ambilight_pc\AmbilightControl\bin\Debug\net8.0-windows\AmbilightControl.dll");
var ep = asm.EntryPoint;
Console.WriteLine("EntryPoint: " + ep?.DeclaringType?.FullName + "." + ep?.Name + " args=" + ep?.GetParameters().Length);
Console.WriteLine("StartupObject referenced? " + (asm.EntryPoint?.DeclaringType?.FullName == "AmbilightControl.Program"));
