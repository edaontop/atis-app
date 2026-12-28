using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>Answers like MSFS: checks every packet and sends the asked values. COM1 is on 121.5, COM2 on the given frequency.</summary>
class FakeMsfs : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly NamedPipeServerStream pipe;
    public readonly ConcurrentDictionary<string, object> Values = new();
    public readonly ConcurrentQueue<string> Errors = new();

    public FakeMsfs(string name, double lat, double lon, double feet, double mhz)
    {
        foreach (var (k, v) in new (string, object)[]
        {
            ("PLANE LATITUDE|degrees", lat), ("PLANE LONGITUDE|degrees", lon), ("PLANE ALTITUDE|feet", feet),
            ("COM ACTIVE FREQUENCY:1|MHz", 121.5), ("COM RECEIVE:1|Bool", 1.0), ("COM VOLUME:1|Percent", 100.0), ("COM STATUS:1|Enum", 0.0),
            ("COM ACTIVE FREQUENCY:2|MHz", mhz), ("COM RECEIVE:2|Bool", 1.0), ("COM VOLUME:2|Percent", 60.0), ("COM STATUS:2|Enum", 0.0)
        }) Values[k] = v;
        pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _ = Task.Run(RunAsync);
    }

    async Task RunAsync()
    {
        var names = new Dictionary<int, string>();
        var asked = new ConcurrentQueue<(int Request, int Definition)>();
        try
        {
            await pipe.WaitForConnectionAsync(stop.Token);
            while (true)
            {
                var head = new byte[16];
                await pipe.ReadExactlyAsync(head, stop.Token);
                int Int(byte[] b, int at) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at));
                var body = new byte[Int(head, 0) - 16];
                await pipe.ReadExactlyAsync(body, stop.Token);
                string Str(int at) => Encoding.Latin1.GetString(body, at, 256).Split('\0')[0];
                int type = Int(head, 8) & 0xff;
                int expected = type switch { 0x01 => 280, 0x0c => 528, 0x0e => 32, _ => -1 };
                if (body.Length != expected) Errors.Enqueue($"packet {type} has {body.Length} bytes");
                if (type == 0x01) { await SendAsync(2, new byte[296]); _ = Task.Run(FeedAsync); }
                if (type == 0x0c) names[Int(body, 0)] = Str(4) + "|" + Str(260);
                if (type == 0x0e) asked.Enqueue((Int(body, 0), Int(body, 4)));
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }

        async Task FeedAsync()
        {
            try
            {
                while (true)
                {
                    foreach (var (request, definition) in asked.ToArray())
                    {
                        if (!Values.TryGetValue(names[definition], out var value)) { await SendAsync(1, new byte[12]); continue; }   // unknown name: an exception, no data
                        var data = new byte[36];
                        BinaryPrimitives.WriteInt32LittleEndian(data, request);
                        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), definition);
                        if (value is double d) BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(28), d);
                        else Encoding.Latin1.GetBytes((string)value, data.AsSpan(28));
                        await SendAsync(8, data);
                    }
                    await Task.Delay(50, stop.Token);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    async Task SendAsync(int type, byte[] body)
    {
        var packet = new byte[12 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(packet, packet.Length);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), 5);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8), type);
        body.CopyTo(packet, 12);
        await pipe.WriteAsync(packet, stop.Token);
    }

    public void Dispose() { stop.Cancel(); pipe.Dispose(); }
}

/// <summary>Answers like X-Plane.</summary>
class FakeXPlane : IDisposable
{
    readonly UdpClient udp;
    readonly ConcurrentDictionary<int, string> asked = new();
    public readonly ConcurrentDictionary<string, float> Values = new();
    public int Port => ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    public int Asked => asked.Count;

    public FakeXPlane(int port, double lat, double lon, double feet, double mhz)
    {
        const string P = "sim/flightmodel/position/", R = "sim/cockpit2/radios/actuators/";
        foreach (var (k, v) in new (string, double)[]
        {
            (P + "latitude", lat), (P + "longitude", lon), (P + "elevation", feet / 3.28084),
            (R + "com1_frequency_hz_833", 121500), (R + "com1_power", 1), (R + "audio_selection_com1", 1), (R + "audio_volume_com1", 1),
            (R + "com2_frequency_hz_833", mhz * 1000), (R + "com2_power", 1), (R + "audio_selection_com2", 1), (R + "audio_volume_com2", 0.6)
        }) Values[k] = (float)v;
        udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
        _ = Task.Run(RunAsync);
    }

    async Task RunAsync()
    {
        IPEndPoint? client = null;
        try
        {
            while (true)
            {
                while (udp.Available > 0)
                {
                    var r = await udp.ReceiveAsync();
                    if (r.Buffer.Length != 413 || Encoding.ASCII.GetString(r.Buffer, 0, 5) != "RREF\0") continue;
                    client = r.RemoteEndPoint;
                    int index = BitConverter.ToInt32(r.Buffer, 9);
                    if (BitConverter.ToInt32(r.Buffer, 5) == 0) asked.TryRemove(index, out _);
                    else asked[index] = Encoding.ASCII.GetString(r.Buffer, 13, 400).Split('\0')[0];
                }
                if (client != null && !asked.IsEmpty)
                {
                    var packet = new List<byte>(Encoding.ASCII.GetBytes("RREF,"));
                    foreach (var (index, name) in asked) { packet.AddRange(BitConverter.GetBytes(index)); packet.AddRange(BitConverter.GetBytes(Values.GetValueOrDefault(name))); }
                    await udp.SendAsync(packet.ToArray(), packet.Count, client);
                }
                await Task.Delay(50);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
    }

    public void Dispose() => udp.Dispose();
}
