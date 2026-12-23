using System;

namespace HudDeclutter;

/// <summary>Opacity, set by distance. Also used for mission objective markers and their text.</summary>
public enum DimEffect { Normal, DimLight, Dim, DimHeavy, Hide }

/// <summary>What terrain in the way does.</summary>
public enum TerrainEffect { Normal, Striped, Hide }

/// <summary>What an out-of-date position does.</summary>
public enum UnknownEffect { Normal, Static, Hide }

/// <summary>Size, set by everything else. Weakest to strongest: when several rules match, the strongest wins.</summary>
public enum ShrinkEffect { Normal, Minimize, Pixel2x2, Pixel1x1, Hide }

public enum StripePattern { Diagonal, DiagonalReversed, Horizontal, Vertical, CrossHatch, Checker }

/// <summary>Which decluttered icons pulse. Icons shown normally never do.</summary>
public enum PulseTarget { None, Striped, Dimmed, Pixels, All, Static }

public enum StripeStyle
{
    /// <summary>Cut the pattern out of the icon, leaving dashed lines.</summary>
    Dashed,
    /// <summary>Keep the outline and fill its inside with the pattern.</summary>
    Hatched
}

public enum DeclutterMode { Off, Light, Standard, Minimal, Custom }

/// <summary>How far an enemy that can currently shoot you is exempt from decluttering.</summary>
public enum ThreatProtection
{
    /// <summary>Threats are never altered.</summary>
    Full,
    /// <summary>Never dimmed, shrunk or hidden. Stripes and static still show, at full brightness.</summary>
    NeverHidden,
    /// <summary>Threats are treated like anything else.</summary>
    None
}

/// <summary>Rules that shrink icons.</summary>
public enum Rule
{
    GameMinimized, WrongWeapon, OutsideFocus, Crowded,
    FriendlyAircraft, FriendlySurface, FriendlyBuildings, FriendlyMissiles, EnemyBuildings, Neutral
}

public sealed class RuleSet
{
    public DimEffect BeyondClose, BeyondFar, Distant;
    public TerrainEffect TerrainBlocked;
    public UnknownEffect UnknownPosition;
    public readonly ShrinkEffect[] Shrink = new ShrinkEffect[DeclutterRules.RuleCount];
    public ShrinkEffect this[Rule rule] { get => Shrink[(int)rule]; set => Shrink[(int)rule] = value; }
}

/// <summary>How to draw an icon. Each part has its own cause and none affects another.</summary>
public struct Look
{
    public bool Hidden, Striped, Static;
    /// <summary>Never Hide; that is <see cref="Hidden"/>.</summary>
    public DimEffect Dim;
    /// <summary>Never Hide; that is <see cref="Hidden"/>.</summary>
    public ShrinkEffect Shrink;
    public bool IsPixel => Shrink == ShrinkEffect.Pixel2x2 || Shrink == ShrinkEffect.Pixel1x1;
}

public enum Side { Friendly, Enemy, Neutral }
public enum Kind { Aircraft, Missile, Surface, Building }

[Flags]
public enum Bands { None = 0, PastClose = 1, PastFar = 2, PastDistant = 4 }

public struct DistanceLimits { public float Close, Far, Distant; }

public struct UnitFacts
{
    public Side Side;
    public Kind Kind;
    public bool Threat, TerrainBlocked, UnknownPosition, GameMinimized, WrongWeapon, Crowded;
    /// <summary>Distance limits this unit is beyond, from <see cref="DeclutterRules.BandsFor"/>.</summary>
    public Bands Bands;
    public float Distance, ViewAngle;
}

public struct Limits
{
    public DistanceLimits Air, Surface;
    public float FocusAngle;
    public ThreatProtection Threats;
}

/// <summary>The decision logic, free of Unity types so it can be tested outside the game.</summary>
public static class DeclutterRules
{
    public static readonly int RuleCount = Enum.GetValues(typeof(Rule)).Length;
    private const float ReturnMargin = 0.95f;

