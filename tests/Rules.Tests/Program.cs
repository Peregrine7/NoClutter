using System.Linq;
using System;
using HudDeclutter;

int passed = 0, failed = 0;
void Check(string name, object expected, object actual)
{
    if (Equals(expected, actual)) { passed++; return; }
    failed++;
    Console.WriteLine($"FAIL {name}: expected {expected}, got {actual}");
}
Limits L(ThreatProtection t = ThreatProtection.NeverHidden) => new() { Surface = new() { Close = 6000, Far = 12000, Distant = 20000 }, Air = new() { Close = 15000, Far = 35000, Distant = 60000 }, FocusAngle = 15, Threats = t };
UnitFacts At(UnitFacts u, float metres) { u.Distance = metres; u.Bands = Bands.None; u.Bands = DeclutterRules.BandsFor(u, L()); return u; }
UnitFacts Tank() => new() { Side = Side.Enemy, Kind = Kind.Surface, Distance = 5000 };
Look Run(UnitFacts u, DeclutterMode m, ThreatProtection t = ThreatProtection.NeverHidden) => DeclutterRules.Decide(u, DeclutterRules.ForMode(m), L(t));
var plain = new Look();

Check("near enemy untouched", plain, Run(Tank(), DeclutterMode.Standard));
var far = At(Tank(), 30000);
Check("far light", DimEffect.Dim, Run(far, DeclutterMode.Light).Dim);
Check("far standard", true, Run(far, DeclutterMode.Standard).Hidden);
Check("off", plain, Run(far, DeclutterMode.Off));
var jet = far; jet.Kind = Kind.Aircraft; jet = At(jet, 14000);
Check("air uses its own limit", plain, Run(jet, DeclutterMode.Standard));
Check("limit 0 disables", Bands.None, DeclutterRules.BandsFor(Tank() with { Distance = 30000 }, new Limits()));

var edge = Tank(); edge.Distance = 19500;
Check("inside limit", Bands.PastClose | Bands.PastFar, DeclutterRules.BandsFor(edge, L()));
edge.Bands = Bands.PastClose | Bands.PastFar | Bands.PastDistant;
Check("hysteresis holds", edge.Bands, DeclutterRules.BandsFor(edge, L()));
edge.Distance = 18900;
Check("hysteresis releases", Bands.PastClose | Bands.PastFar, DeclutterRules.BandsFor(edge, L()));

// The layers are independent: each cause changes its own part of the look and nothing else,
// for every combination of range, terrain, unknown position and the shrinking rules.
var ranges = new[] { (2f, DimEffect.Normal), (8f, DimEffect.DimLight), (15f, DimEffect.Dim), (25f, DimEffect.Hide) };
foreach (Kind kind in new[] { Kind.Surface, Kind.Aircraft })
    foreach (var (surfaceKm, dim) in ranges)
        for (int bits = 0; bits < 16; bits++)
        {
            float km = kind == Kind.Aircraft ? surfaceKm * 3 : surfaceKm; // Lands in the same band.
            var u = At(new UnitFacts { Side = Side.Enemy, Kind = kind }, km * 1000);
            u.TerrainBlocked = (bits & 1) != 0; u.UnknownPosition = (bits & 2) != 0; u.WrongWeapon = (bits & 4) != 0; u.GameMinimized = (bits & 8) != 0;
            string name = $"{kind} {km} km, {bits}";
            RuleSet rules = DeclutterRules.ForMode(DeclutterMode.Standard); rules[Rule.WrongWeapon] = ShrinkEffect.Minimize;
            Look look = DeclutterRules.Decide(u, rules, L());
            Check($"{name}: stripes mean terrain, at any range", u.TerrainBlocked, look.Striped);
            Check($"{name}: static means unknown", u.UnknownPosition, look.Static);
            Check($"{name}: opacity means range", dim == DimEffect.Hide ? DimEffect.Normal : dim, look.Dim);
            Check($"{name}: hidden by range only", dim == DimEffect.Hide, look.Hidden);
            Check($"{name}: size means the rest", u.WrongWeapon ? ShrinkEffect.Minimize : ShrinkEffect.Normal, look.Shrink);
        }
