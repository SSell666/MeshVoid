//ChatService
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Security.Cryptography;

namespace MeshVoidUI;

public class ChatService
{
    private readonly NodeID _localID;
    private readonly int _localPort;
    private readonly Dictionary<string, TcpConnection> _byEndpoint = new();
    private readonly Dictionary<NodeID, TcpConnection> _byID = new();
    private readonly object _lock = new();
    private readonly CryptoService _crypto;
    private readonly Dictionary<string, byte[]> _aesKeys = new();

    public event Action<NodeID, string?, string>? ChatMessageReceived;

    public ChatService(NodeID localID, int localPort, CryptoService crypto)
    {
        _localID = localID;
        _localPort = localPort;
        _crypto = crypto;
    }

    public void HandleIncomingConnection(TcpConnection conn)
    {
        var remote = conn.RemoteEndPoint;
        if (remote != null)
        {
            lock (_lock)
            {
                _byEndpoint[MakeEndpointKey(remote)] = conn;
            }
        }
        
        conn.MessageReceived += msg => OnMessage(conn, msg);
        conn.Disconnected += () => OnDisconnected(conn);
        conn.StartReading();
    }

    public async Task SendChatAsync(IPEndPoint target, string text, string? nickname)
    {
        string key = MakeEndpointKey(target);
        TcpConnection? conn;

        lock (_lock)
        {
            _byEndpoint.TryGetValue(key, out conn);
        }

        if (conn == null)
        {
            var client = new TcpClient();
            await client.ConnectAsync(target.Address, target.Port);
            conn = new TcpConnection(client);

            conn.MessageReceived += msg => OnMessage(conn, msg);
            conn.Disconnected += () => OnDisconnected(conn);

            lock (_lock)
            {
                _byEndpoint[key] = conn;
            }
            
            conn.StartReading();

            byte[] ephemeralPub = _crypto.GetMyPublicKey();
            byte[] identityPub = _crypto.GetMyIdentityPublicKey();
            byte[] signature = _crypto.SignData(ephemeralPub);

            var hello = new DHTMessage
            {
                Type = "HELLO",
                SenderID = _localID.ToHexString(),
                SenderPort = _localPort,
                SenderNickname = nickname,
                SenderPublicKey = GetMyPublicKeyHex(),
                SenderIdentityKey = Convert.ToHexString(identityPub),
                Signature = Convert.ToHexString(signature)
            };
            await conn.SendAsync(hello);
            
            
        }

        byte[]? aesKey;
        lock (_lock)
        {
            _aesKeys.TryGetValue(key, out aesKey);
        }

        if (aesKey == null)
        {
            Logger.Log($"[Crypto] Нет AES-ключа для {key}, отправка в открытом виде");

            var fallback = new DHTMessage
            {
                Type = "CHAT",
                SenderID = _localID.ToHexString(),
                SenderPort = _localPort,
                Text = text,
                SenderNickname = nickname
            };
            await conn.SendAsync(fallback);
        }
        else
        {
            var (ciphertext, nonce) = _crypto.EncryptAes(aesKey, text);
            var chat = new DHTMessage
            {
                Type = "CHAT",
                SenderID = _localID.ToHexString(),
                SenderPort = _localPort,
                SenderNickname = nickname,
                EncryptedText = Convert.ToBase64String(ciphertext),
                Nonce = Convert.ToBase64String(nonce)
            };
            
            await conn.SendAsync(chat);
        }
    }

    public async Task SendFileAsync(IPEndPoint target, string filePath, string? nickname)
    {
        string key = MakeEndpointKey(target);
        TcpConnection? conn;
        lock (_lock)
        {
            _byEndpoint.TryGetValue(key, out conn);
        }

        if (conn == null)
        {
            Logger.Log("[File] Нет TCP-соединения для отправки файла");
            return;
        }
        
        byte[]? aesKey;
        lock (_lock)
        {
            _aesKeys.TryGetValue(key, out aesKey);
        }

        if (aesKey == null)
        {
            Logger.Log("[File] Нет AES-ключа для шифрования файла");
            return;
        }

        try
        {
            byte[] fileBytes = System.IO.File.ReadAllBytes(filePath);
            string fileName = System.IO.Path.GetFileName(filePath);
            string fileId = Guid.NewGuid().ToString();

            int chunkSize = 32 * 1024;
            int totalChunks = (int)Math.Ceiling((double)fileBytes.Length / chunkSize);

            Logger.Log($"[File] Начинаю отправку '{fileName}' ({fileBytes.Length} байт, {totalChunks} чанков)");

            for (int i = 0; i < totalChunks; i++)
            {
                int offset = i * chunkSize;
                int count = Math.Min(chunkSize, fileBytes.Length - offset);
                byte[] chunk = new byte[count];
                Buffer.BlockCopy(fileBytes, offset, chunk, 0, count);

                var innerMsg = new DHTMessage
                {
                    Type = "FILE_CHUNK",
                    SenderID = _localID.ToHexString(),
                    SenderPort = _localPort,
                    SenderNickname = nickname,
                    FileId = fileId,
                    FileName = fileName,
                    ChunkIndex = i,
                    TotalChunks = totalChunks,
                    ChunkData = Convert.ToBase64String(chunk)
                };
                
                string innerJson = innerMsg.ToJson();
                var (ciphertext, nonce)  = _crypto.EncryptAes(aesKey, innerJson);

                var securePacket = new DHTMessage
                {
                    Type = "SECURE",
                    EncryptedText = Convert.ToBase64String(ciphertext),
                    Nonce = Convert.ToBase64String(nonce)
                };
            }
        }
        catch (Exception ex)
        {
            
        }
    }