    /// <summary>The rules of a built-in mode; Custom starts out as a copy of Standard.</summary>
    public static RuleSet ForMode(DeclutterMode mode) => mode switch
    {
        DeclutterMode.Light => new RuleSet
        {
            BeyondFar = DimEffect.DimLight, Distant = DimEffect.Dim,
            TerrainBlocked = TerrainEffect.Striped, UnknownPosition = UnknownEffect.Static
        },
        DeclutterMode.Standard or DeclutterMode.Custom => new RuleSet
        {
            BeyondClose = DimEffect.DimLight, BeyondFar = DimEffect.Dim, Distant = DimEffect.Hide,
            TerrainBlocked = TerrainEffect.Striped, UnknownPosition = UnknownEffect.Static,
            [Rule.WrongWeapon] = ShrinkEffect.Minimize,
            [Rule.Crowded] = ShrinkEffect.Minimize,
            [Rule.FriendlySurface] = ShrinkEffect.Minimize,
            [Rule.FriendlyBuildings] = ShrinkEffect.Hide,
            [Rule.FriendlyMissiles] = ShrinkEffect.Hide,
            [Rule.Neutral] = ShrinkEffect.Hide
        },
        DeclutterMode.Minimal => new RuleSet
        {
            BeyondClose = DimEffect.Dim, BeyondFar = DimEffect.DimHeavy, Distant = DimEffect.Hide,
            TerrainBlocked = TerrainEffect.Hide, UnknownPosition = UnknownEffect.Hide,
            [Rule.GameMinimized] = ShrinkEffect.Hide,
            [Rule.WrongWeapon] = ShrinkEffect.Pixel2x2,
            [Rule.Crowded] = ShrinkEffect.Hide,
            [Rule.FriendlySurface] = ShrinkEffect.Hide,
            [Rule.FriendlyBuildings] = ShrinkEffect.Hide,
            [Rule.FriendlyMissiles] = ShrinkEffect.Hide,
            [Rule.EnemyBuildings] = ShrinkEffect.Minimize,
            [Rule.Neutral] = ShrinkEffect.Hide
        },
        _ => new RuleSet()
    };

    /// <summary>Which distance limits the unit is beyond. A limit of 0 is switched off.</summary>
    public static Bands BandsFor(in UnitFacts u, in Limits limits)
    {
        DistanceLimits d = u.Kind == Kind.Aircraft || u.Kind == Kind.Missile ? limits.Air : limits.Surface;
        Bands previous = u.Bands, result = Bands.None;
        float distance = u.Distance;
        void Test(float limit, Bands band)
        {
            // Having gone past a limit, a unit has to come well inside it again, or it would flicker at the edge.
            if (limit > 0f && distance > ((previous & band) != 0 ? limit * ReturnMargin : limit)) result |= band;
        }
        Test(d.Close, Bands.PastClose);
        Test(d.Far, Bands.PastFar);
        Test(d.Distant, Bands.PastDistant);
        return result;
    }

    /// <summary>Close units are not dimmed by distance, and terrain can stripe but not hide them.</summary>
    public static bool IsClose(in UnitFacts u, in Limits limits) =>
        (u.Kind == Kind.Aircraft || u.Kind == Kind.Missile ? limits.Air : limits.Surface).Close > 0f && (u.Bands & Bands.PastClose) == 0;

    public static Look Decide(in UnitFacts u, RuleSet rules, in Limits limits)
    {
        var look = new Look();
        if (u.Threat && limits.Threats == ThreatProtection.Full) return look;
        bool keep = u.Threat && limits.Threats == ThreatProtection.NeverHidden;

        // Pattern: terrain, at any range. Where hiding is not allowed the pattern is shown instead.
        if (u.TerrainBlocked && rules.TerrainBlocked != TerrainEffect.Normal)
        {
            if (rules.TerrainBlocked == TerrainEffect.Hide && !keep && !IsClose(u, limits)) look.Hidden = true;
            else look.Striped = true;
        }
        // Static: position out of date.
        if (u.UnknownPosition && rules.UnknownPosition != UnknownEffect.Normal)
        {
            if (rules.UnknownPosition == UnknownEffect.Hide && !keep) look.Hidden = true;
            else look.Static = true;
        }
        if (keep) return look;

        // Opacity: distance. Only the furthest limit passed counts, so each band can be stronger or weaker than the last.
        DimEffect dim = (u.Bands & Bands.PastDistant) != 0 ? rules.Distant
            : (u.Bands & Bands.PastFar) != 0 ? rules.BeyondFar
            : (u.Bands & Bands.PastClose) != 0 ? rules.BeyondClose : DimEffect.Normal;
        if (dim == DimEffect.Hide) look.Hidden = true;
        else look.Dim = dim;

        // Size: everything else.
        ShrinkEffect shrink = ShrinkEffect.Normal;
        bool hide = false;
        void Apply(bool matches, Rule rule)
        {
            if (!matches) return;
            if (rules[rule] == ShrinkEffect.Hide) hide = true;
            else if (rules[rule] > shrink) shrink = rules[rule];
        }
        Apply(u.GameMinimized, Rule.GameMinimized);
        Apply(u.WrongWeapon, Rule.WrongWeapon);
        Apply(limits.FocusAngle > 0f && u.ViewAngle > limits.FocusAngle, Rule.OutsideFocus);
        Apply(u.Crowded, Rule.Crowded);
        switch (u.Side)
        {
            case Side.Friendly:
                Apply(u.Kind == Kind.Aircraft, Rule.FriendlyAircraft);
                Apply(u.Kind == Kind.Missile, Rule.FriendlyMissiles);
                Apply(u.Kind == Kind.Surface, Rule.FriendlySurface);
                Apply(u.Kind == Kind.Building, Rule.FriendlyBuildings);
                break;
            case Side.Enemy:
                Apply(u.Kind == Kind.Building, Rule.EnemyBuildings);
                break;
            default:
                Apply(true, Rule.Neutral);
                break;
        }
        look.Shrink = shrink;
        look.Hidden |= hide;
        return look;
    }

