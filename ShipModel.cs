// =====================================================================================
// ShipModel.cs - the ship's figures, and the maths behind the Stats tab
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   When you open the Stats tab, the plugin looks over the ship once (see Game\ShipScan.cs)
//   and writes down plain facts in a "snapshot": how many blocks, how heavy, where each
//   thruster pushes and how hard, how much cargo it can carry, and so on.
//
//   This file holds that snapshot, and the simple maths that turns it into the numbers
//   on screen:
//     - THRUST in each direction, for any gravity and air you choose. Different thruster
//       types work best in different air: atmospheric thrusters need air, ion thrusters
//       are weak in it, hydrogen works anywhere. The game gives each type a range of air
//       density in which it goes from no thrust to full thrust; the same rule is used here.
//     - LIFT: the heaviest total ship that a direction's thrust can hold up against gravity
//       (thrust divided by gravity).
//     - SPARE LIFT: lift minus the ship's mass - how much more the ship could carry.
//     - EXTRA THRUSTERS: how many more thrusters of a chosen type a direction would need to
//       hold the ship up. Each new thruster's own weight is counted too.
//
//   Nothing here talks to the game; it is plain arithmetic on plain numbers.
//
// DIRECTIONS
//   Always relative to the ship's main cockpit, as the pilot sees them. "Up thrust" is
//   the force that pushes the ship UP (it comes from thrusters on the underside).
// =====================================================================================
namespace ShipStats;

/// <summary>The six directions, relative to the main cockpit.</summary>
internal enum Dir { Forward, Backward, Up, Down, Left, Right }

/// <summary>All thrusters of one type (e.g. "Atmospheric"), added up per direction.</summary>
internal sealed class ThrustGroup
{
    public string Class = "";            // the game's thruster class name
    public string Label = "";            // what's shown: "Ion", "Atmospheric", "Hydrogen", ...
    public float MinAirDensity;          // air density with NO thrust   (from the game's settings)
    public float MaxAirDensity;          // air density with FULL thrust (from the game's settings)
    public bool WaterOnly;               // only works under water
    public bool KnownClass;              // false = the game's settings for this type weren't found
    public readonly double[] Force = new double[6]; // newtons, per Dir
    public readonly int[] Count = new int[6];       // number of thrusters, per Dir
    public bool Hydrogen;                // burns hydrogen (otherwise electricity, if anything)
    public readonly double[] Use = new double[6];   // fuel or power used at full thrust, per Dir (L/s or kW)
}

/// <summary>What the game's own ship status (the cockpit HUD's figures) says right now.</summary>
internal sealed record GameStatus(double MassKg, double EnergyKws, double EnergyMaxKws, double EnergyUseKw,
    double HydrogenL, double HydrogenMaxL);

/// <summary>One thruster block the game offers, for the "extra thrusters needed" choice.</summary>
internal sealed class ThrusterOption
{
    public string Name = "";             // the block's in-game name
    public string Label = "";            // its type: "Ion", "Atmospheric", "Hydrogen", ...
    public double Force;                 // newtons at full strength
    public double BlockMassKg;           // the block's own weight
    public float MinAirDensity, MaxAirDensity;
    public bool WaterOnly, KnownClass;
    public int OnShip;                   // how many of these the ship already has
}

/// <summary>A world (planet or moon) the player can pick in the gravity selector.</summary>
internal sealed class WorldOption
{
    public string Name = "";
    public bool Moon;
    public double Gravity;               // m/s² at the surface
    public float AirDensity;             // at the surface; 0 = no air
    public bool Estimated;               // true = standard values, the world's own weren't readable
}

