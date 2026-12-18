// =====================================================================================
// ShipStatsPlugin.cs - the plugin's front door
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   When Space Engineers 2 starts, the SE2 Plugin Loader asks the game to load this
//   plugin. The game then creates one "ShipStatsPlugin" object, and that is
//   where everything begins.
//
//   This file does three things, and nothing else:
//     1. Waits until the game engine is fully running (the game actually starts twice,
//        and the first start is only a short-lived launcher).
//     2. Opens the plugin's log file, tidies away old logs, and switches on the
//        plugin's features (see Game\Hooks.cs for the list).
//     3. Once a second, writes any new log lines to disk.
//
//   It does NOT connect to the internet, read your files, or run other programs.
//
// WHERE THINGS LIVE
//   Game\      the only code that talks to the game itself (the Stats tab, reading the
//              ship, the ground altimeter). If a game update breaks something, it's in here.
//   *.cs       the plugin's own maths and drawing (thrust, lift, the ship outline).
//   SE2Core\   a small shared safety library: logging, and switching features on only
//              when every part of the game they need still exists.
//
// LOG FILE   %APPDATA%\SpaceEngineers2\ShipStats\ShipStats_*.log
// =====================================================================================
using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using SE2Core;

namespace ShipStats;

/// <summary>
/// The object the game creates when it loads the plugin. "IPlugin" is the game's word for
/// "this is a plugin"; "IDisposable" means it gets a chance to clean up when the game closes.
/// </summary>
public class ShipStatsPlugin : IPlugin, IDisposable
{
    // A timer that calls Pump() once a second in the background.
    private readonly Timer _timer;

    // Has the plugin finished starting up? (So start-up only ever happens once.)
    private bool _installed;

    // Set when the game is closing, so the timer stops doing work.
    // "volatile" just makes sure every thread sees the latest value.
    private volatile bool _disposed;

    /// <summary>
    /// Runs the moment the game loads the plugin. Deliberately does almost nothing: at this
    /// point the game engine doesn't exist yet, so the only job is to start the timer.
    /// </summary>
    public ShipStatsPlugin(PluginHost host)
    {
        // First call after 2 seconds, then every 1 second.
        _timer = new Timer(_ => Pump(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// Called once a second by the timer. The first time the game engine is up, it starts the
    /// plugin; every time, it writes waiting log lines to the log file.
    /// </summary>
    private void Pump()
    {
        try
        {
            // "VRageCore.HasValue" = "is the game engine running in this process?"
            // Only the real game gets past here, not the short-lived launcher.
            if (!_disposed && VRageCore.HasValue)
            {
                if (!_installed)
                {
                    _installed = true;
                    Log.Init("ShipStats");
                    DeleteOldLogs();
                    Log.Write($"Plugin loaded (v{typeof(ShipStatsPlugin).Assembly.GetName().Version}).");

                    // Switch the features on. For each feature this first checks that every part
                    // of the game it relies on still exists; a feature whose parts are missing
                    // (for example after a game update) stays OFF instead of crashing the game.
                    // "Harmony" is the standard library plugins use to add behaviour to the game;
                    // the name given here keeps this plugin's changes separate from other plugins'.
                    try { Feature.InstallAll(new HarmonyLib.Harmony("se2.shipstats")); }
                    catch (Exception ex) { Log.Write($"Install failed: {ex}"); }
                }
            }
        }
        catch (Exception ex)
        {
            // Never let an error escape from here: the game must keep running regardless.
            Log.Write($"Pump error: {ex.Message}");
        }
        if (_installed)
            Log.Flush();
    }

    /// <summary>
    /// Keeps only the 10 newest log files, so the log folder doesn't grow forever.
    /// Only touches files in the plugin's own log folder whose names start with
    /// "ShipStats_" and end in ".log" - nothing else is ever deleted.
    /// </summary>
    private static void DeleteOldLogs()
    {
        try
        {
            string? dir = Path.GetDirectoryName(Log.Path);
            if (dir == null)
                return;
            foreach (var f in new DirectoryInfo(dir).GetFiles("ShipStats_*.log")
                         .OrderByDescending(x => x.LastWriteTimeUtc).Skip(10))
                f.Delete();
        }
        catch (Exception ex)
        {
            Log.Write($"Could not delete old logs: {ex.Message}");
        }
    }

    /// <summary>Called when the game closes: stop the timer and close the log file.</summary>
    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        Log.Close();
    }
}
