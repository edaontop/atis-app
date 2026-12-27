# ATIS app for VATSIM (working title)

Tune an ATIS frequency in Microsoft Flight Simulator. When nobody is broadcasting it on VATSIM, this app reads the ATIS to you like a real radio.

- Uses the real-world ATIS when it is recent and agrees with the METAR
- Otherwise builds one from the METAR and estimates the runway from live traffic
- Plays on your PC only and never transmits on the VATSIM network

**Status:** early development, not usable yet. The build plan is in [PLAN.md](PLAN.md) (in Czech).

For flight simulation only. Not affiliated with VATSIM.

## Build

Needs Windows and the .NET 10 SDK.

```powershell
dotnet test
dotnet run --project src/AtisApp
dotnet run --project tools/AirportInfo -- LKPR KJFK   # what every source says
```

## Data

- [VATSIM](https://vatsim.net) network data and METAR
- [aviationweather.gov](https://aviationweather.gov) METAR
- [atis.info](https://atis.info) US digital ATIS
- [adsb.lol](https://www.adsb.lol) live aircraft, [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/)
- [OurAirports](https://ourairports.com/data/) airports, frequencies and runways

## License

[MIT](LICENSE)
