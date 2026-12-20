// =====================================================================================
// Game\ShipScan.cs - looks over a ship and writes down its figures
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   Walks through every block of the ship once and fills in a ShipSnapshot (see
//   ShipModel.cs): block count, size, mass, each thruster's force, type and the direction
//   it pushes, cargo capacity, power, batteries and gyroscopes. It also reads what the
//   game itself currently says: weight with cargo, live thrust per direction, gravity and
//   air - and lists every thruster block in the game for the "extra thrusters" choice.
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
using Keen.Game2.Simulation.StreamedUI;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Multiplayer.Sessions;
using Keen.VRage.Physics.Data;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace ShipStats.Game;

/// <summary>
/// Reads a ship (and the game's planets and thruster list) into a plain ShipSnapshot. Read-only:
/// nothing here changes the game. Every game lookup is wrapped so one odd block can't break the scan.
/// </summary>
internal static class ShipScan
{
    // Block cells are a quarter of a metre (a small block); grid positions are counted in those.
    private const double CellMeters = 0.25;

    // The "First scan: ..." log line is written only for the first ship read in a game session.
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
        var used = new Dictionary<ThrusterDefinition, int>(ReferenceEqualityComparer.Instance);
        var boxes = new List<BoundingBoxI>(blocks.Count);
        double carried = 0;
        bool carriedKnown = false;
        var iceTypes = new HashSet<ItemDefinition>(ReferenceEqualityComparer.Instance); // what gas generators use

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
            // What the block is carrying right now (cargo, ice, ammo, ...), the same way the game
            // adds it to the ship's weight. Your PC may not know this on a server.
            try
            {
                if (b.Entity != null)
                {
                    carried += IDynamicMassProvider.CollectDynamicMassFor(b.Entity);
                    carriedKnown = true;
                }
            }
            catch { }

            // What the block runs on (electricity, hydrogen, ...): its power part says.
            ResourceTypeDefinition? fuel = null;
            foreach (var part in type.Parts)
                if (part is PowerableBlockDefinition pb) { try { fuel = pb.ConsumedResource?.Type; } catch { } break; }
            foreach (var part in type.Parts)
                AddPart(s, b, part, fuel, dirVectors, classes, groups, used, iceTypes);
        }
        s.Groups.AddRange(groups.Values.OrderByDescending(g => g.Force.Sum()));
        if (iceTypes.Count > 0)
            CountIce(s, blocks, iceTypes);

        MeasureSize(s, boxes, dirVectors);
        ReadMass(s, grid, carriedKnown ? carried : null);
        ReadLive(s, grid, dirVectors);
        CheckThrustDirections(s);
        ReadWorlds(s, session, mapping);
        ReadCatalog(s, classes, used);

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

        // Every part of the server's list counts (a block can have, say, two cargo holds of the
        // same kind); from your PC's list only the parts the server's list doesn't already have.
        var parts = new List<Definition>();
        var fromServer = new HashSet<Definition>(ReferenceEqualityComparer.Instance);
        bool cockpit = false;
        try
        {
            if (mapping != null)
            {
                var server = mapping.GetServerComposite(entity.GetComposition());
                foreach (var d in server.Definitions) if (d != null) { parts.Add(d); fromServer.Add(d); }
                cockpit |= server.Types.Any(t => CockpitTypes.Contains(t.Name));
            }
        }
        catch { }
        try
        {
            var local = entity.GetComposition();
            foreach (var d in local.Definitions) if (d != null && !fromServer.Contains(d)) parts.Add(d);
            cockpit |= local.Types.Any(t => CockpitTypes.Contains(t.Name));
        }
        catch { }
        var type = new BlockType(parts.ToArray(), cockpit);
        cache[comp] = type;
        return type;
    }

    /// <summary>Adds what one part of a block contributes (thrust, cargo, power, ...).</summary>
    private static void AddPart(ShipSnapshot s, CubeBlockComponent b, Definition part, ResourceTypeDefinition? fuel, Vector3I[] dirVectors,
        Dictionary<string, ThrustClassData> classes, Dictionary<string, ThrustGroup> groups, Dictionary<ThrusterDefinition, int> used,
        HashSet<ItemDefinition> iceTypes)
    {
        switch (part)
        {
            case ThrusterDefinition t:
            {
                used[t] = used.GetValueOrDefault(t) + 1;
                // Which way this thruster pushes the ship, in the grid, then in cockpit terms.
                var push = Base6Directions.GetIntVector(b.BlockOrientation.TransformDirection(t.ThrustDirection));
                int dir = Array.IndexOf(dirVectors, push);
                if (dir < 0) return;
                string cls = t.ThrustClass.ToString() ?? "";
                bool hydrogen = IsHydrogen(fuel);
                string label = Label(cls, hydrogen);
                if (!groups.TryGetValue(label, out var g))
                {
                    g = new ThrustGroup { Class = cls, Label = label, Hydrogen = hydrogen };
                    if (classes.TryGetValue(cls, out var data))
                    {
                        g.KnownClass = true;
                        g.MinAirDensity = data.MinThrustAirDensity;
                        g.MaxAirDensity = data.MaxThrustAirDensity;
                        g.WaterOnly = data.WaterOnly;
                    }
                    groups[label] = g;
                }
                g.Force[dir] += t.ThrustPower;
                g.Count[dir]++;
                if (hydrogen) s.UsesHydrogen = true;
                if (t.ResourcesRequiredToThrust is { } need)
                {
                    g.Use[dir] += (double)need;
                    if (!hydrogen && IsElectric(fuel)) s.ThrusterPowerKw += (double)need;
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
                        // The game counts stored energy in kilowatt-seconds; 3600 of them make a kWh.
                        s.BatteryCapacityKwh += (double)bat.MaxCapacity / 3600.0;
                        s.BatteryOutputKw += (double)bat.MaxDischargeRate;
                        s.Batteries++;
                    }
                    else if (IsHydrogen(bat.ResourceType))
                    {
                        s.HydrogenCapacityL += (double)bat.MaxCapacity;
                        s.HydrogenTanks++;
                        s.UsesHydrogen = true;
                    }
                    break;
                case SolarGeneratorDefinition solar when IsElectric(solar.ResourceType):
                    s.PowerGenerationKw += (float)solar.MaxOutput; s.Generators++;
                    break;
                case WindTurbineDefinition wind when IsElectric(wind.ResourceType):
                    s.PowerGenerationKw += (float)wind.MaxOutput; s.Generators++;
                    break;
                case ItemToResourceConverterDefinition gen:
                {
                    // The game reads these blocks one of two ways: with a list of products, each made at
                    // "items per second x conversion rate"; or with one product made at "max production".
                    double electricKw = 0, h2Lps = 0, h2PerItem = 0;
                    if (!gen.ResourcesProduced.IsDefaultOrEmpty)
                    {
                        foreach (var r in gen.ResourcesProduced)
                        {
                            double rate = (double)gen.MaxItemsPerSecondConsumed * (double)r.ConversionRate;
                            if (IsElectric(r.Resource)) electricKw += rate;
                            if (IsHydrogen(r.Resource)) { h2Lps += rate; h2PerItem = Math.Max(h2PerItem, (double)r.ConversionRate); }
                        }
                    }
                    else if (gen.ResourceProduced is { } single)
                    {
                        if (IsElectric(single)) electricKw = (double)gen.MaxResourceProduction;
                        if (IsHydrogen(single)) { h2Lps = (double)gen.MaxResourceProduction; h2PerItem = (double)gen.ResourcesPerItem; }
                    }
                    if (electricKw > 0) { s.PowerGenerationKw += electricKw; s.Generators++; }
                    if (h2Lps > 0)
                    {
                        // An O2/H2 generator: ice in, hydrogen (and oxygen) out.
                        s.GasGenerators++;
                        s.IceToHydrogenL = Math.Max(s.IceToHydrogenL, h2PerItem);
                        s.GasGeneratorMaxLps += h2Lps;
                        if (gen.ItemConsumed != null) iceTypes.Add(gen.ItemConsumed);
                    }
                    break;
                }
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

    // The game's electricity and hydrogen, as its own HUD knows them (read once).
    private static ResourceTypeDefinition? _energy, _hydrogen;
    private static bool _resourcesRead;

    /// <summary>Looks up the game's own "electricity" and "hydrogen" resource types once.</summary>
    private static void ReadResourceTypes()
    {
        if (_resourcesRead) return;
        _resourcesRead = true;
        try
        {
            var hud = Singleton<DefinitionManager>.Instance.GetConfiguration<GridHUDStatusConfiguration>();
            _energy = hud.EnergyResourceType;
            _hydrogen = hud.HydrogenResourceType;
        }
        catch (Exception ex)
        {
            Log.Write($"Resource types not readable ({ex.Message}) - telling electricity and hydrogen apart by name.");
        }
    }

    /// <summary>Is this resource electricity (as opposed to hydrogen, oxygen, ...)?</summary>
    private static bool IsElectric(ResourceTypeDefinition? t)
    {
        if (t == null) return false;
        ReadResourceTypes();
        if (_energy != null) return ReferenceEquals(t, _energy);
        string name = (t.DebugName ?? "").ToLowerInvariant();
        return name.Contains("electric") || name.Contains("power") || name.Contains("energy");
    }

    /// <summary>Is this resource hydrogen?</summary>
    private static bool IsHydrogen(ResourceTypeDefinition? t)
    {
        if (t == null) return false;
        ReadResourceTypes();
        if (_hydrogen != null) return ReferenceEquals(t, _hydrogen);
        return (t.DebugName ?? "").Contains("hydrogen", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A friendly name for a kind of thruster.</summary>
    private static string Label(string cls, bool hydrogen)
    {
        if (hydrogen) return "Hydrogen";
        string c = cls.ToLowerInvariant();
        if (c.Contains("ion")) return "Ion";
        if (c.Contains("atmo")) return "Atmospheric";
        if (c.Contains("hydro")) return "Hydrogen";
        if (c.Contains("water")) return "Underwater";
        return cls.Length == 0 ? "Thruster" : cls;
    }

    /// <summary>
    /// How much ice the ship carries, for its O2/H2 generators. Only possible when your PC has
    /// the inventories' contents (e.g. single player); otherwise left unknown.
    /// </summary>
    private static void CountIce(ShipSnapshot s, List<CubeBlockComponent> blocks, HashSet<ItemDefinition> iceTypes)
    {
        double ice = 0;
        bool any = false;
        foreach (var b in blocks)
        {
            try
            {
                if (b.Entity == null) continue;
                foreach (var inv in b.Entity.All<InventoryComponent>())
                {
                    any = true;
                    foreach (var item in iceTypes)
                        ice += (double)inv.CountItem(item);
                }
            }
            catch
            {
                // An inventory that can't be read just isn't counted.
            }
        }
        if (any && double.IsFinite(ice))
            s.IceOnBoard = ice;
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

    /// <summary>The game's link to the server's view of blocks (null if there isn't one).</summary>
    private static IReplicationMapping? TryReplicationMapping(Session session)
    {
        try { return session.Get<IReplicationMapping>(); }
        catch { return null; }
    }

    // ---------------------------------------------------------------------------------
    // Size
    // ---------------------------------------------------------------------------------

    /// <summary>The ship's length, width and height, measured along the cockpit's directions.</summary>
    private static void MeasureSize(ShipSnapshot s, List<BoundingBoxI> boxes, Vector3I[] dirVectors)
    {
        if (boxes.Count == 0)
            return;
        Vector3I f = dirVectors[(int)Dir.Forward], u = dirVectors[(int)Dir.Up], r = dirVectors[(int)Dir.Right];
        int fMin = int.MaxValue, fMax = int.MinValue, uMin = int.MaxValue, uMax = int.MinValue, rMin = int.MaxValue, rMax = int.MinValue;
        foreach (var box in boxes)
        {
            var (f0, f1) = Along(box, f);
            var (u0, u1) = Along(box, u);
            var (r0, r1) = Along(box, r);
            fMin = Math.Min(fMin, f0); fMax = Math.Max(fMax, f1);
            uMin = Math.Min(uMin, u0); uMax = Math.Max(uMax, u1);
            rMin = Math.Min(rMin, r0); rMax = Math.Max(rMax, r1);
        }
        s.SizeForward = (fMax - fMin + 1) * CellMeters;
        s.SizeUp = (uMax - uMin + 1) * CellMeters;
        s.SizeRight = (rMax - rMin + 1) * CellMeters;
    }

    /// <summary>The span of a block's box (inclusive cells) along one of the grid's axis directions.</summary>
    private static (int, int) Along(BoundingBoxI box, Vector3I axis)
    {
        int a = box.Min.X * axis.X + box.Min.Y * axis.Y + box.Min.Z * axis.Z;
        // The box's Max is the last cell inside it; along a negative axis the ends swap.
        int b = box.Max.X * axis.X + box.Max.Y * axis.Y + box.Max.Z * axis.Z;
        return a <= b ? (a, b) : (b, a);
    }

    // ---------------------------------------------------------------------------------
    // Weight right now
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// The ship's weight right now, worked out the way the game's HUD does it: every block's own
    /// weight plus whatever it is carrying. When the game's own total is on your PC (single
    /// player) that is used; otherwise it's added up here. The tab then also asks the game for
    /// the exact HUD figure (see TerminalTab.cs), which replaces this one when it arrives.
    /// (The physics engine keeps a different, rougher mass, so that one isn't used.)
    /// </summary>
    private static void ReadMass(ShipSnapshot s, CubeGridComponent grid, double? carried)
    {
        try
        {
            if (grid.Entity.TryGet<GridMassComputerComponent>() is { } computer && computer.ComputedMass is > 0 and < 1e12f)
            {
                s.LiveMassKg = computer.ComputedMass;
                s.LiveMassFromGame = true;
                return;
            }
        }
        catch { }
        if (carried is { } c && double.IsFinite(c) && c >= 0)
            s.LiveMassKg = s.DryMassKg + c;
    }

    // ---------------------------------------------------------------------------------
    // Every thruster block in the game, for the "extra thrusters needed" choice
    // ---------------------------------------------------------------------------------

    /// <summary>One entry of the game's thruster list, and the thruster parts that make it up.</summary>
    private sealed record CatalogEntry(ThrusterOption Option, HashSet<ThrusterDefinition> Parts);

    // The game's thruster list never changes while it runs, so it's read once and kept.
    private static List<CatalogEntry>? _catalog;

    /// <summary>
    /// Lists every block in the game that has a thruster part, with its force and own weight,
    /// and how many of each this ship has. The list comes from the game's block definitions
    /// (the same on every PC, not from the world) and is read only the first time.
    /// </summary>
    private static void ReadCatalog(ShipSnapshot s, Dictionary<string, ThrustClassData> classes, Dictionary<ThrusterDefinition, int> used)
    {
        _catalog ??= BuildCatalog(classes);
        foreach (var entry in _catalog)
        {
            // A copy per scan, so this ship's counts never leak into another ship's tab.
            var o = entry.Option;
            s.Catalog.Add(new ThrusterOption
            {
                Name = o.Name, Label = o.Label, Force = o.Force, BlockMassKg = o.BlockMassKg,
                MinAirDensity = o.MinAirDensity, MaxAirDensity = o.MaxAirDensity, WaterOnly = o.WaterOnly, KnownClass = o.KnownClass,
                OnShip = entry.Parts.Sum(used.GetValueOrDefault),
            });
        }
    }

    /// <summary>Walks the game's block definitions once and builds the thruster list (one entry per distinct thruster block).</summary>
    private static List<CatalogEntry> BuildCatalog(Dictionary<string, ThrustClassData> classes)
    {
        // Blocks with the same name, thrust and weight are one entry (the game can list a block
        // more than once); blocks that only share a name are kept apart.
        var entries = new Dictionary<(string, double, double), CatalogEntry>();
        try
        {
            foreach (var composite in Singleton<DefinitionManager>.Instance.GetDefinitionsOfTypeAndDescendants<EntityCompositeDefinition>())
            {
                try
                {
                    ThrusterDefinition? thruster = null;
                    CubeBlockDefinition? block = null;
                    ResourceTypeDefinition? fuel = null;
                    foreach (var d in composite.Definitions)
                    {
                        if (d is ThrusterDefinition t) thruster ??= t;
                        else if (d is CubeBlockDefinition b) block ??= b;
                        if (d is PowerableBlockDefinition pb) { try { fuel ??= pb.ConsumedResource?.Type; } catch { } }
                    }
                    if (thruster == null || block == null || thruster.ThrustPower <= 0)
                        continue;

                    string cls = thruster.ThrustClass.ToString() ?? "";
                    string label = Label(cls, IsHydrogen(fuel));
                    var key = (ThrusterName(block, label), (double)thruster.ThrustPower, (double)block.Mass);
                    if (!entries.TryGetValue(key, out var entry))
                    {
                        var opt = new ThrusterOption { Name = key.Item1, Label = label, Force = thruster.ThrustPower, BlockMassKg = block.Mass };
                        if (classes.TryGetValue(cls, out var data))
                        {
                            opt.KnownClass = true;
                            opt.MinAirDensity = data.MinThrustAirDensity;
                            opt.MaxAirDensity = data.MaxThrustAirDensity;
                            opt.WaterOnly = data.WaterOnly;
                        }
                        entry = new CatalogEntry(opt, new HashSet<ThrusterDefinition>(ReferenceEqualityComparer.Instance));
                        entries[key] = entry;
                    }
                    entry.Parts.Add(thruster);
                }
                catch
                {
                    // A block that can't be read is left out of the list.
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Thruster list not readable ({ex.Message}) - the extra-thrusters columns are hidden.");
        }

        var list = entries.Values.Where(e => !e.Option.WaterOnly)
            .OrderBy(e => e.Option.Label).ThenBy(e => e.Option.Force).ThenBy(e => e.Option.Name).ToList();
        // Names must be unique for the drop-down list: number any that repeat ("... (2)").
        foreach (var same in list.GroupBy(e => e.Option.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            int n = 1;
            foreach (var e in same.Skip(1))
                e.Option.Name = $"{e.Option.Name} ({++n})";
        }
        Log.Write($"Thruster list read: {list.Count} thruster block(s).");
        return list;
    }

    /// <summary>
    /// A thruster's short name: its kind and its size, the way the game sizes blocks -
    /// "Atmospheric 2.5m", "Ion 1m", "Flat atmospheric 1m".
    /// </summary>
    private static string ThrusterName(CubeBlockDefinition block, string label)
    {
        double size = 0;
        try { size = block.DisplaySize; } catch { }
        string kind = (block.DebugName ?? "").Contains("Flat", StringComparison.OrdinalIgnoreCase) ? $"Flat {label.ToLowerInvariant()}" : label;
        return size > 0 ? $"{kind} {size:0.##}m" : kind;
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

    // The thrust comparison is logged once per game session.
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

    /// <summary>Live max thrust per direction, gravity and air where the ship is.</summary>
    private static void ReadLive(ShipSnapshot s, CubeGridComponent grid, Vector3I[] dirVectors)
    {
        var data = grid.Entity.Data;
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
