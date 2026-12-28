using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using AtisApp.Audio;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Playback;
using AtisApp.Core.Sources;

namespace AtisApp;

public partial class MainWindow : Window
{
    record FrequencyItem(double Mhz, string Text) { public override string ToString() => Text; }
    record CheckRow(string Result, Brush Color, string Name, string Detail);

    static readonly Brush Green = Brush("#1B7F4B"), Amber = Brush("#9A6200"), Blue = Brush("#1F5FAF"), Red = Brush("#B3261E"), Gray = Brush("#5B6670");

    /// <summary>Started with --dev: shows the aircraft position, checks and failures, and writes the log. Pilots get the simple window.</summary>
    static readonly bool Developer = Environment.GetCommandLineArgs().Contains("--dev");

    readonly HttpClient http = WebSource.CreateClient();
    readonly TestSimulator simulator = new();
    readonly SimulatorLink[] links = [new Msfs(), new XPlane()];
    readonly SpeakerOutput output = new(Random.Shared.NextDouble);
    readonly DecisionLog log = new(Path.Combine(DataFolder, "logs"));
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(0.5) };
    AirportDatabase? database;
    AtisSession? session;
    string logProblem = "", shownLinks = "";
    bool on, settingsLoaded;
    RadioState? radio;

    /// <summary>The radio comes from the flight simulator, not from this window.</summary>
    bool UsesSimulator => SourceBox.SelectedIndex == 0;

    static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtisApp");

    static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    public MainWindow()
    {
        InitializeComponent();
        if (Developer)
        {
            Title = "ATIS (developer)";
        }
        else
        {
            foreach (var e in new UIElement[] { DevPosition, LogButton, ChecksTitle, ChecksPanel }) e.Visibility = Visibility.Collapsed;
            Height = 560;
        }
        NetworkBox.ItemsSource = new[] { "VATSIM", "IVAO", "None" };
        SourceBox.ItemsSource = new[] { "Flight simulator", "By hand" };
        SourceBox.SelectedIndex = Developer ? 1 : 0;
        var saved = UserSettings.Load(SettingsFile);
        NetworkBox.SelectedIndex = Math.Max(0, NetworkBox.Items.IndexOf(saved.Network));
        VolumeSlider.Value = Math.Clamp(saved.Volume, 0, 1);
        PlayOverBox.IsChecked = saved.PlayOverNetworkAtis;
        IgnoreVolumeBox.IsChecked = saved.IgnoreAircraftVolume;
        settingsLoaded = true;
        timer.Tick += (_, _) => Tick();
        Loaded += async (_, _) => await LoadAsync();
        Closed += (_, _) => { timer.Stop(); SaveSettings(); foreach (var link in links) link.Dispose(); output.Dispose(); http.Dispose(); };
        ShowLabels();
        ShowSimulator();
        Show("LOADING", Gray, "Loading airports", "The first start downloads about 20 MB.");
    }

    async Task LoadAsync()
    {
        try
        {
            database = await Task.Run(() => AirportDatabase.LoadAsync(http, Path.Combine(DataFolder, "airports")));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            Show("ERROR", Red, "Could not load airports", e.Message + " Check the internet connection and start the app again.");
            return;
        }
        FindAirport();
        session = new AtisSession(database, new AirportReporter(new WebSource(http)), new AtisDecider(new LandingHistory(), new AtisGenerator()), output)
        {
            Decided = Developer ? WriteLog : null
        };
        ApplySettings();
        PowerButton.IsEnabled = true;
        foreach (var link in links) link.Start();
        if (UsesSimulator) TurnOn(true);   // in the aircraft the radio decides, there is nothing to press
        ShowStatus();
        timer.Start();
    }

    void WriteLog(AirportReport report, AtisDecision decision)
    {
        try { log.Add(report, decision, DateTime.UtcNow); logProblem = ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { logProblem = "Log not saved: " + e.Message; }
    }

    void Tick()
    {
        if (on && !UsesSimulator && FlyBox.IsChecked == true) DistanceSlider.Value -= 0.5;   // 60 NM a minute, sped up for testing
        radio = !UsesSimulator ? simulator.Read() : session!.Choose(links.FirstOrDefault(l => l.Radios.Count > 0)?.Radios ?? []) is { } r
            ? r with { Volume = (IgnoreVolumeBox.IsChecked == true ? 1 : r.Volume) * VolumeSlider.Value } : null;
        session!.Update(on ? radio : null, DateTime.UtcNow, UsesSimulator ? null : simulator.Airport);
        ShowSimulator();
        ShowStatus();
    }

    void ShowSimulator()
    {
        ManualPanel.Visibility = UsesSimulator ? Visibility.Collapsed : Visibility.Visible;
        IgnoreVolumeBox.Visibility = UsesSimulator ? Visibility.Visible : Visibility.Collapsed;
        var link = links.FirstOrDefault(l => l.Radios.Count > 0);
        SimulatorNote.Text = !UsesSimulator ? "Choose the airport and frequency yourself."
            : link != null ? $"Connected to {link.Name}\n" + string.Join("\n", link.Radios.Select(r => FormattableString.Invariant($"{r.Name}  {r.Mhz:F3}  {(r.Volume > 0 ? $"volume {r.Volume * 100:F0}%" : "not heard")}")))
            : links.FirstOrDefault(l => l.Problem.Length > 0)?.Problem ?? "Waiting for MSFS or X-Plane. Start a flight and it connects by itself.";
    }

    void FindAirport()
    {
        simulator.Airport = database?.Find(AirportBox.Text);
        var items = simulator.Airport?.Frequencies.Where(f => f.Kind == BroadcastKind.Atis)
            .Select(f => new FrequencyItem(f.Mhz, FormattableString.Invariant($"{f.Mhz:F3}  {f.Description}"))).ToList() ?? [];
        if (items.Count == 0 && simulator.Airport != null) items.Add(new FrequencyItem(0, "not known, use the code"));
        FrequencyBox.ItemsSource = items;
        FrequencyBox.SelectedIndex = 0;
        simulator.Mhz = (FrequencyBox.SelectedItem as FrequencyItem)?.Mhz ?? 0;
    }

    void ApplySettings()
    {
        if (settingsLoaded) SaveSettings();
        if (session == null) return;
        session.Settings = new SessionSettings
        {
            Network = (Network)NetworkBox.SelectedIndex,
            Decision = new DecisionOptions { PlayOverNetworkAtis = PlayOverBox.IsChecked == true }
        };
    }

    void SaveSettings() => new UserSettings
    {
        Network = (string)NetworkBox.SelectedItem,
        Volume = VolumeSlider.Value,
        PlayOverNetworkAtis = PlayOverBox.IsChecked == true,
        IgnoreAircraftVolume = IgnoreVolumeBox.IsChecked == true
    }.Save(SettingsFile);

    void ShowLabels()
    {
        DistanceLabel.Text = $"Distance: {DistanceSlider.Value:F0} NM";
        HeightLabel.Text = $"Height: {HeightSlider.Value:N0} ft (range {RadioRange(HeightSlider.Value):F0} NM)";
        simulator.DistanceNm = DistanceSlider.Value;
        simulator.HeightFeet = HeightSlider.Value;
        simulator.Volume = VolumeSlider.Value;
    }

    static double RadioRange(double feet) => Core.RadioRange.LimitNm(feet);

    void ShowStatus()
    {
        ShowLinks(on && Developer ? session!.Status : SessionStatus.Nothing);
        if (!on) { Show("OFF", Gray, "Radio is off", UsesSimulator ? "Turn the radio on." : "Choose an airport and turn the radio on."); return; }
        if (UsesSimulator && radio == null) { Show("NO SIMULATOR", Gray, "Waiting for the simulator", "Start a flight in MSFS or X-Plane. The app connects by itself."); return; }
        if (!UsesSimulator && simulator.Airport == null) { Show("NOTHING", Gray, "Unknown airport", "Enter a four-letter code, such as LKPR."); return; }
        var s = session!.Status;
        if (s.Airport == null && UsesSimulator) { Show("LISTENING", Gray, "No ATIS on this frequency", "Tune an ATIS frequency on COM1 or COM2. If its airport is far away, come closer or climb."); return; }
        if (s.Airport == null) { Show("OUT OF RANGE", Gray, simulator.Airport!.Name, "Come closer or climb."); return; }
        if (s.Decision is not { } d) { Show("CHECKING", Gray, s.Airport.Name, Developer && s.Problems.Count > 0 ? string.Join(" ", s.Problems) : "Comparing the sources."); return; }

        var (badge, color) = d.Outcome switch { Outcome.Real => ("REAL ATIS", Green), Outcome.Generated when d.Parts.Any(p => p.Name.StartsWith("Runway") && p.Origin == Origin.Verified) => ("GENERATED, RUNWAY VERIFIED", Blue),
            Outcome.Generated when d.Parts.Any(p => p.Name.StartsWith("Runway") && p.Origin == Origin.Missing) => ("GENERATED, NO RUNWAY", Amber),
            Outcome.Generated => ("GENERATED, RUNWAY ESTIMATED", Amber), _ => ("SILENT", Gray) };
        if (UsesSimulator && radio!.Volume == 0 && d.Outcome != Outcome.Silent) (badge, color) = ("RADIO TURNED DOWN", Amber);
        if (!Developer)
        {
            string text = d.Outcome switch
            {
                Outcome.Real => $"Real-world ATIS, issued at {d.Time:HH:mm}Z.",
                Outcome.Generated => $"No usable real ATIS, so this one is made from the weather report of {d.Time:HH:mm}Z.",
                _ => d.Reason
            };
            // The pilot must know when a controller's ATIS is the valid one
            if (d.Outcome != Outcome.Silent && d.Checks[0].Result == CheckResult.Online) text += " A controller broadcasts another ATIS on the network, and that one applies.";
            Show(badge, color, s.Airport.Name, text, text: d.Text, parts: d.Parts);
            return;
        }
        string source = d.Time is { } t ? $"{d.Source}, {t:HH:mm}Z   Signal {s.Signal:P0}" : "";
        Show(badge, color, s.Airport.Name, d.Reason, string.Join("   ", new[] { source, logProblem }.Concat(s.Problems).Where(x => x.Length > 0)), d.Text, d.Checks, d.Parts);
    }

    // The links lead to the live services, which may have changed since. The log keeps the original answers.
    void ShowLinks(SessionStatus status)
    {
        string key = status.Airport?.Icao + string.Join("|", status.Answers.Select(a => a.Url + a.Time.Ticks));
        if (key == shownLinks) return;   // rebuilding them all the time would swallow clicks
        shownLinks = key;
        SourceLinks.Inlines.Clear();
        SourceLinks.Visibility = status.Answers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (status.Airport is not { } airport) return;
        SourceLinks.Inlines.Add(new Bold(new Run("Sources")));
        foreach (var a in status.Answers.OrderBy(a => a.Url.Contains("aviationweather") ? 0 : a.Url.Contains("metar") ? 1 : 2))
        {
            var url = new Uri(a.Url);
            string name = url.Host switch
            {
                "aviationweather.gov" => "METAR",
                "metar.vatsim.net" => "METAR, second source",
                "atis.info" => "Real ATIS, USA",
                "atis.guru" => "Real ATIS, world",
                "api.adsb.lol" => "Aircraft",
                "data.vatsim.net" => "VATSIM: who is online",
                "api.ivao.aero" => "IVAO: who is online",
                _ => url.Host
            };
            SourceLinks.Inlines.Add(new LineBreak());
            AddLink(name, url);
            if (url.Host == "api.adsb.lol")
            {
                SourceLinks.Inlines.Add(new Run("  "));
                AddLink("on a map", new Uri(FormattableString.Invariant($"https://adsb.lol/?lat={airport.Lat:F4}&lon={airport.Lon:F4}&zoom=11")));
            }
            SourceLinks.Inlines.Add(new Run($"   {url.Host}, read at {a.Time:HH:mm:ss}Z{(a.Text.Length == 0 ? ", nothing there" : "")}") { Foreground = Gray });
        }
        if (!status.Answers.Any(a => a.Url.Contains("atis.guru"))) AddCompareLink(airport.Icao);
    }

    // Worth a look even when the first source had an ATIS
    void AddCompareLink(string icao)
    {
        SourceLinks.Inlines.Add(new LineBreak());
        SourceLinks.Inlines.Add(new Run("Compare yourself: "));
        AddLink("atis.guru", new Uri("https://atis.guru/atis/" + icao));
    }

    void AddLink(string text, Uri url)
    {
        var link = new Hyperlink(new Run(text)) { NavigateUri = url, ToolTip = url.ToString() };
        link.RequestNavigate += (_, e) => Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        SourceLinks.Inlines.Add(link);
    }

    void Show(string badge, Brush color, string heading, string reason, string source = "", string text = "", IReadOnlyList<Check>? checks = null, IReadOnlyList<Part>? parts = null)
    {
        BadgeText.Text = badge;
        Badge.Background = color;
        Heading.Text = heading;
        Reason.Text = reason;
        SourceLine.Text = source;
        if (AtisText.Text != text) AtisText.Text = text;
        PartsTitle.Visibility = parts?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PartsList.ItemsSource = parts?.Select(p => p.Origin switch
        {
            Origin.Real => new CheckRow("Real", Green, p.Name, p.Detail),
            Origin.Verified => new CheckRow("Verified", Green, p.Name, p.Detail),
            Origin.Estimated => new CheckRow("Estimated", Amber, p.Name, p.Detail),
            Origin.Invented => new CheckRow("Made up", Red, p.Name, p.Detail),
            _ => new CheckRow("Left out", Gray, p.Name, p.Detail)
        }).ToList();
        ChecksList.ItemsSource = checks?.Select(c => c.Result switch
        {
            CheckResult.Passed => new CheckRow("OK", Green, c.Name, c.Detail),
            CheckResult.Online => new CheckRow("Online", Amber, c.Name, c.Detail),
            CheckResult.Failed => new CheckRow("Failed", Red, c.Name, c.Detail),
            _ => new CheckRow("Unknown", Gray, c.Name, c.Detail)
        }).ToList();
    }

    void AirportChanged(object sender, TextChangedEventArgs e) { if (database != null) FindAirport(); }
    void FrequencyChanged(object sender, SelectionChangedEventArgs e) { if (FrequencyBox.SelectedItem is FrequencyItem f) simulator.Mhz = f.Mhz; }
    void PositionChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (IsInitialized) ShowLabels(); }
    void SourceChanged(object sender, SelectionChangedEventArgs e) { if (session != null) { TurnOn(UsesSimulator); } else if (IsInitialized) ShowSimulator(); }
    void SettingsChanged(object sender, RoutedEventArgs e) => ApplySettings();

    void LogClicked(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(log.Folder);
        Process.Start(new ProcessStartInfo(log.Folder) { UseShellExecute = true });
    }

    void PowerClicked(object sender, RoutedEventArgs e) => TurnOn(!on);

    void TurnOn(bool value)
    {
        on = value;
        PowerButton.Content = on ? "Turn radio off" : "Turn radio on";
        Tick();
    }

    static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
