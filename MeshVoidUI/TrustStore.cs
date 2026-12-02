// TrustStore
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MeshVoidUI;

public class TrustStore
{
    private static readonly string FilePath = "trusted_contacts.json";
    private static Dictionary<string, string> _keys = new();
    private static readonly object _lock = new object();

    static TrustStore()
    {
        Load();
    }

    private static void Load()
    {
        if (File.Exists(FilePath))
        {
            try
            {
                string json = File.ReadAllText(FilePath);
                _keys = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
            }
            catch
            {
                _keys = new();
            }
        }
    }

    private static void Save()
    {
        lock (_lock)
        {
            string json = JsonSerializer.Serialize(_keys);
            File.WriteAllText(FilePath, json);
        }
    }

    public static bool VerifyOrTrust(string nodeID, string identityKey)
    {
        lock (_lock)
        {
            if (_keys.TryGetValue(nodeID, out string? savedKey))
            {
                return savedKey == identityKey;
            }
            else
            {
                _keys[nodeID] = identityKey;
                Save();
                return true;
            }
        }
    }
}