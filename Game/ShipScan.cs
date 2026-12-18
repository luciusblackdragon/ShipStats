// =====================================================================================
// Game\ShipScan.cs - looks over a ship and writes down its figures
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   Walks through every block of the ship once and fills in a ShipSnapshot (see
//   ShipModel.cs): block count, size, mass, each thruster's force, type and the direction
//   it pushes, cargo capacity, power, batteries and gyroscopes. It also reads what the
//   game itself currently says: live mass, live thrust per direction, gravity and air.
//
//   It only READS the ship - it never changes anything.
//
//   Most figures come from each block's "definition" (the game's description of that
//   block type - e.g. "this thruster pushes 345 kN"). Those are available on your PC
//   even on a dedicated server, where many of the server's own block details are not.
//
// THREADS
//   Runs on the main game thread (asked for through the game's UpdateQueue), because game
//   data must only be read there. The finished snapshot is then handed to the screen.
// =====================================================================================
using Keen.Game2.Simulation.GameSystems.Movement;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Atmosphere;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Multiplayer.Sessions;
using Keen.VRage.Physics.Data;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace ShipStats.Game;

internal static class ShipScan
{
    // Block cells are a quarter of a metre (a small block); grid positions are counted in those.
    private const double CellMeters = 0.25;
    // The outline pictures are at most this many cells across (big ships are drawn coarser).
    private const int MaxSilhouetteCells = 96;

    private static bool _loggedOnce;

    /// <summary>
    /// Builds a snapshot of the ship that <paramref name="block"/> belongs to. Returns null if it
    /// isn't part of a ship or station. Must run on the main game thread.
    /// </summary>
    public static ShipSnapshot? Scan(Session session, Entity block)
    {
        var blockComp = block.TryGet<CubeBlockComponent>();
        var grid = blockComp?.Grid;
        if (grid == null || grid.GridClosing)
            return null;

        var s = new ShipSnapshot();
        var mapping = TryReplicationMapping(session);
        // Blocks of the same type share one "composition", so each type is looked up only once.
        var cache = new Dictionary<object, BlockType>(ReferenceEqualityComparer.Instance);
        BlockType TypeOf(CubeBlockComponent b) => Describe(b, mapping, cache);

        // ---- Which way is "forward"? The block you opened the terminal from, if it's a cockpit;
        // otherwise the first cockpit found; otherwise the grid's own axes.
        IntegerOrientation? cockpit = TypeOf(blockComp!).Cockpit ? blockComp!.BlockOrientation : null;

        var blocks = new List<CubeBlockComponent>();
        grid.VisitAllBlocksWithComponent<CubeBlockComponent>(b => { if (!b.Generated) blocks.Add(b); }, false);
        if (cockpit == null)
            foreach (var b in blocks)
                if (TypeOf(b).Cockpit) { cockpit = b.BlockOrientation; break; }
        s.HasCockpit = cockpit != null;
        var o = cockpit ?? new IntegerOrientation(Base6Directions.Direction.Forward, Base6Directions.Direction.Up);

        // The six cockpit directions as grid vectors, in Dir order.
        var dirVectors = new[]
        {
            Base6Directions.GetIntVector(o.Forward), Base6Directions.GetIntVector(o.Forward.GetOppositeDirection()),
            Base6Directions.GetIntVector(o.Up), Base6Directions.GetIntVector(o.Up.GetOppositeDirection()),
            Base6Directions.GetIntVector(o.Left), Base6Directions.GetIntVector(o.Right),
        };

        var classes = ThrustClasses();
        var groups = new Dictionary<string, ThrustGroup>();
        var boxes = new List<BoundingBoxI>(blocks.Count);

        foreach (var b in blocks)
        {
            s.Blocks++;
            boxes.Add(b.AABB);
            var type = TypeOf(b);
            if (type.Cockpit) s.Cockpits++;
            var def = b.Definition;
            if (def == null)
                continue;
            try { s.DryMassKg += def.Mass; } catch { }

            foreach (var part in type.Parts)
                AddPart(s, b, part, dirVectors, classes, groups);
        }
        s.Groups.AddRange(groups.Values.OrderByDescending(g => g.Force.Sum()));

        BuildShape(s, boxes, dirVectors);
        ReadLive(s, grid, dirVectors);
        CheckThrustDirections(s);
        ReadWorlds(s, session, mapping);

        if (!_loggedOnce)
        {
            _loggedOnce = true;
            Log.Write($"First scan: {s.Blocks} blocks, {s.Groups.Count} thruster type(s), cockpit {(s.HasCockpit ? "found" : "not found")}, " +
                      $"live thrust {(s.LiveThrust != null ? "available" : "not available")}, live mass {(s.LiveMassKg != null ? "available" : "not available")}.");
        }
        return s;
    }

    // ---------------------------------------------------------------------------------
    // Blocks and their parts
    // ---------------------------------------------------------------------------------

    /// <summary>What a block type is made of, and whether a pilot can fly from it.</summary>
    private sealed record BlockType(Definition[] Parts, bool Cockpit);

    private static readonly BlockType Nothing = new(Array.Empty<Definition>(), false);

    // Component types that mark a block as somewhere a pilot sits and flies from.
    private static readonly HashSet<string> CockpitTypes = new(StringComparer.Ordinal)
    {
        "CockpitComponent", "CockpitControllableComponent", "CockpitInputHandlerComponent", "ManagedWorldAreaPilotableComponent",
    };

    /// <summary>
    /// The game definitions that make up a block (its thruster part, its cargo part, ...). The
    /// server's list is used too when available, because your PC's copy of a block often leaves
    /// out the server-side parts such as thrusters and batteries.
    /// </summary>
    private static BlockType Describe(CubeBlockComponent b, IReplicationMapping? mapping, Dictionary<object, BlockType> cache)
    {
        var entity = b.Entity;
        if (entity == null) return Nothing;
        object? comp;
        try { comp = entity.GetComposition(); } catch { return Nothing; }
        if (comp == null) return Nothing;
        if (cache.TryGetValue(comp, out var known)) return known;

        var parts = new List<Definition>();
        var seen = new HashSet<Definition>();
        bool cockpit = false;
        try
        {
            if (mapping != null)
            {
                var server = mapping.GetServerComposite(entity.GetComposition());
                foreach (var d in server.Definitions) if (d != null && seen.Add(d)) parts.Add(d);
                cockpit |= server.Types.Any(t => CockpitTypes.Contains(t.Name));
            }
        }
        catch { }
        try
        {
            var local = entity.GetComposition();
            foreach (var d in local.Definitions) if (d != null && seen.Add(d)) parts.Add(d);
            cockpit |= local.Types.Any(t => CockpitTypes.Contains(t.Name));
        }
        catch { }
        var type = new BlockType(parts.ToArray(), cockpit);
        cache[comp] = type;
        return type;
    }

    /// <summary>Adds what one part of a block contributes (thrust, cargo, power, ...).</summary>
    private static void AddPart(ShipSnapshot s, CubeBlockComponent b, Definition part, Vector3I[] dirVectors,
        Dictionary<string, ThrustClassData> classes, Dictionary<string, ThrustGroup> groups)
    {
        switch (part)
        {
            case ThrusterDefinition t:
            {
                // Which way this thruster pushes the ship, in the grid, then in cockpit terms.
                var push = Base6Directions.GetIntVector(b.BlockOrientation.TransformDirection(t.ThrustDirection));
                int dir = Array.IndexOf(dirVectors, push);
                if (dir < 0) return;
                string cls = t.ThrustClass.ToString() ?? "";
                if (!groups.TryGetValue(cls, out var g))
                {
                    g = new ThrustGroup { Class = cls, Label = Label(cls) };
                    if (classes.TryGetValue(cls, out var data))
                    {
                        g.KnownClass = true;
                        g.MinAirDensity = data.MinThrustAirDensity;
                        g.MaxAirDensity = data.MaxThrustAirDensity;
                        g.WaterOnly = data.WaterOnly;
                    }
                    groups[cls] = g;
                }
                g.Force[dir] += t.ThrustPower;
                g.Count[dir]++;
                if (t.ResourcesRequiredToThrust is { } need)
                {
                    if (g.Label == "Hydrogen") s.UsesHydrogen = true;
                    else s.ThrusterPowerKw += (float)need;
                }
                return;
            }
            case InventoryDefinition inv when !inv.ExcludeFromCapacityStats:
                s.CargoCapacityKg += (float)inv.MaxMass;
                s.CargoBlocks++;
                return;
            case GyroscopeDefinition gyro:
                s.GyroTorque += gyro.MaxTorque;
                s.Gyros++;
                return;
        }
        // Power and everything else. A part type the game renames or removes just isn't counted.
        try
        {
            switch (part)
            {
                case ResourceContainerDefinition bat:
                    if (IsElectric(bat.ResourceType))
                    {
                        s.BatteryCapacityKwh += (float)bat.MaxCapacity;
                        s.BatteryOutputKw += (float)bat.MaxDischargeRate;
                        s.Batteries++;
                    }
                    else s.UsesHydrogen = true; // a hydrogen (or oxygen) tank
                    break;
                case SolarGeneratorDefinition solar when IsElectric(solar.ResourceType):
                    s.PowerGenerationKw += (float)solar.MaxOutput; s.Generators++;
                    break;
                case WindTurbineDefinition wind when IsElectric(wind.ResourceType):
                    s.PowerGenerationKw += (float)wind.MaxOutput; s.Generators++;
                    break;
                case ItemToResourceConverterDefinition gen:
                    bool electric = IsElectric(gen.ResourceProduced);
                    try { if (!gen.ResourcesProduced.IsDefaultOrEmpty) electric |= gen.ResourcesProduced.Any(r => IsElectric(r.Resource)); } catch { }
                    if (electric) { s.PowerGenerationKw += (float)gen.MaxResourceProduction; s.Generators++; }
                    break;
                case PowerableBlockDefinition use when use.ConsumedResource is { } need:
                    if (IsElectric(need.Type)) s.PowerUseKw += (float)need.Amount;
                    break;
            }
            string type = part.GetType().Name;
            if (type.Contains("Weapon", StringComparison.Ordinal) || type.Contains("Turret", StringComparison.Ordinal))
                s.Weapons++;
        }
        catch
        {
            // A part that doesn't have the expected settings is simply not counted.
        }
    }

    /// <summary>Is this resource electricity (as opposed to hydrogen, oxygen, ...)?</summary>
    private static bool IsElectric(ResourceTypeDefinition? t)
    {
        if (t == null) return false;
        string name = (t.DebugName ?? "").ToLowerInvariant();
        return name.Contains("electric") || name.Contains("power") || name.Contains("energy");
    }

    /// <summary>A friendly name for a thruster class.</summary>
    private static string Label(string cls)
    {
        string c = cls.ToLowerInvariant();
        if (c.Contains("ion")) return "Ion";
        if (c.Contains("atmo")) return "Atmospheric";
        if (c.Contains("hydro")) return "Hydrogen";
        return cls.Length == 0 ? "Thruster" : cls;
    }

    /// <summary>The game's thruster types and the air density range each works in.</summary>
    private static Dictionary<string, ThrustClassData> ThrustClasses()
    {
        var result = new Dictionary<string, ThrustClassData>(StringComparer.Ordinal);
        try
        {
            foreach (var kv in Singleton<DefinitionManager>.Instance.GetConfiguration<ThrustClassesConfiguration>().ThrustClasses)
                result[kv.Key.ToString() ?? ""] = kv.Value;
        }
        catch (Exception ex)
        {
            Log.Write($"Thruster types not readable ({ex.Message}) - thrust is shown at full strength for every type.");
        }
        return result;
    }

    private static IReplicationMapping? TryReplicationMapping(Session session)
    {
        try { return session.Get<IReplicationMapping>(); }
        catch { return null; }
    }

    // ---------------------------------------------------------------------------------
    // Shape: size and the two outline pictures
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// Works out the ship's size and draws two flat outlines: from the SIDE (forward to the right,
    /// up at the top) and from ABOVE (forward at the top, right to the right). Each cell counts
    /// how many blocks are behind it, so the picture can be shaded by thickness.
    /// </summary>
    private static void BuildShape(ShipSnapshot s, List<BoundingBoxI> boxes, Vector3I[] dirVectors)
    {
        if (boxes.Count == 0)
            return;
        Vector3I f = dirVectors[(int)Dir.Forward], u = dirVectors[(int)Dir.Up], r = dirVectors[(int)Dir.Right];

        // Each block's box in cockpit terms: (along forward, along up, along right), in cells.
        var spans = new List<(int F0, int F1, int U0, int U1, int R0, int R1)>(boxes.Count);
        int fMin = int.MaxValue, fMax = int.MinValue, uMin = int.MaxValue, uMax = int.MinValue, rMin = int.MaxValue, rMax = int.MinValue;
        foreach (var box in boxes)
        {
            var (f0, f1) = Along(box, f);
            var (u0, u1) = Along(box, u);
            var (r0, r1) = Along(box, r);
            spans.Add((f0, f1, u0, u1, r0, r1));
            fMin = Math.Min(fMin, f0); fMax = Math.Max(fMax, f1);
            uMin = Math.Min(uMin, u0); uMax = Math.Max(uMax, u1);
            rMin = Math.Min(rMin, r0); rMax = Math.Max(rMax, r1);
        }
        int lenF = fMax - fMin + 1, lenU = uMax - uMin + 1, lenR = rMax - rMin + 1;
        s.SizeForward = lenF * CellMeters; s.SizeUp = lenU * CellMeters; s.SizeRight = lenR * CellMeters;

        // One scale for both pictures, so they match.
        int step = Math.Max(1, (int)Math.Ceiling(Math.Max(lenF, Math.Max(lenU, lenR)) / (double)MaxSilhouetteCells));
        s.Side = NewSilhouette(lenF, lenU, step);
        s.Top = NewSilhouette(lenR, lenF, step);
        foreach (var sp in spans)
        {
            // Side: x = forward (to the right), y = up (top row = highest).
            Fill(s.Side, (sp.F0 - fMin) / step, (sp.F1 - fMin) / step, (uMax - sp.U1) / step, (uMax - sp.U0) / step,
                Math.Max(1, (sp.R1 - sp.R0 + 1) / step));
            // Top: x = right, y = forward (top row = front).
            Fill(s.Top, (sp.R0 - rMin) / step, (sp.R1 - rMin) / step, (fMax - sp.F1) / step, (fMax - sp.F0) / step,
                Math.Max(1, (sp.U1 - sp.U0 + 1) / step));
        }
    }

    /// <summary>The span of a block's box (inclusive cells) along one of the grid's axis directions.</summary>
    private static (int, int) Along(BoundingBoxI box, Vector3I axis)
    {
        int a = box.Min.X * axis.X + box.Min.Y * axis.Y + box.Min.Z * axis.Z;
        // The box's Max is the last cell inside it; along a negative axis the ends swap.
        int b = box.Max.X * axis.X + box.Max.Y * axis.Y + box.Max.Z * axis.Z;
        return a <= b ? (a, b) : (b, a);
    }

    private static Silhouette NewSilhouette(int w, int h, int step)
    {
        int cw = Math.Max(1, (w + step - 1) / step), ch = Math.Max(1, (h + step - 1) / step);
        return new Silhouette { Width = cw, Height = ch, Depth = new int[cw * ch], CellMeters = CellMeters * step };
    }

    private static void Fill(Silhouette sil, int x0, int x1, int y0, int y1, int depth)
    {
        x0 = Math.Clamp(x0, 0, sil.Width - 1); x1 = Math.Clamp(x1, 0, sil.Width - 1);
        y0 = Math.Clamp(y0, 0, sil.Height - 1); y1 = Math.Clamp(y1, 0, sil.Height - 1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                sil.Depth[y * sil.Width + x] += depth;
    }

    /// <summary>
    /// Check for the log: the game's own live thrust (when available) should be close to the
    /// thrust worked out from the thrusters. It can be lower when thrusters are switched off or
    /// unpowered. A clear mismatch is noted once in the log; nothing is changed.
    /// </summary>
    private static void CheckThrustDirections(ShipSnapshot s)
    {
        if (_thrustChecked || s.LiveThrust is not { } live || live.Sum() < 1)
            return;
        _thrustChecked = true;
        var mine = ShipMath.ThrustAt(s, s.HereAirDensity);
        double same = 0, swapped = 0;
        for (int i = 0; i < 6; i++)
        {
            same += Math.Abs(mine[i] - live[i]);
            swapped += Math.Abs(mine[i ^ 1] - live[i]); // Dir pairs: 0/1, 2/3, 4/5
        }
        Log.Write(same <= 0.05 * live.Sum()
            ? "Thrust check: worked-out thrust matches the game's live figures."
            : swapped < same
                ? "Thrust check: worked-out thrust looks MIRRORED compared with the game's live figures - please report this."
                : "Thrust check: some thrust is missing from the game's live figures (thrusters off or unpowered?).");
    }

    private static bool _thrustChecked;

    // ---------------------------------------------------------------------------------
    // Planets and moons, for the gravity selector
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// Lists the planets and moons your game knows about, with their surface gravity and air.
    /// Only their names and these two numbers are used - nothing is saved anywhere.
    /// </summary>
    private static void ReadWorlds(ShipSnapshot s, Session session, IReplicationMapping? mapping)
    {
        PlanetTrackerSessionComponent? tracker = null;
        try { tracker = session.TryGet<PlanetTrackerSessionComponent>(); } catch { }
        if (tracker == null)
            return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var planet in tracker.Planets)
        {
            try
            {
                var vp = planet.Component;
                var entity = vp.Entity;
                var w = new WorldOption { Name = Pretty(vp.Name), Moon = vp.Generator?.IsMoon == true };
                if (!seen.Add(w.Name))
                    continue;

                var defs = new List<Definition>();
                if (entity != null)
                {
                    try { if (mapping != null) defs.AddRange(mapping.GetServerComposite(entity.GetComposition()).Definitions); } catch { }
                    try { defs.AddRange(entity.GetComposition().Definitions); } catch { }
                }
                // Gravity: the planet's own gravity part if your PC has it, else its settings,
                // else a standard value (marked as estimated).
                try { w.Gravity = entity?.TryGet<GravityGeneratorComponent>()?.GravitationalAcceleration ?? 0; } catch { }
                if (w.Gravity < 0.01 && defs.OfType<GravityGeneratorDefinition>().FirstOrDefault() is { } gd)
                    w.Gravity = gd.MaxGravitationalAcceleration;
                if (w.Gravity < 0.01) { w.Gravity = w.Moon ? 2.45 : ShipMath.StandardGravity; w.Estimated = true; }

                // Air at the surface.
                if (defs.OfType<AtmosphereGeneratorDefinition>().FirstOrDefault() is { } ad)
                    w.AirDensity = ad.Density;
                else { w.AirDensity = w.Moon ? 0f : 1f; w.Estimated = true; } // standard guess: moons have no air

                if (!double.IsFinite(w.Gravity) || !float.IsFinite(w.AirDensity))
                    continue;
                s.Worlds.Add(w);
            }
            catch
            {
                // A planet that can't be read is just left out of the list.
            }
        }
        s.Worlds.Sort((a, b) => a.Moon != b.Moon ? a.Moon.CompareTo(b.Moon) : b.Gravity.CompareTo(a.Gravity));
    }

    /// <summary>"earth_like" becomes "Earth like".</summary>
    private static string Pretty(string? n)
    {
        if (string.IsNullOrEmpty(n)) return "Planet";
        n = n.Replace('_', ' ');
        if (n.Length > 40) n = n[..40];
        return char.ToUpperInvariant(n[0]) + n[1..];
    }

    // ---------------------------------------------------------------------------------
    // What the game says right now
    // ---------------------------------------------------------------------------------

    /// <summary>Live mass, live max thrust per direction, gravity and air where the ship is.</summary>
    private static void ReadLive(ShipSnapshot s, CubeGridComponent grid, Vector3I[] dirVectors)
    {
        var data = grid.Entity.Data;
        try
        {
            if (data.TryGet<RigidBodyMassProperties>(out var mp) && mp.Mass is > 0 and < 1e12f)
                s.LiveMassKg = mp.Mass;
        }
        catch { }
        try
        {
            if (data.TryGet<MaxThrustData>(out var mt))
            {
                // The game keeps thrust per grid axis: "Positive" pushes towards +X (right), +Y (up)
                // and +Z (back); "Negative" towards -X, -Y, -Z. Pick the right one for each direction.
                var live = new double[6];
                for (int i = 0; i < 6; i++)
                {
                    var v = dirVectors[i];
                    var side = (v.X + v.Y + v.Z) > 0 ? mt.Regular.Positive : mt.Regular.Negative;
                    live[i] = Math.Abs(v.X != 0 ? side.X : v.Y != 0 ? side.Y : side.Z);
                }
                s.LiveThrust = live;
            }
        }
        catch { }
        try
        {
            if (data.TryGet<GravityEffectData>(out var g))
                s.HereGravity = g.GravitySum.Length();
        }
        catch { }
        try
        {
            if (data.TryGet<AirData>(out var air))
                s.HereAirDensity = air.Density;
        }
        catch { }
    }
}
