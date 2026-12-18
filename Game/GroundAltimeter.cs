// =====================================================================================
// Game\GroundAltimeter.cs - a second altimeter on the flight HUD: height above the GROUND
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The game's own altimeter (right of the flight HUD) shows your height above "sea level" -
//   a fixed sphere around the planet - so over a mountain it can say 900 m while the rock is
//   just below you. This adds a matching altimeter on the LEFT of the flight HUD (beyond the
//   speed readout) showing your height above the actual terrain beneath you.
//
//   It only appears near a planet or moon, and hides itself in space.
//
// HOW
//   1. Every time the game updates the flight HUD's figures, this works out the distance from
//      the ship down to the planet's surface (at most 10 times a second). It uses the same
//      surface query the game uses for its own surface checks.
//   2. When the game builds its altimeter on screen, this places a second copy of the very
//      same altimeter (so it looks identical) on the other side, with a "GROUND" label.
//   3. Ten times a second the copy is given the latest ground height.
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
    private static Type? _altimeterType;
    private static AvaloniaProperty? _altitudeProp, _maxAltitudeProp;

    // The latest ground height in metres; NaN = no ground in range (e.g. in space).
    // "volatile" makes sure the screen thread always sees the newest value.
    private static volatile float _ground = float.NaN;
    private static long _nextQuery;              // when the next ground query may run (ms)

    // Our own altimeters, so they aren't mistaken for the game's (they are the same type).
    private static readonly ConditionalWeakTable<Control, object> Ours = new();
    // The game's altimeters that already have a partner, so one is never added twice.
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
        _altimeterType = f.NeedType(AltimeterType);
        var alt = f.NeedField(_altimeterType, "AltitudeProperty");
        var max = f.NeedField(_altimeterType, "MaxAltitudeProperty");
        _altitudeProp = alt?.GetValue(null) as AvaloniaProperty;
        _maxAltitudeProp = max?.GetValue(null) as AvaloniaProperty;
        f.Need("altimeter properties", () => _altitudeProp != null && _maxAltitudeProp != null);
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
    // 2. Placing the second altimeter
    // ---------------------------------------------------------------------------------

    /// <summary>Runs right after any altimeter gets its look ("template") applied.</summary>
    private static void ApplyTemplatePostfix(TemplatedControl __instance) => _feature.Run(() =>
    {
        if (Ours.TryGetValue(__instance, out _) || Partnered.TryGetValue(__instance, out _))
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

    private static void AddPartner(TemplatedControl __instance, Grid grid)
    {
        if (__instance.Parent != grid)
            return; // the HUD was rebuilt in the meantime

        // The speed readout sits left of the horizon; the ground altimeter goes left of it.
        var speedo = grid.Children.OfType<Control>().FirstOrDefault(c => c.GetType().Name == "HUDSpeedometer");

        var ours = (TemplatedControl)Activator.CreateInstance(_altimeterType!, nonPublic: true)!;
        Ours.Add(ours, new object());
        ours.Height = __instance.Height > 0 ? __instance.Height : 200;
        ours.VerticalAlignment = VerticalAlignment.Center;
        ours.SetValue(_maxAltitudeProp!, __instance.GetValue(_maxAltitudeProp!));

        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            IsVisible = false,
        };
        panel.Children.Add(new TextBlock
        {
            Text = "GROUND", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 0xE6, 0xEC, 0xF0)),
        });
        panel.Children.Add(ours);
        Grid.SetColumn(panel, speedo != null ? Grid.GetColumn(speedo) : 0);
        grid.Children.Add(panel);

        // Keep it just left of the speed readout, whatever width that has.
        void Place() => panel.Margin = new Thickness(0, 10, 20 + (speedo?.Bounds.Width ?? 160) + 30, 15);
        Place();
        if (speedo != null)
            speedo.PropertyChanged += (_, e) => { if (e.Property == Visual.BoundsProperty) Place(); };

        LogLayoutOnce($"Ground altimeter placed (speed readout {(speedo != null ? "found" : "not found")}).");
        StartFeeding(__instance, ours, panel);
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

    private static void StartFeeding(TemplatedControl original, TemplatedControl ours, Control panel)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => _feature.Run(() =>
        {
            float g = _ground;
            // Shown only when the game's own altimeter is showing and there's ground in range.
            bool show = original.IsEffectivelyVisible && !original.Classes.Contains("Empty") && float.IsFinite(g);
            panel.IsVisible = show;
            if (!show) return;
            ours.SetValue(_maxAltitudeProp!, original.GetValue(_maxAltitudeProp!));
            ours.SetValue(_altitudeProp!, (int)Math.Min(g, int.MaxValue));
        });
        // Only tick while it's on screen; the HUD is rebuilt from time to time.
        panel.AttachedToVisualTree += (_, _) => timer.Start();
        panel.DetachedFromVisualTree += (_, _) => timer.Stop();
        if (TopLevel.GetTopLevel(panel) != null) timer.Start();
    }
}
