using System.Text.Json;

namespace ClinicServer.Server;

public sealed class MessageDispatcher
{
    private readonly Func<string, string, CancellationToken, Task<string>> _handler;

    public MessageDispatcher(Func<string, string, CancellationToken, Task<string>> handler)
        => _handler = handler;

    public async Task<TcpFrame> DispatchAsync(ClientHandler sender, TcpFrame frame, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(frame.JsonPayload);
            string command = doc.RootElement.GetProperty("command").GetString() ?? "";
            string resultJson = await _handler(command, frame.JsonPayload, ct);
            return new TcpFrame(FrameType.Ack, resultJson);
        }
        catch (Exception ex)
        {
            string err = JsonSerializer.Serialize(new { ok = false, error = ex.Message });
            return new TcpFrame(FrameType.Error, err);
        }
    }
}
