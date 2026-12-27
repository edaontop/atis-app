using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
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

    static readonly Brush Green = Brush("#1B7F4B"), Amber = Brush("#9A6200"), Red = Brush("#B3261E"), Gray = Brush("#5B6670");

    /// <summary>Started with --dev: shows checks, test data and failures, and writes the log. Pilots get the simple window.</summary>
    static readonly bool Developer = Environment.GetCommandLineArgs().Contains("--dev");

    readonly HttpClient http = WebSource.CreateClient();
    readonly TestSimulator simulator = new();
    readonly SpeakerOutput output = new(Random.Shared.NextDouble);
    readonly DecisionLog log = new(Path.Combine(DataFolder, "logs"));
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(0.5) };
    AirportDatabase? database;
    AtisSession? session;
    string logProblem = "";
    bool on;

    static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtisApp");
    TestScenario? Scenario => ScenarioBox.SelectedItem as TestScenario;   // null = live data

    public MainWindow()
    {
        InitializeComponent();
        if (Developer)
        {
            Title = "ATIS (developer)";
            PanelTitle.Text = "Test aircraft";
            PanelNote.Text = "Works without a flight simulator";
        }
        else
        {
            foreach (var e in new UIElement[] { DevData, DevPosition, LogButton, ChecksTitle, ChecksPanel }) e.Visibility = Visibility.Collapsed;
            Height = 560;
        }
        ScenarioBox.ItemsSource = new object[] { "Live, real data" }.Concat(TestScenario.All).ToList();
        ScenarioBox.SelectedIndex = 0;
        NetworkBox.ItemsSource = new[] { "VATSIM", "IVAO", "None" };
        NetworkBox.SelectedIndex = 0;
        timer.Tick += (_, _) => Tick();
        Loaded += async (_, _) => await LoadAsync();
        Closed += (_, _) => { timer.Stop(); output.Dispose(); http.Dispose(); };
        ShowLabels();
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
        StartSession();
        PowerButton.IsEnabled = true;
        ShowStatus();
        timer.Start();
    }

    // A new session forgets everything, so made-up data never mix with real data
    void StartSession()
    {
        if (database == null) return;
        session?.Update(null, DateTime.UtcNow);
        var scenario = Scenario;
        var client = scenario != null && simulator.Airport is { } a ? scenario.CreateClient(a) : http;
        session = new AtisSession(database, new AirportReporter(new WebSource(client)), new AtisDecider(new LandingHistory(), new AtisGenerator()), output)
        {
            Decided = !Developer ? null : (report, decision) =>
            {
                try { log.Add(report, decision, DateTime.UtcNow, scenario); logProblem = ""; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { logProblem = "Log not saved: " + e.Message; }
            }
        };
        ApplySettings();
    }

    void Tick()
    {
        if (on && FlyBox.IsChecked == true) DistanceSlider.Value -= 0.5;   // 60 NM a minute, sped up for testing
        session!.Update(on ? simulator.Read() : null, DateTime.UtcNow);
        ShowStatus();
    }

    void FindAirport()
    {
        simulator.Airport = database?.Find(AirportBox.Text);
        FrequencyBox.ItemsSource = simulator.Airport?.Frequencies.Where(f => f.Kind == BroadcastKind.Atis)
            .Select(f => new FrequencyItem(f.Mhz, FormattableString.Invariant($"{f.Mhz:F3}  {f.Description}"))).ToList();
        FrequencyBox.SelectedIndex = 0;
        simulator.Mhz = (FrequencyBox.SelectedItem as FrequencyItem)?.Mhz ?? 0;
    }

    void ApplySettings()
    {
        if (session == null) return;
        session.Settings = new SessionSettings
        {
            Network = (Network)NetworkBox.SelectedIndex,
            Decision = new DecisionOptions { PlayOverNetworkAtis = PlayOverBox.IsChecked == true }
        };
    }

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
        ShowScenario();
        if (!on) { Show("OFF", Gray, "Radio is off", "Choose an airport and turn the radio on."); return; }
        if (simulator.Airport == null) { Show("NOTHING", Gray, "Unknown airport", "Enter a four-letter code, such as LKPR."); return; }
        if (FrequencyBox.Items.Count == 0) { Show("SILENT", Gray, simulator.Airport.Name, "This airport has no known ATIS frequency."); return; }
        var s = session!.Status;
        if (s.Airport == null) { Show("OUT OF RANGE", Gray, simulator.Airport.Name, "Come closer or climb."); return; }
        if (s.Decision is not { } d) { Show("CHECKING", Gray, s.Airport.Name, Developer && s.Problems.Count > 0 ? string.Join(" ", s.Problems) : "Comparing the sources."); return; }

        var (badge, color) = d.Outcome switch { Outcome.Real => ("REAL ATIS", Green), Outcome.Generated => ("GENERATED, NOT REAL", Amber), _ => ("SILENT", Gray) };
        if (!Developer)
        {
            string text = d.Outcome switch
            {
                Outcome.Real => $"Real-world ATIS, issued at {d.Time:HH:mm}Z.",
                Outcome.Generated => $"No usable real ATIS, so this one is made from the weather report of {d.Time:HH:mm}Z.",
                _ => d.Reason
            };
            // The pilot must know when a controller's ATIS is the valid one
            if (d.Outcome != Outcome.Silent && d.Checks[0].Result == CheckResult.Failed) text += " A controller broadcasts another ATIS on the network, and that one applies.";
            Show(badge, color, s.Airport.Name, text, text: d.Text);
            return;
        }
        string source = d.Time is { } t ? $"{d.Source}, {t:HH:mm}Z   Signal {s.Signal:P0}" : "";
        Show(badge, color, s.Airport.Name, d.Reason, string.Join("   ", new[] { source, logProblem }.Concat(s.Problems).Where(x => x.Length > 0)), d.Text, d.Checks);
    }

    void ShowScenario()
    {
        ScenarioPanel.Visibility = Scenario == null ? Visibility.Collapsed : Visibility.Visible;
        if (Scenario is not { } t) return;
        ScenarioText.Text = "Expected: " + t.Expected;
        var outcome = on ? session!.Status.Decision?.Outcome : null;
        bool right = outcome == t.Outcome;
        // The scenarios describe the default settings
        (ScenarioResult.Text, ScenarioResult.Foreground) = PlayOverBox.IsChecked == true || NetworkBox.SelectedIndex == (int)Network.None
            ? ("TEST DATA, not real. Use the default network settings to compare.", Gray)
            : outcome == null ? ("TEST DATA, not real", Gray) : right ? ("TEST DATA, not real. Correct decision", Green) : ("TEST DATA, not real. WRONG decision", Red);
    }

    void Show(string badge, Brush color, string heading, string reason, string source = "", string text = "", IReadOnlyList<Check>? checks = null)
    {
        BadgeText.Text = badge;
        Badge.Background = color;
        Heading.Text = heading;
        Reason.Text = reason;
        SourceLine.Text = source;
        if (AtisText.Text != text) AtisText.Text = text;
        ChecksList.ItemsSource = checks?.Select(c => c.Result switch
        {
            CheckResult.Passed => new CheckRow("OK", Green, c.Name, c.Detail),
            CheckResult.Failed => new CheckRow("Failed", Red, c.Name, c.Detail),
            _ => new CheckRow("Unknown", Gray, c.Name, c.Detail)
        }).ToList();
    }

    void AirportChanged(object sender, TextChangedEventArgs e) { if (database == null) return; FindAirport(); if (Scenario != null) StartSession(); }
    void FrequencyChanged(object sender, SelectionChangedEventArgs e) { if (FrequencyBox.SelectedItem is FrequencyItem f) simulator.Mhz = f.Mhz; }
    void PositionChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (IsInitialized) ShowLabels(); }
    void SettingsChanged(object sender, RoutedEventArgs e) => ApplySettings();

    void ScenarioChanged(object sender, SelectionChangedEventArgs e) => StartSession();

    void LogClicked(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(log.Folder);
        Process.Start(new ProcessStartInfo(log.Folder) { UseShellExecute = true });
    }

    void PowerClicked(object sender, RoutedEventArgs e)
    {
        on = !on;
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
