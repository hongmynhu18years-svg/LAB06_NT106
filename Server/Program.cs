using System.Net;
using System.Net.Sockets;
using PhongKham;

int port = args.Length > 0 ? int.Parse(args[0]) : 5000;
var clinic = new Clinic(args.Length > 1 ? args[1] : "data");
int delayMs = 0;   // lenh "cham 3000": tre phan hoi de demo ngat mang (D5)

var listener = new TcpListener(IPAddress.Any, port);
listener.Start();
Console.WriteLine($"May chu dang nghe cong {port}. Lenh: dem | tongket | cham <ms>");

_ = Task.Run(async () =>
{
    while (true)
    {
        var client = await listener.AcceptTcpClientAsync();
        _ = Task.Run(() => Serve(client));      // moi ket noi mot task -> gui anh nang khong chan ai
    }
});

while (true)
{
    var line = Console.ReadLine();
    if (line == null) await Task.Delay(Timeout.Infinite);
    if (line == "dem") Console.WriteLine(clinic.Count());
    else if (line == "tongket") Console.WriteLine(clinic.Summary());
    else if (line!.StartsWith("cham ") && int.TryParse(line[5..], out var ms)) delayMs = ms;
}

async Task Serve(TcpClient client)
{
    using (client)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var stream = client.GetStream();
            var (req, data) = await Net.ReadAsync<Request>(stream, cts.Token);
            var (res, outData) = clinic.Handle(req, data);
            if (req.Op != "state" && delayMs > 0) await Task.Delay(delayMs);
            if (req.Op != "state")
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} {req.Op,-9} {(res.Ok ? "OK  " : "LOI ")} {res.Message}");
            await Net.WriteAsync(stream, res, outData, cts.Token);
        }
        catch (Exception e) { Console.WriteLine("Ket noi loi: " + e.Message); }
    }
}
