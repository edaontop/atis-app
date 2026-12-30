using System.Diagnostics;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Navigation;
using AtisApp.Core.Acars;

namespace AtisApp;

public partial class AcarsWindow : Window
{
    readonly HttpClient http;

    /// <summary>The settings with the changes made here.</summary>
    public UserSettings Settings { get; private set; }

    public AcarsWindow(UserSettings settings, HttpClient http)
    {
        InitializeComponent();
        Settings = settings;
        this.http = http;
        OnBox.IsChecked = settings.AcarsOn;
        CodeBox.Password = UserSettings.Unprotect(settings.AcarsSecret);
        StationBox.Text = settings.AcarsStation;
    }

    string Code => CodeBox.Password.Trim();

    string? Mistake() =>
        Code.Length == 0 ? "Enter the logon code." :
        !Regex.IsMatch(StationBox.Text, "^[A-Z0-9]{3,7}$") ? "The station name needs 3 to 7 letters or digits." : null;

    void Changed(object sender, RoutedEventArgs e)
    {
        Result.Text = "";
        HowTo.Text = $"In the aircraft, send a free text to {StationBox.Text} with an airport code, such as LKPR or EGLL ARR. The answer takes about a minute.";
    }

    async void TestClicked(object sender, RoutedEventArgs e)
    {
        if (Mistake() is { } mistake)
        {
            Result.Text = mistake;
            return;
        }
        TestButton.IsEnabled = false;
        Result.Text = "Asking the ACARS network.";
        try
        {
            await new Hoppie(http, Code, StationBox.Text).PingAsync();
            Result.Text = "The code works.";
        }
        catch (Exception problem) when (problem is AcarsException or HttpRequestException)
        {
            Result.Text = AtisStation.Explain(problem);
        }
        TestButton.IsEnabled = true;
    }

    void SaveClicked(object sender, RoutedEventArgs e)
    {
        bool on = OnBox.IsChecked == true;
        if (on && Mistake() is { } mistake)
        {
            Result.Text = mistake;
            return;
        }
        Settings = Settings with { AcarsOn = on, AcarsSecret = UserSettings.Protect(Code), AcarsStation = StationBox.Text };
        DialogResult = true;
    }

    void LinkClicked(object sender, RequestNavigateEventArgs e) =>
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
}
