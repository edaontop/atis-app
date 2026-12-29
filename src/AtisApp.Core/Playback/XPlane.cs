using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AtisApp.Core.Playback;

/// <summary>X-Plane 11 and 12 on this PC. X-Plane sends any value to whoever asks for it over UDP (message RREF).</summary>
public class XPlane(int port = 49000) : SimulatorLink
{
    const string Position = "sim/flightmodel/position/", Radio = "sim/cockpit2/radios/actuators/";
    static readonly string[] Values =
    [
        Position + "latitude", Position + "longitude", Position + "elevation",
        Radio + "com1_frequency_hz_833", Radio + "com1_power", Radio + "audio_selection_com1", Radio + "audio_volume_com1",
        Radio + "com2_frequency_hz_833", Radio + "com2_power", Radio + "audio_selection_com2", Radio + "audio_volume_com2"
    ];
    const double FeetPerMeter = 3.28084;

    public override string Name => "X-Plane";
    protected virtual TimeSpan Silence => TimeSpan.FromSeconds(4);

    protected override async Task ReadAsync(Action<IReadOnlyList<RadioState>> report, CancellationToken cancel)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        udp.Connect(IPAddress.Loopback, port);
        await AskAsync(udp, timesPerSecond: 2, cancel);
        try
        {
            var values = new float?[Values.Length];
            while (true)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                limit.CancelAfter(Silence);
                byte[] packet = (await udp.ReceiveAsync(limit.Token)).Buffer;
                if (packet.Length < 5 || Encoding.ASCII.GetString(packet, 0, 4) != "RREF") continue;
                for (int i = 5; i + 8 <= packet.Length; i += 8)
                    if (BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(i)) is var index && index >= 0 && index < values.Length)
                        values[index] = BinaryPrimitives.ReadSingleLittleEndian(packet.AsSpan(i + 4));
                if (values.Any(v => v == null)) continue;
                double V(int i) => values[i]!.Value;
                RadioState Com(string name, int i)
                {
                    bool heard = V(i + 1) > 0 && V(i + 2) > 0;
                    return new(ToMhz(V(i)), V(0), V(1), V(2) * FeetPerMeter, heard ? Math.Clamp(V(i + 3), 0, 1) : 0) { Name = name };
                }
                report([Com("COM1", 3), Com("COM2", 7)]);
            }
        }
        finally
        {
            try { await AskAsync(udp, timesPerSecond: 0, default); } catch (SocketException) { }   // 0 stops the sending
        }
    }

    static async Task AskAsync(UdpClient udp, int timesPerSecond, CancellationToken cancel)
    {
        for (int i = 0; i < Values.Length; i++)
        {
            var packet = new byte[413];   // "RREF", 0, how often, our number, name padded to 400 bytes
            Encoding.ASCII.GetBytes("RREF", packet);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(5), timesPerSecond);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(9), i);
            Encoding.ASCII.GetBytes(Values[i], packet.AsSpan(13));
            await udp.SendAsync(packet, cancel);
        }
    }
}