    private void OnMessage(TcpConnection conn, DHTMessage msg)
    {
        NodeID senderID;
        try
        {
            senderID = NodeID.FromHexString(msg.SenderID);
        }
        catch
        {
            return;
        }

        lock (_lock)
        {
            _byID[senderID] = conn;
        }

        var remote = conn.RemoteEndPoint;
        if (remote == null) return;
        string endpointKey = MakeEndpointKey(remote);

        if (msg.Type == "HELLO")
        {
            if (string.IsNullOrEmpty(msg.SenderPublicKey) ||
                string.IsNullOrEmpty(msg.SenderIdentityKey) ||
                string.IsNullOrEmpty(msg.Signature))
            {
                Logger.Log("[Crypto] HELLO без публичного ключа");
                return;
            }

            try
            {
                byte[] ephemeralPub = Convert.FromHexString(msg.SenderPublicKey);
                byte[] identityPub = Convert.FromHexString(msg.SenderIdentityKey);
                byte[] sig = Convert.FromHexString(msg.Signature);

                byte[] expectedIdHash = SHA1.HashData(identityPub);
                if (Convert.ToHexString(expectedIdHash) != msg.SenderID)
                {
                    Logger.Log($"[MITM WARNING] NodeID не соответствует ключу! Соединение сброшено");
                    conn.Close();
                    return;
                }

                if (!CryptoService.VerifySignature(identityPub, ephemeralPub, sig))
                {
                    Logger.Log($"[MITM WARNING] Подпись недействительна! Возможна атака MITM. Соединение сброшено");
                    conn.Close();
                    return;
                }

                if (!TrustStore.VerifyOrTrust(msg.SenderID, msg.SenderIdentityKey))
                {
                    Logger.Log($"[SECURITY ALERT] Ключ узла {msg.SenderID[..8]}... Изменился! Возможна атака MITM. Соединение сброшено");
                    conn.Close();
                    return;
                }

                byte[] aesKey = _crypto.DeriveAesKey(ephemeralPub);

                bool alreadyHadKey;
                lock (_lock)
                {
                    alreadyHadKey = _aesKeys.ContainsKey(endpointKey);
                    _aesKeys[endpointKey] = aesKey;
                }

                if (!alreadyHadKey)
                {
                    Logger.Log($"[Crypto] Подпись проверена. Установлен AES-ключ для {endpointKey}");

                    byte[] myEphemeralPub = _crypto.GetMyPublicKey();
                    byte[] myIdentityPub = _crypto.GetMyIdentityPublicKey();
                    byte[] mySig = _crypto.SignData(myEphemeralPub);

                    var helloReply = new DHTMessage
                    {
                        Type = "HELLO",
                        SenderID = _localID.ToHexString(),
                        SenderPort = _localPort,
                        SenderPublicKey = Convert.ToHexString(myEphemeralPub),
                        SenderIdentityKey = Convert.ToHexString(myIdentityPub),
                        Signature = Convert.ToHexString(mySig)
                    };
                    _ = conn.SendAsync(helloReply);
                }
                
            }
            catch (Exception ex)
            {
                Logger.Log($"[Crypto] Ошибка HELLO: {ex.Message}");
                lock (_lock) { _aesKeys.Remove(endpointKey); }
            }

            return;
        }
        
        if (msg.Type == "CHAT")
        {
            string? plaintext = null;

            byte[]? aesKey;
            lock (_lock)
            {
                _aesKeys.TryGetValue(endpointKey, out aesKey);
            }

            if (!string.IsNullOrEmpty(msg.EncryptedText) && !string.IsNullOrEmpty(msg.Nonce) && aesKey != null)
            {
                try
                {
                    byte[] ct = Convert.FromBase64String(msg.EncryptedText);
                    byte[] nonce = Convert.FromBase64String(msg.Nonce);
                    plaintext = _crypto.DecryptAes(aesKey, ct, nonce);
                }
                catch (Exception ex)
                {
                    Logger.Log($"[Crypto] Ошибка расшифровки: {ex.Message}");
                    lock (_lock)
                    {
                        _aesKeys.Remove(endpointKey);
                    }
                    return;
                }
            }
            else
            {
                plaintext = msg.Text ?? "";
            }

            bool wasEncrypted = !string.IsNullOrEmpty(msg.EncryptedText) && aesKey != null;
            Logger.Log($"[Chat] {(wasEncrypted ? "Зашифровано" : " Открыто")}");
            ChatMessageReceived?.Invoke(senderID, msg.SenderNickname, plaintext);
        }
    }

    private void OnDisconnected(TcpConnection conn)
    {
        var remote = conn.RemoteEndPoint;
        if (remote != null)
        {
            string endpointKey = MakeEndpointKey(remote);
            lock (_lock)
            {
                _aesKeys.Remove(endpointKey);
            }
        }
        
        lock (_lock)
        {
            var endpointKeys = _byEndpoint
                .Where(kv => kv.Value == conn)
                .Select(kv => kv.Key)
                .ToList();
            foreach (var k in endpointKeys) _byEndpoint.Remove(k);

            var idKeys = _byID
                .Where(kv => kv.Value == conn)
                .Select(kv => kv.Key)
                .ToList();
            foreach (var k in idKeys) _byID.Remove(k);
        }
    }

    public string GetMyPublicKeyHex()
    {
        return Convert.ToHexString(_crypto.GetMyPublicKey());
    }

    private static string MakeEndpointKey(IPEndPoint ep)
    {
        var ip = ep.Address;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return $"{ip}:{ep.Port}";
    }
}