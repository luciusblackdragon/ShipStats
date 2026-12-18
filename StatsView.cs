// =====================================================================================
// StatsView.cs - what you see in the Stats tab
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   Draws the Stats tab from a ShipSnapshot (ShipModel.cs):
//
//     - a row of GRAVITY choices: "Here" (where the ship is now), each planet and moon in
//       your world, and fixed values (0 g to 2 g). With a fixed value you also pick the air.
//     - a row of LOAD choices: empty, as it is now, or with every container full.
//     - two BLUEPRINT pictures of the ship - from the side and from above - with an arrow for
//       each direction's thrust. Longer arrow = more thrust. The UP arrow turns green when
//       the ship can hold itself up at the chosen gravity, and red when it can't.
//     - a LIFT gauge: how heavy the ship is against the most its upward thrust can hold.
//     - a table per direction: thrust, acceleration, the most mass it can hold up, and how
//       much is spare.
//     - thruster types (how well each works in the chosen air), and the ship's other systems.
//
//   Clicking a choice just redraws the tab from the same snapshot; nothing in the game is
//   changed. "Refresh" reads the ship again (e.g. after you've built more thrusters).
//
// DRAWING
//   Everything is made of simple pieces (boxes, lines and text) and the blueprint is drawn as
//   merged strips rather than one box per block, so even big ships stay light to draw.
// =====================================================================================
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ShipStats;

internal sealed class StatsView : UserControl
{
    /// <summary>Set by the tab: read the ship again.</summary>
    public Action? RefreshRequested;

    // ---- Colours (made per view, never shared, as the interface library expects) -------
    private readonly IBrush _text = Brush(0xFF, 0xE6, 0xEC, 0xF0);
    private readonly IBrush _muted = Brush(0xB0, 0xC8, 0xD2, 0xDC);
    private readonly IBrush _accent = Brush(0xFF, 0x4F, 0xC3, 0xF7);   // blueprint cyan
    private readonly IBrush _good = Brush(0xFF, 0x6C, 0xD8, 0x6C);
    private readonly IBrush _bad = Brush(0xFF, 0xF0, 0x5A, 0x4A);
    private readonly IBrush _warn = Brush(0xFF, 0xF2, 0xB8, 0x3A);
    private readonly IBrush _panel = Brush(0x66, 0x08, 0x14, 0x22);
    private readonly IBrush _tile = Brush(0x55, 0x10, 0x16, 0x1C);
    private readonly IBrush _tileHover = Brush(0x88, 0x2A, 0x36, 0x42);
    private readonly IBrush _tileOn = Brush(0xCC, 0x1E, 0x5A, 0x7A);
    private readonly IBrush _track = Brush(0x40, 0xC8, 0xD2, 0xDC);
    private readonly IBrush _gridLine = Brush(0x22, 0x4F, 0xC3, 0xF7);
    private readonly IBrush[] _shade =
    {
        Brush(0x55, 0x4F, 0xC3, 0xF7), Brush(0x99, 0x4F, 0xC3, 0xF7), Brush(0xE0, 0x7F, 0xD6, 0xFA),
    };

    private static IBrush Brush(byte a, byte r, byte g, byte b) => new SolidColorBrush(Color.FromArgb(a, r, g, b));

    // ---- What's chosen --------------------------------------------------------------
    private enum Load { Empty, Now, Full }
    private sealed record GravityOption(string Label, double Gravity, float? Air, bool Live, bool Estimated);

