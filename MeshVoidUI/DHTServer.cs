// DHTServer
using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace MeshVoidUI;

public class DHTServer
{
    private readonly UdpClient _udp;
    private readonly RoutingTable _routingTable;
    private readonly NodeID _localID;

    public event Action<DHTMessage, IPEndPoint>? MessageReceived;

    public DHTServer(int port, RoutingTable routingTable, NodeID localID)
    {
        _udp = new UdpClient(port);
        _routingTable = routingTable;
        _localID = localID;
    }

    public async Task StartAsync()
    {
        var localEndPoint = (IPEndPoint)_udp.Client.LocalEndPoint;
        Console.WriteLine($"UDP-сервер слушает порт {localEndPoint.Port}");

        while (true)
        {
            var result = await _udp.ReceiveAsync();
            byte[] buffer = result.Buffer;

            if (buffer.Length < 28)
            {
                Logger.Log($"[UDP] Слишком короткий пакет ({buffer.Length} байт), отброшен");
                continue;
            }

            try
            {
                byte[] nonce = new byte[12];
                Buffer.BlockCopy(buffer, 0, nonce, 0, 12);

                int ctLen = buffer.Length - 12 - 16;
                byte[] ciphertext = new byte[ctLen];
                byte[] tag = new byte[16];
                Buffer.BlockCopy(buffer, 12, ciphertext, 0, ctLen);
                Buffer.BlockCopy(buffer, 12 + ctLen, tag, 0, 16);

                byte[] plaintext = new byte[ctLen];

                byte[] key = CryptoService.GetNetworkKey();
                using var aes = new AesGcm(key, 16);
                aes.Decrypt(nonce, ciphertext, tag, plaintext);

                string json = Encoding.UTF8.GetString(plaintext);
                var message = DHTMessage.FromJson(json);

                if (message == null) continue;

                MessageReceived?.Invoke(message, result.RemoteEndPoint);
            }
            catch (CryptographicException)
            {
                Logger.Log($"[UDP] Не удалось расшифровать пакет от {result.RemoteEndPoint} - чужой узел");
            }
            catch (Exception ex)
            {
                Logger.Log($"[UDP] Ошибка обработки: {ex.Message}");
            }
        }
    }

    public async Task SendAsync(DHTMessage message, IPEndPoint target)
    {
        string json = message.ToJson();
        byte[] plaintext = Encoding.UTF8.GetBytes(json);

        byte[] key = CryptoService.GetNetworkKey();
        byte[] nonce = new byte[12];
        RandomNumberGenerator.Fill(nonce);

        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[16];

        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);

        byte[] packet = new byte[12 + ciphertext.Length + 16];
        Buffer.BlockCopy(nonce, 0, packet, 0, 12);
        Buffer.BlockCopy(ciphertext, 0, packet, 12, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, packet, 12 + ciphertext.Length, 16);
        
        await _udp.SendAsync(packet, packet.Length, target);
    }
    
    public Socket GetSocket() => _udp.Client;

    public async Task SendRawAsync(byte[] data, IPEndPoint target)
    {
        await _udp.SendAsync(data, data.Length, target);
    }
    
    public void Stop() => _udp.Close();
}