    /// <summary>Stripes per icon width that are baked in advance.</summary>
    public static readonly int[] StripeCounts = { 1, 2, 3, 4, 6 };

    /// <summary>
    /// Index into <see cref="StripeCounts"/> for an icon this many pixels wide: about one stripe per
    /// <paramref name="spacing"/> pixels, and at least two unless it is too small to resolve them.
    /// </summary>
    public static int StripeVariant(float pixels, float spacing)
    {
        if (pixels < 5f) return 0;
        float wanted = Math.Max(2f, pixels / Math.Max(1f, spacing));
        int best = 1;
        for (int i = 2; i < StripeCounts.Length; i++)
            if (Math.Abs(StripeCounts[i] - wanted) < Math.Abs(StripeCounts[best] - wanted)) best = i;
        return best;
    }

    /// <summary>Alpha multiplier for one pixel: 1 on the pattern, <paramref name="gap"/> between.</summary>
    /// <param name="offset">Scroll position in repeats; whole numbers all look the same, so 0 to 1 loops cleanly.</param>
    /// <param name="thickness">Share of each repeat that is solid.</param>
    public static float PatternAlpha(StripePattern pattern, int x, int y, int size, int count, float thickness, float gap, float offset = 0f)
    {
        bool Line(float position, float shift)
        {
            float phase = (position + 0.5f) / size * count + shift;
            return phase - (float)Math.Floor(phase) < thickness;
        }
        bool solid = pattern switch
        {
            StripePattern.DiagonalReversed => Line(y - x * 0.5f, offset),
            StripePattern.Horizontal => Line(y, offset),
            StripePattern.Vertical => Line(x, offset),
            // Two sets of lines cover more, so each is thinner to keep the same overall weight.
            StripePattern.CrossHatch => CrossLine(y + x * 0.5f, offset) || CrossLine(y - x * 0.5f, offset),
            StripePattern.Checker => Line(x, offset) == Line(y, 0f),
            // A shallow diagonal crosses every edge of the diamond (45 degrees) and aircraft triangle
            // (about 63); a line parallel to an edge would keep or erase that edge whole.
            _ => Line(y + x * 0.5f, offset)
        };
        return solid ? 1f : gap;

        bool CrossLine(float position, float shift)
        {
            float phase = (position + 0.5f) / size * count + shift;
            return phase - (float)Math.Floor(phase) < 1f - (float)Math.Sqrt(1f - thickness);
        }
    }

    /// <summary>Opacity multiplier for a pulsing icon: swings between 1 and 1 - <paramref name="depth"/>.</summary>
    public static float Pulse(float time, float perSecond, float depth) =>
        1f - depth * (0.5f - 0.5f * (float)Math.Cos(time * perSecond * 2.0 * Math.PI));

    public static bool Pulses(PulseTarget target, in Look look) => target switch
    {
        PulseTarget.Striped => look.Striped,
        PulseTarget.Static => look.Static,
        PulseTarget.Dimmed => look.Dim != DimEffect.Normal,
        PulseTarget.Pixels => look.IsPixel,
        PulseTarget.All => look.Striped || look.Static || look.Dim != DimEffect.Normal || look.Shrink != ShrinkEffect.Normal,
        _ => false
    };

    public static DimEffect Objectives(DeclutterMode mode, DimEffect custom) => mode switch
    {
        DeclutterMode.Minimal => DimEffect.Hide,
        DeclutterMode.Custom => custom,
        _ => DimEffect.Normal
    };

