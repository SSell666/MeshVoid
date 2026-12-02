// KBucket
using System;
using System.Collections.Generic;

namespace MeshVoidUI;

public class KBucket
{
    private readonly int _k;
    private readonly List<Node> _nodes;
    private readonly object _lock = new object();

    public KBucket(int k = 20)
    {
        _k = k;
        _nodes = new List<Node>();
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _nodes.Count;
            }
        }
    }

    public void Add(Node node)
    {
        lock (_lock)
        {
            var existing = _nodes.Find(n => n.ID.Equals(node.ID));

            if (existing != null)
            {
                _nodes.Remove(existing);
                existing.LastSeen = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(node.Nickname))
                {
                    existing.Nickname = node.Nickname;
                }
                _nodes.Add(existing);
                return;
            }

            if (_nodes.Count >= _k)
            {
                _nodes.RemoveAt(0);
            }
            
            _nodes.Add(node);
        }
    }

    public bool Remove(Node node)
    {
        lock (_lock)
        {
            return _nodes.RemoveAll(n => n.ID.Equals(node.ID)) > 0;
        }
    }

    public List<Node> GetNodes()
    {
        lock (_lock)
        {
            return new List<Node>(_nodes);
        }
    }

    public Node? GetOldest()
    {
        lock (_lock)
        {
            return _nodes.Count > 0 ? _nodes[0] : null;
        }
    }
}