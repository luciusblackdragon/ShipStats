// =====================================================================================
// Game\TerminalTab.cs - adds the "Stats" tab to a ship's control panel
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   When you open a terminal, the game builds the list of tabs along the top (Inventory,
//   Control Panel, Production, ...). Straight after it has done so, this file adds one more
//   tab, "Stats", to the ship ("Grid") group of tabs.
//
//   When you click the tab, it shows "Reading the ship..." at once, asks the main game
//   thread to look the ship over (Game\ShipScan.cs), and then shows the numbers
//   (StatsView.cs). It also asks the game for the HUD's exact weight figure, which updates
//   the "As now" load a moment later.
//
// THREADS
//   The tab lives on the screen ("UI") thread; the ship is read on the main game thread;
//   the finished figures are handed back to the UI thread to be shown.
// =====================================================================================
using System.Diagnostics;
using System.Reflection;
using Avalonia.Threading;
using Keen.Game2.Simulation.StreamedUI;
using Keen.Game2.Client.UI.TerminalScreen;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace ShipStats.Game;

/// <summary>
/// Adds the Stats tab to the terminal, and runs the ship scan and the HUD-figure request for it.
/// Everything here is wrapped in Feature.Run so an error is logged and never reaches the game.
/// </summary>
internal static class TerminalTab
{
    // The tab's id. "Grid/" puts it in the ship group of tabs.
    public const string TabId = "Grid/ShipStats";
    private const string TabTitle = "Stats";

    private static Feature _feature = null!;
    private static PropertyInfo? _subScreens;    // TerminalScreenViewModel.SubScreens (private setter)
    private static PropertyInfo? _categories;    // TerminalScreenViewModel.Categories
    private static PropertyInfo? _header;        // TerminalSubScreen.LocalizedHeader (private setter)
    private static FieldInfo? _headerKey;        // TerminalSubScreen._header (the text's key)
    private static MethodInfo? _notify;          // TerminalSubScreen.OnPropertyChanged

    /// <summary>Tells SE2Core what this feature hooks into (see Game\Hooks.cs).</summary>
    public static void Declare(Feature f)
    {
        _feature = f;
        f.Postfix(typeof(TerminalScreenViewModel), "BuildScreenTree", typeof(TerminalTab), nameof(BuildScreenTreePostfix));
        // When the game language changes the game re-reads every tab title; put ours back after.
        f.Postfix(typeof(TerminalSubScreen), "RefreshLocalizedHeader", typeof(TerminalTab), nameof(RefreshHeaderPostfix));
        _subScreens = f.NeedProperty(typeof(TerminalScreenViewModel), "SubScreens");
        _categories = f.NeedProperty(typeof(TerminalScreenViewModel), "Categories");
        _header = f.NeedProperty(typeof(TerminalSubScreen), "LocalizedHeader");
        _headerKey = f.NeedField(typeof(TerminalSubScreen), "_header");
        _notify = f.NeedMethod(typeof(TerminalSubScreen), "OnPropertyChanged") as MethodInfo;
        f.Need("tab list can be replaced", () => _subScreens?.SetMethod != null && _header?.SetMethod != null);
    }

    /// <summary>
    /// Runs right after the game has built the terminal's tabs. "owningSession" and
    /// "interactedEntity" are the game's own names for the session and the block you opened
    /// the terminal from.
    /// </summary>
    private static void BuildScreenTreePostfix(TerminalScreenViewModel __instance, Session owningSession, Entity? interactedEntity) => _feature.Run(() =>
    {
        if (_subScreens!.GetValue(__instance) is not IReadOnlyList<TerminalSubScreen> existing)
            return;
        if (existing.Any(x => x != null && x.Id.Value == TabId))
            return; // already added (never add it twice)

        // The ship group of tabs: the category the game's own "Grid/..." tabs belong to.
        var grid = existing.FirstOrDefault(x => x != null && x.Id.Category.Value == "Grid")?.Category;
        if (grid == null && _categories?.GetValue(__instance) is IReadOnlyList<TerminalCategoryTab> cats && cats.Count > 1)
            grid = cats[1];
        if (grid == null)
            return;

        // Only on ships and stations (not when the terminal was opened from your suit).
        bool onGrid = interactedEntity?.TryGet<Keen.Game2.Simulation.WorldObjects.CubeBlocks.CubeBlockComponent>()?.Grid != null;
        var session = owningSession;
        var block = interactedEntity;
        // The game wants a translation key for the title. Borrow the key of one of its own ship
        // tabs (so it doesn't log a "missing translation" warning), then show our own title.
        var key = existing.Where(x => x != null && x.Category == grid).Select(x => _headerKey!.GetValue(x)).OfType<LocKey>().FirstOrDefault();
        var tab = new TerminalSubScreen(grid, new TerminalScreenId(TabId), key, onGrid, typeof(StatsView),
            self => Open(self, session, block));
        SetHeader(tab);

        // Put it straight after the last visible ship tab (Inventory, Control Panel, Production).
        var list = existing.ToList();
        int after = list.FindLastIndex(x => x != null && x.Category == grid && x.IsVisible);
        list.Insert(after < 0 ? list.Count : after + 1, tab);
        _subScreens.SetValue(__instance, list.ToArray());
    });

    /// <summary>The game re-reads tab titles (e.g. on a language change): put our own title back.</summary>
    private static void RefreshHeaderPostfix(TerminalSubScreen __instance) => _feature.Run(() =>
    {
        if (__instance.Id.Value == TabId)
            SetHeader(__instance);
    });

    /// <summary>Gives the tab its title and tells the screen the title changed.</summary>
    private static void SetHeader(TerminalSubScreen tab)
    {
        _header?.SetValue(tab, TabTitle);
        _notify?.Invoke(tab, new object?[] { "LocalizedHeader" }); // tell the screen it changed
    }

    /// <summary>
    /// The tab was clicked for the first time this terminal visit: show a placeholder straight
    /// away, then read the ship on the main game thread and show the result.
    /// </summary>
    private static object? Open(TerminalSubScreen self, Session session, Entity? block)
    {
        var view = new StatsView();
        view.RefreshRequested = () => Scan(view, session, block);
        Scan(view, session, block);
        return view;
    }

    /// <summary>
    /// Shows "Reading the ship...", reads the ship on the main game thread, then hands the result
    /// (or a plain message if it couldn't be read) to the screen thread.
    /// </summary>
    private static void Scan(StatsView view, Session session, Entity? block)
    {
        view.ShowMessage("Reading the ship...");
        Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() => _feature.Run(() =>
        {
            ShipSnapshot? snap = null;
            string? problem = null;
            try { snap = block == null ? null : ShipScan.Scan(session, block); }
            catch (Exception ex)
            {
                // One unreadable ship shouldn't switch the whole tab off: say so and log it.
                problem = "This ship couldn't be read - see the ShipStats log for details.";
                Log.Write($"Ship scan failed: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
            Dispatcher.UIThread.Post(() => _feature.Run(() =>
            {
                if (snap != null) view.Show(snap);
                else view.ShowMessage(problem ?? "Open the terminal from a block on a ship or station to see its stats.");
            }));
            if (snap != null)
                AskForHudMass(view, snap, session, block!);
        }));
    }

    // ---------------------------------------------------------------------------------
    // The HUD's weight figure
    // ---------------------------------------------------------------------------------

    // Each HUD-figure outcome is written to the log once per game session, so the log stays short.
    private static bool _loggedMassProblem, _loggedMassResult;

    /// <summary>
    /// Asks the game for the same ship status the cockpit HUD shows (it comes from the server),
    /// waits for the answer, reads the weight and hangs up again. The answer arrives a moment
    /// later, so the tab first shows its own estimate and then updates. Runs on the main game
    /// thread; checks for the answer five times a second. An answer after a minute isn't shown
    /// any more, but is still waited for (up to ten minutes) so the request is always hung up.
    /// </summary>
    private static void AskForHudMass(StatsView view, ShipSnapshot snap, Session session, Entity block)
    {
        IGridStatusProvider? provider = null;
        Entity? grid = null;
        Keen.VRage.Library.Threading.Task<GridStatusModel> answer;
        try
        {
            grid = block.TryGet<Keen.Game2.Simulation.WorldObjects.CubeBlocks.CubeBlockComponent>()?.Grid?.Entity;
            provider = session.Get<IGridStatusProvider>();
            if (grid == null || provider == null)
                return;
            answer = provider.Attach(grid);
        }
        catch (Exception ex)
        {
            NoteMassProblem(ex);
            return;
        }

        var waited = Stopwatch.StartNew();
        int checking = 0; // 1 while a check is queued, so checks never pile up
        Dispatcher.UIThread.Post(() =>
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += (_, _) =>
            {
                if (Interlocked.Exchange(ref checking, 1) == 1)
                    return;
                try
                {
                    Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() => Check(timer));
                }
                catch (Exception ex)
                {
                    // The game is closing or leaving the world: stop asking.
                    timer.Stop();
                    NoteMassProblem(ex);
                }
            };
            timer.Start();
        });

        // One check, on the main game thread. Keeps checking until the game has answered, so
        // the request can always be hung up - even an answer that comes too late to show.
        void Check(DispatcherTimer timer)
        {
            bool answered = true;
            GameStatus? status = null;
            try
            {
                if (!answer.IsCompleted)
                    answered = waited.Elapsed > TimeSpan.FromMinutes(10); // the game will never answer
                else if (answer.TryGetResult(out var model) && model != null)
                {
                    status = new GameStatus(model.GridMass, model.EnergyAmount, model.EnergyMax, model.EnergyConsumed,
                        model.HydrogenAmount, model.HydrogenMax);
                    provider.Detach(model); // stop the server sending updates
                }
            }
            catch (Exception ex) { NoteMassProblem(ex); }
            bool inTime = waited.Elapsed < TimeSpan.FromMinutes(1);
            if ((answered || !inTime) && !_loggedMassResult)
            {
                _loggedMassResult = true;
                Log.Write(answered && status != null && inTime ? "HUD ship status (weight, power, hydrogen) received from the game."
                    : answered ? "The game answered without a ship status - using the tab's own estimate."
                               : "The game didn't send the HUD ship status within a minute - using the tab's own estimate.");
            }
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    if (answered)
                    {
                        timer.Stop();
                        if (inTime && status != null) view.SetGameStatus(snap, status);
                    }
                }
                catch (Exception ex) { NoteMassProblem(ex); }
                Interlocked.Exchange(ref checking, 0);
            });
        }
    }

    /// <summary>Logs (once) that the HUD's figures couldn't be read; the tab keeps its own estimate.</summary>
    private static void NoteMassProblem(Exception ex)
    {
        if (_loggedMassProblem) return;
        _loggedMassProblem = true;
        Log.Write($"The HUD's weight figure couldn't be read ({ex.GetType().Name}: {ex.Message}) - using the tab's own estimate.");
    }
}
