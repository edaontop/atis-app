# ATIS app for VATSIM and IVAO (working title)

Tune an ATIS frequency in Microsoft Flight Simulator or X-Plane. When nobody is broadcasting it on the network, this app reads the ATIS to you like a real radio.

- Uses the real-world ATIS when it is recent and agrees with the METAR
- Otherwise builds one from the METAR and estimates the runway from live traffic
- Knows the ATIS frequency of about 1,370 airports with a current METAR; the simulator adds the ones it knows itself
- Reads every text back before playing it and stays silent when anything in it is not in the sources
- Follows the official order and wording: FAA JO 7110.65 in North America, ICAO Annex 11 / SERA.9010 elsewhere, with magnetic wind
- Says where each part comes from: real, verified, estimated or made up
- Reads COM1 and COM2, the volume knobs and the aircraft position by itself, nothing to install in the simulator
- Knows who is online on VATSIM and IVAO
- Sends the ATIS to the cockpit as text through Hoppie's ACARS when you ask for it (optional)
- Plays on your PC only and never transmits on the network

**Status:** early development. The connections to MSFS 2020/2024 and X-Plane 11/12 are built; MSFS works in a first test, X-Plane has only been tested with a pretend simulator. Without a simulator, choose "By hand" in the window.

For flight simulation only. Not affiliated with VATSIM or IVAO.

## Download

[**Download AtisApp.exe**](https://github.com/edaontop/atis-app/releases/download/latest/AtisApp.exe) (Windows 10 or 11, nothing to install). It is rebuilt after every change. Windows may warn about an unknown publisher: choose "More info", then "Run anyway".

**Two voices at once?** The simulator has an ATIS of its own on the same frequency. In MSFS turn off "ATC Voices" in the options (Assistance, User Experience).

## ATIS as a text message (Hoppie)

Works in aircraft that can send free text (telex) through [Hoppie's ACARS](https://www.hoppie.nl/acars/). Not yet tested in a real cockpit.

1. Open "Hoppie settings", enter your own Hoppie logon code (the same one as in the aircraft) and turn on "Answer ATIS requests".
2. In the aircraft, send a free text to the station name shown there, with an airport code: `LKPR`, `EGLL ARR` or `EGLL DEP`.
3. The answer comes in about a minute. It says first whether it is a real-world ATIS or made from the METAR.

The app must be listening, with a flight running. It polls once every 45 to 75 seconds, as the network asks, and never writes to an aircraft that did not ask. The logon code is stored encrypted on your PC and sent only to hoppie.nl.

## Build

Needs Windows and the .NET 10 SDK.

```powershell
dotnet test
dotnet run --project src/AtisApp                      # what pilots see
dotnet run --project src/AtisApp -- --dev             # also the aircraft position, checks and the decision log
./publish.ps1                                         # one file, dist/AtisApp.exe
dotnet run --project tools/AirportInfo -- --fake-msfs LKTB # pretend to be MSFS (or --fake-xplane)
dotnet run --project tools/AirportInfo -- LKPR KJFK   # what every source says, and the decision
dotnet run --project tools/AirportInfo -- --audit       # check all airports in the world
dotnet run --project tools/AirportInfo -- --accuracy 15 # compare our runway with the real US ATIS
```

## Data

- [VATSIM](https://vatsim.net) and [IVAO](https://ivao.aero) network data, VATSIM METAR
- [aviationweather.gov](https://aviationweather.gov) METAR
- [atis.info](https://atis.info) US digital ATIS
- [atis.guru](https://atis.guru) digital ATIS worldwide, used with permission, one airport at a time on request
- [World Magnetic Model 2025](https://www.ncei.noaa.gov/products/world-magnetic-model) by NOAA and the British Geological Survey
- [FlightGear](https://gitlab.com/flightgear/fgdata) ATIS frequencies and ILS runways, GPL, see [data/flightgear](data/flightgear)
- [adsb.lol](https://www.adsb.lol) live aircraft, [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/)
- [OurAirports](https://ourairports.com/data/) airports, frequencies and runways
- [FAA NASR](https://www.faa.gov/air_traffic/flight_info/aeronav/aero_data/) US frequencies
- [Hoppie's ACARS](https://www.hoppie.nl/acars/) text messages, with your own logon code

## License

[MIT](LICENSE)
