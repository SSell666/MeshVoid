// DHTProtocol
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading.Tasks;

namespace MeshVoidUI;

public class DHTProtocol
{
    private readonly NodeID _localID;
    private readonly int _localPort;
    private readonly RoutingTable _table;
    private readonly DHTServer _server;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<DHTMessage>> _pending = new();
    private readonly Dictionary<string, (string Value, DateTime Expires)> _storage = new();
    private readonly object _storagelock = new();
    public string? myNickname { get; set; }
    private const int StorageTTLMinutes = 10;
    private readonly ConcurrentDictionary<string, DateTime> _lastPinged = new();

    public DHTProtocol(NodeID localID, int localPort, RoutingTable table, DHTServer server)
    {
        _localID = localID;
        _localPort = localPort;
        _table = table;
        _server = server;
        _server.MessageReceived += OnMessageReceived;
    }

    private async void OnMessageReceived(DHTMessage msg, IPEndPoint sender)
    {
        Logger.Log($"[P] {msg.Type}, senderID={msg.SenderID}");
        try
        {
            var senderID = NodeID.FromHexString(msg.SenderID);
            var senderNode = new Node(senderID, new IPEndPoint(sender.Address, msg.SenderPort))
            {
                Nickname = msg.SenderNickname
            };

            var existing = _table.GetNode(senderID);
            bool isNewNick = !string.IsNullOrEmpty(msg.SenderNickname)
                             && (existing?.Nickname == null
                                 || existing.Nickname != msg.SenderNickname);
            _table.AddNode(senderNode);

            if (isNewNick)
            {
                Console.WriteLine($"[Nick] Узел {msg.SenderID[..8]}... теперь известен как '{msg.SenderNickname}'");
            }

            if (msg.Type == "PUNCH")
            {
                var ack = new DHTMessage
                {
                    Type = "PUNCH_ACK",
                    SenderID = _localID.ToHexString()
                };
                await _server.SendAsync(ack, sender);
                Logger.Log($"[NAT] Получен PUNCH от {sender}. Отправлен ACK");
                return;
            }

            if (msg.Type == "PUNCH_ACK")
            {
                Logger.Log($"[NAT] Прямое UDP-соединение установлено с {sender}");
                HolePunched?.Invoke(sender);
                return;
            }
        }
        catch
        {
            
        }

        switch (msg.Type)
        {
            case "PING":
                await SendPongAsync(sender);
                break;
            case "FIND_NODE":
                await HandleFindNodeAsync(msg, sender);
                break;
            case "FIND_NODE_RESPONSE":
                HandleFindNodeResponse(msg);
                break;
            case "CHAT":
                Console.WriteLine($"Сообщение от {sender}: {msg.Text}");
                break;
            case "STORE":
                HandleStore(msg);
                break;
            case "FIND_VALUE":
                await HandleFindValueAsync(msg, sender);
                break;
            case "FIND_VALUE_RESPONSE":
                HandleFindValueResponse(msg);
                break;
            case "PONG":
                HandlePong(msg, sender);
                break;
        }
    }

    private async Task SendPongAsync(IPEndPoint target)
    {
        var pong = new DHTMessage
        {
            Type = "PONG",
            SenderID = _localID.ToHexString(),
            SenderPort = _localPort,
            SenderNickname = myNickname
        };
        await _server.SendAsync(pong, target);
    }

    private void HandlePong(DHTMessage msg, IPEndPoint sender)
    {
        string keyId = $"{msg.SenderID}_ping";
        if (_pending.TryRemove(keyId, out var tcsId))
        {
            tcsId.TrySetResult(msg);
            return;
        }

        string keyEp = $"{MakeEndpointKey(sender)}_ping";
        if (_pending.TryRemove(keyEp, out var tcsEp))
        {
            tcsEp.TrySetResult(msg);
        }
    }

    private void HandleFindNodeResponse(DHTMessage msg)
    {
        if (msg.TargetID == null) return;

        string key = $"{msg.SenderID}_{msg.TargetID}";
        if (_pending.TryRemove(key, out var tcs))
        {
            tcs.TrySetResult(msg);
        }
    }
    
