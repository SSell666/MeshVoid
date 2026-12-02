// Logger
using System;

namespace MeshVoidUI;

public static class Logger
{
    public static event Action<string>? OnLog;

    public static void Log(string message)
    {
        Console.WriteLine(message);
        OnLog?.Invoke(message);
    }
}