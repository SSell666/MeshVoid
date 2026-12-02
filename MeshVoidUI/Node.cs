// Node
using System;
using System.Net;

namespace MeshVoidUI;

public class Node
{
    public NodeID ID { get; }
    public IPEndPoint EndPoint { get; set; }
    public DateTime LastSeen { get; set; }
    public string? Nickname { get; set; }

    public Node(NodeID id, IPEndPoint endpoint)
    {
        ID = id;
        EndPoint = endpoint;
        LastSeen = DateTime.UtcNow;
    }

    public override bool Equals(object? obj)
    {
        return obj is Node other && ID.Equals(other.ID);
    }

    public override int GetHashCode()
    {
        return ID.GetHashCode();
    }

    public override string ToString()
    {
        return $"{ID} @ {EndPoint} (last seen: {LastSeen:HH:mm:ss})";
    }

    public NodeDto ToDto()
    {
        return new NodeDto
        {
            ID = ID.ToHexString(),
            IP = EndPoint.Address.ToString(),
            Port = EndPoint.Port,
            Nickname = Nickname
        };
    }
}