    private async Task HandleFindNodeAsync(DHTMessage msg, IPEndPoint sender)
    {
        if (msg.TargetID == null) return;

        var targetID = NodeID.FromHexString(msg.TargetID);
        var closest = _table.FindClosest(targetID, 8);

        var response = new DHTMessage
        {
            Type = "FIND_NODE_RESPONSE",
            SenderID = _localID.ToHexString(),
            SenderPort = _localPort,
            TargetID = msg.TargetID,
            Nodes = closest.Select(n => n.ToDto()).ToList(),
            SenderNickname = myNickname
        };

        await _server.SendAsync(response, sender);
        Logger.Log($"Отправлено {closest.Count} узлов в ответ на FIND_NODE");
    }

    private void HandleStore(DHTMessage msg)
    {
        if (msg.TargetID == null || msg.Value == null) return;

        lock (_storagelock)
        {
            _storage[msg.TargetID] = (msg.Value, DateTime.UtcNow.AddMinutes(StorageTTLMinutes));
        }
        Logger.Log($"[STORE] Сохранен ключ {msg.TargetID[..8]}... => {msg.Value}");
    }

    private async Task HandleFindValueAsync(DHTMessage msg, IPEndPoint sender)
    {
        if (msg.TargetID == null) return;

        string? value = null;
        lock (_storagelock)
        {
            if (_storage.TryGetValue(msg.TargetID, out var entry))
            {
                if (entry.Expires > DateTime.UtcNow)
                    value = entry.Value;
                else
                    _storage.Remove(msg.TargetID);
            }
        }

        var response = new DHTMessage
        {
            Type = "FIND_VALUE_RESPONSE",
            SenderID = _localID.ToHexString(),
            SenderPort = _localPort,
            TargetID = msg.TargetID,
            Value = value,
            SenderNickname = myNickname
        };

        if (value == null)
        {
            var targetID = NodeID.FromHexString(msg.TargetID);
            var closest = _table.FindClosest(targetID, 8);
            response.Nodes = closest.Select(n => n.ToDto()).ToList();
        }

        await _server.SendAsync(response, sender);
    }

    private void HandleFindValueResponse(DHTMessage msg)
    {
        if (msg.TargetID == null) return;

        string key = $"{msg.SenderID}_{msg.TargetID}_value";
        if (_pending.TryRemove(key, out var tcs))
        {
            tcs.TrySetResult(msg);
        }
    }

    public async Task<DHTMessage?> QueryFindNodeAsync(Node targetNode, NodeID targetID, TimeSpan timeout)
    {
        var query = new DHTMessage
        {
            Type = "FIND_NODE",
            SenderID = _localID.ToHexString(),
            SenderPort = _localPort,
            TargetID = targetID.ToHexString(),
            SenderNickname = myNickname
        };

        string key = $"{targetNode.ID.ToHexString()}_{targetID.ToHexString()}";

        var tcs = new TaskCompletionSource<DHTMessage>();
        _pending[key] = tcs;

        await _server.SendAsync(query, targetNode.EndPoint);

        var delay = Task.Delay(timeout);
        var winner = await Task.WhenAny(tcs.Task, delay);

        _pending.TryRemove(key, out _);

        if (winner == delay) return null;
        return await tcs.Task;
    }

    public async Task<bool> PingAsync(Node target, TimeSpan timeout)
    {
        var ping = new DHTMessage
        {
            Type = "PING",
            SenderID = _localID.ToHexString(),
            SenderPort = _localPort,
            SenderNickname = myNickname
        };

        string key = $"{target.ID.ToHexString()}_ping";
        var tcs = new TaskCompletionSource<DHTMessage>();
        _pending[key] = tcs;

        await _server.SendAsync(ping, target.EndPoint);

        var delay = Task.Delay(timeout);
        var winner = await Task.WhenAny(tcs.Task, delay);

        _pending.TryRemove(key, out _);

        return winner != delay;
    }

