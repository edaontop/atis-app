using AtisApp.Core.Playback;

namespace AtisApp.Tests;

public class SimulatorTests
{
    static async Task<IReadOnlyList<RadioState>> Wait(SimulatorLink link, Func<IReadOnlyList<RadioState>, bool> until)
    {
        for (int i = 0; i < 300; i++) { if (until(link.Radios)) return link.Radios; await Task.Delay(50); }
        return link.Radios;
    }

    static bool Both(IReadOnlyList<RadioState> r) => r.Count == 2 && r[1].Volume < 1;

    static void CheckRadios(IReadOnlyList<RadioState> r)
    {
        Assert.Equal(["COM1", "COM2"], r.Select(x => x.Name));
        Assert.Equal(121.5, r[0].Mhz, 3);
        Assert.Equal(128.08, r[1].Mhz, 3);
        Assert.Equal(50.1, r[1].Lat, 4);
        Assert.Equal(14.26, r[1].Lon, 4);
        Assert.Equal(6000, r[1].AltitudeFeet, 1);
        Assert.Equal(0.6, r[1].Volume, 3);
    }

    [Fact]
    public async Task Msfs_radios_are_read()
    {
        string name = @"AtisTest\" + Guid.NewGuid();
        using var fake = new FakeMsfs(name, 50.1, 14.26, 6000, 128.08);
        using var link = new Msfs(name);
        link.Start();
        CheckRadios(await Wait(link, Both));
        Assert.Empty(fake.Errors);
        Assert.Null(link.Radios[1].Station);   // this simulator does not know the station, the rest still works

        fake.Values["COM ACTIVE FREQ TYPE:2|"] = "ATIS";
        fake.Values["COM ACTIVE FREQ IDENT:2|"] = "LKPR";
        Assert.Equal("LKPR", (await Wait(link, r => r.Count == 2 && r[1].Station != null))[1].Station);

        fake.Values["COM STATUS:2|Enum"] = 2.0;   // no power
        Assert.Equal(0, (await Wait(link, r => r[1].Volume == 0))[1].Volume);
        fake.Values["COM STATUS:2|Enum"] = 0.0;
        Assert.Equal(0.6, (await Wait(link, r => r[1].Volume > 0))[1].Volume, 3);
        fake.Values["COM RECEIVE:2|Bool"] = 0.0;   // not selected on the audio panel
        Assert.Equal(0, (await Wait(link, r => r[1].Volume == 0))[1].Volume);
    }

    [Fact]
    public async Task Msfs_restart_is_survived()
    {
        string name = @"AtisTest\" + Guid.NewGuid();
        using var link = new Msfs(name);
        link.Start();   // the app may run first
        using (new FakeMsfs(name, 50.1, 14.26, 6000, 128.08)) Assert.Equal(2, (await Wait(link, Both)).Count);
        Assert.Empty(await Wait(link, r => r.Count == 0));
        using (new FakeMsfs(name, 50.1, 14.26, 6000, 128.08)) Assert.Equal(2, (await Wait(link, Both)).Count);
    }

    [Fact]
    public async Task XPlane_radios_are_read()
    {
        using var fake = new FakeXPlane(0, 50.1, 14.26, 6000, 128.08);
        var link = new XPlane(fake.Port);
        link.Start();
        CheckRadios(await Wait(link, Both));
        fake.Values["sim/cockpit2/radios/actuators/com2_power"] = 0;
        Assert.Equal(0, (await Wait(link, r => r[1].Volume == 0))[1].Volume);

        link.Dispose();
        for (int i = 0; i < 40 && fake.Asked > 0; i++) await Task.Delay(50);
        Assert.Equal(0, fake.Asked);   // X-Plane must not keep sending
    }

    [Fact]
    public async Task XPlane_restart_is_survived()
    {
        int port;
        using var link = new XPlane(port = new Random().Next(50000, 60000));
        link.Start();
        using (new FakeXPlane(port, 50.1, 14.26, 6000, 128.08)) Assert.Equal(2, (await Wait(link, Both)).Count);
        Assert.Empty(await Wait(link, r => r.Count == 0));
        using (new FakeXPlane(port, 50.1, 14.26, 6000, 128.08)) Assert.Equal(2, (await Wait(link, Both)).Count);
    }
}
