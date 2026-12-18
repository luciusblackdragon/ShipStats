// =====================================================================================
// Game\GroundAltimeter.cs - a second altimeter on the flight HUD: height above the GROUND
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The game's own altimeter (right of the flight HUD) shows your height above "sea level" -
//   a fixed sphere around the planet - so over a mountain it can say 900 m while the rock is
//   just below you. This adds a small amber "GROUND" readout just UNDER that altimeter,
//   showing your height above the actual terrain beneath you, and labels the game's own one
//   "SEA LEVEL" so the two can't be mixed up.
//
//   Both only appear near a planet or moon, and hide themselves in space.
//
// HOW
//   1. Every time the game updates the flight HUD's figures, this works out the distance from
//      the ship down to the planet's surface (at most 10 times a second). It uses the same
//      surface query the game uses for its own surface checks.
//   2. When the game builds its altimeter on screen, this adds the "SEA LEVEL" label above it
//      and the "GROUND" readout below it, and keeps them lined up with it.
//   3. Ten times a second the readout is given the latest ground height.
//
// THREADS
//   Step 1 runs wherever the game updates its HUD figures; it only stores one number.
//   Steps 2 and 3 run on the screen ("UI") thread.
// =====================================================================================
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Keen.Game2.Client.UI.HUD.Flight;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace ShipStats.Game;

internal static class GroundAltimeter
{
    private const string AltimeterType = "Keen.Game2.Client.UI.HUD.Flight.HUDAltimeter";

    private static Feature _feature = null!;
    private static PropertyInfo? _target;        // FlightHUDViewModel.Target: what you're flying
    private static FieldInfo? _tracker;          // FlightHUDViewModel._planetTracker

    // The latest ground height in metres; NaN = no ground in range (e.g. in space).
    // "volatile" makes sure the screen thread always sees the newest value.
    private static volatile float _ground = float.NaN;
    private static long _nextQuery;              // when the next ground query may run (ms)

    // The game's altimeters that already have a readout, so one is never added twice.
    private static readonly ConditionalWeakTable<Control, object> Partnered = new();

    private static bool _loggedLayout;

    /// <summary>Tells SE2Core what this feature hooks into (see Game\Hooks.cs).</summary>
    public static void Declare(Feature f)
    {
        _feature = f;
        f.Postfix(typeof(FlightHUDViewModel), "Update", typeof(GroundAltimeter), nameof(UpdatePostfix));
        f.Postfix(AltimeterType, "OnApplyTemplate", typeof(GroundAltimeter), nameof(ApplyTemplatePostfix));
        _target = f.NeedProperty(typeof(FlightHUDViewModel), "Target");
        _tracker = f.NeedField(typeof(FlightHUDViewModel), "_planetTracker");
        f.NeedType(AltimeterType);
    }

    // ---------------------------------------------------------------------------------
    // 1. Working out the ground height
    // ---------------------------------------------------------------------------------

    private static void UpdatePostfix(FlightHUDViewModel __instance) => _feature.Run(() =>
    {
        long now = Environment.TickCount64;
        if (now < _nextQuery)
            return;
        _nextQuery = now + 100;
        // A planet that's still loading (or being removed) can make the query fail; that just
        // means "no reading this time", not a reason to switch the feature off.
        try { _ground = Measure(__instance); }
        catch { _ground = float.NaN; }
    });

    /// <summary>Height above the terrain under the ship, or NaN if there's no planet nearby.</summary>
    private static float Measure(FlightHUDViewModel vm)
    {
        if (_target!.GetValue(vm) is not Entity target || _tracker!.GetValue(vm) is not PlanetTrackerSessionComponent tracker)
            return float.NaN;
        Keen.VRage.Library.Mathematics.Vector3D pos = target.Data.GetWorldTransform().Position;
        var closest = tracker.TryGetClosestPlanet(pos);
        if (closest is not { } found)
            return float.NaN;
        var (planet, distance) = found;
        // Same rule as the game's altimeter: beyond this the HUD counts you as "in space".
        if (distance > planet.Component.MaxAltimeterRadius)
            return float.NaN;

        // The ship's position relative to the planet's centre, then the surface point below it.
        var local = (Vector3)Keen.VRage.Core.WorldTransform.TransformInv(pos, planet.Transform);
        if (!planet.Component.QuerySurfacePosition(local, out Vector3 surface, 0, true))
            return float.NaN;
        float height = Vector3.Distance(local, surface);
        // Below the surface (e.g. in a cave or tunnel) counts as 0.
        if (local.LengthSquared() < surface.LengthSquared())
            height = 0;
        return float.IsFinite(height) ? height : float.NaN;
    }