    public async Task<bool> PingEndpointAsync(IPEndPoint target, TimeSpan timeout)
    {
        var ping = new DHTMessage
        {
            Type = "PING",
            SenderID = _localID.ToHexString(),
            SenderPort = _localPort,
            SenderNickname = myNickname
        };

        string key = $"{MakeEndpointKey(target)}_ping";
        
        var tcs = new TaskCompletionSource<DHTMessage>();
        _pending[key] = tcs;
        
        await _server.SendAsync(ping, target);
        
        var delay = Task.Delay(timeout);
        var winner = await Task.WhenAny(tcs.Task, delay);
        _pending.TryRemove(key, out _);
        
        return winner != delay;
    }

    public async Task<DHTMessage?> QueryFindValueAsync(Node targetNode, NodeID targetKey, TimeSpan timeout)
    {
        var query = new DHTMessage
        {
            Type = "FIND_VALUE",
            SenderID = _localID.ToHexString(),
            SenderPort = _localPort,
            TargetID = targetKey.ToHexString(),
            SenderNickname = myNickname
        };

        string key = $"{targetNode.ID.ToHexString()}_{targetKey.ToHexString()}_value";
        var tcs = new TaskCompletionSource<DHTMessage>();
        _pending[key] = tcs;

        await _server.SendAsync(query, targetNode.EndPoint);

        var delay = Task.Delay(timeout);
        var winner = await Task.WhenAny(tcs.Task, delay);

        _pending.TryRemove(key, out _);

        if (winner == delay) return null;
        return await tcs.Task;
    }

    public async Task<List<Node>> IterativeFindNodeAsync(NodeID targetID, int maxRounds = 10)
    {
        var queried = new HashSet<NodeID>();
        var candidates = new List<Node>();

        foreach (var n in _table.FindClosest(targetID, 8))
        {
            if(!n.ID.Equals(_localID)) candidates.Add(n);
        }

        for (int round = 0; round < maxRounds; round++)
        {
            var toQuery = candidates
                .Where(n => !queried.Contains(n.ID))
                .OrderBy(n => n.ID.Xor(targetID))
                .Take(3)
                .ToList();

            if (toQuery.Count == 0) break;

            var tasks = toQuery.Select(n => QueryFindNodeAsync(n, targetID,
                TimeSpan.FromSeconds(2))).ToList();
            var results = await Task.WhenAll(tasks);

            foreach (var n in toQuery) queried.Add(n.ID);

            bool addedNew = false;
            foreach (var resp in results)
            {
                if (resp == null) continue;
                foreach (var dto in resp.Nodes)
                {
                    var newNode = dto.ToNode();
                    if (!newNode.ID.Equals(_localID)
                        && !queried.Contains(newNode.ID)
                        && !candidates.Any(c => c.ID.Equals(newNode.ID)))
                    {
                        candidates.Add(newNode);
                        addedNew = true;
                    }
                }
            }
            
            Logger.Log($"Итерация {round + 1}: опрошено {toQuery.Count}, кандидатов {candidates.Count}");

            if (!addedNew) break;
        }

        return candidates.OrderBy(n => n.ID.Xor(targetID)).Take(8).ToList();
    }
    
    public async Task<bool> PublishAsync(string nickname, string selfAddress)
    {
        var keyID = NodeID.FromString(nickname);
        string keyHex = keyID.ToHexString();
        
        Console.WriteLine($"Проверяю доступность ника '{nickname}'...");

        var existing = await FindValueAsync(keyID);

        if (existing != null)
        {
            string existingAddr = $"{existing.Value.IP}:{existing.Value.Port}";
            if (existingAddr != selfAddress)
            {
                Console.WriteLine($"Ник '{nickname}' уже занят узлом {existingAddr}");
                return false;
            }
        }
        
        Console.WriteLine($"Публикую ник '{nickname}' (ключ {keyHex[..8]}...)");
        
        lock (_storagelock)
        {
            _storage[keyHex] = (selfAddress, DateTime.UtcNow.AddMinutes(StorageTTLMinutes));
        }

        var store = new DHTMessage
        {
            Type = "STORE",
            SenderID = _localID.ToHexString(),
            SenderPort = _localPort,
            TargetID = keyHex,
            Value = selfAddress,
            SenderNickname = myNickname
        };

        var allKnown = _table.FindClosest(keyID, 160);

        int sentCount = 0;

        foreach (var node in allKnown)
        {
            if (node.ID.Equals(_localID)) continue;
            await _server.SendAsync(store, node.EndPoint);
            sentCount++;
        }
        
        Console.WriteLine($"Опубликовано {sentCount} узлам (все известные)");

        return true;
    }

