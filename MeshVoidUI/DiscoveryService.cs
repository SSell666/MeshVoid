// DiscoveryService
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace MeshVoidUI;

public class DiscoveryService
{
    private const int DiscoveryPort = 9999;
    private readonly UdpClient _udp;
    private readonly RoutingTable _table;
    private readonly NodeID _localID;
    private readonly int _localPort;
    private readonly Func<string?> _getmyNickname;
    public DiscoveryService(RoutingTable table, NodeID localID, int localPort, Func<string?> getmyNickname)
    {
        _table = table;
        _localID = localID;
        _localPort = localPort;
        _getmyNickname = getmyNickname;

        _udp = new UdpClient();
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, 
            SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        _udp.EnableBroadcast = true;
        
    }

    public async Task StartAsync()
    {
        var known = new HashSet<string>();
        
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    var result = await _udp.ReceiveAsync();
                    string json = Encoding.UTF8.GetString(result.Buffer);
                    var msg = DHTMessage.FromJson(json);

                    if (msg == null || msg.Type != "DISCOVER") continue;

                    var senderID = NodeID.FromHexString(msg.SenderID);
                    if (senderID.Equals(_localID)) continue;

                    var senderNode = new Node(senderID,
                        new IPEndPoint(result.RemoteEndPoint.Address, msg.SenderPort))
                    {
                        Nickname = msg.SenderNickname
                    };

                    _table.AddNode(senderNode);
                    if (known.Add(msg.SenderID))
                    {
                        Logger.Log($"Обнаружен узел {senderID} @ {senderNode.EndPoint}");
                    }
                    
                }
                catch (Exception ex)
                {
                    Logger.Log($"[Discovery] Ошибка: {ex.Message}");
                }
            }
        });

        while (true)
        {
            try
            {
                var discover = new DHTMessage
                {
                    Type = "DISCOVER",
                    SenderID = _localID.ToHexString(),
                    SenderPort = _localPort,
                    SenderNickname = _getmyNickname()
                };
                byte[] data = Encoding.UTF8.GetBytes(discover.ToJson());
                await _udp.SendAsync(data, data.Length,
                    new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
            }
            catch (Exception ex)
            {
                Logger.Log($"[Discovery] Ошибка рассылки: {ex.Message}");
            }

            int nodeCount = _table.TotalNodes;
            int delayMS;

            if (nodeCount < 3)
            {
                delayMS = 3000;
            }
            else if (nodeCount < 10)
            {
                delayMS = 15000;
            }
            else
            {
                delayMS = 60000;
            }

            await Task.Delay(delayMS);
        }
    }
}