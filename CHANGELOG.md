# Changelog

The version number goes up with every change. It's set in `<Version>` in
`ShipStats.csproj`, and the SE2 Plugin Loader shows it.

## 0.4.1

- Documentation and code comments updated after a full security review. No change to what
  the plugin does.

## 0.4.0

- **The ground altimeter has moved** to the new Improved Flight Controls plugin, with the other
  flight aids. Ship Stats is now just the Stats tab. Install Improved Flight Controls to keep
  the GROUND readout.

## 0.3.2

- **Fixed: battery "all on" time could be longer than "now".** Block settings miss much of what
  blocks really draw, so "all on" is now never less than the ship's current use plus every
  electric thruster firing.
- **Fixed: hydrogen use when hovering was too low.** The game charges a firing thruster its full
  fuel use whatever the throttle, so hovering now counts every upward hydrogen thruster at full.

## 0.3.1

- Author shown as "Lucius Blackdragon" in the plugin loader.

## 0.3.0

- **Thruster names** in the drop-down list are now kind and size, e.g. "Atmospheric 2.5m",
  "Ion 1m". Types that don't work on the chosen world (atmospheric with no air, ion in thick
  air) are greyed out and can't be picked.
- **New: Fuel and power.** Hydrogen in the tanks, use per minute at full thrust and hovering,
  and how long it lasts (counting ice when there's an O2/H2 generator). Battery charge, power
  use now and with everything on, and how long the batteries last.
- **Fixed:** battery capacity was shown 3600 times too big (the game stores kilowatt-seconds).
- **Fixed:** hydrogen thrusters are now recognised by the fuel they burn.
- **Ground altimeter** moved under the game's altimeter as an amber "▼ GROUND" readout, and
  the game's one is labelled "SEA LEVEL".

## 0.2.0

- **Fixed: "As now" weight was wrong.** It used the physics engine's mass, which isn't what the
  HUD shows. It now uses the same figure as the HUD (every block plus what it carries), asked
  from the game when you open the tab.
- **Fixed: full cargo** could miss a hold when a block has two of the same kind.
- **New: extra thrusters needed.** The direction table now shows, for empty, as-now and full
  cargo, how many more thrusters each direction needs to hold the ship up. Pick the thruster
  type from a drop-down list of every thruster block in the game.
- **New:** how much cargo the ship could lift off with on the chosen world, and what it's
  carrying now.
- **Removed:** the ship pictures, and the fixed 0–2 g and air choices. You now pick from "Here"
  and the planets and moons in your world.

## 0.1.0

First version.

- **Stats tab** in the ship control panel:
  - side and top blueprint pictures of the ship with thrust arrows;
  - a lift gauge;
  - thrust, acceleration and lift for each direction;
  - thruster types and how strong they are in the chosen air;
  - ship systems: mass, cargo, power, batteries, gyroscopes.
- **Gravity choices:** where the ship is now, every planet and moon in the world, or a fixed
  0–2 g with a choice of air.
- **Load choices:** empty, as it is now, or full cargo.
- **Ground altimeter** on the flight HUD: height above the terrain beneath you, shown on the left
  beyond the speed readout, and hidden in space.