    public async Task<(string IP, int Port)?> FindValueAsync(NodeID targetKey)
    {
        string keyHex = targetKey.ToHexString();
        lock (_storagelock)
        {
            if (_storage.TryGetValue(keyHex, out var entry) && entry.Expires > DateTime.UtcNow)
            {
                var parts = entry.Value.Split(':');
                if (parts.Length == 2 && int.TryParse(parts[1], out int port))
                    return (parts[0], port);
            }
        }
        
        var queried = new HashSet<NodeID>();
        var candidates = new List<Node>();

        foreach (var n in _table.FindClosest(targetKey, 8))
        {
            if (!n.ID.Equals(_localID)) candidates.Add(n);
        }

        for (int round = 0; round < 5; round++)
        {
            var toQuery = candidates
                .Where(n => !queried.Contains(n.ID))
                .OrderBy(n => n.ID.Xor(targetKey))
                .Take(3)
                .ToList();

            if (toQuery.Count == 0) break;

            var tasks = toQuery
                .Select(n => QueryFindValueAsync(n, targetKey, TimeSpan.FromSeconds(2)))
                .ToList();
            var results = await Task.WhenAll(tasks);

            foreach (var n in toQuery) queried.Add(n.ID);

            bool addedNew = false;
            foreach (var resp in results)
            {
                if (resp == null) continue;

                if (resp.Value != null)
                {
                    var parts = resp.Value.Split(':');
                    if (parts.Length == 2 && int.TryParse(parts[1], out int port))
                        return (parts[0], port);
                }

                foreach (var dto in resp.Nodes)
                {
                    var newNode = dto.ToNode();
                    if (!newNode.ID.Equals(_localID)
                        && !queried.Contains(newNode.ID)
                        && !candidates.Any(c => c.ID.Equals(newNode.ID)))
                    {
                        candidates.Add(newNode);
                        addedNew = true;
                    }
                }
            }
            
            Logger.Log($"Поиск значения, итерация {round + 1}");

            if (!addedNew) break;
        }

        return null;
    }

    public async Task RefreshBucketAsync()
    {
        var allNodes = _table.FindClosest(_localID, 160);
        int pinged = 0;

        foreach (var node in allNodes)
        {
            if (pinged >= 3) break;

            string id = node.ID.ToHexString();

            if (_lastPinged.TryGetValue(id, out var lastTime) && (DateTime.UtcNow - lastTime).TotalSeconds < 60)
            {
                continue;
            }

            _lastPinged[id] = DateTime.UtcNow;
            await PingAsync(node, TimeSpan.FromSeconds(2));
            pinged++;
        }
        
        if (pinged > 0)
            Logger.Log($"[Refresh] Пропинговано {pinged}");
    }

    public event Action<IPEndPoint>? HolePunched;

    public async Task PunchAsync(IPEndPoint publictarget)
    {
        Logger.Log($"[NAT] Начинаю UDP Hole Punching с {publictarget}...");
        var punchMsg = new DHTMessage
        {
            Type = "PUNCH",
            SenderID = _localID.ToHexString()
        };

        for (int i = 0; i < 15; i++)
        {
            await _server.SendAsync(punchMsg, publictarget);
            await Task.Delay(200);
        }
    }

    private static string MakeEndpointKey(IPEndPoint ep)
    {
        var ip = ep.Address;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return $"{ip}:{ep.Port}";
    }
    
    
}