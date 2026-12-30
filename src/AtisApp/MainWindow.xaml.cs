using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using AtisApp.Audio;
using AtisApp.Core.Acars;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Playback;
using AtisApp.Core.Sources;

namespace AtisApp;

public partial class MainWindow : Window
{
    record FrequencyItem(double Mhz, string Text) { public override string ToString() => Text; }
    record RadioRow(string Name, string Frequency, string Note, Brush Color);
    record ValueCell(string Name, string Value, string Note, Brush Color);
    record CheckRow(string Result, Brush Color, string Name, string Detail);

    static readonly Brush Green = Brush("#1B7F4B"), Amber = Brush("#9A6200"), Blue = Brush("#1F5FAF"), Red = Brush("#B3261E");
    static readonly Brush Gray = Brush("#5B6670"), Lit = Brush("#F2B63C"), Unlit = Brush("#7E968C");

    /// <summary>Started with --dev: also shows the aircraft position and the checks, and writes the log.</summary>
    static readonly bool Developer = Environment.GetCommandLineArgs().Contains("--dev");

    readonly HttpClient http = WebSource.CreateClient();
    readonly TestSimulator simulator = new();
    readonly SimulatorLink[] links = [new Msfs(), new XPlane()];
    readonly SpeakerOutput output = new(Random.Shared.NextDouble);
    readonly DecisionLog log = new(Path.Combine(DataFolder, "logs"));
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(0.5) };
    AirportDatabase? database;
    AtisSession? session;
    Func<Hoppie, AtisStation>? createStation;
    AtisStation? station;
    UserSettings saved = new();
    string logProblem = "", shownLinks = "";
    bool listening, settingsLoaded, showParts = Developer;
    RadioState? radio;

    /// <summary>The radio comes from the flight simulator, not from this window.</summary>
    bool UsesSimulator => SourceBox.SelectedIndex == 0;

    static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtisApp");
    static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    public MainWindow()
    {
        InitializeComponent();
        if (Developer) Title = "ATIS (developer)";
        else foreach (var e in new UIElement[] { DevPosition, LogButton, ChecksTitle, ChecksList }) Display(e, false);
        NetworkBox.ItemsSource = new[] { "VATSIM", "IVAO", "None" };
        SourceBox.ItemsSource = new[] { "Simulator", "By hand" };
        SourceBox.SelectedIndex = Developer ? 1 : 0;
        saved = UserSettings.Load(SettingsFile);
        NetworkBox.SelectedIndex = Math.Max(0, NetworkBox.Items.IndexOf(saved.Network));
        VolumeSlider.Value = Math.Clamp(saved.Volume, 0, 1);
        PlayOverBox.IsChecked = saved.PlayOverNetworkAtis;
        settingsLoaded = true;
        timer.Tick += (_, _) => Tick();
        Loaded += async (_, _) => await LoadAsync();
        Closed += (_, _) => ShutDown();
        ShowLabels();
        ShowSimulator();
        Show("Loading", Gray, "Loading airports", "The first start downloads about 20 MB.");
    }

    void ShutDown()
    {
        timer.Stop();
        SaveSettings();
        station?.Dispose();
        foreach (var link in links) link.Dispose();
        output.Dispose();
        http.Dispose();
    }

    async Task LoadAsync()
    {
        try
        {
            database = await Task.Run(() => AirportDatabase.LoadAsync(http, Path.Combine(DataFolder, "airports")));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            Show("Error", Red, "Could not load airports", e.Message + " Check the internet connection and start the app again.");
            return;
        }
        FindAirport();
        var reporter = new AirportReporter(new WebSource(http));
        var decider = new AtisDecider(new LandingHistory(), new AtisGenerator());
        session = new AtisSession(database, reporter, decider, output)
        {
            Decided = Developer ? WriteLog : null
        };
        createStation = network => new AtisStation(database, reporter, decider, network, Random.Shared.NextDouble);
        ApplySettings();
        StartAcars();
        PowerButton.IsEnabled = true;
        foreach (var link in links) link.Start();
        if (UsesSimulator) Listen(true);
        ShowStatus();
        timer.Start();
    }

    void WriteLog(AirportReport report, AtisDecision decision)
    {
        try
        {
            log.Add(report, decision, DateTime.UtcNow);
            logProblem = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logProblem = "Log not saved: " + e.Message;
        }
    }

    void Tick()
    {
        if (listening && !UsesSimulator && FlyBox.IsChecked == true) DistanceSlider.Value -= 0.5;
        radio = UsesSimulator ? ReadAircraft() : simulator.Read();
        session!.Update(listening ? radio : null, DateTime.UtcNow, UsesSimulator ? null : simulator.Airport);
        // Polling without a flight would only load the free network
        if (listening && (!UsesSimulator || radio != null)) station?.Update(session.Settings, DateTime.UtcNow);
        ShowSimulator();
        ShowAcars();
        ShowStatus();
    }

    void StartAcars()
    {
        station?.Dispose();
        string code = UserSettings.Unprotect(saved.AcarsSecret);
        station = saved.AcarsOn && code.Length > 0 ? createStation?.Invoke(new Hoppie(http, code, saved.AcarsStation)) : null;
        ShowAcars();
    }

    void ShowAcars()
    {
        Display(AcarsNote, station != null);
        if (station == null) return;
        AcarsNote.Text = station.Problem.Length > 0 ? "Hoppie: " + station.Problem
            : station.LastAnswer.Length > 0 ? $"Hoppie: {station.LastAnswer}"
            : station.Connected ? $"Hoppie: ready as {station.Callsign}" : "Hoppie: not connected yet";
    }

    SimulatorLink? Connected => links.FirstOrDefault(l => l.Radios.Count > 0);

    RadioState? ReadAircraft()
    {
        var chosen = session!.Choose(Connected?.Radios ?? []);
        return chosen == null ? null : chosen with { Volume = chosen.Volume * VolumeSlider.Value };
    }

    void ShowSimulator()
    {
        Display(ManualPanel, !UsesSimulator);
        var link = Connected;
        var rows = UsesSimulator && link != null ? link.Radios.Select(Row).ToList() : [];
        if (RadioList.ItemsSource is not List<RadioRow> shown || !shown.SequenceEqual(rows)) RadioList.ItemsSource = rows;
        SimulatorNote.Text = !UsesSimulator ? "Choose the airport and frequency yourself."
            : link != null ? $"Connected to {link.Name}"
            : links.FirstOrDefault(l => l.Problem.Length > 0)?.Problem ?? "Not connected to a simulator";

        RadioRow Row(RadioState r)
        {
            bool heard = r.Name == radio?.Name && session?.Status.Airport != null;
            string volume = r.Volume > 0 ? $"volume {r.Volume * 100:F0}%" : "not heard";
            return new(r.Name, FormattableString.Invariant($"{r.Mhz:F3}"), volume, heard ? Lit : Unlit);
        }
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

    void SaveSettings()
    {
        saved = saved with
        {
            Network = (string)NetworkBox.SelectedItem,
            Volume = VolumeSlider.Value,
            PlayOverNetworkAtis = PlayOverBox.IsChecked == true
        };
        saved.Save(SettingsFile);
    }

    void ShowLabels()
    {
        VolumeLabel.Text = $"Volume {VolumeSlider.Value * 100:F0}%";
        DistanceLabel.Text = $"Distance: {DistanceSlider.Value:F0} NM";
        HeightLabel.Text = $"Height: {HeightSlider.Value:N0} ft (range {Core.RadioRange.LimitNm(HeightSlider.Value):F0} NM)";
        simulator.DistanceNm = DistanceSlider.Value;
        simulator.HeightFeet = HeightSlider.Value;
        simulator.Volume = VolumeSlider.Value;
    }

    void ShowStatus()
    {
        ShowLinks(listening && Developer ? session!.Status : SessionStatus.Nothing);
        if (ReasonToWait() is { } wait)
        {
            Show(wait.Badge, Gray, wait.Heading, wait.Hint);
            return;
        }

        var status = session!.Status;
        var decision = status.Decision!;
        var (badge, color) = Describe(decision);
        string name = status.Airport!.Name;
        if (Developer)
        {
            string source = decision.Time is { } time ? $"{decision.Source}, {time:HH:mm}Z   Signal {status.Signal:P0}" : "";
            string details = string.Join("   ", new[] { source, logProblem }.Concat(status.Problems).Where(x => x.Length > 0));
            Show(badge, color, name, decision.Reason, details, decision);
        }
        else Show(badge, color, name, Explain(decision), "", decision);
    }

    /// <returns>What to show while there is no decision yet, otherwise null.</returns>
    (string Badge, string Heading, string Hint)? ReasonToWait()
    {
        if (!listening)
            return ("Stopped", "Not listening", UsesSimulator ? "Press Start listening." : "Choose an airport and press Start listening.");
        if (UsesSimulator && radio == null)
            return ("No simulator", "Waiting for the simulator", "Start a flight in MSFS or X-Plane. The app connects by itself.");
        if (!UsesSimulator && simulator.Airport == null)
            return ("Unknown code", "Unknown airport", "Enter a four-letter code, such as LKPR.");

        var status = session!.Status;
        if (status.Airport == null && UsesSimulator)
            return ("Listening", "No ATIS on this frequency",
                "Tune an ATIS frequency on COM1 or COM2. If its airport is far away, come closer or climb.");
        if (status.Airport == null) return ("Out of range", simulator.Airport!.Name, "Come closer or climb.");
        if (status.Decision != null) return null;
        bool showProblems = Developer && status.Problems.Count > 0;
        return ("Checking", status.Airport.Name, showProblems ? string.Join(" ", status.Problems) : "Comparing the sources.");
    }

    (string Badge, Brush Color) Describe(AtisDecision decision)
    {
        if (decision.Outcome == Outcome.Silent) return ("Silent", Gray);
        if (UsesSimulator && radio!.Volume == 0)
            return (VolumeSlider.Value == 0 ? "The volume in this app is at zero" : "Radio turned down in the aircraft", Amber);
        if (decision.Outcome == Outcome.Real) return ("Real ATIS", Green);
        return RunwayOrigin(decision) switch
        {
            Origin.Verified => ("Generated, runway seen in use", Blue),
            Origin.Missing => ("Generated, no runway", Amber),
            _ => ("Generated, runway estimated", Amber)
        };
    }

    static Origin? RunwayOrigin(AtisDecision? decision) => decision?.Parts.FirstOrDefault(p => p.Name.StartsWith("Runway"))?.Origin;

    static string Explain(AtisDecision decision)
    {
        if (decision.Outcome == Outcome.Silent) return decision.Reason;
        string text = decision.Outcome == Outcome.Real
            ? $"Real-world ATIS, issued at {decision.Time:HH:mm}Z."
            : $"No usable real ATIS, so this one is made from the weather report of {decision.Time:HH:mm}Z.";
        bool onNetwork = decision.Checks[0].Result == CheckResult.Online;
        return onNetwork ? text + " A controller broadcasts another ATIS on the network, and that one applies." : text;
    }

    void ShowLinks(SessionStatus status)
    {
        string key = status.Airport?.Icao + string.Join("|", status.Answers.Select(a => a.Url + a.Time.Ticks));
        if (key == shownLinks) return;   // rebuilding them would swallow clicks
        shownLinks = key;
        SourceLinks.Inlines.Clear();
        Display(SourceLinks, status.Answers.Count > 0);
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
                string map = FormattableString.Invariant($"https://adsb.lol/?lat={airport.Lat:F4}&lon={airport.Lon:F4}&zoom=11");
                AddLink("on a map", new Uri(map));
            }
            string nothing = a.Text.Length == 0 ? ", nothing there" : "";
            SourceLinks.Inlines.Add(new Run($"   {url.Host}, read at {a.Time:HH:mm:ss}Z{nothing}") { Foreground = Gray });
        }
        if (!status.Answers.Any(a => a.Url.Contains("atis.guru"))) AddCompareLink(airport.Icao);
    }

    void AddCompareLink(string icao)
    {
        SourceLinks.Inlines.Add(new LineBreak());
        SourceLinks.Inlines.Add(new Run("Compare yourself: "));
        AddLink("atis.guru", new Uri("https://atis.guru/atis/" + icao));
    }

    void AddLink(string text, Uri url)
    {
        var link = new Hyperlink(new Run(text)) { NavigateUri = url, ToolTip = url.ToString(), Foreground = Green };
        link.RequestNavigate += (_, e) => Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        SourceLinks.Inlines.Add(link);
    }

    void Show(string badge, Brush color, string heading, string reason, string source = "", AtisDecision? decision = null)
    {
        string text = decision?.Text ?? "";
        BadgeText.Text = badge;
        Badge.Background = color;
        Heading.Text = heading;
        Reason.Text = reason;
        SourceLine.Text = source;
        if (AtisText.Text != text) AtisText.Text = text;
        Display(AtisText, text.Length > 0);
        ShowValues(text, decision);
        Display(PartsButton, decision?.Parts.Count > 0);
        PartsButton.Content = showParts ? "Hide where this comes from" : "Show where this comes from";
        Display(PartsPanel, showParts);
        PartsList.ItemsSource = decision?.Parts.Select(p => p.Origin switch
        {
            Origin.Real => new CheckRow("Real", Green, p.Name, p.Detail),
            Origin.Verified => new CheckRow("Verified", Green, p.Name, p.Detail),
            Origin.Estimated => new CheckRow("Estimated", Amber, p.Name, p.Detail),
            Origin.Invented => new CheckRow("Made up", Red, p.Name, p.Detail),
            _ => new CheckRow("Left out", Gray, p.Name, p.Detail)
        }).ToList();
        if (!Developer) return;
        ChecksList.ItemsSource = decision?.Checks.Select(c => c.Result switch
        {
            CheckResult.Passed => new CheckRow("OK", Green, c.Name, c.Detail),
            CheckResult.Online => new CheckRow("Online", Amber, c.Name, c.Detail),
            CheckResult.Failed => new CheckRow("Failed", Red, c.Name, c.Detail),
            _ => new CheckRow("Unknown", Gray, c.Name, c.Detail)
        }).ToList();
    }

    void ShowValues(string text, AtisDecision? decision)
    {
        var values = AtisReadout.From(text);
        Display(LetterPanel, values.Letter != null);
        LetterText.Text = values.Letter;
        (LetterNote.Text, LetterNote.Foreground) = decision?.Outcome == Outcome.Generated ? ("made up", Red) : ("real", Green);

        var origin = RunwayOrigin(decision);
        var runway = values.Runway != null
            ? new ValueCell("Runway", values.Runway, origin == Origin.Estimated ? "estimated" : "", Amber)
            : new ValueCell("Runway", "–", origin == Origin.Missing ? "not known" : "see the text", Gray);
        ValueCell[] cells = text.Length == 0 ? [] :
        [
            runway,
            Cell("Wind", values.Wind),
            Cell(values.Inches ? "Altimeter" : "QNH", values.Pressure),
            Cell("Temperature / dew point", values.Temperature),
            Cell("Visibility", values.Visibility)
        ];
        if (ValueList.ItemsSource is not ValueCell[] shown || !shown.SequenceEqual(cells)) ValueList.ItemsSource = cells;

        static ValueCell Cell(string name, string? value) => new(name, value ?? "–", value == null ? "see the text" : "", Gray);
    }

    static void Display(UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    void PartsClicked(object sender, RoutedEventArgs e)
    {
        showParts = !showParts;
        ShowStatus();
    }

    void AirportChanged(object sender, TextChangedEventArgs e)
    {
        if (database != null) FindAirport();
    }

    void FrequencyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FrequencyBox.SelectedItem is FrequencyItem f) simulator.Mhz = f.Mhz;
    }

    void PositionChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsInitialized) ShowLabels();
    }

    void SourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (session != null) Listen(UsesSimulator);
        else if (IsInitialized) ShowSimulator();
    }

    void SettingsChanged(object sender, RoutedEventArgs e) => ApplySettings();

    void LogClicked(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(log.Folder);
        Process.Start(new ProcessStartInfo(log.Folder) { UseShellExecute = true });
    }

    void AcarsClicked(object sender, RoutedEventArgs e)
    {
        var window = new AcarsWindow(saved, http) { Owner = this };
        if (window.ShowDialog() != true) return;
        saved = window.Settings;
        SaveSettings();
        StartAcars();
    }

    void PowerClicked(object sender, RoutedEventArgs e) => Listen(!listening);

    void Listen(bool value)
    {
        listening = value;
        PowerButton.Content = listening ? "Stop listening" : "Start listening";
        Tick();
    }

    static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
