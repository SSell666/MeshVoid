// DHTMessage
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Net;

namespace MeshVoidUI;

public class DHTMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("senderID")] public string SenderID { get; set; } = "";
    [JsonPropertyName("senderPort")] public int SenderPort { get; set; }
    [JsonPropertyName("senderNickname")] public string? SenderNickname { get; set; }
    [JsonPropertyName("senderPublicKey")] public string? SenderPublicKey {get; set;}
    [JsonPropertyName("encryptedText")] public string? EncryptedText {get; set;}
    [JsonPropertyName("nonce")] public string? Nonce {get; set;}
    [JsonPropertyName("targetID")] public string? TargetID { get; set; }
    [JsonPropertyName("nodes")] public List<NodeDto> Nodes { get; set; } = new();
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("value")] public string? Value { get; set; }
    [JsonPropertyName("senderIdentityKey")] public string? SenderIdentityKey { get; set; }
    [JsonPropertyName("signature")] public string? Signature { get; set; }
    [JsonPropertyName("publicIp")] public string? PublicIp { get; set; }
    [JsonPropertyName("publicPort")]  public int PublicPort { get; set; }
    [JsonPropertyName("fileId")] public string? FileId { get; set; }
    [JsonPropertyName("fileName")] public string? FileName { get; set; }
    [JsonPropertyName("chunkIndex")] public int ChunkIndex { get; set; }
    [JsonPropertyName("totalChunks")]  public int TotalChunks { get; set; }
    [JsonPropertyName("chunkData")] public string? ChunkData { get; set; }

    public string ToJson() => JsonSerializer.Serialize(this);
    
    public static DHTMessage? FromJson(string json) => JsonSerializer.Deserialize<DHTMessage>(json);
}

public class NodeDto
{
    [JsonPropertyName("id")] public string ID { get; set; } = "";
    [JsonPropertyName("ip")] public string IP { get; set; } = "";
    [JsonPropertyName("port")] public int Port { get; set; }
    [JsonPropertyName("nickname")] public string? Nickname { get; set; }

    public Node ToNode()
    {
        var node = new Node(
            NodeID.FromHexString(ID), new IPEndPoint(IPAddress.Parse(IP), Port));
        node.Nickname = Nickname;
        return node;
    }
}