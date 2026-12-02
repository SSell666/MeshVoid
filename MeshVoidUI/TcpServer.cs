// TcpServer
using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace MeshVoidUI;

public class TcpServer
{
    private readonly TcpListener _listener;

    public event Action<TcpConnection>? ConnectionAccepted;

    public TcpServer(int port)
    {
        _listener = new TcpListener(IPAddress.Any, port);
    }

    public async Task StartAsync()
    {
        _listener.Start();
        Console.WriteLine($"TCP-сервер слушает порт {((IPEndPoint)_listener.LocalEndpoint).Port}");

        while (true)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync();
                var conn = new TcpConnection(client);
                ConnectionAccepted?.Invoke(conn);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TCP] Ошибка приема: {ex.Message}");
            }
        }
    }

    public void Stop()
    {
        _listener.Stop();
    }
}