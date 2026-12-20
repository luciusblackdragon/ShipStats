# Troubleshooting

## Where the logs are

- Plugin: `%APPDATA%\SpaceEngineers2\ShipStats\` (newest file, named
  `ShipStats_<date>_<time>_<number>.log`)
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\`

Paste `%APPDATA%\SpaceEngineers2\ShipStats` into the Windows Explorer address bar to open the
folder. The game starts twice, so there are two log files per play; the newest one is the real
game.

## What the log lines mean

| Line | Meaning |
|---|---|
| `Plugin loaded (v0.4.0.0).` | The plugin started. (The number is the plugin's version.) |
| `game <version>` or `built for game ..., running on newer ... (untested on this build)` | The game's version. "Newer" means a game update since the plugin was built; it usually still works. |
| `Feature "Stats tab (ship control panel)": ON (2 hooks)` | The Stats tab is working. |
| `Feature "...": OFF - ...` | A game update changed something that feature needs. The rest of the plugin still works. |
| `Feature "..." error: ...` / `switched OFF: ...` | The feature hit errors while running, and stopped itself. Please report it with the log. |
| `Reference check: ...` / `WARNING: uses ...` | A start-up self-check of the game parts the plugin uses. A WARNING means a game update changed something; rebuild or update the plugin. |
| `First scan: N blocks, ...` | The first ship was read. It says whether the game's own live thrust and mass were available. |
| `Thrust check: ...` | A one-off comparison of the worked-out thrust with the game's live figures. "Matches" is the normal case; "missing" usually means some thrusters were off or unpowered; "MIRRORED" would be a bug - please report it. |
| `HUD ship status (weight, power, hydrogen) received from the game.` | The "As now" load uses the HUD's exact weight, and tank and battery levels are shown. |
| `The game answered without a ship status ...` / `The game didn't send the HUD ship status within a minute ...` / `The HUD's weight figure couldn't be read ...` | "As now" stays the tab's own estimate (marked ≈) and tank and battery levels show "?". |
| `Thruster list read: N thruster block(s).` | The game's thruster blocks were listed for the drop-down list (once per game start). |
| `Thruster list not readable ...` | The game's list of thruster blocks couldn't be read, so the extra-thrusters columns are hidden. |
| `Thruster types not readable ...` | The game's air-density rules for thrusters couldn't be read, so every thruster is shown at full strength. |
| `Resource types not readable ...` | The plugin tells electricity and hydrogen apart by name instead. Figures should still be right. |
| `Ship scan failed: ...` | One ship couldn't be read. The tab shows a message, and this line helps fix it. |

## Symptoms and what to check

**There's no Stats tab.**
1. Open the terminal from a block on a ship or station, not from your suit. The tab only
   appears in the ship tabs.
2. Check the plugin is enabled in the SE2 Plugin Loader, then restart the game.
3. Open the newest plugin log. It should say `Feature "Stats tab (ship control panel)": ON`.
   If it says OFF, a game update probably changed something; the line says what.
4. If there is no log at all, the plugin did not load. Look in the game log folder for a
   "Plugin NOT loaded" line.

**The tab says "Reading the ship..." for a long time, or "This ship couldn't be read".**
Click **Refresh**. If it keeps happening, look for `Ship scan failed` in the log and report it.

**The numbers differ from what the game shows when flying.** The plugin's figures assume every
thruster works at full power. Low power, empty tanks, damaged or switched-off thrusters, and
thruster overrides all change real flight.

**"Here" and a planet show different thrust while I'm on that planet.** Air gets thinner with
height. **Here** uses the air where you are now, and a planet uses its surface air.

**A world is marked ≈.** The plugin couldn't read that world's own gravity or air, so it used
standard values: 1 g with air for a planet, and 0.25 g with no air for a moon.

**Only "Here" is offered.** The tab says "No planets or moons found in this world". The game
did not list any to the plugin.

**"As now" has a ≈ in front.** The tab is using its own estimate until the game sends the
HUD's weight. Wait a moment; check the log for the `HUD ship status` line.

**Tank or battery levels show "?" or "Waiting for the game's tank and battery levels...".**
The same wait as above. If it never arrives, the log says why.

**Ice on board says "unknown here".** Your PC doesn't have the contents of the inventories
(common in multiplayer). That is expected.

**The extra-thrusters columns are missing.** Either the thruster list couldn't be read (see
the log), or no thruster type can lift itself on that world (the tab says so).

**Directions look wrong.** Directions follow the main cockpit. If there's no cockpit, the
ship's own build directions are used and the tab says so. If the figures look mirrored, check
for a `Thrust check: ... MIRRORED` line and please report it with your log.

**Where did the GROUND altimeter go?** It moved to the Improved Flight Controls plugin in
0.4.0. Ship Stats no longer has one.

## Reporting a bug

Open an issue at https://github.com/luciusblackdragon/ShipStats and attach the plugin log. It has
your Windows user folder removed and contains no ship, player or place names. Say what you
did, what you expected and what happened. A screenshot helps.
