// =====================================================================================
// Game\Hooks.cs - the list of the plugin's features
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The plugin is split into separate "features", each switched on on its own. Before a
//   feature is switched on, the plugin checks that every part of the game it relies on is
//   still there; if a game update has changed something, only that feature stays off (and
//   the log says why) - the game and the other feature carry on normally.
//
//   The features:
//     Stats tab          the "Stats" tab in a ship's control panel (Game\TerminalTab.cs)
//     Ground altimeter   height above the terrain on the flight HUD (Game\GroundAltimeter.cs)
// =====================================================================================
using SE2Core;

namespace ShipStats.Game;

[FeatureDeclarations]
internal static class Hooks
{
    public static Feature StatsTab = null!, Ground = null!;

    public static void Declare()
    {
        StatsTab = Feature.Define("Stats tab (ship control panel)", TerminalTab.Declare);
        Ground = Feature.Define("Ground altimeter (flight HUD)", GroundAltimeter.Declare);
    }
}
