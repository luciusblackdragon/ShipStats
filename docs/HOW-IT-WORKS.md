# How it works

A plain-English tour of Ship Stats for anyone curious, coder or not. Every source file also
starts with an **IN PLAIN ENGLISH** summary. Technical names are in `code font`.

## The big picture

```
 You open a terminal ──► TerminalTab adds a "Stats" tab
                              │ you click it
                              ▼
                    ShipScan reads the ship once  (main game thread)
                              │ a "snapshot" of plain numbers
                              ▼
                    StatsView draws it            (screen thread)
                    ShipMath does the sums each time you pick a world, load or thruster
```

## The life cycle

1. **The game loads the plugin.** The SE2 Plugin Loader makes the game create one
   `ShipStatsPlugin` object. Its constructor only starts a timer (first tick after 2 seconds,
   then once a second). The game engine does not exist yet, so nothing else happens.
2. **Waiting for the real game.** The game starts twice; the first start is a short-lived
   launcher. Each timer tick checks `VRageCore.HasValue` ("is the engine running?"). Only the
   real game passes.
3. **Start-up (once).** The plugin opens its log, deletes all but the 10 newest logs, writes
   "Plugin loaded", then calls `Feature.InstallAll` with its own Harmony id (`se2.shipstats`).
   Before a feature is switched on, SE2Core checks that every part of the game it needs still
   exists. If not, that feature stays OFF and the log says why.
4. **Running.** Each timer tick writes waiting log lines to disk. Everything else happens only
   when you open the Stats tab.
5. **Closing.** `Dispose` stops the timer and closes the log.

## The files

| File | What it does |
|---|---|
| `ShipStatsPlugin.cs` | The front door. Waits for the game to start, opens the log, switches the features on, and flushes the log once a second. |
| `Game/Hooks.cs` | The list of features. There is one: "Stats tab (ship control panel)". |
| `Game/TerminalTab.cs` | Adds the Stats tab and starts a ship scan when you open or refresh it. Also asks the game for the HUD's weight and power figures. |
| `Game/ShipScan.cs` | Looks over the ship and writes down its figures (the "snapshot"). Only reads, never changes anything. |
| `ShipModel.cs` | The snapshot itself, plus the sums: thrust in any air, lift at any gravity, extra thrusters, and number formatting. |
| `StatsView.cs` | Everything you see in the tab: choices, gauge, tables, the thruster list. |
| `SE2Core/` | A small shared safety library (not written for this plugin): the log, the feature switch, and the checks that the game still has what a feature needs. |

## What it hooks in the game

