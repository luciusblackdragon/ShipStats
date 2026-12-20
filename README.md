# Ship Stats

Version 0.4.0 · by Lucius Blackdragon · a plugin for Space Engineers 2 (SE2 Plugin Loader)

Ship Stats adds a **Stats** tab to the control panel (the terminal) of every ship and station.
It tells you, in plain numbers, how strong your ship's thrusters are in each direction, how
much the ship can lift, how it would do on each planet and moon in your world, and how many
extra thrusters of any type it would need to hold itself up there.

The ground altimeter that used to be part of this plugin is now in the **Improved Flight
Controls** plugin (since version 0.4.0). Ship Stats no longer has one.

## Before you run it

This is a community plugin, not part of the game. **A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start.** Only run it if you
trust where you got it. The source code is in this repository, so you can read it, or build it
yourself. Back up any save you care about first.

## Privacy in one line

No internet access and no personal data collected. It only reads your ship; it never changes
anything in the game. The only file it writes is its own local log, which contains no ship,
player or place names and has your Windows user folder removed. See
[Privacy and security](docs/PRIVACY-AND-SECURITY.md).

## Requirements

- Space Engineers 2 (Steam, Windows).
- The SE2 Plugin Loader.
- Built against game build 4.1.1.97. A game update can switch a feature off; the log says
  which (see [Troubleshooting](docs/TROUBLESHOOTING.md)).

## Install (SE2 Plugin Loader)

