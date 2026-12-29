# CemeteryTransfers

[한국어](README.ko.md) · [Paradox Mods](https://mods.paradoxplaza.com/mods/170616/Windows)

CemeteryTransfers dispatches a hearse from a nearby eligible crematorium when a cemetery has less than 5% of its capacity free. The mod runs automatically while your Cities: Skylines II city is playing and has no settings panel.

## 1.4.1 · Transfer details start collapsed

Click **Cemetery transfers** in the building information panel to see details. The section stays open through status and language changes. Selecting another cemetery or clearing the selection resets it. Detail updates stop while the section is collapsed.

## 1.4.0 · Cemetery transfer status

The section follows the game language, using Korean or English. It stays hidden on crematoriums and ordinary buildings.

- The white mark shows 95% occupancy. Exactly 5% free requires no further dispatch. The panel shows the full count even if it exceeds capacity. **To reach 5% free** counts all burials that would need to move at the current occupancy.
- **Pickup** gives the maximum for the current trip. **In transit** shows the load returning to the crematorium. Both sites update their counts after the arrival checks. Use **Follow hearse** to focus the camera on the vehicle while it is assigned to this cemetery.
- Operating status, road access and efficiency reflect the selected building. **Last dispatch check** reports eligibility, service district or retry constraints observed during the most recent dispatch pass.
- The retry timer shows when the first affected crematorium can be considered again, in city time. Another crematorium may already be serving this cemetery. Dispatch can take longer. The reason and direction appear only for interruptions observed in the current session.

The panel shows **Awaiting departure** after assignment until the hearse appears on the map. The tracking button is available while the vehicle is on the map. The retry timer skips demolished crematoriums.

The numbers after names distinguish facilities and vehicles with the same name. They can change when you reload the city. Dispatch rules and the save format are unchanged.

## 1.3.3

Incomplete trip logs now identify the reason, direction, cemetery and crematorium. Each dispatch pass indexes the pairs on cooldown once. The save format and retry interval are unchanged.

## 1.3.2

The mod checks district coverage again at pickup and delivery. If the hearse receives a regular call, the transfer stops without changing either facility’s stored count. Invalid or duplicate trip reservations are skipped on load.

## Install and watch a transfer

Add Cemetery Transfers to your active Paradox Mods playset and load a new or existing city. The published Windows package runs on its own. Use one copy of the mod in a playset. [Paradox Mods](https://mods.paradoxplaza.com/mods/170616/Windows)

For example, a 1,000-space cemetery with 953 occupied spaces needs to move three bodies to reach its target. Let the simulation run with an eligible crematorium and a hearse able to carry three. The cemetery's count changes when the vehicle returns to the crematorium. If occupancy stays otherwise unchanged, that trip brings the cemetery to 950 and ends further transfers.

## How transfers work

- A cemetery becomes eligible at the next dispatch check when less than 5% of its capacity is free. Transfers stop once at least 5% is free. A cemetery with 1,000 spaces qualifies at 49 free spaces and stops at 50. The calculation uses the updated capacity after a facility upgrade.
- Each cemetery and each crematorium can take part in one transfer at a time. A hearse carries up to four bodies per round trip, within the vehicle's capacity. The mod checks whether the crematorium is operating, serves the cemetery's district, has room to receive the transfer, and has a hearse available.
- When several cemeteries are waiting, a cemetery moves to the back of the queue once a hearse is dispatched to it. Newly eligible cemeteries join the back. A cemetery temporarily blocked by a service district or route issue keeps its place while other cemeteries receive service.
- The hearse visits the cemetery and returns to the crematorium. The two facilities' storage counts change together when the hearse returns. The crematorium then processes the bodies at its normal rate. If the vehicle disappears or the route fails, the cemetery retains the bodies and the mod can try a different crematorium.
- At least half of the crematorium's capacity is reserved for ordinary calls. A facility with 101 spaces and 49 occupied can accept one body from a cemetery, leaving 51 spaces for ordinary calls. A facility with an ordinary dispatch pending receives no transfer assignment. A fleet of two or more keeps one hearse available for ordinary calls.
- A failed route between the same cemetery and crematorium can be retried after three in-game hours. The queue order, active trips, and retry times are saved with the city. Reloading preserves the wait for that route so another crematorium can be tried first.

## Compatibility, saves and troubleshooting

- The release targets Windows game version 1.7.0f1. Civic Service Traffic handles citizen requests for hearses. A transfer is a separate trip between facilities and does not create a citizen request in its panel. Another mod that changes deathcare storage, hearse ownership, or vehicle targets can affect a trip. A comparison with only Cemetery Transfers enabled can help isolate the symptom.
- If a full cemetery gets no hearse, first check that both buildings are active, have positive efficiency, and are connected to a road. Check the crematorium's service district, ordinary dispatch queue, free storage, and spare fleet. The mod ranks eligible crematoria by straight-line distance, then the vehicle must find an actual road route.
- The game's `Player.log` records `[CemeteryTransfers] Dispatched`, `Collected`, and `Delivered`. A `Closed incomplete trip` entry means the trip ended before the storage counts changed. Dispatch checks run every 2,048 simulation ticks.
- To remove the mod, let dispatched hearses return and keep a separate save. Disable the mod in the playset and restart the game, or close the game and remove its folder for a manual installation. Completed deliveries are already recorded in the facilities' normal storage. In-progress trips, the queue order, and retry times belong to the mod. Keep the original save to resume them later.

## Build, verify and install locally

Use Windows, PowerShell 7, and a local Cities: Skylines II installation. The mod was built and verified against game version 1.7.0f1. Run these commands from the repository root. If your installation is outside the default Steam directory, pass `-GamePath` with the game directory to both scripts.

```powershell
pwsh -File ./build.ps1
pwsh -File ./verify.ps1
node ./verify-ui.mjs
```

The verification script checks the cemetery's 5% threshold, the crematorium's intake reserve, capacity checks at dispatch and arrival, dispatch rotation, and four save layouts. The UI tests use Node.js 20 or later and cover localization, selection changes, collapsing and tracking requests.

To install the local build, close the game and copy the entire `dist/CemeteryTransfers` folder into `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`.
