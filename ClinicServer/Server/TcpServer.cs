using System.Net;
using System.Net.Sockets;

namespace ClinicServer.Server;

public sealed class TcpServer
{
    private readonly TcpListener _listener;
    private readonly ClientManager _manager;
    private readonly MessageDispatcher _dispatcher;

    public TcpServer(int port, ClientManager manager, MessageDispatcher dispatcher)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _manager = manager;
        _dispatcher = dispatcher;
    }

    public async Task StartAsync(CancellationToken ct)
    {
        _listener.Start();
        while (!ct.IsCancellationRequested)
        {
            TcpClient client = await _listener.AcceptTcpClientAsync(ct);
            if (!await _manager.TryAcquireSlotAsync(ct))
            {
                client.Close();
                continue;
            }

            var handler = new ClientHandler(Guid.NewGuid().ToString("N")[..8], client, _manager, _dispatcher);
            _ = Task.Run(() => handler.RunAsync(ct), ct);
        }
    }
}
