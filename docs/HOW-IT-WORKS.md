# How it works

A plain-English tour of Ship Stats for anyone curious, coder or not. Every source file also
starts with an **IN PLAIN ENGLISH** summary.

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

 You fly near a planet ──► GroundAltimeter measures the height to the ground,
                           and shows it in a copy of the game's own altimeter
```

## The files

| File | What it does |
|---|---|
| `ShipStatsPlugin.cs` | The front door. Waits for the game to start, opens the log and switches the features on. |
| `Game/Hooks.cs` | The list of features. Each one is switched on separately, and only if the game still has everything it needs. |
| `Game/TerminalTab.cs` | Adds the Stats tab to the ship tabs of the terminal and starts a ship scan when you open it. |
| `Game/ShipScan.cs` | Looks over the ship and writes down its figures (the "snapshot"). Only reads, never changes anything. |
| `ShipModel.cs` | The snapshot itself, plus the sums: thrust in any air, lift at any gravity, and number formatting. |
| `StatsView.cs` | Everything you see in the tab: choices, gauge, tables, the thruster list. |
| `Game/GroundAltimeter.cs` | The ground altimeter on the flight HUD. |
| `SE2Core/` | A small shared safety library: the log, and checking that the game still has what a feature needs. |

## The sums, in words

**Thrust per direction.** Every thruster pushes the ship one way. The plugin adds up all the
thrusters pushing *up*, all those pushing *forward*, and so on. Directions are taken from the
main cockpit, so "up" means up for the pilot.

**Thrust in air.** Each thruster type has a range of air density in the game's settings, from
"no thrust" to "full thrust". Atmospheric thrusters need air. Ion thrusters are strongest in
space and weak in thick air. Hydrogen works everywhere. The plugin uses exactly the same rule
the game uses.

**Lift.** To hold a ship up against gravity, its upward thrust must be at least *mass ×
gravity*. Turned around, the heaviest ship a direction can hold up is *thrust ÷ gravity*. For
example, 300 kN of upward thrust at 1 g (9.81 m/s²) holds about 30.6 t.

**Extra thrusters.** The thrust still missing is *mass × gravity − thrust*. Each extra
thruster adds its own thrust in that world's air, but also its own weight, so it really adds
*thrust − its weight × gravity*. The number needed is the missing thrust divided by that,
rounded up. If a thruster can't even lift itself there (for example an atmospheric thruster
where there's no air), the table says "can't".

**Weight.** The HUD's weight is every block's own weight plus whatever it is carrying. The
plugin first adds that up itself, then asks the game for the HUD's exact figure (the same
request the cockpit HUD makes), reads it once and hangs up. **Full cargo** adds the most weight
every cargo hold can take, using the game's own rule for what counts as cargo space.

**Acceleration.** *Thrust ÷ mass*, in space. Near a planet, pointing up you get that minus
gravity.

**Here vs. elsewhere.** For **Here**, the game already knows the exact thrust in your current
air, so the plugin uses the game's own figure. For any other choice it works the thrust out
from the thrusters' settings. The first time, the plugin also compares the two
and notes in the log whether they agree. They can differ when thrusters are switched off
or unpowered.

## Fuel and power

The tank and battery levels and the power being used right now come from the same ship status
the cockpit HUD shows. How fast hydrogen is used comes from each hydrogen thruster's settings
(its use at full thrust). The game charges a thruster its full fuel use whenever it fires at
all, whatever the throttle, so hovering costs as much as every upward hydrogen thruster at
full. "All on" power is an estimate: never less than what the ship uses right now plus every
electric thruster firing. Ice counts only when there's an O2/H2 generator, at the generator's own rate of
hydrogen per unit of ice. Batteries are worked out on their own: time = charge ÷ power used.

## The thruster list

The drop-down list comes from the game's own block definitions: every block that has a
thruster part, with its thrust and its weight. It's the same on every PC and doesn't depend on
the world. It first picks the thruster type the ship uses most that works on the chosen world.

## The ground altimeter

The game's altimeter measures from a fixed "sea level" sphere around the planet. The plugin
asks the planet for the surface point directly beneath you, the same way the game finds the
surface for its own checks, and measures the distance to it. It does this at most ten times a
second. It shows the result in an amber **▼ GROUND** box just under the game's own altimeter,
and adds a **SEA LEVEL** label above the game's one, so the two readings can't be confused.

## When the game updates

Every part of the game the plugin relies on is checked at start-up. If an update renames or
removes something, only the feature that needs it switches off, the log says why, and the game
carries on normally.
