# ATIS frequencies and ILS runways from FlightGear

`atis.csv` and `ils.csv` are extracts of `Airports/apt.dat.ws3.gz` and `Navaids/nav.dat.gz` from
[FlightGear's fgdata](https://gitlab.com/flightgear/fgdata), which come from X-Plane data by Robin A. Peel and the X-Plane community.

This folder is licensed under the **GNU General Public License, version 2 or later** (see `COPYING`), not under the MIT license of the app.
The app does not contain these files. It downloads them when it runs.

The ILS list is from 2013 and the frequencies from 2023, so treat both as hints. To rebuild them:

```powershell
dotnet run --project tools/AirportInfo -- --flightgear data/flightgear
```
