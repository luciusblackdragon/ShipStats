// =====================================================================================
// StatsView.cs - what you see in the Stats tab
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   Draws the Stats tab from a ShipSnapshot (ShipModel.cs):
//
//     - a row of WORLD choices: "Here" (where the ship is now) and each planet and moon in
//       your world, with its gravity and air.
//     - a row of LOAD choices: empty, as it is now (the same weight the HUD shows), or with
//       every container full.
//     - a LIFT gauge: how heavy the ship is against the most its upward thrust can hold, and
//       how much cargo it could lift there.
//     - a table per direction: thrust, acceleration, the most weight it can hold up, and how
//       many EXTRA THRUSTERS of a chosen type it would need to hold the ship up - empty, as
//       it is now and fully loaded. The thruster type is picked from a drop-down list of
//       every thruster block in the game.
//     - thruster types (how well each works in the chosen world's air).
//     - FUEL AND POWER: hydrogen and battery levels, how fast they're used (now, hovering and
//       with everything on) and how long they'd last. Ice counts when there's a generator.
//     - the ship's other systems.
//
//   Clicking a choice just redraws the tab from the same snapshot; nothing in the game is
//   changed. "Refresh" reads the ship again (e.g. after you've built more thrusters).
// =====================================================================================
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ShipStats;

/// <summary>
/// The Stats tab's screen. It draws from a ShipSnapshot and keeps the player's choices (world, load,
/// thruster type). Runs only on the screen thread; it never touches the game's data directly.
/// </summary>
internal sealed class StatsView : UserControl
{
    /// <summary>Set by the tab: read the ship again.</summary>
    public Action? RefreshRequested;

    // ---- Colours (made per view, never shared, as the interface library expects) -------
    private readonly IBrush _text = Brush(0xFF, 0xE6, 0xEC, 0xF0);
    private readonly IBrush _muted = Brush(0xB0, 0xC8, 0xD2, 0xDC);
    private readonly IBrush _accent = Brush(0xFF, 0x4F, 0xC3, 0xF7);
    private readonly IBrush _good = Brush(0xFF, 0x6C, 0xD8, 0x6C);
    private readonly IBrush _bad = Brush(0xFF, 0xF0, 0x5A, 0x4A);
    private readonly IBrush _warn = Brush(0xFF, 0xF2, 0xB8, 0x3A);
    private readonly IBrush _tile = Brush(0x55, 0x10, 0x16, 0x1C);
    private readonly IBrush _tileHover = Brush(0x88, 0x2A, 0x36, 0x42);
    private readonly IBrush _tileOn = Brush(0xCC, 0x1E, 0x5A, 0x7A);
    private readonly IBrush _track = Brush(0x40, 0xC8, 0xD2, 0xDC);
    private readonly IBrush _rowShade = Brush(0x22, 0xC8, 0xD2, 0xDC);

    private static IBrush Brush(byte a, byte r, byte g, byte b) => new SolidColorBrush(Color.FromArgb(a, r, g, b));

    // ---- What's chosen --------------------------------------------------------------
    private enum Load { Empty, Now, Full }
    private sealed record WorldChoice(string Label, double Gravity, float Air, bool Live, bool Estimated);

