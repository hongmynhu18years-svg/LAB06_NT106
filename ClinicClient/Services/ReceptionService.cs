using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ClinicClient.Services;

public sealed class ReceptionService : IDisposable
{
    private TcpClient _client = new();
    private NetworkStream? _stream;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private CancellationTokenSource? _listenCts;
    private TaskCompletionSource<string>? _pendingAck;

    public event Action<string>? ServerEventReceived;
    public event Action<string>? ConnectionLost;
    public bool IsConnected => _stream is not null && _client.Connected;

    public async Task ConnectAsync(string host, int port, CancellationToken ct)
    {
        if (_client.Connected)
        {
            _listenCts?.Cancel();
            _client.Dispose();
            _client = new TcpClient();
            _stream = null;
        }

        await _client.ConnectAsync(host, port, ct);
        _stream = _client.GetStream();
        _listenCts = new CancellationTokenSource();
        _ = Task.Run(() => ListenLoopAsync(_stream, _listenCts.Token));
    }

    private async Task ListenLoopAsync(NetworkStream stream, CancellationToken ct)
    {
        try
        {
            byte[] lenBuf = new byte[4];
            while (!ct.IsCancellationRequested)
            {
                await stream.ReadExactlyAsync(lenBuf, ct);
                int bodyLen = BinaryPrimitives.ReadInt32BigEndian(lenBuf);
                if (bodyLen <= 0) continue;

                byte[] body = new byte[bodyLen];
                await stream.ReadExactlyAsync(body, ct);
                byte frameType = body[0];
                string json = Encoding.UTF8.GetString(body, 1, bodyLen - 1);

                if (frameType == 2)
                    ServerEventReceived?.Invoke(json);
                else
                    _pendingAck?.TrySetResult(json);
            }
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                _stream = null;
                ConnectionLost?.Invoke(ex.Message);
            }
        }
    }

    public async Task<string> SendCommandAsync(object payloadObj, CancellationToken ct)
    {
        if (!IsConnected || _stream is null)
            throw new InvalidOperationException("Chưa kết nối Server.");

        string payload = JsonSerializer.Serialize(payloadObj);
        await _ioLock.WaitAsync(ct);
        try
        {
            _pendingAck = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            byte[] body = Encoding.UTF8.GetBytes(payload);
            byte[] frame = new byte[5 + body.Length];
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(0, 4), 1 + body.Length);
            frame[4] = 1;
            body.CopyTo(frame.AsSpan(5));

            await _stream.WriteAsync(frame, ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await using var _ = timeout.Token.Register(() => _pendingAck.TrySetCanceled());
            return await _pendingAck.Task;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public Task<string> RegisterPatientAsync(
        string idempotencyKey, int patientId, int roomNumber, string visitType, CancellationToken ct, string patientName = "Bệnh nhân lẻ")
        => SendCommandAsync(new { command = "REGISTER", idempotencyKey, patientId, patientName, roomNumber, visitType }, ct);

    public Task<string> CallNextAsync(int roomNumber, CancellationToken ct)
        => SendCommandAsync(new { command = "CALL_NEXT", roomNumber }, ct);

    public Task<string> RoutePatientAsync(int currentRoom, bool needsAudio, bool needsEndoscopy, CancellationToken ct)
        => SendCommandAsync(new { command = "ROUTE_PATIENT", currentRoom, needsAudio, needsEndoscopy }, ct);

    public async Task<(string ResponseJson, string Sha256Hex, long BytesSent)> UploadImageAsync(
        int visitId, string orderCode, string filePath, IProgress<int>? progress, CancellationToken ct)
    {
        byte[] allBytes = await File.ReadAllBytesAsync(filePath, ct);
        string sha256Hex = Convert.ToHexString(SHA256.HashData(allBytes));

        const int chunkSize = 64 * 1024;
        long offset = 0;
        while (offset < allBytes.Length)
        {
            offset += Math.Min(chunkSize, allBytes.Length - offset);
            progress?.Report((int)(offset * 100 / Math.Max(1, allBytes.Length)));
            await Task.Delay(5, ct);
        }

        string resp = await SendCommandAsync(new
        {
            command = "UPLOAD_IMAGE",
            visitId,
            orderCode,
            fileName = Path.GetFileName(filePath),
            sha256 = sha256Hex,
            base64Data = Convert.ToBase64String(allBytes)
        }, ct);

        return (resp, sha256Hex, allBytes.Length);
    }

    public Task<string> CompleteVisitAsync(int visitId, int roomNumber, string notes, string orderCode, string sha256, CancellationToken ct)
        => SendCommandAsync(new { command = "COMPLETE_VISIT", visitId, roomNumber, notes, orderCode, sha256 }, ct);

    public Task<string> GetHistoryAsync(int? visitId, CancellationToken ct)
        => SendCommandAsync(new { command = "GET_HISTORY", visitId }, ct);

    public Task<string> GetPrescriptionsAsync(CancellationToken ct)
        => SendCommandAsync(new { command = "GET_PRESCRIPTIONS" }, ct);

    public Task<string> DispensePrescriptionAsync(int visitId, CancellationToken ct)
        => SendCommandAsync(new { command = "DISPENSE_PRESCRIPTION", visitId }, ct);

    public Task<string> GetSummaryAsync(CancellationToken ct)
        => SendCommandAsync(new { command = "DAILY_SUMMARY_D7" }, ct);

    public void Dispose()
    {
        _listenCts?.Cancel();
        _client.Dispose();
        _ioLock.Dispose();
    }
}
