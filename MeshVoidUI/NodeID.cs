// NodeID
using System;
using System.Security.Cryptography;

namespace MeshVoidUI;

public class NodeID : IComparable<NodeID>
{
    private readonly byte[] _bytes;
    public NodeID(byte[] bytes)
    {
        if (bytes.Length != 20)
        {
            throw new ArgumentException("NodeID должен содержать ровно 20 байт");
            
        }

        _bytes = (byte[])bytes.Clone();
    }

    public static NodeID CreateRandom()
    {
        using var rng = RandomNumberGenerator.Create();
        byte[] bytes = new byte[20];
        rng.GetBytes(bytes);
        return new NodeID(bytes);
    }

    public NodeID Xor(NodeID other)
    {
        byte[] result = new byte[20];
        
        for (int i = 0; i < 20; i++)
        {
            result[i] = (byte)(_bytes[i] ^ other._bytes[i]);
        }

        return new NodeID(result);
    }

    public int CompareTo(NodeID? other)
    {
        if (other is null) return 1;
        for (int i = 0; i < 20; i++)
        {
            int cmp = _bytes[i].CompareTo(other._bytes[i]);
            if (cmp != 0) return cmp;
        }

        return 0;
    }
    
    public override bool Equals(object? obj)
    {
        return obj is NodeID other && CompareTo(other) == 0;
    }

    public override int GetHashCode()
    {
        return BitConverter.ToInt32(_bytes, 0);
    }

    public override string ToString()
    {
        string hex = BitConverter.ToString(_bytes).Replace("-", "");
        return BitConverter.ToString(_bytes).Replace("-","");
    }

    public int BucketIndex(NodeID other)
    {
        var xor = Xor(other);
        for (int i = 0; i < 20; i++)
        {
            if (xor._bytes[i] == 0) continue;
            for (int bit = 7; bit >= 0; bit--)
            {
                if ((xor._bytes[i] & (1 << bit)) != 0)
                {
                    return (19 - i) * 8 + bit;
                }
            }
        }

        return -1;
    }

    public string ToHexString()
    {
        return BitConverter.ToString(_bytes).Replace("-", "");
    }

    public static NodeID FromHexString(string hex)
    {
        if (hex.Length != 40) throw new ArgumentException("Hex-строка должна содержать 40 символов (20 байт)");

        byte[] bytes = new byte[20];
        for (int i = 0; i < 20; i++)
        {
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        }

        return new NodeID(bytes);
    }

    public static NodeID FromString(string str)
    {
        using var sha = SHA1.Create();
        byte[] hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(str));
        return new NodeID(hash);
    }
    
}