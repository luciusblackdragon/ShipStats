# Privacy and security

This page sets out plainly what Ship Stats does and doesn't do with your PC and your data.

## Summary

- **No internet:** the plugin never connects to the internet. The only thing it asks the game
  for is the ship's status, using the game's own request that the cockpit HUD makes.
- **No personal data:** it collects nothing about you, your PC or your Steam account.
- **Read-only in the game:** it only *reads* your ship and the planets. It never changes a
  block, a setting or your save.
- **One local log file:** the only file it writes is its own log, kept on your PC.
- **No key or input capture:** it doesn't listen to the keyboard or mouse outside its own tab.

## What the plugin reads

| What | Why |
|---|---|
| The blocks of the ship whose terminal you opened: type, size, mass, what they're carrying, and thruster, cargo, power and gyroscope settings | To work out its size, thrust, lift and systems. |
| The game's own live figures for that ship: weight (the HUD's figure), max thrust, gravity and air density | For the **Here** choice and the "as now" load. |
| The planets and moons your game knows about: their name, surface gravity and air | For the world choices. |
| The game's list of thruster blocks: name, thrust and weight | For the "extra thrusters" drop-down list. |
| Your height above the ground (on the flight HUD) | For the ground altimeter. |
| Its own program file (`ShipStats.dll`) | A start-up check that every part of the game it uses still exists. |

It reads these from the game's memory, and only while the Stats tab or the flight HUD is open.
None of it is saved or sent anywhere. It doesn't read your saves, documents, browser, other
programs or any other files.

## What the plugin writes

| What | Where | Contents |
|---|---|---|
| A log file | `%APPDATA%\SpaceEngineers2\ShipStats\ShipStats_<date>_<time>_<number>.log` | Start-up messages, which features are ON or OFF, the game version, a one-line summary of the first ship read (number of blocks and thruster types only), and any errors. |

That's the only file it writes. Unlike some ship tools, it doesn't keep a list of the planets
it has seen.

About the log:

- It never contains ship names, block names, player names, planet names, positions, Steam IDs
  or chat.
- Any mention of your Windows user folder (`C:\Users\<your name>`) is replaced with
  `%USERPROFILE%` before it's written. That means the log can be shared in a bug report without
  revealing who you are.
- Only the 10 newest logs are kept. Older ones are deleted, and the plugin only ever deletes
  files in its own log folder whose names start with `ShipStats_` and end in `.log`.
- The number in the file name is a process number, which helps tell apart the two times the
  game starts. It isn't an ID for you or your PC.

## Multiplayer

The plugin's only network traffic is one game request each time you open or refresh the tab:
it asks for the ship's status (the same request the cockpit HUD makes when you sit in it),
reads the weight once and then cancels it. The server checks you're allowed to see that ship,
exactly as it does for the HUD. Apart from that it only uses what the game already sends to
your PC, so it can't show anything about other players' ships beyond what the game already
lets you open.

Planet names come from the world and could be anything, so they are shortened to 40 characters
and shown only as plain text.

## Built-in safety

- Every hook is checked before it's switched on, and errors in the plugin's own code are caught.
  A problem turns that one feature off instead of crashing the game.
- A ship that can't be read shows a message in the tab instead of switching the tab off.
- Game data is only read on the game's main thread; the screen only receives finished numbers.
- The tab is drawn from a fixed, small number of simple text and bar pieces, so a huge ship can't slow
  the screen down.
- The release build contains no paths from the developer's PC: the build replaces them with
  `/_/`, and no debug-symbol file is produced.

## Building from source

Building is only for developers; players don't need to do it. When you build, the helper
`tools/find-game.ps1`:

- reads Steam's location from the Windows registry and Steam's own library list, only to find
  where Space Engineers 2 is installed;
- remembers the Steam folder in `%LOCALAPPDATA%\prototype-engineers\steam-path.txt`, and the
  game folder in `Game2Dir.local.props` next to the project.

`Game2Dir.local.props` is listed in `.gitignore`, so it's never uploaded to GitHub.

## Third-party code

The plugin uses [Harmony](https://github.com/pardeike/Harmony) 2.4.2 (MIT licence), the
standard open-source library that game plugins use to add hooks. It's the same version the
other SE2 Plugin Loader plugins use.

## A general word of caution

Any game plugin runs with the same permissions as the game itself. This one is open source, so
anyone can read exactly what it does. Even so, only install plugins from places you trust, and
back up saves you care about.

## Reporting a problem

If you find a security or privacy issue, please open an issue on the project's GitHub page.
Don't include anything personal in it; plugin logs already have your Windows user name removed.
