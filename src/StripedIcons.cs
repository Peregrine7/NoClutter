using System.Collections.Generic;
using UnityEngine;

namespace HudDeclutter;

/// <summary>
/// Copies of the game's icons with stripes, static or both, made at runtime so no custom shader or asset bundle is needed.
///
/// Every icon is baked with several stripe counts and the one that suits its on-screen size is used.
/// With a single count, lines on a small icon come out a pixel or two wide and the HUD's filtering and
/// glow blur them into plain dimming.
///
/// Static never repeats in a useful way, so on the 3D HUD it is not baked: spare atlas slices are
/// handed out to the icons that need it and redrawn as it changes.
/// </summary>
internal static class StripedIcons
{
    private const int MaxCanvasSize = 128, MaxStaticSize = 64; // Static has many more frames to keep.
    private const int Frames = 8, BuildsPerUpdate = 2;
    private static readonly Dictionary<CanvasKey, Sprite> CanvasSprites = new Dictionary<CanvasKey, Sprite>();
    private static readonly Dictionary<(Sprite, int), Shape> CanvasShapes = new Dictionary<(Sprite, int), Shape>();
    private static readonly Dictionary<int, Animation> Animations = new Dictionary<int, Animation>();
    private static readonly List<int> Unused = new List<int>();
    private static int _frame, _buildsLeft;
    private static bool _loggedStripes, _loggedStatic;

    private const int SlotCount = 64, SlotDrawsPerUpdate = 2;
    private static readonly Dictionary<SlotKey, Slot> Slots = new Dictionary<SlotKey, Slot>();
    private static readonly Dictionary<(int, int), byte[]> SlotPatterns = new Dictionary<(int, int), byte[]>();
    private static readonly Dictionary<int, bool[]> Silhouettes = new Dictionary<int, bool[]>(); // By atlas slice.
    private static Texture2D _scratch;

    /// <param name="Variant">Index into the stripe counts, plus their number for thin cuts, or -1 for neither.</param>
    /// <param name="Cells">Static chunks across the icon, or 0 for no static.</param>
    private readonly record struct CanvasKey(Sprite Source, int Variant, int Scroll, int Cells, int Static);
    private readonly record struct SlotKey(int Icon, int Variant, int Cells);

    private sealed class Slot { public int Slice, Step = -1; public bool Drawn; public float LastUsed, LastDrawn; }

    private sealed class Shape { public byte[] Coverage; public bool[] Silhouette; public int Width, Height; public bool Opaque; public float PixelsPerUnit; }

    /// <summary>Scroll frames for one atlas slice. Built once, then playing them is only a GPU copy.</summary>
    private sealed class Animation
    {
        public readonly Texture2D[] Textures = new Texture2D[Frames];
        public int Shown = -1;
        public float LastUsed;
    }
    private static Texture2DArray _atlas;
    private static byte[][] _coverage; // Shape of each original icon, kept so the pattern can change in flight.
    private static Sprite _solid;
    private static float _rebuildAt = float.PositiveInfinity;

    private static int Originals => _coverage?.Length ?? 0;

    /// <summary>A fully filled square, for pixel dots. -1 if the atlas could not be extended.</summary>
    internal static int SolidSlice => _coverage == null ? -1 : Originals * (DeclutterRules.StripeCounts.Length + 1);

    /// <summary>The altered twin of an atlas slice, or the slice itself if the atlas could not be extended.</summary>
    internal static int ForAtlas(int slice, float pixels, bool striped, bool cut, bool withStatic)
    {
        if (slice >= Originals) return slice;
        // Only locked units get cuts, so there are too few to be worth baking into the atlas.
        if (withStatic || cut)
        {
            Slot slot = FindSlot(new SlotKey(slice, Variant(pixels, striped, cut), withStatic ? DeclutterRules.StaticCells(pixels, Plugin.MapStaticDetail.Value) : 0));
            if (slot != null && slot.Drawn) return slot.Slice;
        }
        return striped ? Striped(slice, pixels) : slice;
    }