The plugin changes game code in exactly two places, both with Harmony "postfixes" (a postfix
runs *after* the game's own code and cannot stop it):

| Game method | Why |
|---|---|
| `TerminalScreenViewModel.BuildScreenTree` | The game has just built the list of terminal tabs. The plugin adds the "Stats" tab to the ship ("Grid") group, straight after the last visible one. It only does so when you opened the terminal from a block on a ship or station, never twice, and never from your suit. |
| `TerminalSubScreen.RefreshLocalizedHeader` | When the game language changes the game re-reads every tab title. The plugin puts "Stats" back. |

To add the tab, it also uses reflection (looking up game members by their fixed names) on
`SubScreens`, `Categories`, `LocalizedHeader`, `_header` and `OnPropertyChanged`. If any of
these is missing after a game update, the feature stays OFF.

## Which thread does what

| Work | Thread |
|---|---|
| Building the tab list (the hook above) | The thread the game builds its screens on, inside the game's own call |
| Reading the ship (`ShipScan.Scan`) | The main game thread, queued with `VRageCore.UpdateQueue.Enqueue` |
| Drawing and clicking in the tab (`StatsView`) | The screen thread (the finished snapshot is handed over with `Dispatcher.UIThread.Post`) |
| Waiting for the HUD figures | A 200 ms screen-thread timer queues a short check on the main game thread, one at a time |
| Writing the log | The plugin's own timer thread (lines are queued by any thread and written once a second) |

Every one of these entry points is wrapped (`Feature.Run`) so that an error is logged and
never reaches the game. A feature that keeps failing (5 errors) switches itself OFF and
removes its hooks.

## What it reads and writes

- **Reads (from the game, only when you open or refresh the tab):** the ship's blocks and
  their definitions, the HUD's ship status, the ship's live thrust, gravity and air, the list
  of planets and moons, and the game's list of thruster blocks.
- **Reads (from disk):** its own `ShipStats.dll`, once at start-up, for a self-check that
  every game part it uses still exists.
- **Writes:** only its own log file in `%APPDATA%\SpaceEngineers2\ShipStats\`.
- **Never:** changes a block, a setting or a save, and it never opens a network connection.

## The sums, in words

**Thrust per direction.** Every thruster pushes the ship one way. The plugin adds up all the
thrusters pushing *up*, all those pushing *forward*, and so on. Directions are taken from the
main cockpit, so "up" means up for the pilot. The cockpit used is the block you opened the
terminal from if it is one, otherwise the first one found.

**Thrust in air.** Each thruster type has a range of air density in the game's settings, from
"no thrust" to "full thrust". Atmospheric thrusters need air. Ion thrusters are strongest in
space and weak in thick air. Hydrogen works everywhere. The plugin uses the same rule the
game uses (`ShipMath.Efficiency`).

**Lift.** To hold a ship up against gravity, its upward thrust must be at least *mass ×
gravity*. Turned around, the heaviest ship a direction can hold up is *thrust ÷ gravity*. For
example, 300 kN of upward thrust at 1 g (9.81 m/s²) holds about 30.6 t.

**Extra thrusters.** The thrust still missing is *mass × gravity − thrust*. Each extra
thruster adds its own thrust in that world's air, but also its own weight, so it really adds
*thrust − its weight × gravity*. The number needed is the missing thrust divided by that,
rounded up. If a thruster can't even lift itself there (for example an atmospheric thruster
where there's no air), the table says "can't".

**Weight.** The HUD's weight is every block's own weight plus whatever it is carrying. The
plugin first takes the game's own total if your PC has it, or adds it up itself (marked ≈).
It then asks the game for the HUD's exact figure (the same request the cockpit HUD makes),
reads it once and hangs up. **Full cargo** adds the most weight every cargo hold can take,
using the game's own rule for what counts as cargo space.

**Acceleration.** *Thrust ÷ mass*, ignoring gravity. Near a planet, pointing up you get that
minus gravity.

**Here vs. elsewhere.** For **Here**, the game already knows the exact thrust in your current
air, so the plugin uses the game's own figure. For any other choice it works the thrust out
from the thrusters' settings. The first time, the plugin also compares the two and notes in
the log whether they agree. They can differ when thrusters are switched off or unpowered.

**Planets and moons.** Gravity comes from the planet's own gravity part, else its settings,
else a standard value (1 g for a planet, 0.25 g for a moon; marked ≈). Air comes from the
planet's atmosphere settings, else standard (full air for a planet, none for a moon; marked ≈).
Names are tidied (underscores become spaces) and cut to 40 characters.

## Fuel and power

The tank and battery levels and the power being used right now come from the same ship status
the cockpit HUD shows. How fast hydrogen is used comes from each hydrogen thruster's settings
(its use at full thrust). The game charges a thruster its full fuel use whenever it fires at
all, whatever the throttle, so hovering costs as much as every upward hydrogen thruster at
full. "All on" power is an estimate: never less than what the ship uses right now plus every
electric thruster firing. Ice counts only when there's an O2/H2 generator, at the generator's
own rate of hydrogen per unit of ice. Batteries are worked out on their own: time = charge ÷
power used. Until the HUD figures arrive, the tab shows "?" for levels, from the blocks'
own capacity settings.

## The HUD figure request

When a scan finishes, `TerminalTab.AskForHudMass` asks the game's `IGridStatusProvider` to
attach to the ship (the game then sends the HUD's ship status). A 200 ms timer on the screen
thread queues a check on the main game thread until the answer arrives. The answer is read
once (mass, battery, hydrogen, power use) and the request is detached so the game stops
sending updates. An answer later than one minute is not shown; the plugin stops waiting
after ten minutes. Each click on **Refresh** starts one such request.

## The thruster list

The drop-down list comes from the game's own block definitions: every block that has a
thruster part, with its thrust and its weight (underwater-only types are left out). It's the
same on every PC and doesn't depend on the world, so it is read once per game start. It
first picks the thruster type the ship uses most that works on the chosen world.

## When the game updates

Every part of the game the plugin relies on is checked at start-up. If an update renames or
removes something, only the feature that needs it switches off, the log says why, and the game
carries on normally.