1. Get the folder `ShipStats`. It contains `plugin.json`, `ShipStats.dll` and `0Harmony.dll`.
2. Add it to the loader as a local plugin. Or copy the whole folder into
   `%APPDATA%\SpaceEngineers2\PluginLoader\Plugins\`.
3. Enable the plugin in the loader.
4. Start the game.

It runs alongside other loader plugins: it binds no keys, uses its own Harmony id
(`se2.shipstats`), and uses the same Harmony version (2.4.2) as the other loader plugins.

## How to use it

1. Open the terminal of any block on a ship or station (for example, press the use key on a
   cockpit or a control panel).
2. In the ship tabs at the top (next to Inventory, Control Panel and Production), click
   **Stats**.
3. Pick a **world**:
   - **Here**: where the ship is now, using the game's own live thrust figures;
   - each **planet and moon** in your world, with its own gravity and air.
4. Pick a **load**: empty, as it is now (the same weight the HUD shows), or with every
   container full.
5. Optionally pick a thruster type in the drop-down list to see how many extra thrusters of
   that type each direction needs.
6. Click **Refresh** to read the ship again, for example after you have added thrusters.

The tab only reads your ship. Clicking choices just redraws the numbers.

## What you see

| Part | What it tells you |
|---|---|
| **Header** | Number of blocks and the ship's length, width and height. |
| **Lift** | A bar comparing the ship's mass with the most its upward thrust can hold, the spare amount or the shortfall, and how much cargo it could lift off with. |
| **By direction** | For forward, backward, up, down, left and right: thrust, acceleration and the heaviest ship it could hold up. Then **Extra · Empty / As now / Full cargo**: how many more thrusters of the type picked in the drop-down list (named by kind and size, e.g. "Atmospheric 2.5m"; types that don't work on the chosen world are greyed out) that direction needs to hold the ship up (✓ = enough already, "can't" = that type gives no lift there, e.g. atmospheric thrusters on a moon). The new thrusters' own weight is counted. |
| **Thrusters on this ship** | Each thruster type (atmospheric, ion, hydrogen, ...), how many there are, and how strong they are in the chosen world's air. |
| **Fuel and power** | Hydrogen in the tanks, ice on board (counted only when the ship has an O2/H2 generator to turn it into hydrogen), hydrogen used per minute at full thrust and when hovering on the chosen world, and how long it lasts. Battery charge, power used now and with everything on (all thrusters at full and every block powered), and how long the batteries last at each. |
| **Systems** | Mass empty and now, what it's carrying, cargo capacity, power generation, batteries, the power the thrusters need at full thrust, other blocks' power use, gyroscopes, cockpits and (if any) weapons. |

Directions are as seen from the main cockpit. If there's no cockpit, the ship's own build
directions are used, and the tab says so.

## Keys

The plugin has no keys of its own and does not listen to the keyboard. You use it with the
mouse, inside the terminal.

| Key | What it does |
|---|---|
| none | - |

## Settings and files

There are no settings and no settings file.

| File | Where | What |
|---|---|---|
| Plugin log | `%APPDATA%\SpaceEngineers2\ShipStats\ShipStats_<date>_<time>_<number>.log` | A short text diary: start-up, which features are ON or OFF, errors. The 10 newest are kept. |
| Game log (the game's own, not ours) | `%APPDATA%\SpaceEngineers2\Temp\Logs\` | Written by the game. |

That is everything it writes. What the log lines mean: [Troubleshooting](docs/TROUBLESHOOTING.md).

## Single player and multiplayer

- **Single player:** every figure should be available, including the ice in your
  inventories.
- **Multiplayer (joining a server):** the plugin works from what your PC already knows. Ice on
  board may show "unknown here", and "As now" is first an estimate until the game sends the
  HUD's weight (the tab then switches to it). The plugin sends nothing of its own. The only
  traffic is the game's own ship-status request, the same one the cockpit HUD makes (see
  [Privacy and security](docs/PRIVACY-AND-SECURITY.md#multiplayer)).

## Known limits

- The figures are estimates for planning. Real flight also depends on power, fuel, damage,
  speed and how full the tanks are.
- Except for **Here**, thrust comes from each thruster's settings in the game, worked out for
  the chosen air. The thrust shown for **Here** is the game's own figure.
- If a world's gravity or air can't be read, standard values are used and marked with **≈**.
- **As now** is first added up from the blocks and what they hold (marked **≈**). A moment later
  the game sends the HUD's own figure and the tab switches to it.
- Tank and battery levels come from the game's HUD figures, so they appear a moment after the
  tab opens. Battery times are for the batteries alone, without help from generators.
- Ice on board can only be counted when your PC has the inventories' contents (e.g. single
  player); otherwise it shows "unknown here".
- **Full cargo** is the empty ship plus the most weight every cargo hold can take, as the game
  counts cargo capacity (inventories the game leaves out of its capacity figures don't count).
- The ship is read when you open the tab or click **Refresh**; it does not update live (only the HUD figures arrive a moment later).

## Documentation

- [How it works](docs/HOW-IT-WORKS.md): a plain-English tour of what the plugin does and where
  each part is in the code. Every source file also starts with an **IN PLAIN ENGLISH** summary.
- [Privacy and security](docs/PRIVACY-AND-SECURITY.md): what it reads, what it writes, and what
  it never does.
- [Troubleshooting](docs/TROUBLESHOOTING.md): logs, common questions and reporting bugs.
- [Changelog](CHANGELOG.md)
- [Plan](PLAN.md): the original design note (history only; it is not a description of the
  finished plugin).

## Build from source

You need the .NET SDK and Space Engineers 2 installed through Steam.

1. Run `dotnet build -c Release` in this folder.
2. The build finds Space Engineers 2 through Steam by running one local helper script,
   `tools\find-game.ps1` (see
   [Privacy and security](docs/PRIVACY-AND-SECURITY.md#building-from-source)).
3. It lays out the ready-to-import loader folder at `dist\loader\ShipStats\`.
4. To test a build, close the game and copy that folder over the plugin's folder in
   `%APPDATA%\SpaceEngineers2\PluginLoader\Plugins\`.

Raise `<Version>` in `ShipStats.csproj` for each change; it is written into `plugin.json`.

## Third-party

Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence; see
`0Harmony-LICENSE.txt`.

## Licence

MIT; see [LICENSE](LICENSE).

Project page: https://github.com/luciusblackdragon/ShipStats
