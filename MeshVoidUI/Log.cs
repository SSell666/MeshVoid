using System;

namespace MeshVoidUI;

public static class Log
{
    public static bool Verbose = false;

    public static void Debug(string msg)
    {
        if (Verbose) Console.WriteLine(msg);
    }

    public static void Info(string msg)
    {
        Console.WriteLine(msg);
    }
    
}