    /// <summary>Null if every spare slice is in use, which leaves the icon without its static.</summary>
    private static Slot FindSlot(SlotKey key)
    {
        float now = Time.unscaledTime;
        if (!Slots.TryGetValue(key, out Slot slot))
        {
            int slice = SolidSlice + 1 + Slots.Count;
            if (Slots.Count >= SlotCount)
            {
                SlotKey oldest = default;
                float used = now - 1f; // Anything newer may still be on screen.
                bool found = false;
                foreach (KeyValuePair<SlotKey, Slot> pair in Slots)
                    if (pair.Value.LastUsed < used) { used = pair.Value.LastUsed; oldest = pair.Key; found = true; }
                if (!found) return null;
                slice = Slots[oldest].Slice;
                Slots.Remove(oldest);
            }
            Slots[key] = slot = new Slot { Slice = slice };
        }
        slot.LastUsed = now;
        return slot;
    }

    private static int Striped(int slice, float pixels)
    {
        int striped = Originals * (1 + Variant(pixels)) + slice;
        if (Plugin.StripeScrollSpeed.Value > 0f)
        {
            if (!Animations.TryGetValue(striped, out Animation animation)) Animations[striped] = animation = new Animation();
            animation.LastUsed = Time.unscaledTime;
        }
        return striped;
    }

    private static int Variant(float pixels) => DeclutterRules.StripeVariant(pixels, Plugin.StripeSpacing.Value);

    private static int Variant(float pixels, bool striped, bool cut) =>
        striped ? Variant(pixels) : cut ? Variant(pixels) + DeclutterRules.StripeCounts.Length : -1;

    /// <summary>Stripes or cuts an icon's shape.</summary>
    private static byte[] ApplyVariant(byte[] shape, int width, int height, int variant, byte[] pattern) =>
        // Cuts are taken out of the lines whatever the style: hatching would nearly fill the icon.
        DeclutterRules.ApplyPattern(shape, pattern, width, height, variant < DeclutterRules.StripeCounts.Length ? Plugin.Style.Value : StripeStyle.Dashed);

    private static byte[] VariantPattern(int width, int height, int variant, int frame)
    {
        int counts = DeclutterRules.StripeCounts.Length;
        return variant < counts
            ? Pattern(width, height, DeclutterRules.StripeCounts[variant], frame)
            : Pattern(width, height, DeclutterRules.StripeCounts[variant - counts], frame, 1f - Plugin.LockedCutSize.Value);
    }

    /// <summary>
    /// Replaces the atlas with a deeper one: the originals at their old indices, then one full set per
    /// stripe count, then the solid square, then the spare slices.
    /// </summary>
    internal static void ExtendAtlas(ref Texture2DArray atlas)
    {
        _coverage = null;
        _atlas = null;
        ClearAnimations();
        Slots.Clear();
        Silhouettes.Clear();
        if (atlas == null) return;
        int size = atlas.width, count = atlas.depth, mips = atlas.mipmapCount;
        int depth = count * (DeclutterRules.StripeCounts.Length + 1) + 1 + SlotCount;
        if (depth > SystemInfo.maxTextureArraySlices)
        {
            Plugin.Logger.LogWarning($"{depth} icon slices needed, too many for this GPU; no stripes or static on the 3D HUD");
            return;
        }

        var extended = new Texture2DArray(size, size, depth, TextureFormat.RGBA32, mips > 1)
        {
            name = atlas.name + "_Declutter", filterMode = atlas.filterMode, wrapMode = atlas.wrapMode
        };
        extended.Apply(false, true); // GPU only, like the game's own.

        // Linear throughout, matching how the game fills the atlas: raw bytes in, raw bytes out.
        RenderTexture rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var copy = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
        RenderTexture previous = RenderTexture.active;
        var coverage = new byte[count][];
        try
        {
            for (int slice = 0; slice < count; slice++)
            {
                for (int mip = 0; mip < mips; mip++) Graphics.CopyTexture(atlas, slice, mip, extended, slice, mip);
                Graphics.CopyTexture(atlas, slice, 0, rt, 0, 0);
                RenderTexture.active = rt;
                copy.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                coverage[slice] = ReadCoverage(copy.GetPixels32());
            }
            _coverage = coverage;
            BakePatterns(extended);
        }
        catch
        {
            _coverage = null;
            Object.Destroy(extended);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            Object.Destroy(copy);
        }

        Object.Destroy(atlas);
        atlas = _atlas = extended;
        Plugin.Logger.LogInfo($"Added {depth - count} altered icons to the 3D HUD atlas");
    }