    // ---------------------------------------------------------------------------------
    // 2. Placing the labels
    // ---------------------------------------------------------------------------------

    /// <summary>Runs right after any altimeter gets its look ("template") applied.</summary>
    private static void ApplyTemplatePostfix(TemplatedControl __instance) => _feature.Run(() =>
    {
        if (Partnered.TryGetValue(__instance, out _))
            return;
        if (__instance.Parent is not Grid grid)
        {
            LogLayoutOnce($"The game's altimeter isn't where expected (inside {__instance.Parent?.GetType().Name ?? "nothing"}) - ground altimeter not shown.");
            return;
        }
        Partnered.Add(__instance, new object());
        // Add it a moment later: templates are applied while the screen is being laid out,
        // and adding to the layout in the middle of that isn't safe.
        var original = __instance;
        Dispatcher.UIThread.Post(() => _feature.Run(() => AddPartner(original, grid)));
    });

    // Amber, so the ground reading can't be mistaken for the game's white sea-level one.
    private static IBrush Amber() => new SolidColorBrush(Color.FromArgb(0xFF, 0xF2, 0xB8, 0x3A));

    private static void AddPartner(TemplatedControl altimeter, Grid grid)
    {
        if (altimeter.Parent != grid)
            return; // the HUD was rebuilt in the meantime

        // "SEA LEVEL" just above the game's altimeter.
        var seaLabel = new TextBlock
        {
            Text = "SEA LEVEL", FontSize = 11, IsHitTestVisible = false, IsVisible = false,
            Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 0xE6, 0xEC, 0xF0)),
        };

        // The ground readout just below it: an amber outlined box, "▼ GROUND" and the height.
        var value = new TextBlock { FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Amber(), Text = "-" };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = "▼ GROUND", FontSize = 11, Foreground = Amber(), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(value);
        var box = new Border
        {
            Child = row, BorderBrush = Amber(), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00)),
            Padding = new Thickness(8, 3), IsHitTestVisible = false, IsVisible = false,
        };

        // Same cell and alignment as the altimeter, centred on it, then nudged above and below it
        // with a "render offset". That offset only moves where they're drawn - it never changes the
        // HUD's layout - so placing them can't push the game's own readouts around.
        foreach (var c in new Control[] { seaLabel, box })
        {
            Grid.SetColumn(c, Grid.GetColumn(altimeter));
            Grid.SetRow(c, Grid.GetRow(altimeter));
            Grid.SetRowSpan(c, Grid.GetRowSpan(altimeter));
            c.HorizontalAlignment = altimeter.HorizontalAlignment;
            c.VerticalAlignment = VerticalAlignment.Center;
            c.Margin = new Thickness(altimeter.Margin.Left, 0, altimeter.Margin.Right, 0);
            c.RenderTransform = new TranslateTransform();
            grid.Children.Add(c);
        }

        // Keep both just outside the altimeter's top and bottom edges, whatever its height.
        void Place()
        {
            double half = (altimeter.Bounds.Height > 0 ? altimeter.Bounds.Height : altimeter.Height) / 2;
            if (!double.IsFinite(half) || half <= 0) half = 100;
            ((TranslateTransform)seaLabel.RenderTransform!).Y = -(half + 10);
            ((TranslateTransform)box.RenderTransform!).Y = half + 20;
        }
        Place();
        altimeter.PropertyChanged += (_, e) => { if (e.Property == Visual.BoundsProperty) _feature.Run(Place); };

        LogLayoutOnce("Ground altimeter placed under the sea-level altimeter.");
        StartFeeding(altimeter, seaLabel, box, value);
    }

    private static void LogLayoutOnce(string message)
    {
        if (_loggedLayout) return;
        _loggedLayout = true;
        Log.Write(message);
    }

    // ---------------------------------------------------------------------------------
    // 3. Feeding it the latest height
    // ---------------------------------------------------------------------------------

    private static void StartFeeding(TemplatedControl original, Control seaLabel, Control box, TextBlock value)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => _feature.Run(() =>
        {
            float g = _ground;
            // Shown only when the game's own altimeter is showing and there's ground in range.
            bool show = original.IsEffectivelyVisible && !original.Classes.Contains("Empty") && float.IsFinite(g);
            seaLabel.IsVisible = show;
            box.IsVisible = show;
            if (show)
                value.Text = g >= 10000 ? $"{g / 1000:0.0} km" : $"{g:#,0} m";
        });
        // Only tick while it's on screen; the HUD is rebuilt from time to time.
        box.AttachedToVisualTree += (_, _) => timer.Start();
        box.DetachedFromVisualTree += (_, _) => timer.Stop();
        if (TopLevel.GetTopLevel(box) != null) timer.Start();
    }
}