    private ShipSnapshot? _snap;
    private List<WorldChoice> _worlds = new();
    private int _world;                  // index into _worlds (0 = Here)
    private Load _load = Load.Now;
    private string? _thrusterName;       // the thruster type picked for "extra thrusters"
    private ComboBox? _combo;            // the thruster drop-down list, while it's on screen
    private readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
    };

    public StatsView()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    /// <summary>Shows a single line of text instead of the stats (e.g. while reading).</summary>
    public void ShowMessage(string message)
    {
        if (_snap != null && message.StartsWith("Reading", StringComparison.Ordinal))
            return; // keep showing the old figures while refreshing; they'll be replaced shortly
        _snap = null; // a problem message replaces the figures
        Content = new TextBlock
        {
            Text = message, Foreground = _muted, FontSize = 16, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24),
        };
    }

    /// <summary>Shows a freshly read ship.</summary>
    public void Show(ShipSnapshot snap)
    {
        string? previous = _worlds.Count > _world ? _worlds[_world].Label : null;
        _snap = snap;
        _worlds = new List<WorldChoice>
        {
            new($"Here · {ShipMath.Gees(snap.HereGravity)}", snap.HereGravity, snap.HereAirDensity, true, false),
        };
        foreach (var w in snap.Worlds)
            _worlds.Add(new WorldChoice($"{w.Name} · {(w.Estimated ? "≈" : "")}{ShipMath.Gees(w.Gravity)}", w.Gravity, w.AirDensity, false, w.Estimated));
        // Keep the same choice across a refresh where possible.
        int keep = previous == null ? -1 : _worlds.FindIndex(o => o.Label == previous);
        _world = keep >= 0 ? keep : 0;
        Rebuild();
    }

    /// <summary>The game's own ship status (the HUD's figures) has arrived for this snapshot.</summary>
    public void SetGameStatus(ShipSnapshot snap, GameStatus status)
    {
        snap.Status = status;
        if (status.MassKg > 0 && double.IsFinite(status.MassKg))
        {
            snap.LiveMassKg = status.MassKg;
            snap.LiveMassFromGame = true;
        }
        if (!ReferenceEquals(snap, _snap))
            return;
        // Don't pull the thruster list away while it's open; its next choice redraws anyway.
        if (_combo is { IsDropDownOpen: true })
            return;
        Rebuild();
    }

    // =================================================================================
    // Building the tab
    // =================================================================================

    /// <summary>Redraws the whole tab from the snapshot and the current choices (cheap: a few dozen small controls).</summary>
    private void Rebuild()
    {
        var s = _snap;
        if (s == null) return;
        var world = _worlds[Math.Clamp(_world, 0, _worlds.Count - 1)];
        float air = world.Air;
        double gravity = world.Gravity;
        // "Here" uses the game's own live thrust figures when it has them - the most exact.
        double[] thrust = world.Live && s.LiveThrust != null ? s.LiveThrust : ShipMath.ThrustAt(s, air);
        double mass = MassFor(s, _load);
        double upLift = ShipMath.LiftKg(thrust[(int)Dir.Up], gravity);

        var root = new StackPanel { Spacing = 10, Margin = new Thickness(18, 12, 18, 18) };
        root.Children.Add(Header(s));
        root.Children.Add(ChoiceRow("WORLD", _worlds.Select(o => o.Label).ToList(), _world, i => { _world = i; Rebuild(); }));
        var loads = new List<string>
        {
            $"Empty · {ShipMath.Mass(s.DryMassKg)}",
            s.LiveMassKg is { } live ? $"As now · {(s.LiveMassFromGame ? "" : "≈")}{ShipMath.Mass(live)}" : "As now · unknown",
            $"Full cargo · {ShipMath.Mass(s.DryMassKg + s.CargoCapacityKg)}",
        };
        root.Children.Add(ChoiceRow("LOAD", loads, (int)_load, i => { _load = (Load)i; Rebuild(); }));
        root.Children.Add(Line($"Air {AirText(air)}" + (gravity < 0.01 ? " · no gravity" : $" · gravity {ShipMath.Gees(gravity)} ({gravity:0.##} m/s²)"), _muted, 12));

        root.Children.Add(LiftGauge(s, mass, gravity, upLift));
        root.Children.Add(DirectionTable(s, thrust, mass, gravity, air));
        root.Children.Add(ThrusterTypes(s, air, world.Live && s.LiveThrust != null));
        root.Children.Add(FuelAndPower(s, mass, gravity, air));
        root.Children.Add(Systems(s));
        root.Children.Add(Notes(s, world));

        _scroll.Content = root;   // the same scroll box, so the tab keeps its place when redrawn
        if (!ReferenceEquals(Content, _scroll))
            Content = _scroll;
    }

    /// <summary>The ship's weight for the chosen load: empty, as it is now, or with every hold full.</summary>
    private static double MassFor(ShipSnapshot s, Load load) => load switch
    {
        Load.Empty => s.DryMassKg,
        Load.Full => s.DryMassKg + s.CargoCapacityKg,
        _ => s.LiveMassKg ?? s.DryMassKg,
    };

    /// <summary>Air density in words (none / thin / medium / full) with the number.</summary>
    private static string AirText(float air) =>
        air <= 0.001f ? "none" : air < 0.3f ? $"thin ({air:0.##})" : air < 0.8f ? $"medium ({air:0.##})" : $"full ({air:0.##})";

    private Control Header(ShipSnapshot s)
    {
        var row = new DockPanel { LastChildFill = true };
        var refresh = Tile("Refresh", false, () => RefreshRequested?.Invoke());
        DockPanel.SetDock(refresh, Dock.Right);
        row.Children.Add(refresh);
        var title = new StackPanel { Orientation = Orientation.Vertical };
        title.Children.Add(new TextBlock { Text = "SHIP STATS", Foreground = _accent, FontSize = 20, FontWeight = FontWeight.Bold });
        title.Children.Add(new TextBlock
        {
            Foreground = _muted, FontSize = 13,
            Text = $"{s.Blocks} blocks  ·  {ShipMath.Meters(s.SizeForward)} long × {ShipMath.Meters(s.SizeRight)} wide × {ShipMath.Meters(s.SizeUp)} tall",
        });
        row.Children.Add(title);
        return row;
    }

    /// <summary>A labelled row of clickable choices; the chosen one is highlighted.</summary>
    private Control ChoiceRow(string label, List<string> items, int chosen, Action<int> pick)
    {
        var row = new DockPanel { LastChildFill = true };
        var caption = new TextBlock { Text = label, Foreground = _muted, FontSize = 12, Width = 70, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(caption, Dock.Left);
        row.Children.Add(caption);
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < items.Count; i++)
        {
            int n = i;
            wrap.Children.Add(Tile(items[i], i == chosen, () => pick(n)));
        }
        row.Children.Add(wrap);
        return row;
    }

    /// <summary>A small clickable box with text.</summary>
    private Border Tile(string text, bool on, Action click)
    {
        var b = new Border
        {
            Background = on ? _tileOn : _tile, CornerRadius = new CornerRadius(3),
            Padding = new Thickness(10, 5), Margin = new Thickness(0, 0, 6, 6), Cursor = new Cursor(StandardCursorType.Hand),
            Child = new TextBlock { Text = text, Foreground = on ? _text : _muted, FontSize = 13 },
        };
        b.PointerEntered += (_, _) => { if (!on) b.Background = _tileHover; };
        b.PointerExited += (_, _) => { if (!on) b.Background = _tile; };
        b.PointerPressed += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    // ---------------------------------------------------------------------------------
    // The lift gauge
    // ---------------------------------------------------------------------------------

    private Control LiftGauge(ShipSnapshot s, double mass, double gravity, double upLift)
    {
        var box = Section("LIFT");
        if (gravity < 0.01)
        {
            box.Children.Add(Line("No gravity: any load can be held. See acceleration in the table below.", _muted));
            return box;
        }
        bool ok = upLift >= mass;
        double full = s.DryMassKg + s.CargoCapacityKg;
        double scale = Math.Max(Math.Max(upLift, full), mass) * 1.08;

        // Two bars on top of each other: the track shows what the upward thrust can hold,
        // the coloured bar shows how heavy the ship is.
        var bars = new Grid { Height = 22 };
        bars.Children.Add(Bar(upLift / scale, _track, 22));
        bars.Children.Add(Bar(mass / scale, ok ? _good : _bad, 12));
        box.Children.Add(bars);

        string verdict = ok
            ? $"Can hold itself up · {ShipMath.Mass(upLift - mass)} spare ({(upLift / mass - 1) * 100:0}% margin)"
            : $"Too heavy to hold itself up by {ShipMath.Mass(mass - upLift)}";
        box.Children.Add(Line(verdict, ok ? _good : _bad, 14));

        // How much cargo the empty ship could lift off here, against what its containers hold.
        double cargoLift = upLift - s.DryMassKg;
        string cargo = cargoLift <= 0
            ? "Can't lift off empty here."
            : s.CargoCapacityKg <= 0
                ? $"Could lift {ShipMath.Mass(cargoLift)} of cargo (no cargo containers)."
                : cargoLift >= s.CargoCapacityKg
                    ? $"Can lift off with every container full ({ShipMath.Mass(s.CargoCapacityKg)}), with {ShipMath.Mass(cargoLift - s.CargoCapacityKg)} to spare."
                    : $"Can lift off with up to {ShipMath.Mass(cargoLift)} of cargo - {cargoLift / s.CargoCapacityKg * 100:0}% of the {ShipMath.Mass(s.CargoCapacityKg)} the containers hold.";
        box.Children.Add(Line(cargo, _text, 13));
        box.Children.Add(Line($"Ship {ShipMath.Mass(mass)}   ·   upward thrust holds up to {ShipMath.Mass(upLift)} at {ShipMath.Gees(gravity)}", _muted, 12));
        return box;
    }

    /// <summary>A bar filling <paramref name="fraction"/> of the width.</summary>
    private static Grid Bar(double fraction, IBrush brush, double height)
    {
        fraction = double.IsFinite(fraction) ? Math.Clamp(fraction, 0, 1) : 0;
        var g = new Grid { Height = height, VerticalAlignment = VerticalAlignment.Center };
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(fraction, 0.0001), GridUnitType.Star)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(1 - fraction, 0.0001), GridUnitType.Star)));
        g.Children.Add(new Border { Background = brush, CornerRadius = new CornerRadius(2) });
        return g;
    }

    // ---------------------------------------------------------------------------------
    // The table
    // ---------------------------------------------------------------------------------

    private Control DirectionTable(ShipSnapshot s, double[] thrust, double mass, double gravity, float air)
    {
        var box = Section("BY DIRECTION");
        bool hasGravity = gravity >= 0.01;
        var option = hasGravity ? ChosenThruster(s, air, gravity) : null;
        _combo = null;
        if (option != null)
            box.Children.Add(ThrusterPicker(s, option, air, gravity));
        else if (hasGravity && s.Catalog.Count > 0)
            box.Children.Add(Line("No thruster type can lift itself on this world, so there are no extra-thruster figures.", _warn, 12));

        var loads = new[] { (Load.Empty, "Empty"), (Load.Now, "As now"), (Load.Full, "Full cargo") };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(option != null ? "90,*,*,*,*,*,*" : "90,*,*,*") };
        string liftHead = hasGravity ? $"Holds up at {ShipMath.Gees(gravity)}" : "Holds up";
        var head = new List<string> { "Direction", "Thrust", $"Accel. ({LoadName(_load)})", liftHead };
        if (option != null)
            head.AddRange(loads.Select(l => $"Extra · {l.Item2}"));
        AddRow(grid, 0, null, head.Select(h => (h, _muted)).ToArray(), 12);

        int row = 1;
        foreach (var d in ShipMath.AllDirs)
        {
            double t = thrust[(int)d];
            double lift = ShipMath.LiftKg(t, gravity);
            var main = t <= 0 ? _muted : _text;
            var cells = new List<(string, IBrush)>
            {
                (ShipMath.Name(d), main),
                (t <= 0 ? "none" : ShipMath.Force(t), main),
                (ShipMath.Accel(ShipMath.Acceleration(t, mass)), main),
                (double.IsInfinity(lift) ? "any" : ShipMath.Mass(lift), !hasGravity ? main : lift >= mass ? _good : _warn),
            };
            if (option != null)
                foreach (var (load, _) in loads)
                {
                    int n = ShipMath.ExtraThrusters(t, MassFor(s, load), gravity, option, air);
                    cells.Add(n == 0 ? ("✓ enough", _good) : n == ShipMath.Impossible ? ("can't", _bad) : ($"+{n}", _warn));
                }
            AddRow(grid, row, row % 2 == 0 ? _rowShade : null, cells.ToArray(), 13);
            row++;
        }
        box.Children.Add(grid);
        box.Children.Add(Line("\"Holds up\": the heaviest ship that direction's thrusters could hold against gravity if that side faced the ground. " +
                              (option != null ? "\"Extra\": how many more of the chosen thruster that direction needs to hold the ship up (their own weight counted)." : ""),
                              _muted, 11));
        return box;
    }

    private static string LoadName(Load l) => l switch { Load.Empty => "empty", Load.Full => "full", _ => "now" };

    /// <summary>
    /// Can this thruster do any good on the chosen world: does it give thrust in that air, and
    /// more than enough to lift its own weight? (No atmospheric thrusters on an airless moon, no
    /// ion thrusters in thick air.)
    /// </summary>
    private static bool Usable(ThrusterOption o, float air, double gravity) =>
        ShipMath.Efficiency(o, air) > 0.05 && o.Force * ShipMath.Efficiency(o, air) > o.BlockMassKg * gravity;

    /// <summary>
    /// The thruster type picked in the list. At first, and whenever the picked one doesn't work
    /// on the chosen world, the usable type the ship has most of (or else the strongest usable one).
    /// </summary>
    private ThrusterOption? ChosenThruster(ShipSnapshot s, float air, double gravity)
    {
        var usable = s.Catalog.Where(o => Usable(o, air, gravity)).ToList();
        if (usable.Count == 0) return null;
        var picked = usable.FirstOrDefault(o => o.Name == _thrusterName)
                     ?? usable.Where(o => o.OnShip > 0).OrderByDescending(o => o.OnShip).FirstOrDefault()
                     ?? usable.OrderByDescending(o => o.Force * ShipMath.Efficiency(o, air)).First();
        _thrusterName = picked.Name;
        return picked;
    }

    /// <summary>
    /// The drop-down list of thruster blocks for the "extra thrusters" columns. Types that don't
    /// work on the chosen world are greyed out and can't be picked.
    /// </summary>
    private Control ThrusterPicker(ShipSnapshot s, ThrusterOption chosen, float air, double gravity)
    {
        var row = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 4) };
        var caption = new TextBlock { Text = "Extra thrusters of type", Foreground = _muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        row.Children.Add(caption);

        var items = new List<ComboBoxItem>();
        foreach (var o in s.Catalog)
        {
            bool ok = Usable(o, air, gravity);
            items.Add(new ComboBoxItem
            {
                Content = o.Name + (o.OnShip > 0 ? $"  ·  {o.OnShip} on ship" : "") + (ok ? "" : "  ·  doesn't work here"),
                IsEnabled = ok,
                Foreground = ok ? _text : _muted,
            });
        }
        var combo = _combo = new ComboBox
        {
            ItemsSource = items,
            SelectedIndex = s.Catalog.IndexOf(chosen),
            MinWidth = 260, FontSize = 13,
            MaxDropDownHeight = 360,
        };
        combo.SelectionChanged += (_, _) =>
        {
            int i = combo.SelectedIndex;
            if (i < 0 || i >= s.Catalog.Count || s.Catalog[i].Name == _thrusterName || !Usable(s.Catalog[i], air, gravity)) return;
            _thrusterName = s.Catalog[i].Name;
            // Redraw after the list has finished closing, not while it is still handling the click.
            Dispatcher.UIThread.Post(Rebuild);
        };
        row.Children.Add(combo);
        return row;
    }

    private static void AddRow(Grid grid, int row, IBrush? shade, (string Text, IBrush Brush)[] cells, double size)
    {
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        if (shade != null)
        {
            var band = new Border { Background = shade };
            Grid.SetRow(band, row);
            Grid.SetColumnSpan(band, cells.Length);
            grid.Children.Add(band);
        }
        for (int c = 0; c < cells.Length; c++)
        {
            var tb = new TextBlock { Text = cells[c].Text, Foreground = cells[c].Brush, FontSize = size, Margin = new Thickness(4, 3, 8, 3) };
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, c);
            grid.Children.Add(tb);
        }
    }

    // ---------------------------------------------------------------------------------
    // Thruster types and other systems
    // ---------------------------------------------------------------------------------

    private Control ThrusterTypes(ShipSnapshot s, float air, bool live)
    {
        var box = Section("THRUSTERS ON THIS SHIP");
        if (s.Groups.Count == 0)
        {
            box.Children.Add(Line("No thrusters found.", _muted));
            return box;
        }
        foreach (var g in s.Groups)
        {
            double eff = ShipMath.Efficiency(g, air);
            int count = g.Count.Sum();
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*,170"), Margin = new Thickness(0, 2) };
            var name = new TextBlock { Text = $"{g.Label} ×{count}", Foreground = _text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            var bar = Bar(eff, eff > 0.66 ? _good : eff > 0.2 ? _warn : _bad, 10);
            bar.Margin = new Thickness(0, 0, 12, 0);
            var value = new TextBlock
            {
                Text = $"{eff * 100:0}% here · {ShipMath.Force(g.Force.Sum() * eff)}", Foreground = _muted, FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(bar, 1);
            Grid.SetColumn(value, 2);
            row.Children.Add(name); row.Children.Add(bar); row.Children.Add(value);
            box.Children.Add(row);
        }
        box.Children.Add(Line($"Strength in the chosen world's air. " +
                              (live ? "The thrust figures above are the game's own live values." : "Worked out from each thruster's settings."), _muted, 11));
        return box;
    }

    // ---------------------------------------------------------------------------------
    // Fuel and power: how fast they're used and how long they last
    // ---------------------------------------------------------------------------------

    private Control FuelAndPower(ShipSnapshot s, double mass, double gravity, float air)
    {
        var box = Section("FUEL AND POWER");
        var st = s.Status;
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(string label, string value, IBrush? brush = null) => wrap.Children.Add(Stat(label, value, brush));

        // ---- Hydrogen
        double fullH2 = ShipMath.FullUse(s, hydrogen: true);
        if (fullH2 > 0 || s.HydrogenTanks > 0 || s.GasGenerators > 0)
        {
            double? stored = st != null && st.HydrogenMaxL > 0 ? st.HydrogenL : null;
            double capacity = st != null && st.HydrogenMaxL > 0 ? st.HydrogenMaxL : s.HydrogenCapacityL;
            Add("Hydrogen in tanks", stored is { } h
                ? $"{ShipMath.Litres(h)} of {ShipMath.Litres(capacity)} ({(capacity > 0 ? h / capacity * 100 : 0):0}%)"
                : capacity > 0 ? $"? of {ShipMath.Litres(capacity)}" : "no tanks");

            // Ice counts only if there's a generator to turn it into hydrogen.
            double fromIce = 0;
            if (s.GasGenerators > 0)
            {
                if (s.IceOnBoard is { } ice)
                {
                    fromIce = ice * s.IceToHydrogenL;
                    Add("Ice on board", $"{ice:#,0} units → {ShipMath.Litres(fromIce)} H₂");
                }
                else Add("Ice on board", "unknown here");
                Add("O2/H2 generators", $"{s.GasGenerators} · up to {ShipMath.Litres(s.GasGeneratorMaxLps * 60)}/min");
            }
            else Add("O2/H2 generators", "none · tanks only");

            if (fullH2 > 0)
            {
                double hover = ShipMath.HoverHydrogen(s, mass, gravity, air);
                double total = (stored ?? 0) + fromIce;
                Add("H₂ use, full thrust", $"{ShipMath.Litres(fullH2 * 60)}/min");
                if (stored != null)
                    Add("Lasts at full thrust", ShipMath.Duration(total / fullH2), total / fullH2 < 120 ? _warn : null);
                if (hover > 0)
                {
                    Add("H₂ use, hovering here", $"{ShipMath.Litres(hover * 60)}/min");
                    if (stored != null)
                        Add("Lasts hovering", ShipMath.Duration(total / hover), total / hover < 300 ? _warn : null);
                }
            }
        }

        // ---- Batteries
        // "All on": every block powered and every thruster firing. The blocks' settings alone miss
        // much of what they really draw (production, tools, ... add their own), so it is never
        // taken as less than what the ship uses right now plus every electric thruster firing.
        double fullKw = s.ThrusterPowerKw + s.PowerUseKw;
        if (st != null) fullKw = Math.Max(fullKw, st.EnergyUseKw + s.ThrusterPowerKw);
        if (s.Batteries > 0 || (st != null && st.EnergyMaxKws > 0))
        {
            double capKwh = st != null && st.EnergyMaxKws > 0 ? st.EnergyMaxKws / 3600 : s.BatteryCapacityKwh;
            double? kwh = st != null && st.EnergyMaxKws > 0 ? st.EnergyKws / 3600 : null;
            Add("Battery charge", kwh is { } k
                ? $"{ShipMath.Energy(k)} of {ShipMath.Energy(capKwh)} ({(capKwh > 0 ? k / capKwh * 100 : 0):0}%)"
                : $"? of {ShipMath.Energy(capKwh)}");
            if (st != null)
            {
                Add("Power use now", ShipMath.Power(st.EnergyUseKw));
                if (kwh is { } k2 && st.EnergyUseKw > 0.01)
                    Add("Batteries last, now", ShipMath.Duration(k2 * 3600 / st.EnergyUseKw), k2 * 3600 / st.EnergyUseKw < 600 ? _warn : null);
            }
            if (fullKw > 0)
            {
                Add("Power use, all on", ShipMath.Power(fullKw));
                if (kwh is { } k3)
                    Add("Batteries last, all on", ShipMath.Duration(k3 * 3600 / fullKw), k3 * 3600 / fullKw < 600 ? _warn : null);
            }
        }

        if (wrap.Children.Count == 0)
        {
            box.Children.Add(Line("No hydrogen or batteries on this ship.", _muted));
            return box;
        }
        box.Children.Add(wrap);
        box.Children.Add(Line((st == null ? "Waiting for the game's tank and battery levels... " : "") +
            "\"All on\" (an estimate): every thruster firing and every block powered. Battery times are for the batteries alone, " +
            "without help from reactors, solar panels or other generators. Hydrogen times count ice only when the ship has an O2/H2 generator.",
            _muted, 11));
        return box;
    }

    /// <summary>The "Systems" box: mass, cargo, power, batteries, gyroscopes, cockpits and weapons.</summary>
    private Control Systems(ShipSnapshot s)
    {
        var box = Section("SYSTEMS");
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(string label, string value) => wrap.Children.Add(Stat(label, value));
        Add("Mass (empty)", ShipMath.Mass(s.DryMassKg));
        if (s.LiveMassKg is { } live)
        {
            Add(s.LiveMassFromGame ? "Mass (now, as HUD)" : "Mass (now, estimate)", ShipMath.Mass(live));
            Add("Carrying now", ShipMath.Mass(Math.Max(0, live - s.DryMassKg)));
        }
        Add("Cargo capacity", s.CargoCapacityKg > 0 ? $"{ShipMath.Mass(s.CargoCapacityKg)} · {s.CargoBlocks} hold(s)" : "none");
        Add("Power generation", ShipMath.Power(s.PowerGenerationKw));
        Add("Batteries", s.Batteries > 0 ? $"{ShipMath.Energy(s.BatteryCapacityKwh)} · {ShipMath.Power(s.BatteryOutputKw)}" : "none");
        if (s.ThrusterPowerKw > 0) Add("Thrusters at full power", ShipMath.Power(s.ThrusterPowerKw));
        if (s.PowerUseKw > 0) Add("Other blocks' power use", ShipMath.Power(s.PowerUseKw));
        if (s.PowerGenerationKw + s.BatteryOutputKw > 0 && s.ThrusterPowerKw > 0)
        {
            double cover = (s.PowerGenerationKw + s.BatteryOutputKw) / s.ThrusterPowerKw;
            Add("Power for full thrust", cover >= 1 ? "enough" : $"{cover * 100:0}% of needed");
        }
        Add("Gyroscopes", s.Gyros > 0 ? $"{s.Gyros} · {ShipMath.Force(s.GyroTorque).Replace("N", "N·m")}" : "none");
        Add("Cockpits / seats", s.Cockpits.ToString());
        if (s.Weapons > 0) Add("Weapons", s.Weapons.ToString());
        box.Children.Add(wrap);
        return box;
    }

    private Control Stat(string label, string value, IBrush? brush = null)
    {
        var p = new StackPanel { Width = 190, Margin = new Thickness(0, 0, 10, 8) };
        p.Children.Add(new TextBlock { Text = label, Foreground = _muted, FontSize = 11 });
        p.Children.Add(new TextBlock { Text = value, Foreground = brush ?? _text, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        return p;
    }

    /// <summary>Small grey footnotes that explain any estimate (≈) or missing data on screen.</summary>
    private Control Notes(ShipSnapshot s, WorldChoice world)
    {
        var box = new StackPanel { Spacing = 2 };
        if (!s.HasCockpit)
            box.Children.Add(Line("No cockpit found: directions are the ship's own build directions.", _warn, 11));
        if (world.Estimated)
            box.Children.Add(Line("≈ This world's own gravity or air couldn't be read, so standard values are used.", _muted, 11));
        if (s.LiveMassKg != null && !s.LiveMassFromGame)
            box.Children.Add(Line("≈ \"As now\" is added up from the blocks; it changes to the HUD's exact figure as soon as the game sends it.", _muted, 11));
        if (s.Worlds.Count == 0)
            box.Children.Add(Line("No planets or moons found in this world, so only \"Here\" is offered.", _muted, 11));
        box.Children.Add(Line("Estimates for planning: real flight also depends on power, fuel, damage and speed.", _muted, 11));
        return box;
    }

    private StackPanel Section(string title)
    {
        var p = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
        p.Children.Add(new TextBlock { Text = title, Foreground = _accent, FontSize = 13, FontWeight = FontWeight.SemiBold });
        return p;
    }

    private static TextBlock Line(string text, IBrush brush, double size = 13) =>
        new() { Text = text, Foreground = brush, FontSize = size, TextWrapping = TextWrapping.Wrap };
}
