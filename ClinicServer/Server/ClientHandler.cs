using System.Net.Sockets;

namespace ClinicServer.Server;

public sealed class ClientHandler
{
    public string ClientId { get; }
    private readonly TcpClient _tcpClient;
    private readonly ClientManager _manager;
    private readonly MessageDispatcher _dispatcher;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public ClientHandler(string clientId, TcpClient tcpClient, ClientManager manager, MessageDispatcher dispatcher)
    {
        ClientId = clientId;
        _tcpClient = tcpClient;
        _manager = manager;
        _dispatcher = dispatcher;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        _manager.Register(this);
        try
        {
            using NetworkStream stream = _tcpClient.GetStream();
            while (!ct.IsCancellationRequested)
            {
                TcpFrame? frame = await TcpFrame.ReadAsync(stream, ct);
                if (frame is null) break;

                TcpFrame response = await _dispatcher.DispatchAsync(this, frame, ct);
                await SendAsync(response, ct);
            }
        }
        finally
        {
            _manager.Remove(ClientId);
            _tcpClient.Dispose();
            _manager.ReleaseSlot();
        }
    }

    public async Task SendAsync(TcpFrame frame, CancellationToken ct)
    {
        byte[] data = frame.ToBytes();
        await _writeLock.WaitAsync(ct);
        try
        {
            await _tcpClient.GetStream().WriteAsync(data, ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
