using System.Collections.Concurrent;

namespace ClinicServer.Server;

public sealed class ClientManager
{
    private readonly SemaphoreSlim _slotLimiter = new(5, 5);
    private readonly ConcurrentDictionary<string, ClientHandler> _clients = new();

    public async Task<bool> TryAcquireSlotAsync(CancellationToken ct)
        => await _slotLimiter.WaitAsync(TimeSpan.FromSeconds(3), ct);

    public void ReleaseSlot() => _slotLimiter.Release();

    public void Register(ClientHandler handler) => _clients[handler.ClientId] = handler;

    public void Remove(string clientId) => _clients.TryRemove(clientId, out _);

    public async Task BroadcastAsync(TcpFrame frame, CancellationToken ct = default)
    {
        foreach (var client in _clients.Values)
        {
            try { await client.SendAsync(frame, ct); }
            catch { }
        }
    }
}