// All three at once, as asked for.
var all = At(Tank(), 15000); all.TerrainBlocked = all.UnknownPosition = true;
Check("dimmed + striped + static", new Look { Dim = DimEffect.Dim, Striped = true, Static = true }, Run(all, DeclutterMode.Standard));
// Minimal hides behind terrain, but close units stay on the HUD at full brightness, striped.
var hill = At(Tank(), 2000); hill.TerrainBlocked = true;
Check("minimal, close behind terrain", new Look { Striped = true }, Run(hill, DeclutterMode.Minimal));
Check("minimal, further behind terrain", true, Run(At(hill, 8000), DeclutterMode.Minimal).Hidden);
var noClose = L(); noClose.Surface.Close = 0;
Check("close band off: terrain can hide everywhere", true, DeclutterRules.Decide(hill, DeclutterRules.ForMode(DeclutterMode.Minimal), noClose).Hidden);
// Each band uses its own effect, even if a nearer band's is stronger.
Check("furthest band wins", DimEffect.DimLight, DeclutterRules.Decide(At(Tank(), 25000), new RuleSet { BeyondFar = DimEffect.DimHeavy, Distant = DimEffect.DimLight }, L()).Dim);
var pad = new UnitFacts { Side = Side.Friendly, Kind = Kind.Building, Distance = 3000 };
Check("helipad ignores the vehicle rule", plain, DeclutterRules.Decide(pad, new RuleSet { [Rule.FriendlySurface] = ShrinkEffect.Hide }, L()));

// Safety: a threat keeps full size and brightness in every mode, unless protection is switched off.
foreach (DeclutterMode m in Enum.GetValues<DeclutterMode>())
    for (int bits = 0; bits < 32; bits++)
    {
        var t = new UnitFacts { Side = Side.Enemy, Kind = (Kind)(bits % 4), Threat = true, Distance = 500000, Bands = Bands.PastClose | Bands.PastFar | Bands.PastDistant, ViewAngle = 90,
            TerrainBlocked = (bits & 1) != 0, UnknownPosition = (bits & 2) != 0, GameMinimized = (bits & 4) != 0, WrongWeapon = (bits & 8) != 0, Crowded = (bits & 16) != 0 };
        bool on = m != DeclutterMode.Off;
        Check($"threat {m}/{bits}", new Look { Striped = on && t.TerrainBlocked, Static = on && t.UnknownPosition }, Run(t, m));
        Check($"threat full {m}/{bits}", plain, Run(t, m, ThreatProtection.Full));
    }
far.Threat = true;
Check("protection off", true, Run(far, DeclutterMode.Standard, ThreatProtection.None).Hidden);

// Enemy missiles judged by heading: only those facing the player in plain view are kept, in every mode and with any protection.
foreach (DeclutterMode m in Enum.GetValues<DeclutterMode>())
    foreach (ThreatProtection protection in Enum.GetValues<ThreatProtection>())
        for (int bits = 0; bits < 32; bits++)
        {
            var t = new UnitFacts { Side = Side.Enemy, Kind = Kind.Missile, Threat = true, Distance = 500000, Bands = Bands.PastClose | Bands.PastFar | Bands.PastDistant, ViewAngle = 90,
                HeadingAtPlayer = (bits & 1) != 0, TerrainBlocked = (bits & 2) != 0, UnknownPosition = (bits & 4) != 0, GameMinimized = (bits & 8) != 0, Crowded = (bits & 16) != 0 };
            var filter = L(); filter.Threats = protection; filter.OnlyApproachingMissiles = true;
            filter.OtherMissilesSize = ShrinkEffect.Hide;
            Look seen = DeclutterRules.Decide(t, DeclutterRules.ForMode(m), filter);
            bool approaching = t.HeadingAtPlayer && !t.TerrainBlocked;
            Check($"missile filter {m}/{protection}/{bits} hides", !approaching, seen.Hidden);
            if (approaching) Check($"missile filter {m}/{protection}/{bits} keeps", new Look { Static = seen.Static }, seen);
            foreach (var other in new[] { t with { Kind = Kind.Aircraft }, t with { Side = Side.Friendly }, t with { Side = Side.Neutral } })
            {
                var without = L(); without.Threats = protection;
                Check($"missile filter {m}/{protection}/{bits} leaves {other.Side} {other.Kind}", DeclutterRules.Decide(other, DeclutterRules.ForMode(m), without), DeclutterRules.Decide(other, DeclutterRules.ForMode(m), filter));
            }
        }
