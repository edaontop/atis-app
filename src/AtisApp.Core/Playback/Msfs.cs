using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;

namespace AtisApp.Core.Playback;

/// <summary>Microsoft Flight Simulator 2020 and 2024 on this PC. Speaks the SimConnect protocol over the simulator's own pipe,
/// so Microsoft's SimConnect.dll does not have to be shipped with the app.</summary>
public class Msfs(string pipeName = Msfs.PipeName) : SimulatorLink
{
    public const string PipeName = @"Microsoft Flight Simulator\SimConnect";

    // The protocol of MSFS 2020, which 2024 understands too
    const int Protocol = 5;
    const int Open = 0x01, AddToDefinition = 0x0c, RequestData = 0x0e;          // what we send
    const int Quit = 3, ObjectData = 8;                                         // what we receive
    const int Float64 = 4, String8 = 5;
    const int EverySecond = 4;

    record Variable(string Name, string? Unit);

    static readonly Variable[] Variables =
    [
        new("PLANE LATITUDE", "degrees"), new("PLANE LONGITUDE", "degrees"), new("PLANE ALTITUDE", "feet"),
        .. Com(1), .. Com(2)
    ];
    const int Common = 3, PerRadio = 6;

    static Variable[] Com(int n) =>
    [
        new($"COM ACTIVE FREQUENCY:{n}", "MHz"), new($"COM RECEIVE:{n}", "Bool"), new($"COM VOLUME:{n}", "Percent"),
        new($"COM STATUS:{n}", "Enum"), new($"COM ACTIVE FREQ TYPE:{n}", null), new($"COM ACTIVE FREQ IDENT:{n}", null)
    ];

    public override string Name => "MSFS";

    protected override async Task ReadAsync(Action<IReadOnlyList<RadioState>> report, CancellationToken cancel)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(500, cancel);

        int sent = 0;
        async Task Send(int type, Action<BinaryWriter> content)
        {
            var body = new MemoryStream();
            content(new BinaryWriter(body));
            var packet = new byte[16 + body.Length];
            BinaryPrimitives.WriteInt32LittleEndian(packet, packet.Length);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), Protocol);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), 0xf0000000 | (uint)type);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(12), sent++);
            body.ToArray().CopyTo(packet, 16);
            await pipe.WriteAsync(packet, cancel);
        }

        async Task AskAsync()
        {
            await Send(Open, w =>
            {
                Text(w, "ATIS app", 256);
                w.Write(0); w.Write((byte)0);
                Text(w, "HK", 3);
                foreach (int version in new[] { 11, 0, 62651, 3 }) w.Write(version);
            });
            // One request per variable, so that an unknown one does not break the others
            for (int n = 0; n < Variables.Length; n++)
            {
                int i = n;
                var (name, unit) = Variables[i];
                await Send(AddToDefinition, w =>
                {
                    w.Write(i);
                    Text(w, name, 256);
                    Text(w, unit ?? "", 256);
                    w.Write(unit == null ? String8 : Float64);
                    w.Write(0f);
                    w.Write(uint.MaxValue);
                });
                await Send(RequestData, w => { foreach (int x in new[] { i, i, 0, EverySecond, 0, 0, 0, 0 }) w.Write(x); });
            }
        }
        // Not awaited here: both sides would wait for the other one to read
        var asking = AskAsync();

        var values = new object?[Variables.Length];
        var header = new byte[12];
        while (true)
        {
            await pipe.ReadExactlyAsync(header, cancel);
            if (asking.IsFaulted) await asking;
            int size = BinaryPrimitives.ReadInt32LittleEndian(header), type = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8));
            if (size is < 12 or > 1 << 20) throw new InvalidDataException("unknown answer");
            var data = new byte[size - 12];
            await pipe.ReadExactlyAsync(data, cancel);
            if (type == Quit) return;
            // request, object, definition, flags, entry, out of, count, then the value
            if (type != ObjectData || data.Length < 36) continue;
            int index = BinaryPrimitives.ReadInt32LittleEndian(data);
            if (index < 0 || index >= values.Length) continue;
            values[index] = Variables[index].Unit == null
                ? Encoding.Latin1.GetString(data, 28, 8).Split('\0')[0].Trim()
                : BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(28));
            if (values[0] is not double lat || values[1] is not double lon || values[2] is not double feet) continue;

            RadioState? Radio(int n)
            {
                int i = Common + PerRadio * (n - 1);
                if (values[i] is not double mhz) return null;
                bool receives = values[i + 1] is not 0.0;
                bool works = values[i + 3] is not (1.0 or 2.0 or 3.0);   // missing, without power, failed
                double volume = values[i + 2] is double percent ? Math.Clamp(percent / 100, 0, 1) : 1;
                return new RadioState(ToMhz(mhz), lat, lon, feet, receives && works ? volume : 0)
                {
                    Name = "COM" + n,
                    Station = values[i + 4] is "ATIS" && values[i + 5] is string { Length: > 0 } station ? station : null
                };
            }
            if (Radio(1) is { } com1) report(Radio(2) is { } com2 ? [com1, com2] : [com1]);
        }
    }

    static void Text(BinaryWriter w, string text, int length)
    {
        var bytes = new byte[length];
        Encoding.Latin1.GetBytes(text, bytes);
        w.Write(bytes);
    }
}