/// <summary>Everything the Stats tab shows, captured at one moment.</summary>
internal sealed class ShipSnapshot
{
    public int Blocks;
    public bool HasCockpit;              // false = directions are the grid's own axes
    public double SizeForward, SizeUp, SizeRight;   // metres
    public double DryMassKg;             // all blocks, empty
    public double? LiveMassKg;           // the ship's weight right now, with what it carries, if known
    public bool LiveMassFromGame;        // true = the game's own figure (as on the HUD); false = added up here
    public double CargoCapacityKg;       // most cargo the ship's containers can hold
    public readonly List<ThrustGroup> Groups = new();
    public double[]? LiveThrust;         // the game's own current max thrust per Dir (here, now), if known
    public double HereGravity;           // m/s² where the ship is now
    public float HereAirDensity;         // where the ship is now
    public double PowerGenerationKw, BatteryCapacityKwh, BatteryOutputKw, PowerUseKw, ThrusterPowerKw;
    public bool UsesHydrogen;
    public double HydrogenCapacityL;     // all hydrogen tanks together, from their settings
    public int HydrogenTanks, GasGenerators;   // gas generators turn ice into hydrogen and oxygen
    public double IceToHydrogenL;        // hydrogen a generator makes from one unit of ice (the best one)
    public double GasGeneratorMaxLps;    // hydrogen all generators together can make per second
    public double? IceOnBoard;           // ice in the ship's inventories, if your PC knows it
    public GameStatus? Status;           // the HUD's figures, once the game has sent them
    public double GyroTorque;            // N·m
    public int Cockpits, Gyros, Batteries, Generators, CargoBlocks, Weapons;
    public readonly List<WorldOption> Worlds = new();
    public readonly List<ThrusterOption> Catalog = new();   // every thruster block in the game
}

/// <summary>The arithmetic behind the numbers on screen.</summary>
internal static class ShipMath
{
    public const double StandardGravity = 9.81; // 1 g in m/s²

    public static readonly Dir[] AllDirs = { Dir.Forward, Dir.Backward, Dir.Up, Dir.Down, Dir.Left, Dir.Right };

    public static string Name(Dir d) => d switch
    {
        Dir.Forward => "Forward", Dir.Backward => "Backward", Dir.Up => "Up",
        Dir.Down => "Down", Dir.Left => "Left", _ => "Right",
    };

    /// <summary>
    /// How much of its full thrust a thruster type gives at this air density (0 to 1).
    /// The same rule as the game's own GridMovementCollectorComponent.GetThrustEfficiency
    /// (on the surface, not under water).
    /// </summary>
    public static double Efficiency(ThrustGroup g, float air) =>
        Efficiency(g.KnownClass, g.WaterOnly, g.MinAirDensity, g.MaxAirDensity, air);

    public static double Efficiency(ThrusterOption t, float air) =>
        Efficiency(t.KnownClass, t.WaterOnly, t.MinAirDensity, t.MaxAirDensity, air);

    private static double Efficiency(bool known, bool waterOnly, float min, float max, float air)
    {
        if (!known) return 1.0;
        if (waterOnly) return 0.0;
        if (max >= min)
            return max - min < 1e-6f ? (air >= max ? 1.0 : 0.0) : Math.Clamp((air - min) / (max - min), 0f, 1f);
        // "Max" below "min" means the type is strongest in thin air (e.g. ion).
        return 1.0 - Math.Clamp((air - max) / (min - max), 0f, 1f);
    }

    /// <summary>Total thrust per direction (newtons) at this air density, worked out from the thrusters.</summary>
    public static double[] ThrustAt(ShipSnapshot s, float air)
    {
        var t = new double[6];
        foreach (var g in s.Groups)
        {
            double e = Efficiency(g, air);
            for (int i = 0; i < 6; i++) t[i] += g.Force[i] * e;
        }
        return t;
    }

    /// <summary>The heaviest total ship (kg) a thrust can hold up at this gravity; infinite in zero g.</summary>
    public static double LiftKg(double thrustN, double gravity) =>
        gravity < 0.01 ? double.PositiveInfinity : thrustN / gravity;

    /// <summary>What ExtraThrusters returns when no number of that thruster would do it.</summary>
    public const int Impossible = -1;