var away = new UnitFacts { Side = Side.Enemy, Kind = Kind.Missile, Threat = true, Distance = 3000 };
var others = L(); others.OnlyApproachingMissiles = true; others.OtherMissilesSize = ShrinkEffect.Pixel2x2; others.OtherMissilesDim = DimEffect.Dim;
Check("other missiles: size and dimming", new Look { Shrink = ShrinkEffect.Pixel2x2, Dim = DimEffect.Dim }, DeclutterRules.Decide(away, new RuleSet(), others));
Check("other missiles: stronger distance dimming wins", DimEffect.DimHeavy, DeclutterRules.Decide(away with { Bands = Bands.PastClose }, new RuleSet { BeyondClose = DimEffect.DimHeavy }, others).Dim);
Check("other missiles: weaker distance dimming loses", DimEffect.Dim, DeclutterRules.Decide(away with { Bands = Bands.PastClose }, new RuleSet { BeyondClose = DimEffect.DimLight }, others).Dim);
Check("heading limit", (true, false, true, false), (DeclutterRules.IsHeadingAt(45, 45, false), DeclutterRules.IsHeadingAt(46, 45, false), DeclutterRules.IsHeadingAt(49, 45, true), DeclutterRules.IsHeadingAt(51, 45, true)));

// Every rule, on its own, can hide a unit it describes and leaves an ordinary enemy alone.
void Hides(string name, RuleSet rules, UnitFacts u)
{
    Check($"{name} matches", true, DeclutterRules.Decide(u, rules, L()).Hidden);
    Check($"{name} spares others", plain, DeclutterRules.Decide(Tank(), rules, L()));
}
Hides("BeyondClose", new RuleSet { BeyondClose = DimEffect.Hide }, At(Tank(), 6001));
Hides("BeyondFar", new RuleSet { BeyondFar = DimEffect.Hide }, At(Tank(), 12001));
Hides("Distant", new RuleSet { Distant = DimEffect.Hide }, At(Tank(), 20001));
Hides("TerrainBlocked", new RuleSet { TerrainBlocked = TerrainEffect.Hide }, At(Tank(), 6001) with { TerrainBlocked = true });
Hides("UnknownPosition", new RuleSet { UnknownPosition = UnknownEffect.Hide }, Tank() with { UnknownPosition = true });
foreach (Rule r in Enum.GetValues<Rule>())
{
    var u = Tank();
    switch (r)
    {
        case Rule.GameMinimized: u.GameMinimized = true; break;
        case Rule.WrongWeapon: u.WrongWeapon = true; break;
        case Rule.OutsideFocus: u.ViewAngle = 16; break;
        case Rule.Crowded: u.Crowded = true; break;
        case Rule.FriendlyAircraft: u.Side = Side.Friendly; u.Kind = Kind.Aircraft; break;
        case Rule.FriendlySurface: u.Side = Side.Friendly; break;
        case Rule.FriendlyBuildings: u.Side = Side.Friendly; u.Kind = Kind.Building; break;
        case Rule.FriendlyMissiles: u.Side = Side.Friendly; u.Kind = Kind.Missile; break;
        case Rule.EnemyBuildings: u.Kind = Kind.Building; break;
        case Rule.Neutral: u.Side = Side.Neutral; break;
    }
    Hides(r.ToString(), new RuleSet { [r] = ShrinkEffect.Hide }, u);
}
var strongest = Tank(); strongest.WrongWeapon = strongest.Crowded = true;
Check("strongest size rule wins", ShrinkEffect.Pixel1x1, DeclutterRules.Decide(strongest, new RuleSet { [Rule.WrongWeapon] = ShrinkEffect.Pixel1x1, [Rule.Crowded] = ShrinkEffect.Minimize }, L()).Shrink);

foreach (StripePattern p in Enum.GetValues<StripePattern>())
    foreach (int count in DeclutterRules.StripeCounts)
    {
        int solid = 0;
        for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
            if (DeclutterRules.PatternAlpha(p, x, y, 128, count, 0.5f, 0.1f) == 1f) solid++;
        // Both solid and gap must be well represented, or the pattern would not be visible.
        Check($"{p} x{count} is about half solid ({solid / 16384f:P0})", true, solid > 16384 * 0.4 && solid < 16384 * 0.6);
    }
