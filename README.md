## A Cities: Skylines Asian Rush Hour Mod

I made this for my own cities. I adapted [Real Time](https://github.com/dymanoid/RealTime)’s citizen schedules for Asian cities and reworked [TM:PE](https://github.com/CitiesSkylinesMods/TMPE)’s lane management to respond to traffic demand. The idea is to let cars use a second turn lane when queues build up, especially near highway exits.

I based the traffic patterns mostly on [Singapore’s LTA DataMall](https://datamall.lta.gov.sg/content/datamall/en/dynamic-data.html) and [Hong Kong’s Transport Department](https://data.gov.hk/en-data/dataset/hk-td-sm_4-traffic-data-strategic-major-roads). I’d have included Japan and South Korea too, but the data I found was less granular.

## To build

You’ll need Cities: Skylines 1, PowerShell 7 and a .NET SDK.

```sh
pwsh tests/Run.ps1
pwsh build.ps1 -Managed "/path/to/Cities_Data/Managed"
```

Unzip `dist/RushHour.zip` into your local mods folder. Disable Real Time and TM:PE to avoid conflicts, then turn on `Automatic lane management` in settings.

[CI and draft releases](.github/BUILD.md)
