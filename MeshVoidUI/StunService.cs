// StunService
using System;
using System.Net;
using System.Net.Sockets;
using LumiSoft.Net.STUN.Client;

namespace MeshVoidUI;

public static class StunService
{
    private const string StunHost = "stun.l.google.com";
    private const int StunPort = 19302;

    public static IPEndPoint? GetPublicEndPoint(Socket socket)
    {
        try
        {
            var result = STUN_Client.Query(StunHost, StunPort, socket);

            if (result.NetType == STUN_NetType.UdpBlocked)
            {
                Logger.Log("[STUN] UDP заблокирован провайдером или фаерволом");
                return null;
            }

            Logger.Log($"[STUN] Тип NAT: {result.NetType}");
            return result.PublicEndPoint;
        }
        catch (Exception ex)
        {
            Logger.Log($"[STUN] Ошибка: {ex.Message}");
            return null;
        }
    }
}