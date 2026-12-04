# CemeteryTransfers

[한국어](README.ko.md) · [Paradox Mods](https://mods.paradoxplaza.com/mods/170616/Windows)

CemeteryTransfers dispatches a hearse from a nearby eligible crematorium when a cemetery has less than 5% of its capacity free. The mod runs automatically while your Cities: Skylines II city is playing and has no settings panel.

## How transfers work

- A cemetery becomes eligible at the next dispatch check when less than 5% of its capacity is free. Transfers stop once at least 5% is free. A cemetery with 1,000 spaces qualifies at 49 free spaces and stops at 50. The calculation uses the updated capacity after a facility upgrade.
- Each cemetery and each crematorium can take part in one transfer at a time. A hearse carries up to four bodies per round trip, within the vehicle's capacity. The mod checks whether the crematorium is operating, serves the cemetery's district, has room to receive the transfer, and has a hearse available.
- When several cemeteries are waiting, a cemetery moves to the back of the queue once a hearse is dispatched to it. Newly eligible cemeteries join the back. A cemetery temporarily blocked by a service district or route issue keeps its place while other cemeteries receive service.
- The hearse visits the cemetery and returns to the crematorium. The two facilities' storage counts change together when the hearse returns. The crematorium then processes the bodies at its normal rate. If the vehicle disappears or the route fails, the cemetery retains the bodies and the mod can try a different crematorium.
- At least half of the crematorium's capacity is reserved for ordinary calls. A facility with 101 spaces and 49 occupied can accept one body from a cemetery, leaving 51 spaces for ordinary calls. A facility with an ordinary dispatch pending receives no transfer assignment. A fleet of two or more keeps one hearse available for ordinary calls.
- A failed route between the same cemetery and crematorium can be retried after three in-game hours. The queue order, active trips, and retry times are saved with the city. Reloading preserves the wait for that route so another crematorium can be tried first.

## Build, verify and install locally

Use Windows, PowerShell 7, and a local Cities: Skylines II installation. The mod was built and verified against game version 1.7.0f1. Run these commands from the repository root. If your installation is outside the default Steam directory, pass `-GamePath` with the game directory to both scripts.

```powershell
pwsh -File ./build.ps1
pwsh -File ./verify.ps1
```

The verification script checks the cemetery's 5% threshold, the crematorium's intake reserve, capacity checks at dispatch and arrival, dispatch rotation, and four save layouts.

To install the local build, close the game and copy the entire `dist/CemeteryTransfers` folder into `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`.
