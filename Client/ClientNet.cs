using System.Net.Sockets;
using System.Text.Json;
using Shared;

namespace Client;

public record NetRes<T>(bool Ok, string Error, T? Data, byte[] Bin);
public record FileMeta(string FileName, string Sha);

public sealed class ClinicClient : IDisposable
{
    public static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };

    private readonly string _host;
    private readonly int _port;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private TcpClient? _tcp;
    private NetworkStream? _stream;

    public string Endpoint => $"{_host}:{_port}";

    public ClinicClient(string host, int port) { _host = host; _port = port; }

    public async Task<NetRes<T>> CallAsync<T>(
        string action, object? payload = null, byte[]? bin = null, int timeoutSec = 5, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));

            if (_tcp is null || !_tcp.Connected || _stream is null)
            {
                Reset();
                _tcp = new TcpClient { NoDelay = true };
                await _tcp.ConnectAsync(_host, _port, cts.Token);
                _stream = _tcp.GetStream();
            }

            var json = payload is null ? "{}" : JsonSerializer.Serialize(payload);
            await Framing.WriteAsync(_stream, new Msg(action, json), bin, cts.Token);
            var reply = await Framing.ReadAsync(_stream, cts.Token);
            if (reply is null)
            {
                Reset();
                return new NetRes<T>(false, "Server đã đóng kết nối.", default, []);
            }

            if (!reply.Value.Msg.Ok)
                return new NetRes<T>(false, reply.Value.Msg.Error, default, reply.Value.Bin);

            T? data = default;
            if (typeof(T) != typeof(object) && !string.IsNullOrWhiteSpace(reply.Value.Msg.Json) && reply.Value.Msg.Json != "null")
                data = JsonSerializer.Deserialize<T>(reply.Value.Msg.Json, JsonOpt);

            return new NetRes<T>(true, "", data, reply.Value.Bin);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
            Reset(); // Đóng socket hỏng để lần sau tự connect lại (D4, D5)
            return new NetRes<T>(false, $"Mất kết nối / hết thời gian chờ: {ex.Message}", default, []);
        }
        catch (Exception ex)
        {
            Reset();
            return new NetRes<T>(false, ex.Message, default, []);
        }
        finally { _ioLock.Release(); }
    }

    private void Reset()
    {
        try { _stream?.Dispose(); } catch { }
        try { _tcp?.Dispose(); } catch { }
        _stream = null;
        _tcp = null;
    }

    public void Dispose() => Reset();
}