using System.Net;
using System.Net.Sockets;
using System.Text;
using Server;
using Shared;

Console.OutputEncoding = Encoding.UTF8;

if (args.Contains("--test"))
{
    await Framing.SelfTestAsync();
    await ClinicDb.SelfTestAsync();
    Console.WriteLine("ALL SERVER SELF-TESTS PASSED (D1, D3, D5, D6, D7)!");
    return;
}

int port = args.Length > 0 && int.TryParse(args[0], out var p) ? p : 5000;
var baseDir = Path.Combine(AppContext.BaseDirectory, "data");
Directory.CreateDirectory(baseDir);
var dbPath = Path.Combine(baseDir, "clinic.db");
var db = new ClinicDb(dbPath, Path.Combine(baseDir, "uploads"));

var listener = new TcpListener(IPAddress.Any, port);
listener.Start();

Console.WriteLine($"=== CLINIC SERVER LISTENING ON PORT {port} ===");
foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList.Where(a => a.AddressFamily == AddressFamily.InterNetwork))
    Console.WriteLine($"  LAN IP: {ip}:{port}");
Console.WriteLine($"DB: {dbPath}");
Console.WriteLine("SQL kiem tra D5/D7: SELECT Status, COUNT(*) FROM Visits GROUP BY Status;");
Console.WriteLine("                    SELECT COUNT(*), COUNT(DISTINCT QueueNumber) FROM Visits;");

while (true)
{
    var client = await listener.AcceptTcpClientAsync();
    _ = Task.Run(async () =>
    {
        try
        {
            client.NoDelay = true;
            using var _ = client;
            using var stream = client.GetStream();
            while (await Framing.ReadAsync(stream) is { } req)
            {
                var (resp, bin) = await db.HandleAsync(req.Msg, req.Bin);
                await Framing.WriteAsync(stream, resp, bin);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException)
        {
            // Client ngắt mạng đột ngột (D5) -> bỏ qua socket đó, không sập Server
        }
    });
}