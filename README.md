# ATIS app for VATSIM and IVAO (working title)

Tune an ATIS frequency in Microsoft Flight Simulator. When nobody is broadcasting it on the network, this app reads the ATIS to you like a real radio.

- Uses the real-world ATIS when it is recent and agrees with the METAR
- Otherwise builds one from the METAR and estimates the runway from live traffic
- Works at about 1,200 airports worldwide: every one with a known ATIS frequency and a current METAR
- Plays on your PC only and never transmits on the network

**Status:** early development. The test window works without a simulator; the simulator connection is not built yet. The build plan is in [PLAN.md](PLAN.md) (in Czech).

For flight simulation only. Not affiliated with VATSIM or IVAO.

## Build

Needs Windows and the .NET 10 SDK.

```powershell
dotnet test
dotnet run --project src/AtisApp                      # what pilots see
dotnet run --project src/AtisApp -- --dev             # test aircraft, test scenarios, checks and the decision log
./publish.ps1                                         # one file, dist/AtisApp.exe
dotnet run --project tools/AirportInfo -- LKPR KJFK   # what every source says, and the decision
dotnet run --project tools/AirportInfo -- --audit       # check all airports in the world
dotnet run --project tools/AirportInfo -- --accuracy 15 # compare our runway with the real US ATIS
```

## Data

- [VATSIM](https://vatsim.net) and [IVAO](https://ivao.aero) network data, VATSIM METAR
- [aviationweather.gov](https://aviationweather.gov) METAR
- [atis.info](https://atis.info) US digital ATIS
- [adsb.lol](https://www.adsb.lol) live aircraft, [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/)
- [OurAirports](https://ourairports.com/data/) airports, frequencies and runways
- [FAA NASR](https://www.faa.gov/air_traffic/flight_info/aeronav/aero_data/) US frequencies

## License

[MIT](LICENSE)