    /// <summary>
    /// How many more thrusters of type <paramref name="t"/> a direction needs so that its thrust
    /// can hold a ship of <paramref name="massKg"/> against <paramref name="gravity"/>. 0 = none
    /// needed. Each added thruster also adds its own weight. Returns Impossible if that type
    /// can't even hold itself up here (e.g. atmospheric thrusters where there's no air).
    /// </summary>
    public static int ExtraThrusters(double thrustN, double massKg, double gravity, ThrusterOption t, float air)
    {
        if (gravity < 0.01) return 0;
        double missing = massKg * gravity - thrustN;
        if (missing <= 0) return 0;
        double each = t.Force * Efficiency(t, air) - t.BlockMassKg * gravity;
        if (each <= 0) return Impossible;
        double n = Math.Ceiling(missing / each - 1e-9);
        return n > 99999 ? Impossible : (int)n;
    }

    /// <summary>Acceleration (m/s²) this thrust gives the ship, ignoring gravity.</summary>
    public static double Acceleration(double thrustN, double massKg) => massKg > 0 ? thrustN / massKg : 0;

    // ---- Formatting, so every number on screen reads the same way --------------------

    public static string Force(double n) =>
        n >= 1e6 ? $"{n / 1e6:0.##} MN" : n >= 1e3 ? $"{n / 1e3:0.#} kN" : $"{n:0} N";

    public static string Mass(double kg) =>
        double.IsInfinity(kg) ? "∞" : kg >= 1e6 ? $"{kg / 1e6:0.##} kt" : kg >= 1e3 ? $"{kg / 1e3:0.#} t" : $"{kg:0} kg";

    public static string Accel(double a) => $"{a:0.0} m/s²";

    public static string Gees(double g) => $"{g / StandardGravity:0.##} g";

    public static string Power(double kw) => kw >= 1000 ? $"{kw / 1000:0.##} MW" : $"{kw:0.#} kW";

    public static string Energy(double kwh) => kwh >= 1000 ? $"{kwh / 1000:0.##} MWh" : $"{kwh:0.#} kWh";

    public static string Meters(double m) => m >= 1000 ? $"{m / 1000:0.##} km" : $"{m:0.#} m";

    public static string Litres(double l) => l >= 1e6 ? $"{l / 1e6:0.##} ML" : l >= 1e4 ? $"{l / 1e3:0.#} kL" : $"{l:0} L";

    /// <summary>A time span in plain words: "45 s", "12 min", "3 h 20 min", "more than 99 h".</summary>
    public static string Duration(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) return "-";
        if (double.IsInfinity(seconds) || seconds > 99 * 3600) return "more than 99 h";
        if (seconds < 90) return $"{seconds:0} s";
        if (seconds < 3600) return $"{seconds / 60:0} min";
        int h = (int)(seconds / 3600);
        int m = (int)((seconds - h * 3600) / 60);
        return m == 0 ? $"{h} h" : $"{h} h {m} min";
    }

    /// <summary>Total fuel or power the thrusters of one kind use at full thrust (L/s or kW).</summary>
    public static double FullUse(ShipSnapshot s, bool hydrogen) =>
        s.Groups.Where(g => g.Hydrogen == hydrogen).Sum(g => g.Use.Sum());

    /// <summary>
    /// Hydrogen (L/s) used to hover: the upward thrusters at just enough throttle to hold the
    /// ship against gravity. Thrusters of every kind facing down share the work evenly.
    /// </summary>
    public static double HoverHydrogen(ShipSnapshot s, double massKg, double gravity, float air)
    {
        if (gravity < 0.01) return 0;
        int up = (int)Dir.Up;
        double thrust = ThrustAt(s, air)[up];
        if (thrust <= 0) return 0;
        double throttle = Math.Min(1, massKg * gravity / thrust);
        return throttle * s.Groups.Where(g => g.Hydrogen).Sum(g => g.Use[up] * (Efficiency(g, air) > 0 ? 1 : 0));
    }
}