    /// <summary>
    /// The icon shape as the 3D HUD's marker shader sees it: alpha, except that opaque pixels are
    /// judged by brightness. Nearly all the game's icons are opaque with the shape on black, so changing
    /// only their alpha makes the shader lose the shape.
    /// </summary>
    private static byte[] ReadCoverage(Color32[] pixels)
    {
        var result = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            Color32 p = pixels[i];
            if (p.a < 253) { result[i] = p.a; continue; }
            float brightness = Mathf.GammaToLinearSpace(Mathf.Max(p.r, Mathf.Max(p.g, p.b)) / 255f);
            result[i] = (byte)(Mathf.Clamp01((brightness - 0.02f) * 1.136364f) * 255f);
        }
        return result;
    }

    private static void BakePatterns(Texture2DArray target)
    {
        int size = target.width, mips = target.mipmapCount;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, mips > 1, true);
        var pixels = new Color32[size * size];
        void Upload(int slice)
        {
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            for (int mip = 0; mip < mips; mip++) Graphics.CopyTexture(texture, 0, mip, target, slice, mip);
        }
        try
        {
            for (int variant = 0; variant < DeclutterRules.StripeCounts.Length; variant++)
            {
                byte[] pattern = Pattern(size, size, DeclutterRules.StripeCounts[variant]);
                for (int icon = 0; icon < _coverage.Length; icon++)
                {
                    byte[] alpha = DeclutterRules.ApplyPattern(_coverage[icon], pattern, size, size, Plugin.Style.Value);
                    for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, alpha[i]);
                    Upload(_coverage.Length * (variant + 1) + icon);
                }
            }
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 255);
            Upload(_coverage.Length * (DeclutterRules.StripeCounts.Length + 1));
        }
        finally { Object.Destroy(texture); }
    }

    private static byte[] Pattern(int width, int height, int count, int frame = 0, float? solid = null)
    {
        var result = new byte[width * height];
        int size = Mathf.Max(width, height);
        StripePattern kind = solid.HasValue ? DeclutterRules.ForCuts(Plugin.Pattern.Value) : Plugin.Pattern.Value;
        float thickness = solid ?? Plugin.StripeThickness.Value, gap = Plugin.StripeGapOpacity.Value;
        for (int i = 0; i < result.Length; i++)
            result[i] = (byte)(255f * DeclutterRules.PatternAlpha(kind, i % width, i / width, size, count, thickness, gap, (float)frame / Frames));
        return result;
    }

    /// <summary>Rebaking takes a moment, so wait until a slider has stopped moving.</summary>
    internal static void QueueRebuild() => _rebuildAt = Time.unscaledTime + 0.4f;

    internal static void Poll()
    {
        if (Time.unscaledTime >= _rebuildAt)
        {
            _rebuildAt = float.PositiveInfinity;
            ClearCanvasSprites();
            ClearAnimations();
            SlotPatterns.Clear();
            foreach (Slot slot in Slots.Values) slot.Step = -1;
            if (_atlas != null && _coverage != null) BakePatterns(_atlas);
        }

        _buildsLeft = BuildsPerUpdate; // New frames are spread out so none of this causes a hitch.
        float speed = Plugin.StripeScrollSpeed.Value;
        _frame = speed > 0f ? (int)(Time.time * speed * Frames % Frames) : 0;
        if (_atlas != null && _coverage != null)
        {
            Animate();
            DrawSlots();
        }
    }

    private static float StaticTime => Time.time * Plugin.MapStaticSpeed.Value;

    /// <summary>Redraws the most out-of-date slices, a few per frame. With many in use, static changes more slowly.</summary>
    private static void DrawSlots()
    {
        int staticStep = (int)StaticTime;
        for (int n = 0; n < SlotDrawsPerUpdate; n++)
        {
            SlotKey key = default;
            Slot next = null;
            int nextStep = 0;
            foreach (KeyValuePair<SlotKey, Slot> pair in Slots)
            {
                Slot slot = pair.Value;
                int step = pair.Key.Cells > 0 ? staticStep : _frame;
                if (slot.Step == step || Time.unscaledTime - slot.LastUsed > 0.5f || (next != null && slot.LastDrawn >= next.LastDrawn)) continue;
                key = pair.Key;
                next = slot;
                nextStep = step;
            }
            if (next == null) return;
            DrawSlot(key, next, nextStep);
        }
    }

    private static void DrawSlot(SlotKey key, Slot slot, int step)
    {
        int size = _atlas.width;
        byte[] alpha = _coverage[key.Icon];
        if (!Silhouettes.TryGetValue(key.Icon, out bool[] silhouette))
            Silhouettes[key.Icon] = silhouette = DeclutterRules.Silhouette(alpha, size, size);
        if (key.Variant >= 0)
        {
            if (!SlotPatterns.TryGetValue((key.Variant, _frame), out byte[] pattern))
                SlotPatterns[(key.Variant, _frame)] = pattern = VariantPattern(size, size, key.Variant, _frame);
            alpha = ApplyVariant(alpha, size, size, key.Variant, pattern);
        }
        if (key.Cells > 0)
        {
            alpha = DeclutterRules.ApplyStatic(alpha, size, size, key.Cells, Plugin.MapStaticAmount.Value, step + key.Icon * 31);
            alpha = DeclutterRules.AddNoise(alpha, silhouette, size, size, key.Cells, NoiseLevel(false), step + key.Icon * 31);
        }
        var pixels = new Color32[alpha.Length];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, alpha[i]);
        if (_scratch == null) _scratch = new Texture2D(size, size, TextureFormat.RGBA32, _atlas.mipmapCount > 1, true);
        _scratch.SetPixels32(pixels);
        _scratch.Apply(true, false);
        for (int mip = 0; mip < _atlas.mipmapCount; mip++) Graphics.CopyTexture(_scratch, 0, mip, _atlas, slot.Slice, mip);
        slot.Step = step;
        slot.LastDrawn = Time.unscaledTime;
        slot.Drawn = true;
    }

    private static void Animate()
    {
        Unused.Clear();
        foreach (KeyValuePair<int, Animation> pair in Animations)
        {
            Animation animation = pair.Value;
            float idle = Time.unscaledTime - animation.LastUsed;
            if (idle > 30f) Unused.Add(pair.Key);
            // Once scrolling is switched off, put the still image (frame 0) back.
            bool active = idle < 0.5f || (Plugin.StripeScrollSpeed.Value <= 0f && animation.Shown > 0);
            if (!active || animation.Shown == _frame) continue;
            Texture2D texture = animation.Textures[_frame];
            if (texture == null)
            {
                if (_buildsLeft-- <= 0) continue; // Keeps the previous frame until this one is ready.
                texture = animation.Textures[_frame] = BuildFrame(pair.Key, _frame);
            }
            for (int mip = 0; mip < _atlas.mipmapCount; mip++) Graphics.CopyTexture(texture, 0, mip, _atlas, pair.Key, mip);
            animation.Shown = _frame;
        }
        foreach (int slice in Unused)
        {
            DestroyFrames(Animations[slice]);
            Animations.Remove(slice);
        }
    }

    private static Texture2D BuildFrame(int slice, int frame)
    {
        int size = _atlas.width, count = DeclutterRules.StripeCounts[slice / Originals - 1];
        byte[] alpha = DeclutterRules.ApplyPattern(_coverage[slice % Originals], Pattern(size, size, count, frame), size, size, Plugin.Style.Value);
        var pixels = new Color32[alpha.Length];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, alpha[i]);
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, _atlas.mipmapCount > 1, true);
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    private static void DestroyFrames(Animation animation)
    {
        foreach (Texture2D texture in animation.Textures)
            if (texture != null) Object.Destroy(texture);
    }

    private static void ClearAnimations()
    {
        foreach (Animation animation in Animations.Values) DestroyFrames(animation);
        Animations.Clear();
    }

    internal static Sprite Solid
    {
        get
        {
            if (_solid == null)
            {
                Texture2D white = Texture2D.whiteTexture;
                _solid = Sprite.Create(white, new Rect(0, 0, white.width, white.height), new Vector2(0.5f, 0.5f));
            }
            return _solid;
        }
    }

    /// <param name="id">Keeps the static on different units out of step.</param>
    internal static Sprite ForCanvas(Sprite source, float pixels, bool striped, bool cut, bool withStatic, uint id)
    {
        if (source == null) return null;
        var still = new CanvasKey(source, Variant(pixels, striped, cut), 0,
            withStatic ? DeclutterRules.StaticCells(pixels, Plugin.MapStaticDetail.Value) : 0, 0);
        CanvasKey key = still with
        {
            Scroll = striped || cut ? _frame : 0,
            Static = withStatic ? (int)(((long)(StaticTime + id % 97 / 97f) + id * 5L) % Frames) : 0
        };
        if (CanvasSprites.TryGetValue(key, out Sprite sprite)) return sprite;
        // Until this frame has been built, show the first one, which is always built at once.
        bool canWait = key != still && CanvasSprites.TryGetValue(still, out sprite);
        if (!canWait) key = still;
        else if (_buildsLeft-- <= 0) return sprite;
        try { sprite = CreateSprite(key); }
        catch (System.Exception e) { Plugin.Report("altered icon", e); }
        CanvasSprites[key] = sprite; // Also remembers a failure (null), which leaves the normal icon.
        return sprite;
    }

    private static Sprite CreateSprite(CanvasKey key)
    {
        int maxSize = key.Cells > 0 ? MaxStaticSize : MaxCanvasSize;
        if (!CanvasShapes.TryGetValue((key.Source, maxSize), out Shape shape))
            CanvasShapes[(key.Source, maxSize)] = shape = ReadShape(key.Source, maxSize);
        byte[] result = shape.Coverage;
        if (key.Variant >= 0)
        {
            byte[] pattern = VariantPattern(shape.Width, shape.Height, key.Variant, key.Scroll);
            result = ApplyVariant(result, shape.Width, shape.Height, key.Variant, pattern);
        }
        if (key.Cells > 0)
        {
            result = DeclutterRules.ApplyStatic(result, shape.Width, shape.Height, key.Cells, Plugin.MapStaticAmount.Value, key.Static);
            result = DeclutterRules.AddNoise(result, shape.Silhouette ??= DeclutterRules.Silhouette(shape.Coverage, shape.Width, shape.Height), shape.Width, shape.Height, key.Cells, NoiseLevel(shape.Opaque), key.Static);
        }
        var pixels = new Color32[result.Length];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = shape.Opaque ? new Color32(result[i], result[i], result[i], 255) : new Color32(255, 255, 255, result[i]);
        Sprite sprite = MakeSprite(key.Source.name + "_Declutter", pixels, shape.Width, shape.Height, shape.PixelsPerUnit);
        LogFirst(ref _loggedStripes, key.Variant >= 0, "stripes", key.Source);
        LogFirst(ref _loggedStatic, key.Cells > 0, "static", key.Source);
        return sprite;
    }

    /// <param name="opaque">Whether the icon is drawn in white on black instead of with alpha.</param>
    internal static byte NoiseLevel(bool opaque) => opaque
        ? DeclutterRules.BrightnessFor(Plugin.NoiseOpacity.Value)
        : (byte)Mathf.RoundToInt(255f * Plugin.NoiseOpacity.Value);

    private static void LogFirst(ref bool logged, bool drawn, string what, Sprite source)
    {
        if (logged || !drawn) return;
        logged = true;
        Plugin.Logger.LogInfo($"Drawing {what} on the classic HUD (first: {source.name})");
    }

    /// <summary>
    /// The texture has to stay readable: by default Unity traces the sprite's outline from its pixels, and
    /// a sprite it cannot build comes back empty, which shows as the unchanged icon. FullRect also skips
    /// the tracing, which is slow and of no use to a UI image.
    /// </summary>
    internal static Sprite MakeSprite(string name, Color32[] pixels, int width, int height, float pixelsPerUnit)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(pixels);
        texture.Apply(true, false);
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), pixelsPerUnit, 0, SpriteMeshType.FullRect);
        if (sprite != null) return sprite;
        Object.Destroy(texture);
        throw new System.InvalidOperationException($"Unity could not make a sprite for {name}");
    }

    /// <summary>Game textures are not CPU-readable, so this goes through the GPU. Slow, so callers do it once per icon.</summary>
    internal static Color32[] ReadPixels(Sprite source, int maxSize, out int width, out int height, out float pixelsPerUnit)
    {
        Rect rect = source.rect;
        float shrink = Mathf.Min(1f, maxSize / Mathf.Max(rect.width, rect.height));
        width = Mathf.Max(1, Mathf.RoundToInt(rect.width * shrink));
        height = Mathf.Max(1, Mathf.RoundToInt(rect.height * shrink));
        pixelsPerUnit = source.pixelsPerUnit * shrink;
        Texture texture = source.texture;
        RenderTexture rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture previous = RenderTexture.active;
        var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
        try
        {
            Graphics.Blit(texture, rt, new Vector2(rect.width / texture.width, rect.height / texture.height),
                new Vector2(rect.x / texture.width, rect.y / texture.height));
            RenderTexture.active = rt;
            copy.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            return copy.GetPixels32();
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            Object.Destroy(copy);
        }
    }

    /// <summary>
    /// Most of the game's icons are opaque with the shape drawn in white on black; some use alpha.
    /// Changes have to keep to whichever the icon uses, since that is what its material expects.
    /// </summary>
    internal static byte[] VisibleShape(Color32[] pixels, out bool opaque)
    {
        opaque = true;
        foreach (Color32 p in pixels) opaque &= p.a >= 253;
        var shape = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
            shape[i] = opaque ? (byte)Mathf.Max(pixels[i].r, Mathf.Max(pixels[i].g, pixels[i].b)) : pixels[i].a;
        return shape;
    }

    private static Shape ReadShape(Sprite source, int maxSize)
    {
        Color32[] pixels = ReadPixels(source, maxSize, out int width, out int height, out float pixelsPerUnit);
        byte[] coverage = VisibleShape(pixels, out bool opaque);
        return new Shape { Coverage = coverage, Width = width, Height = height, Opaque = opaque, PixelsPerUnit = pixelsPerUnit };
    }

    private static void ClearCanvasSprites()
    {
        foreach (Sprite sprite in CanvasSprites.Values)
        {
            if (sprite == null) continue;
            Object.Destroy(sprite.texture);
            Object.Destroy(sprite);
        }
        CanvasSprites.Clear();
    }

    internal static void Dispose()
    {
        ClearCanvasSprites();
        ClearAnimations();
        CanvasShapes.Clear();
        Slots.Clear();
        if (_scratch != null) Object.Destroy(_scratch);
        if (_solid != null) Object.Destroy(_solid);
    }
}