// A diamond outline like the enemy icons, and a solid dot, through every pattern and style.
var diamond = new byte[128 * 128]; var disc = new byte[128 * 128];
for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
{
    float dx = x - 63.5f, dy = y - 63.5f, d = Math.Abs(dx) + Math.Abs(dy);
    diamond[y * 128 + x] = (byte)(d > 55 && d < 61 ? 255 : 0);
    disc[y * 128 + x] = (byte)(dx * dx + dy * dy < 2500 ? 255 : 0);
}
foreach (StripePattern p in Enum.GetValues<StripePattern>())
{
    var pattern = new byte[128 * 128];
    for (int i = 0; i < pattern.Length; i++) pattern[i] = (byte)(255 * DeclutterRules.PatternAlpha(p, i % 128, i / 128, 128, 3, 0.5f, 0f));
    var dashed = DeclutterRules.ApplyPattern(diamond, pattern, 128, 128, StripeStyle.Dashed);
    // Every edge has to be broken up, neither whole nor missing.
    for (int side = 0; side < 4; side++)
    {
        int lit = 0, total = 0;
        for (int i = 0; i < pattern.Length; i++)
            if (diamond[i] > 0 && (i % 128 < 64 ? 0 : 1) + (i / 128 < 64 ? 0 : 2) == side) { total++; if (dashed[i] > 0) lit++; }
        Check($"{p} dashes diamond edge {side} ({100 * lit / total}%)", true, lit > total * 0.2 && lit < total * 0.8);
    }
    // The aircraft triangle's two long edges; a stripe must not run along either.
    if (p != StripePattern.Checker)
        foreach (int slope in new[] { -1, 1 })
        {
            int lit = 0, total = 0;
            for (int y = 32; y < 96; y++)
            {
                int x = 64 + slope * (96 - y) / 2;
                total++; if (pattern[y * 128 + x] > 0) lit++;
            }
            Check($"{p} dashes triangle edge {slope} ({100 * lit / total}%)", true, lit > total * 0.2 && lit < total * 0.8);
        }
    var hatched = DeclutterRules.ApplyPattern(diamond, pattern, 128, 128, StripeStyle.Hatched);
    int leaks = 0, broken = 0, fill = 0;
    for (int i = 0; i < pattern.Length; i++)
    {
        float d = Math.Abs(i % 128 - 63.5f) + Math.Abs(i / 128 - 63.5f);
        if (d >= 61 && hatched[i] != 0) leaks++;
        if (diamond[i] > 0 && hatched[i] != 255) broken++;
        if (d < 55 && hatched[i] > 0) fill++;
    }
    Check($"{p} hatch stays inside", 0, leaks);
    Check($"{p} hatch keeps outline", 0, broken);
    Check($"{p} hatch fills", true, fill > 1500);
    Check($"{p} dot is striped even when hatched", true, DeclutterRules.ApplyPattern(disc, pattern, 128, 128, StripeStyle.Dashed).AsSpan().SequenceEqual(DeclutterRules.ApplyPattern(disc, pattern, 128, 128, StripeStyle.Hatched)));
}
// Thin cuts on locked icons: every edge is cut, but most of it stays.
foreach (StripePattern p in Enum.GetValues<StripePattern>())
{
    var pattern = new byte[128 * 128];
    for (int i = 0; i < pattern.Length; i++) pattern[i] = (byte)(255 * DeclutterRules.PatternAlpha(DeclutterRules.ForCuts(p), i % 128, i / 128, 128, 3, 0.8f, 0f));
    var cut = DeclutterRules.ApplyPattern(diamond, pattern, 128, 128, StripeStyle.Dashed);
    for (int side = 0; side < 4; side++)
    {
        int lit = 0, total = 0;
        for (int i = 0; i < pattern.Length; i++)
            if (diamond[i] > 0 && (i % 128 < 64 ? 0 : 1) + (i / 128 < 64 ? 0 : 2) == side) { total++; if (cut[i] > 0) lit++; }
        Check($"{p} cuts diamond edge {side} lightly ({100 * lit / total}% left)", true, lit > total * 0.6 && lit < total * 0.95);
    }
}
// Scrolling: every frame keeps a visible pattern, each differs from the last, and the loop closes.
foreach (StripePattern p in Enum.GetValues<StripePattern>())
    foreach (int count in DeclutterRules.StripeCounts)
    {
        bool Lit(int i, float o) => DeclutterRules.PatternAlpha(p, i % 128, i / 128, 128, count, 0.5f, 0f, o) > 0.5f;
        int seam = 0;
        for (int i = 0; i < 16384; i++) if (Lit(i, 0f) != Lit(i, 1f)) seam++;
        Check($"{p} x{count} loop closes", true, seam < 16384 * 0.01);
        for (int f = 0; f < 8; f++)
        {
            int solid = 0, changed = 0;
            for (int i = 0; i < 16384; i++) { if (Lit(i, f / 8f)) solid++; if (Lit(i, f / 8f) != Lit(i, (f + 1) / 8f)) changed++; }
            Check($"{p} x{count} frame {f} visible", true, solid > 16384 * 0.3 && solid < 16384 * 0.7);
            Check($"{p} x{count} frame {f} moves", true, changed > 16384 * 0.05);
        }
    }
