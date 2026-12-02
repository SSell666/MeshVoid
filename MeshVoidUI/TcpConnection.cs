// TcpConnection
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MeshVoidUI;

public class TcpConnection
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _sendlock = new(1, 1);

    public IPEndPoint? RemoteEndPoint
    {
        get
        {
            try
            {
                return (IPEndPoint?)_client.Client.RemoteEndPoint;
            }
            catch
            {
                return null;
            }
        }
    }
    
    public event Action<DHTMessage>? MessageReceived;
    public event Action? Disconnected;

    public TcpConnection(TcpClient client)
    {
        _client = client;
        _stream = client.GetStream();
    }

    public void StartReading()
    {
        _ = Task.Run(ReadLoopAsync);
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[8192];
        var sb = new StringBuilder();

        try
        {
            while (true)
            {
                int bytesRead = await _stream.ReadAsync(buffer, 0, buffer.Length);
                if (bytesRead == 0) break;
                sb.Append(Encoding.UTF8.GetString(buffer, 0, bytesRead));
                while (true)
                {
                    string accumulated = sb.ToString();
                    int newlineIndex = accumulated.IndexOf('\n');
                    if (newlineIndex < 0) break;

                    string line = accumulated.Substring(0, newlineIndex);
                    sb.Remove(0, newlineIndex + 1);

                    var msg = DHTMessage.FromJson(line);
                    if (msg != null)
                        MessageReceived?.Invoke(msg);
                }
            }
        }
        catch
        {

        }
        finally
        {
            Disconnected?.Invoke();
            try { _client.Close(); } catch { }
        }
        
    }

    public async Task SendAsync(DHTMessage message)
    {
        string json = message.ToJson() + "\n";
        byte[] data = Encoding.UTF8.GetBytes(json);

        await _sendlock.WaitAsync();
        try
        {
            await _stream.WriteAsync(data, 0, data.Length);
        }
        finally
        {
            _sendlock.Release();
        }
    }

    public void Close()
    {
        try { _client.Close(); } catch { }
    }
}