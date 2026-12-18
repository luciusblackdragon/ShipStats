# Ship Stats

A Space Engineers 2 client plugin for the SE2 Plugin Loader. It adds two things:

- **A Stats tab** in every ship's and station's control panel. It shows each direction's
  thrust, how much the ship can lift, how it would do on each planet and moon in your world,
  and how many extra thrusters of any type it would need to hold itself up there.
- **A ground altimeter** on the flight HUD. The game's own altimeter shows your height above
  sea level; this one shows your height above the actual ground beneath you.

## Before you run it

This is a community plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start. Only run it if you trust
where you got it, and back up any save you care about first.

## Privacy in one line

No internet access and no personal data collected. It only reads your ship; it never changes
anything in the game. The only file it writes is its own local log, which contains no ship,
player or place names and has your Windows user name removed. See
[Privacy and security](docs/PRIVACY-AND-SECURITY.md).

## Install (SE2 Plugin Loader)

Use the folder `ShipStats`, which contains `plugin.json`, `ShipStats.dll` and `0Harmony.dll`.
Add it to the loader as a local plugin, or copy the folder into
`%APPDATA%\SpaceEngineers2\PluginLoader\Plugins\`, enable it, and start the game.

It runs alongside other loader plugins: it binds no keys, uses its own Harmony id, and uses the
same Harmony version (2.4.2) as the other loader plugins.

## Use it

### The Stats tab

1. Open the terminal of any block on a ship or station (for example, press the use key on a
   cockpit or a control panel).
2. In the ship tabs at the top (next to Inventory, Control Panel and Production), click
   **Stats**.
3. Pick a **world**:
   - **Here**: where the ship is now, using the game's own live thrust figures;
   - each **planet and moon** in your world, with its own gravity and air.
4. Pick a **load**: empty, as it is now (the same weight the HUD shows), or with every
   container full.

What you see:

| Part | What it tells you |
|---|---|
| **Lift** | A bar comparing the ship's mass with the most its upward thrust can hold, the spare amount or the shortfall, and how much cargo it could lift off with. |
| **By direction** | For forward, backward, up, down, left and right: thrust, acceleration and the heaviest ship it could hold up. Then **Extra · Empty / As now / Full cargo**: how many more thrusters of the type picked in the drop-down list (named by kind and size, e.g. "Atmospheric 2.5m"; types that don't work on the chosen world are greyed out) that direction needs to hold the ship up (✓ = enough already, "can't" = that type gives no lift there, e.g. atmospheric thrusters on a moon). The new thrusters' own weight is counted. |
| **Thrusters on this ship** | Each thruster type (atmospheric, ion, hydrogen, ...), how many there are, and how strong they are in the chosen world's air. |
| **Fuel and power** | Hydrogen in the tanks, ice on board (counted only when the ship has an O2/H2 generator to turn it into hydrogen), hydrogen used per minute at full thrust and when hovering on the chosen world, and how long it lasts. Battery charge, power used now and with everything on (all thrusters at full and every block powered), and how long the batteries last at each. |
| **Systems** | Mass empty and now, what it's carrying, cargo capacity, power generation, batteries, the power the thrusters need at full thrust, gyroscopes, cockpits and weapons. |

Directions are as seen from the main cockpit. If there's no cockpit, the ship's own build
directions are used, and the tab says so. **Refresh** reads the ship again, for example after
you've added thrusters.

### The ground altimeter

Fly near a planet or moon. An amber **▼ GROUND** readout appears just under the game's own
altimeter on the right of the flight HUD, and the game's altimeter gets a small **SEA LEVEL**
label, so you can tell them apart at a glance. GROUND is your height above the terrain directly
beneath you. Both hide themselves in space. Inside caves and tunnels GROUND shows 0.

## Keys

None.

## Known limits

- Built against Space Engineers 2 4.1.1.97 (Steam). A game update can switch a feature off;
  the log says which.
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
  counts cargo capacity (cockpit and tool inventories don't count).
- The ground altimeter measures from the block you are controlling the ship from (usually the
  cockpit), not from the lowest point of the ship.

## Logs

- Plugin: `%APPDATA%\SpaceEngineers2\ShipStats\`
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\`

What the log lines mean: [Troubleshooting](docs/TROUBLESHOOTING.md).

## Documentation

- [How it works](docs/HOW-IT-WORKS.md): a plain-English tour of what the plugin does and where
  each part is in the code. Every source file also starts with an **IN PLAIN ENGLISH** summary.
- [Privacy and security](docs/PRIVACY-AND-SECURITY.md): what it reads, what it writes, and what
  it never does.
- [Troubleshooting](docs/TROUBLESHOOTING.md): logs, common questions and reporting bugs.
- [Changelog](CHANGELOG.md)

## Third-party

Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence; see
`0Harmony-LICENSE.txt`.

## Build from source

Building runs one local helper script, `tools\find-game.ps1`, to find the game through Steam
(see [Privacy and security](docs/PRIVACY-AND-SECURITY.md#building-from-source)).

`dotnet build` finds Space Engineers 2 through Steam, builds, and lays out the ready-to-import
loader folder at `dist\loader\ShipStats\`. Raise `<Version>` in `ShipStats.csproj` for each
change; it's written into `plugin.json`. To test a build, close the game and copy that folder
over the plugin's folder in `%APPDATA%\SpaceEngineers2\PluginLoader\Plugins\`.

## Licence

MIT; see [LICENSE](LICENSE).