for (float time = 0; time < 5; time += 0.01f)
{
    float pulse = DeclutterRules.Pulse(time, 0.5f, 0.6f);
    Check("pulse stays in range", true, pulse >= 0.399f && pulse <= 1.001f);
}
foreach (PulseTarget target in Enum.GetValues<PulseTarget>()) Check($"{target} never pulses normal icons", false, DeclutterRules.Pulses(target, plain));
// Static on map icons: 10 to 20% of what is drawn goes missing, in chunks, and it keeps changing.
var wide = new byte[64 * 20]; Array.Fill(wide, (byte)255);
var small = new byte[64 * 64]; for (int i = 0; i < small.Length; i++) small[i] = diamond[i / 64 * 2 * 128 + i % 64 * 2];
foreach (var (name, shape, w, h) in new[] { ("outline", diamond, 128, 128), ("dot", disc, 128, 128), ("small outline", small, 64, 64), ("wide building", wide, 64, 20) })
    foreach (int detail in new[] { 8, 24 })
    {
        byte[] last = null;
        for (int frame = 0; frame < 8; frame++)
        {
            byte[] now = DeclutterRules.ApplyStatic(shape, w, h, detail, 0.15f, frame);
            double before = shape.Sum(v => (double)v), share = 1 - now.Sum(v => (double)v) / before;
            Check($"static {name} x{detail} frame {frame} hides {share:P0}", true, share > 0.095 && share < 0.201);
            Check($"static {name} x{detail} frame {frame} only removes", true, now.Zip(shape).All(p => p.First == 0 || p.First == p.Second));
            Check($"static {name} x{detail} frame {frame} changes", false, last != null && now.AsSpan().SequenceEqual(last));
            last = now;
        }
    }
foreach (var (name, w, h) in new[] { ("square", 64, 64), ("wide", 64, 23), ("tiny", 5, 7) })
    foreach (int detail in new[] { 2, 5, 8, 24 })
        for (int frame = 0; frame < 8; frame++)
        {
            byte[] icon = Enumerable.Range(0, w * h).Select(i => (byte)(i % w < w / 2 ? 0 : i % 3 == 0 ? 10 : 255)).ToArray();
            bool[] everywhere = Enumerable.Repeat(true, w * h).ToArray();
            byte[] noisy = DeclutterRules.AddNoise(icon, everywhere, w, h, detail, 26, frame);
            Check($"noise {name} x{detail} frame {frame} only adds, faintly", true, noisy.Zip(icon).All(p => p.First == p.Second || p.First == 26 && p.Second < 26));
            double share = DeclutterRules.AddNoise(new byte[w * h], everywhere, w, h, detail, 26, frame).Count(v => v == 26) / (double)(w * h);
            Check($"noise {name} x{detail} frame {frame} covers some ({share:P0})", true, share > 0.02 && share < 0.9);
            if (name != "tiny" && detail >= 5) Check($"noise {name} x{detail} frame {frame} changes", false, noisy.AsSpan().SequenceEqual(DeclutterRules.AddNoise(icon, everywhere, w, h, detail, 26, frame + 1)));
        }
// On an outline icon, noise fills the inside and spills over the edge by less than a square.
bool[] filled = DeclutterRules.Silhouette(diamond, 128, 128);
Check("silhouette covers the inside, not the corners", (true, false), (filled[64 * 128 + 64], filled[0]));
foreach (int detail in new[] { 5, 8, 16 })
    for (int frame = 0; frame < 8; frame++)
    {
        byte[] noise = DeclutterRules.AddNoise(new byte[128 * 128], filled, 128, 128, detail, 26, frame);
        int inside = 0; float furthest = 0;
        for (int i = 0; i < noise.Length; i++)
        {
            if (noise[i] == 0) continue;
            if (filled[i]) inside++;
            furthest = Math.Max(furthest, (Math.Abs(i % 128 - 63.5f) + Math.Abs(i / 128 - 63.5f) - 61) / MathF.Sqrt(2));
        }
        Check($"noise x{detail} frame {frame} stays near the shape ({furthest:0} px out)", true, furthest < MathF.Ceiling(128f / detail) * MathF.Sqrt(2));
        Check($"noise x{detail} frame {frame} fills some of the inside", true, inside > filled.Count(f => f) * 0.15);
    }
