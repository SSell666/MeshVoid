// RoutingTable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace MeshVoidUI;

public class RoutingTable
{
    private readonly NodeID _localID;
    private readonly KBucket[] _buckets;
    private readonly int _k;

    public RoutingTable(NodeID localID, int k = 20)
    {
        _localID = localID;
        _k = k;
        _buckets = new KBucket[160];

        for (int i = 0; i < 160; i++)
        {
            _buckets[i] = new KBucket(k);
        }
    }

    public Node? GetNode(NodeID id)
    {
        int index = _localID.BucketIndex(id);
        if (index < 0) return null;

        var bucket = _buckets[index].GetNodes();
        foreach (var n in bucket)
        {
            if (n.ID.Equals(id)) return n;
        }

        return null;
    }

    public void AddNode(Node node)
    {
        if (node.ID.Equals(_localID)) return;

        int index = _localID.BucketIndex(node.ID);
        if (index < 0) return;

        _buckets[index].Add(node);
    }

    public void UpdateNode(Node node)
    {
        AddNode(node);
    }

    public List<Node> FindClosest(NodeID target, int count = 20)
    {
        var allNodes = new List<Node>();

        foreach (var bucket in _buckets)
        {
            allNodes.AddRange(bucket.GetNodes());
        }

        allNodes.Sort((a, b) =>
        {
            var distA = a.ID.Xor(target);
            var distB = b.ID.Xor(target);
            return distA.CompareTo(distB);
        });

        return allNodes.Count > count
            ? allNodes.GetRange(0, count)
            : allNodes;
    }

    public int TotalNodes
    {
        get
        {
            int sum = 0;
            foreach (var bucket in _buckets)
            {
                sum += bucket.Count;
            }

            return sum;
        }
    }

    public List<NodeDto> ExportNodes()
    {
        var all = new List<NodeDto>();
        foreach (var bucket in _buckets)
        {
            foreach (var node in bucket.GetNodes())
            {
                all.Add(node.ToDto());
            }
        }

        return all;
    }
    
    public List<Node> RemoveStale(TimeSpan maxAge)
    {
        var removed = new List<Node>();
        var now = DateTime.UtcNow;

        foreach (var bucket in _buckets)
        {
            var nodes = bucket.GetNodes();
            foreach (var node in nodes)
            {
                if ((now - node.LastSeen) > maxAge)
                {
                    if (bucket.Remove(node))
                        removed.Add(node);
                }
            }
        }

        return removed;
    }
}    