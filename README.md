# Road Construction Events

Road Construction Events is a Cities: Skylines II code mod that adds temporary single-lane construction zones.

Published Paradox Mods id: `142520`

## Features

- Random temporary single-lane road construction events
- Hard lane restrictions so cars route around the closed lane
- Invisible lane blockers so pathfinding treats the work zone like a real occupied lane
- Blocked lane-entry connections for turns and merges into the work zone
- Full-segment cone tapers, straight cone lines, barricades, signs, and repair patches
- Optional temporary alternating signals for one-lane work-zone traffic flow
- Optional warning icon above each active closure
- Optional police and road maintenance support vehicles when the city has available vehicles
- In-game settings for scheduling, traffic behavior, visuals, and scan limits
- Active closure lane data is temporarily restored before saving to avoid writing modified road state into the save
- Startup cleanup repairs orphaned lane closure data left behind by older test builds

## Recommended First Settings

- Active Road Closures: 1 to 3
- Closure Duration: 240 seconds
- Time Between New Closures: 60 seconds
- Hard Lane Closure: on
- Block Lane Entry Paths: on
- Physical Lane Blockers: on
- Full Segment Work Zones: on
- Avoid Lots And Driveways: on
- Avoid Middle Lanes: on

Raise the active closure count slowly after testing performance in a real city.

## Known Notes

This is still being tested. Keep a backup save while tuning closure count, closure duration, and support vehicle options.

## Source Code

GitHub: https://github.com/northernst11-bot/RoadConstructionEvents

This source code is released under the MIT License so anyone can use, copy, modify, publish, distribute, sublicense, or sell copies of the mod source. See `LICENSE` for the full license text.

## Build

Build the code mod with the bundled SDK:

```powershell
& 'C:\Users\stoot\OneDrive\Documents\New project\tools\dotnet-sdk\dotnet.exe' build 'C:\Users\stoot\OneDrive\Documents\New project\RoadConstructionEvents_src\RoadConstructionEvents\RoadConstructionEvents.csproj' -c Release
```