    private ShipSnapshot? _snap;
    private List<GravityOption> _options = new();
    private int _choice;                 // index into _options (0 = Here)
    private float _fixedAir = 1f;        // air for the fixed-gravity choices
    private Load _load = Load.Now;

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
        string? previous = _options.Count > _choice ? _options[_choice].Label : null;
        _snap = snap;
        _options = new List<GravityOption>
        {
            new($"Here · {ShipMath.Gees(snap.HereGravity)}", snap.HereGravity, snap.HereAirDensity, true, false),
        };
        foreach (var w in snap.Worlds)
            _options.Add(new GravityOption($"{w.Name} · {(w.Estimated ? "≈" : "")}{ShipMath.Gees(w.Gravity)}", w.Gravity, w.AirDensity, false, w.Estimated));
        foreach (double g in new[] { 0, 0.25, 0.5, 1, 1.5, 2 })
            _options.Add(new GravityOption($"{g:0.##} g", g * ShipMath.StandardGravity, null, false, false));
        // Keep the same choice across a refresh where possible.
        int keep = previous == null ? -1 : _options.FindIndex(o => o.Label == previous);
        _choice = keep >= 0 ? keep : Math.Min(_choice, _options.Count - 1);
        Rebuild();
    }

    // =================================================================================
    // Building the tab
    // =================================================================================

    private void Rebuild()
    {
        var s = _snap;
        if (s == null) return;
        var opt = _options[_choice];
        float air = opt.Air ?? _fixedAir;
        double gravity = opt.Gravity;
        // "Here" uses the game's own live thrust figures when it has them - the most exact.
        double[] thrust = opt.Live && s.LiveThrust != null ? s.LiveThrust : ShipMath.ThrustAt(s, air);
        double mass = MassFor(s, _load);
        double upLift = ShipMath.LiftKg(thrust[(int)Dir.Up], gravity);

        var root = new StackPanel { Spacing = 10, Margin = new Thickness(18, 12, 18, 18) };

        root.Children.Add(Header(s));
        root.Children.Add(ChoiceRow("GRAVITY", _options.Select(o => o.Label).ToList(), _choice, i => { _choice = i; Rebuild(); }));
        if (opt.Air == null)
        {
            var airs = new[] { (0f, "No air (space)"), (0.5f, "Thin air"), (1f, "Full air") };
            int airIndex = Array.FindIndex(airs, a => Math.Abs(a.Item1 - _fixedAir) < 0.01f);
            root.Children.Add(ChoiceRow("AIR", airs.Select(a => a.Item2).ToList(), airIndex, i => { _fixedAir = airs[i].Item1; Rebuild(); }));
        }
        var loads = new List<string>
        {
            $"Empty · {ShipMath.Mass(s.DryMassKg)}",
            s.LiveMassKg is { } live ? $"As now · {ShipMath.Mass(live)}" : "As now · unknown",
            $"Full cargo · {ShipMath.Mass(s.DryMassKg + s.CargoCapacityKg)}",
        };
        root.Children.Add(ChoiceRow("LOAD", loads, (int)_load, i => { _load = (Load)i; Rebuild(); }));

        // The two blueprints side by side (they wrap underneath each other on a narrow screen).
        var pictures = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        pictures.Children.Add(Blueprint("SIDE VIEW", s.Side, thrust, mass, gravity, upLift, side: true));
        pictures.Children.Add(Blueprint("TOP VIEW", s.Top, thrust, mass, gravity, upLift, side: false));
        root.Children.Add(pictures);

        root.Children.Add(LiftGauge(s, mass, gravity, upLift));
        root.Children.Add(DirectionTable(thrust, mass, gravity));
        root.Children.Add(ThrusterTypes(s, air, opt.Live && s.LiveThrust != null));
        root.Children.Add(Systems(s));
        root.Children.Add(Notes(s, opt));

        Content = new ScrollViewer
        {
            Content = root,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
    }

    private static double MassFor(ShipSnapshot s, Load load) => load switch
    {
        Load.Empty => s.DryMassKg,
        Load.Full => s.DryMassKg + s.CargoCapacityKg,
        _ => s.LiveMassKg ?? s.DryMassKg,
    };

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
    // The blueprint pictures
    // ---------------------------------------------------------------------------------

    private const double PicW = 380, PicH = 270, ArrowRoom = 62;

    private Control Blueprint(string title, Silhouette sil, double[] thrust, double mass, double gravity, double upLift, bool side)
    {
        double max = Math.Max(1, thrust.Max());
        var canvas = new Canvas { Width = PicW, Height = PicH };

        // The ship's outline, scaled to fit inside the space left for the arrows.
        double areaW = PicW - 2 * ArrowRoom, areaH = PicH - 2 * ArrowRoom + 20;
        double cell = Math.Max(0.5, Math.Min(areaW / Math.Max(1, sil.Width), areaH / Math.Max(1, sil.Height)));
        double shipW = cell * sil.Width, shipH = cell * sil.Height;
        double x0 = (PicW - shipW) / 2, y0 = (PicH - shipH) / 2;
        var drawing = new OutlineDrawing(sil, x0, y0, cell, _shade, _gridLine) { Width = PicW, Height = PicH };
        canvas.Children.Add(drawing);

        // Arrows: (direction, where it points).
        var arrows = side
            ? new[] { (Dir.Forward, 1, 0), (Dir.Backward, -1, 0), (Dir.Up, 0, -1), (Dir.Down, 0, 1) }
            : new[] { (Dir.Right, 1, 0), (Dir.Left, -1, 0) };
        foreach (var (dir, dx, dy) in arrows)
        {
            double t = thrust[(int)dir];
            IBrush colour = _accent;
            if (dir == Dir.Up && gravity >= 0.01)
                colour = upLift >= mass ? _good : _bad;
            double len = t <= 0 ? 0 : 14 + (ArrowRoom - 26) * Math.Sqrt(t / max);
            // Start at the edge of the ship, in the middle of that side.
            double sx = dx > 0 ? x0 + shipW + 4 : dx < 0 ? x0 - 4 : x0 + shipW / 2;
            double sy = dy > 0 ? y0 + shipH + 4 : dy < 0 ? y0 - 4 : y0 + shipH / 2;
            drawing.Arrows.Add(new OutlineDrawing.Arrow(sx, sy, dx, dy, len, t <= 0 ? _track : colour));

            // Its label, just beyond the arrow tip.
            var label = new TextBlock
            {
                Text = $"{ShipMath.Name(dir).ToUpperInvariant()}\n{(t <= 0 ? "none" : ShipMath.Force(t))}",
                Foreground = t <= 0 ? _muted : colour, FontSize = 11, TextAlignment = TextAlignment.Center, Width = 76,
            };
            double lx = sx + dx * (len + 6) - 38, ly = sy + dy * (len + 4) - 14;
            if (dx > 0) lx = Math.Min(PicW - 76, lx + 30);
            if (dx < 0) lx = Math.Max(0, lx - 30);
            if (dy < 0) ly -= 14;
            if (dy > 0) ly += 12;
            Canvas.SetLeft(label, Math.Clamp(lx, 0, PicW - 76));
            Canvas.SetTop(label, Math.Clamp(ly, 0, PicH - 30));
            canvas.Children.Add(label);
        }

        // Orientation hints.
        var hint = new TextBlock
        {
            Text = side ? "front →" : "↑ front", Foreground = _muted, FontSize = 11,
        };
        Canvas.SetLeft(hint, side ? PicW - 60 : 8);
        Canvas.SetTop(hint, side ? PicH - 18 : 6);
        canvas.Children.Add(hint);
        if (side && gravity >= 0.01)
        {
            var g = new TextBlock { Text = $"gravity ↓ {ShipMath.Gees(gravity)}", Foreground = _muted, FontSize = 11 };
            Canvas.SetLeft(g, 8);
            Canvas.SetTop(g, PicH - 18);
            canvas.Children.Add(g);
        }

        var box = new StackPanel { Margin = new Thickness(6) };
        box.Children.Add(new TextBlock { Text = title, Foreground = _muted, FontSize = 12, Margin = new Thickness(4, 0, 0, 2) });
        box.Children.Add(new Border { Background = _panel, CornerRadius = new CornerRadius(4), Child = canvas });
        return box;
    }

    /// <summary>
    /// Draws the ship outline (shaded by how thick the ship is there), a faint blueprint grid and
    /// the thrust arrows.
    /// </summary>
    private sealed class OutlineDrawing : Control
    {
        public sealed record Arrow(double X, double Y, int Dx, int Dy, double Length, IBrush Brush);

        public readonly List<Arrow> Arrows = new();
        private readonly List<(Rect Rect, int Level)> _strips = new();
        private readonly IBrush[] _shade;
        private readonly Pen _grid;
        private readonly double _x0, _y0, _w, _h;

        // The most boxes drawn for one outline; above this the shading is dropped so the
        // strips merge into fewer, longer ones.
        private const int MaxStrips = 240;

        public OutlineDrawing(Silhouette sil, double x0, double y0, double cell, IBrush[] shade, IBrush gridLine)
        {
            _shade = shade;
            _grid = new Pen(gridLine, 1);
            _x0 = x0; _y0 = y0; _w = cell * sil.Width; _h = cell * sil.Height;
            IsHitTestVisible = false;
            BuildStrips(sil, cell, shaded: true, rows: 1);
            // Too many? Drop the shading; still too many? Merge rows together, coarser each time.
            for (int rows = 1; _strips.Count > MaxStrips && rows <= sil.Height; rows *= 2)
            {
                _strips.Clear();
                BuildStrips(sil, cell, shaded: false, rows: rows);
            }
        }

        /// <summary>Turns each row of cells into a few long strips of the same shade.</summary>
        private void BuildStrips(Silhouette sil, double cell, bool shaded, int rows)
        {
            int maxDepth = Math.Max(1, sil.Depth.Length == 0 ? 1 : sil.Depth.Max());
            // A cell of a merged row counts as filled if any of the rows in it are filled there.
            int At(int x, int y0)
            {
                int d = 0;
                for (int y = y0; y < Math.Min(sil.Height, y0 + rows); y++) d = Math.Max(d, sil.Depth[y * sil.Width + x]);
                return Level(d, maxDepth, shaded);
            }
            for (int y = 0; y < sil.Height; y += rows)
            {
                double h = Math.Min(rows, sil.Height - y) * cell;
                int x = 0;
                while (x < sil.Width)
                {
                    int level = At(x, y);
                    int start = x;
                    while (x < sil.Width && At(x, y) == level) x++;
                    if (level > 0)
                        _strips.Add((new Rect(_x0 + start * cell, _y0 + y * cell, (x - start) * cell + 0.5, h + 0.5), level));
                }
            }
        }

        private static int Level(int depth, int maxDepth, bool shaded)
        {
            if (depth <= 0) return 0;
            if (!shaded) return 2;
            double f = depth / (double)maxDepth;
            return f < 0.34 ? 1 : f < 0.67 ? 2 : 3;
        }

        public override void Render(DrawingContext ctx)
        {
            // Faint blueprint grid: about ten lines each way.
            double step = Math.Max(16, Math.Max(Bounds.Width, Bounds.Height) / 12);
            for (double x = step / 2; x < Bounds.Width; x += step) ctx.DrawLine(_grid, new Point(x, 0), new Point(x, Bounds.Height));
            for (double y = step / 2; y < Bounds.Height; y += step) ctx.DrawLine(_grid, new Point(0, y), new Point(Bounds.Width, y));

            foreach (var (rect, level) in _strips)
                ctx.FillRectangle(_shade[Math.Clamp(level - 1, 0, _shade.Length - 1)], rect);

            foreach (var a in Arrows)
            {
                if (a.Length <= 0) continue;
                var pen = new Pen(a.Brush, 3);
                var tip = new Point(a.X + a.Dx * a.Length, a.Y + a.Dy * a.Length);
                ctx.DrawLine(pen, new Point(a.X, a.Y), tip);
                // Arrow head: two short lines back from the tip.
                double px = -a.Dy, py = a.Dx; // at right angles to the arrow
                var back = new Point(tip.X - a.Dx * 8, tip.Y - a.Dy * 8);
                ctx.DrawLine(pen, tip, new Point(back.X + px * 6, back.Y + py * 6));
                ctx.DrawLine(pen, tip, new Point(back.X - px * 6, back.Y - py * 6));
            }
        }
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
        box.Children.Add(Line($"Ship {ShipMath.Mass(mass)}   ·   upward thrust holds up to {ShipMath.Mass(upLift)} at {ShipMath.Gees(gravity)}" +
                              (s.CargoCapacityKg > 0 ? $"   ·   full cargo {ShipMath.Mass(full)}" : ""), _muted, 12));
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
    // The table, thruster types and other systems
    // ---------------------------------------------------------------------------------

    private Control DirectionTable(double[] thrust, double mass, double gravity)
    {
        var box = Section("BY DIRECTION");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("100,*,*,*,*") };
        string liftHead = gravity < 0.01 ? "Holds up" : $"Holds up at {ShipMath.Gees(gravity)}";
        AddRow(grid, 0, _muted, 12, "Direction", "Thrust", "Acceleration", liftHead, "Spare");
        int row = 1;
        foreach (var d in ShipMath.AllDirs)
        {
            double t = thrust[(int)d];
            double lift = ShipMath.LiftKg(t, gravity);
            double spare = lift - mass;
            var brush = t <= 0 ? _muted : _text;
            string spareText = double.IsInfinity(spare) ? "-" : spare >= 0 ? $"+{ShipMath.Mass(spare)}" : $"−{ShipMath.Mass(-spare)}";
            AddRow(grid, row++, brush, 13, ShipMath.Name(d), t <= 0 ? "none" : ShipMath.Force(t),
                ShipMath.Accel(ShipMath.Acceleration(t, mass)), double.IsInfinity(lift) ? "any" : ShipMath.Mass(lift), spareText);
            if (!double.IsInfinity(spare) && t > 0)
                ((TextBlock)grid.Children[^1]).Foreground = spare >= 0 ? _good : _warn;
        }
        box.Children.Add(grid);
        box.Children.Add(Line("\"Holds up\": the heaviest ship that direction's thrusters could hold against gravity if it pointed straight up.", _muted, 11));
        return box;
    }

    private static void AddRow(Grid grid, int row, IBrush brush, double size, params string[] cells)
    {
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int c = 0; c < cells.Length; c++)
        {
            var tb = new TextBlock { Text = cells[c], Foreground = brush, FontSize = size, Margin = new Thickness(0, 2, 8, 2) };
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, c);
            grid.Children.Add(tb);
        }
    }

    private Control ThrusterTypes(ShipSnapshot s, float air, bool live)
    {
        var box = Section("THRUSTERS");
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
        box.Children.Add(Line($"Strength in the chosen air (density {air:0.##}). " +
                              (live ? "The thrust figures above are the game's own live values." : "Worked out from each thruster's settings."), _muted, 11));
        return box;
    }

    private Control Systems(ShipSnapshot s)
    {
        var box = Section("SYSTEMS");
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(string label, string value) => wrap.Children.Add(Stat(label, value));
        Add("Mass (empty)", ShipMath.Mass(s.DryMassKg));
        if (s.LiveMassKg is { } live) Add("Mass (now)", ShipMath.Mass(live));
        Add("Cargo capacity", s.CargoCapacityKg > 0 ? ShipMath.Mass(s.CargoCapacityKg) : "none");
        Add("Power generation", ShipMath.Power(s.PowerGenerationKw));
        Add("Batteries", s.Batteries > 0 ? $"{ShipMath.Energy(s.BatteryCapacityKwh)} · {ShipMath.Power(s.BatteryOutputKw)}" : "none");
        if (s.ThrusterPowerKw > 0) Add("Thrusters at full power", ShipMath.Power(s.ThrusterPowerKw));
        if (s.PowerUseKw > 0) Add("Other blocks' power use", ShipMath.Power(s.PowerUseKw));
        if (s.PowerGenerationKw + s.BatteryOutputKw > 0 && s.ThrusterPowerKw > 0)
        {
            double cover = (s.PowerGenerationKw + s.BatteryOutputKw) / s.ThrusterPowerKw;
            Add("Power for full thrust", cover >= 1 ? "enough" : $"{cover * 100:0}% of needed");
        }
        if (s.UsesHydrogen) Add("Hydrogen", "used");
        Add("Gyroscopes", s.Gyros > 0 ? $"{s.Gyros} · {ShipMath.Force(s.GyroTorque).Replace("N", "N·m")}" : "none");
        Add("Cockpits / seats", s.Cockpits.ToString());
        if (s.Weapons > 0) Add("Weapons", s.Weapons.ToString());
        box.Children.Add(wrap);
        return box;
    }

    private Control Stat(string label, string value)
    {
        var p = new StackPanel { Width = 170, Margin = new Thickness(0, 0, 10, 8) };
        p.Children.Add(new TextBlock { Text = label, Foreground = _muted, FontSize = 11 });
        p.Children.Add(new TextBlock { Text = value, Foreground = _text, FontSize = 14 });
        return p;
    }

    private Control Notes(ShipSnapshot s, GravityOption opt)
    {
        var box = new StackPanel { Spacing = 2 };
        if (!s.HasCockpit)
            box.Children.Add(Line("No cockpit found: directions are the ship's own build directions.", _warn, 11));
        if (opt.Estimated)
            box.Children.Add(Line("≈ This world's own gravity or air couldn't be read, so standard values are used.", _muted, 11));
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
