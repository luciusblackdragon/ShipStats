# Troubleshooting

## Where the logs are

- Plugin: `%APPDATA%\SpaceEngineers2\ShipStats\` (newest file, named
  `ShipStats_<date>_<time>_<number>.log`)
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\`

Paste `%APPDATA%\SpaceEngineers2\ShipStats` into the Windows Explorer address bar to open the
folder.

## What the log lines mean

| Line | Meaning |
|---|---|
| `Plugin loaded (v0.3.0)` | The plugin started. |
| `Feature "Stats tab (ship control panel)": ON (2 hooks)` | The Stats tab is working. |
| `Feature "Ground altimeter (flight HUD)": ON (2 hooks)` | The ground altimeter is working. |
| `Feature "...": OFF - ...` | A game update changed something that feature needs. The rest of the plugin still works. |
| `First scan: N blocks, ...` | The first ship was read. It says whether the game's own live thrust and mass were available. |
| `Thrust check: ...` | A one-off comparison of the worked-out thrust with the game's live figures. "Matches" is the normal case; "missing" usually means some thrusters were off or unpowered; "MIRRORED" would be a bug - please report it. |
| `HUD ship status (weight, power, hydrogen) received from the game.` | The "As now" load uses the HUD's exact weight, and tank and battery levels are shown. If instead it says it couldn't be read or didn't arrive, "As now" stays the tab's own estimate (marked ≈). |
| `Thruster list read: N thruster block(s).` | The game's thruster blocks were listed for the drop-down list (once per game start). |
| `Thruster list not readable ...` | The game's list of thruster blocks couldn't be read, so the extra-thrusters columns are hidden. |
| `Ground altimeter placed ...` | The GROUND readout was added under the game's altimeter. |
| `Ship scan failed: ...` | One ship couldn't be read. The tab shows a message, and this line helps fix it. |

## Common questions

**There's no Stats tab.** It only appears in the ship tabs, and only when you open the
terminal from a block on a ship or station, not from your suit. Check that the log says
`Feature "Stats tab (ship control panel)": ON`.

**The numbers differ from what the game shows when flying.** The plugin's figures assume every
thruster works at full power. Low power, empty tanks, damaged or switched-off thrusters, and
thruster overrides all change real flight.

**"Here" and a planet show different thrust while I'm on that planet.** Air gets thinner with
height. **Here** uses the air where you are now, and a planet uses its surface air.

**A world is marked ≈.** The plugin couldn't read that world's own gravity or air, so it used
standard values: 1 g with air for a planet, and 0.25 g with no air for a moon.

**Directions look wrong.** Directions follow the main cockpit. If there's no cockpit, the
ship's own build directions are used and the tab says so. If the arrows point the opposite way
to the real thrusters, please report it with your log.

**The GROUND altimeter is in a strange place or overlaps something.** Its position is worked
out from the game's own flight HUD layout. Please report it with a screenshot and your log.

**The GROUND altimeter doesn't appear.** It only shows near a planet or moon and when the
game's own altimeter is showing. Check that the log says `Feature "Ground altimeter (flight HUD)": ON`.

## Reporting a bug

Open an issue on the project's GitHub page and attach the plugin log. It has your Windows user
name removed and contains no ship, player or place names. Say what you did, what you expected
and what happened. A screenshot helps.
