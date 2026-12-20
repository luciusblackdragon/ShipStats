# Ship Stats tab: plan (design note, history only)

**Status: this is the ORIGINAL PLAN, kept as a design note. It is not a description of the
plugin you can run.** The plugin has since been built; for what it really does, read the
[README](README.md) and [How it works](docs/HOW-IT-WORKS.md). Where this plan and those
disagree, they are right and this is not.

Known differences: the fixed 0 g to 2 g gravity choices, the turn-time estimate and the colour
coding of spare lift were planned but not built, and the plugin has one feature, not two. The
ground altimeter was never part of this plan and is not in Ship Stats (it is in the Improved
Flight Controls plugin). Everything below describes intent, not finished features.

Researched against game build 4.1.1.97.

## Goal

Add a new **Stats** tab to the control panel (terminal) of any ship or station, listing its key
figures at a glance. The headline is **max thrust** and **max lift weight per direction**, with a
**gravity selector** to see how the ship would do on different worlds.

The Virtual Shipyard prototype (`se2shipyard`) already works out much of this, but only for its
own virtual designs. This plugin shows it for **real ships in the world**.

## What it shows

**Header:** ship name, block count, size (m), and mass (dry / current / with full cargo).

**Thrust and lift by direction.** One row per direction, for the selected gravity:

| Direction | Thrusters | Max thrust | Acceleration (current mass) | Max lift (total mass) | Spare lift (payload) |
|---|---|---|---|---|---|
| Up | 8 | 1.92 MN | 14.2 m/s² | 195 t | 60 t ✔ |
| Down | 2 | … | … | … | … |
| Forward / Backward / Left / Right | … | … | … | … | … |

- **Max lift** = thrust in that direction ÷ gravity. It's the heaviest total ship that direction
  can hold up.
- **Spare lift** = max lift − current mass. It's coloured green when there's margin, amber when
  the margin is under 20%, and red when the ship **can't** hover that way.
- A **"with full cargo"** toggle recalculates using the mass with all cargo full.

**Gravity selector.** A row of choices above the table:

- **Here:** the ship's current gravity and air.
- **Each planet and moon in this world, by name:** its surface gravity and air density. This
  matters because atmospheric thrusters weaken as the air thins and ion thrusters are weak in air,
  so the same ship lifts very differently on each world.
- **Fixed:** 0 g (space, no air), 0.25 g, 0.5 g, 1 g, 1.5 g, 2 g. These use the air of "here",
  with a note.

**Other stats** (smaller, below the table):

- Power: generation, battery capacity and output, and use at full thrust.
- Hydrogen use, if there are hydrogen thrusters.
- Cargo capacity (kg).
- Gyro torque and an estimated time to turn 180°.
- Counts of thrusters by type (ion, atmospheric, hydrogen), weapons and cockpits.

## What the research established

| Need | How | Where |
|---|---|---|
| A new terminal tab | Postfix the ctor of `Keen.Game2.Client.UI.TerminalScreen.TerminalScreenViewModel`, then add `new TerminalSubScreen(category, new TerminalScreenId("Grid/Stats"), locKey, true, typeof(StatsView), factory)` to `vm.SubScreens` (private setter, set by reflection). Reuse a grid sub-screen's `Category` (e.g. `TerminalScreenId.From(GridScreenMode.Production)`). The terminal's grid is `vm.Interacted`. This is a documented pattern in the skill cookbook. | Client, UI thread |
| Thrust per direction **right now** | Grid `Data.Get<MaxThrustData>().Regular` gives a `Thrust6Directions` (Positive +X right, +Y up, +Z back; Negative). It's already scaled for current air and efficiency, and replicated to the client. | Client |
| Thrust per direction **for another world** | Per thruster: its force and **thrust class** (from `ThrusterDefinition`, plus `ThrustClass`) and its push direction (block orientation). Efficiency comes from the game's own `GridMovementCollectorComponent.GetThrustEfficiency(ref ThrustClassData, airDensity, 0f)`, with classes from `DefinitionManager.GetConfiguration<ThrustClassesConfiguration>().ThrustClasses` (`MaxThrustAirDensity`, `MinThrustAirDensity`). This is exactly how Virtual Shipyard does it (`ShipStats.SideForceAt`, `Worlds.ThrustEfficiency`). | Client (definitions) |
| Directions relative to the pilot | Map grid directions through the main cockpit's `BlockOrientation`, as Virtual Shipyard does (`IntegerOrientation` Forward/Up and `Base6Directions.GetIntVector`). | Client |
| Mass | Dry mass = sum of `CubeBlockDefinition.Mass`. Full-cargo mass adds inventory `MaxMass` per cargo block. Live mass comes from grid `RigidBodyMassProperties.Mass` (to verify that it includes cargo on the client). | Client |
| Planets and moons with gravity and air | `IGravitySystem.GetGravityForGeneratorAtPoint(...)`, planet `Radius`, and air density from the atmosphere settings. Virtual Shipyard's `Worlds.Refresh()` builds exactly this list (name, moon flag, gravity, air density) and falls back to 9.81 or 2.45 m/s². | Client (with care) |
| Current gravity | Grid `Data`: `GravityEffectData.GravitySum` | Client |
| Power, battery, cargo, torque | Block definitions (`PowerableBlockDefinition`, battery and generator definitions, inventory `MaxMass`, gyro torque). See Virtual Shipyard's `ShipStats.Info`. | Client (definitions) |

**Important rules from the skill:**

- The UI thread can't read server-only components. Compute a snapshot on the engine thread, then
  show it.
- Don't put a non-string value in `Control.Tag` (crash).
- Avoid the game's `Expander` theme.
- Client block entities often lack server components, so work from **definitions**, as Virtual
  Shipyard does.

## Open questions to check first

1. Does the client's `RigidBodyMassProperties.Mass` include cargo contents? If it doesn't, show the
   dry and full-cargo masses, plus the live value only in single-player, where the server is local.
2. Can the planet list (gravity and air density) be read on the client when connected to a
   dedicated server, or only partly? If only partly, use names with standard values marked
   "estimated", as Virtual Shipyard does.
3. Is a "Grid" sub-tab offered for stations and small grids too, and does the tab need to hide
   itself when there's no grid?
4. "Damaged or unpowered thrusters": `MaxThrustData` already leaves them out for **Here**, but the
   definition-based figures for other worlds don't. Decide whether to count only working thrusters.

## Phases

1. **Tab and table:** the Stats tab, thrust and lift per direction for **Here** (from
   `MaxThrustData`), and the mass header.
2. **Gravity selector:** definition-based thrust with the game's efficiency formula, the planet
   list and the fixed g options.
3. **Other stats:** power, hydrogen, cargo, torque and turn time, and the thruster counts.
4. **Polish:** SE2 theme, the full-cargo toggle, and remembering the chosen gravity.

## Structure (same as Improved GPS Markers)

- Its own loader folder, with `plugin.json` id `ship-stats`.
- Its own Harmony id (`se2.shipstats`), Harmony 2.4.2 and no key bindings.
- The SE2Core safety layer, with two features: "Stats tab" and "Other-world estimates". If the
  planet or efficiency part breaks after a game update, the basic tab keeps working.
- Read-only: it never changes the ship. Privacy: no network access, and no personal data in logs.
- Credit Virtual Shipyard in the README for the approach.