    /// <summary>Chunks across a HUD icon this many pixels wide. Small icons get fewer, or they would blur into dimming.</summary>
    public static int StaticCells(float pixels, int detail) =>
        Math.Min(detail, pixels < 5f ? 2 : pixels < 12f ? 3 : pixels < 24f ? 5 : detail);

    /// <summary>
    /// Cuts random square chunks out of an icon. The share cut is of what is actually drawn, not of the
    /// whole image, and varies by a third either way between frames: 0.15 gives 10 to 20%.
    /// </summary>
    /// <param name="detail">Chunks across the longer side.</param>
    public static byte[] ApplyStatic(byte[] alpha, int width, int height, int detail, float amount, int seed)
    {
        var random = new Random(seed * 7919 + 17);
        int cell = Math.Max(1, (Math.Max(width, height) + detail - 1) / detail);
        int columns = (width + cell - 1) / cell, rows = (height + cell - 1) / cell;
        var weight = new long[columns * rows];
        long total = 0;
        for (int i = 0; i < alpha.Length; i++)
        {
            weight[i / width / cell * columns + i % width / cell] += alpha[i];
            total += alpha[i];
        }
        var order = new int[weight.Length];
        for (int i = 0; i < order.Length; i++)
        {
            int j = random.Next(i + 1);
            order[i] = order[j];
            order[j] = i;
        }
        double target = total * amount * (0.7 + 0.5 * random.NextDouble()), most = total * amount * 4.0 / 3.0, hidden = 0;
        var cut = new bool[weight.Length];
        foreach (int c in order)
        {
            if (hidden >= target) break;
            if (weight[c] == 0 || hidden + weight[c] > most) continue;
            cut[c] = true;
            hidden += weight[c];
        }
        // On a tiny dot every chunk is over the limit; take one anyway, or it would show nothing.
        if (hidden == 0)
            foreach (int c in order)
                if (weight[c] > 0) { cut[c] = true; break; }
        var result = new byte[alpha.Length];
        for (int i = 0; i < alpha.Length; i++)
            result[i] = cut[i / width / cell * columns + i % width / cell] ? (byte)0 : alpha[i];
        return result;
    }

    /// <summary>Combines an icon's shape with a pattern; both are 0-255 per pixel.</summary>
    public static byte[] ApplyPattern(byte[] shape, byte[] pattern, int width, int height, StripeStyle style)
    {
        var result = new byte[shape.Length];
        bool[] outside = style == StripeStyle.Hatched ? FindOutside(shape, width, height) : null;
        if (outside != null)
        {
            // Dots and other solid icons have no inside to fill, so they are cut instead.
            int inside = 0, drawn = 0;
            for (int i = 0; i < shape.Length; i++)
                if (shape[i] >= EdgeLevel) drawn++;
                else if (!outside[i]) inside++;
            if (inside < drawn / 2) outside = null;
        }
        for (int i = 0; i < shape.Length; i++)
            result[i] = outside == null ? (byte)(shape[i] * pattern[i] / 255)
                : outside[i] ? shape[i] : Math.Max(shape[i], pattern[i]);
        return result;
    }

    private const byte EdgeLevel = 64;

    /// <summary>Everything reachable from the border without crossing the icon's lines.</summary>
    private static bool[] FindOutside(byte[] shape, int width, int height)
    {
        var outside = new bool[shape.Length];
        var open = new System.Collections.Generic.Stack<int>();
        void Visit(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            int i = y * width + x;
            if (outside[i] || shape[i] >= EdgeLevel) return;
            outside[i] = true;
            open.Push(i);
        }
        for (int x = 0; x < width; x++) { Visit(x, 0); Visit(x, height - 1); }
        for (int y = 0; y < height; y++) { Visit(0, y); Visit(width - 1, y); }
        while (open.Count > 0)
        {
            int i = open.Pop(), x = i % width, y = i / width;
            Visit(x - 1, y); Visit(x + 1, y); Visit(x, y - 1); Visit(x, y + 1);
        }
        return outside;
    }

    /// <summary>
    /// Stable Rewired action id from a name (FNV-1a), so bindings survive other mods being added or
    /// removed. Same scheme as ArcadeCam, where sequential ids were found to shuffle bindings.
    /// </summary>
    public static int StableActionId(string name)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in name) { hash ^= c; hash *= 16777619; }
            return 1000 + (int)(hash % 9000);
        }
    }
}