Check("nothing drawn, no noise", 0, DeclutterRules.AddNoise(new byte[64], DeclutterRules.Silhouette(new byte[64], 8, 8), 8, 8, 8, 26, 1).Sum(v => v));
if (args.Length > 0)
{
    // A picture to look at: the shapes with static and noise, as a PGM, noise drawn stronger so it shows.
    var triangle = new byte[128 * 128];
    for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++) { float slope = (110 - y) * 0.5f - Math.Abs(x - 63.5f); triangle[y * 128 + x] = (byte)(y >= 14 && (slope is > 0 and < 5 || y < 19 && slope > 0) ? 255 : 0); }
    var picture = new byte[3 * 128 * 4 * 128];
    var shapes = new[] { diamond, disc, triangle };
    for (int row = 0; row < 3; row++) for (int f = 0; f < 4; f++)
    {
        byte[] drawn = DeclutterRules.AddNoise(DeclutterRules.ApplyStatic(shapes[row], 128, 128, 8, 0.21f, f), DeclutterRules.Silhouette(shapes[row], 128, 128), 128, 128, 8, 80, f);
        for (int i = 0; i < drawn.Length; i++) picture[(row * 128 + i / 128) * 512 + f * 128 + i % 128] = drawn[i];
    }
    System.IO.File.WriteAllBytes(args[0], System.Text.Encoding.ASCII.GetBytes("P5 512 384 255\n").Concat(picture).ToArray());
}
Check("no noise at 0", 0, DeclutterRules.AddNoise(new byte[64], new bool[64], 8, 8, 8, 0, 1).Sum(v => v));
// What the marker shader makes of the brightness must be the opacity asked for.
foreach (float opacity in new[] { 0.01f, 0.1f, 0.3f, 0.5f })
{
    double b = DeclutterRules.BrightnessFor(opacity) / 255.0, seen = (Math.Pow((b + 0.055) / 1.055, 2.4) - 0.02) * 1.136364;
    Check($"brightness for {opacity} reads as {seen:0.000}", true, Math.Abs(seen - opacity) < 0.004);
}
Check("static on an empty icon", 0, DeclutterRules.ApplyStatic(new byte[64], 8, 8, 8, 0.15f, 1).Sum(v => v));
foreach (DeclutterMode mode in Enum.GetValues<DeclutterMode>())
{
    foreach (DimEffect effect in Enum.GetValues<DimEffect>())
        Check($"{mode} objectives with custom {effect}", mode is DeclutterMode.Minimal or DeclutterMode.Standard ? DimEffect.Hide : mode == DeclutterMode.Custom ? effect : DimEffect.Normal, DeclutterRules.Objectives(mode, effect));
}
int Stripes(float px) => DeclutterRules.StripeCounts[DeclutterRules.StripeVariant(px, 9f)];
Check("tiny friendly dot", 1, Stripes(3));
Check("enemy dot", 2, Stripes(6));
Check("1080p icon", 3, Stripes(30));
Check("4K icon", 6, Stripes(60));
for (float px = 12; px < 200; px++) Check($"lines stay at least 2 px wide at {px}", true, px / Stripes(px) / 2 >= 2f);
// Static on tiny HUD dots: something always goes missing, but never the whole dot.
foreach (float px in new[] { 3f, 6f, 9f, 20f, 44f })
    for (int frame = 0; frame < 8; frame++)
    {
        long before = disc.Sum(v => (long)v), after = DeclutterRules.ApplyStatic(disc, 128, 128, DeclutterRules.StaticCells(px, 8), 0.15f, frame).Sum(v => (long)v);
        Check($"static shows on a {px} px dot, frame {frame} ({1 - (double)after / before:P0})", true, after < before * 0.97 && after > before * 0.7);
    }
Check("action ids differ", true, DeclutterRules.StableActionId("HudDeclutter_CycleMode") != DeclutterRules.StableActionId("HudDeclutter_Peek"));
var custom = DeclutterRules.ForMode(DeclutterMode.Custom); var standard = DeclutterRules.ForMode(DeclutterMode.Standard);
Check("custom starts as standard", true, custom.Shrink.AsSpan().SequenceEqual(standard.Shrink) && custom.Distant == standard.Distant && custom.TerrainBlocked == standard.TerrainBlocked);
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
