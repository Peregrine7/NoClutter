using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace HudDeclutter;

/// <summary>
/// Static over map and minimap icons whose position is out of date: small chunks of the icon drop out
/// and change several times a second, with faint noise added around them.
///
/// Needs no hook. It reads the map's own icon list and only sets overrideSprite, which the game never
/// touches, so it does not matter that NO_Optimisation throttles the minimap's updates.
/// </summary>
internal static class MapStatic
{
    private const int Frames = 8, MaxSize = 64, BuildsPerUpdate = 2, ScanFrames = 30;

    private sealed class Source { public Color32[] Pixels; public byte[] Shape; public bool[] Silhouette; public bool Opaque; public int Width, Height; public float PixelsPerUnit; }

    private static readonly Dictionary<UnitMapIcon, int> Active = new Dictionary<UnitMapIcon, int>(); // Value: last step drawn.
    private static readonly List<UnitMapIcon> Icons = new List<UnitMapIcon>();
    private static readonly Dictionary<Sprite, Source> Sources = new Dictionary<Sprite, Source>();
    private static readonly Dictionary<(Sprite, int), Sprite> Sprites = new Dictionary<(Sprite, int), Sprite>();
    private static int _scan, _buildsLeft;
    private static bool _rebuild;

    internal static void QueueRebuild() => _rebuild = true;

    internal static void Poll()
    {
        if (_rebuild)
        {
            _rebuild = false;
            Clear();
            DestroySprites();
        }
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        // No HQ means spectating or the editor, where every position is known.
        if (!Plugin.Enabled || !Plugin.MapStaticEnabled.Value || map == null || map.HQ == null)
        {
            if (Active.Count > 0) Clear();
            return;
        }
        _buildsLeft = BuildsPerUpdate;
        Scan(map);
        Animate(map.HQ);
    }

    /// <summary>Looks for newly lost units, a slice of the list per frame: a large mission has around 2,000.</summary>
    private static void Scan(DynamicMap map)
    {
        List<MapIcon> icons = map.mapIcons;
        if (_scan >= icons.Count) _scan = 0;
        int end = Mathf.Min(_scan + icons.Count / ScanFrames + 1, icons.Count);
        for (; _scan < end; _scan++)
            if (icons[_scan] is UnitMapIcon icon && icon != null && !Active.ContainsKey(icon) && IsUnknown(icon, map.HQ))
                Active[icon] = -1;
    }

    private static bool IsUnknown(UnitMapIcon icon, FactionHQ hq) =>
        icon.unit != null && hq.GetTrackingData(icon.unit.persistentID) != null && UnitTracker.IsUnknown(icon.unit, hq)
        && !UnitTracker.IsIncomingMissile(icon.unit, SceneSingleton<CombatHUD>.i?.aircraft);

    private static void Animate(FactionHQ hq)
    {
        if (Active.Count == 0) return;
        Icons.Clear();
        Icons.AddRange(Active.Keys);
        foreach (UnitMapIcon icon in Icons)
        {
            if (icon == null || icon.unit == null || icon.iconImage == null)
            {
                Active.Remove(icon);
                continue;
            }
            // Offset per unit, so they do not all flicker in step or all redraw in the same frame.
            uint id = icon.unit.persistentID.Id;
            int step = (int)(Time.unscaledTime * Plugin.MapStaticSpeed.Value + id % 97 / 97f);
            if (step == Active[icon]) continue;
            if (!IsUnknown(icon, hq))
            {
                icon.iconImage.overrideSprite = null;
                Active.Remove(icon);
                continue;
            }
            Image image = icon.iconImage;
            if (!icon.gameObject.activeInHierarchy || image.sprite == null) continue;
            if (!TryGet(image.sprite, (int)((step + id * 5L) % Frames), out Sprite sprite)) continue; // Not built yet; try next frame.
            image.overrideSprite = sprite;
            Active[icon] = step;
        }
    }

    private static bool TryGet(Sprite original, int frame, out Sprite sprite)
    {
        if (Sprites.TryGetValue((original, frame), out sprite)) return true;
        if (_buildsLeft-- <= 0) return false;
        try { sprite = Create(original, frame); }
        catch (System.Exception e) { Plugin.Report("map static", e); }
        Sprites[(original, frame)] = sprite; // Null after a failure, which leaves the normal icon.
        return true;
    }

    private static Sprite Create(Sprite original, int frame)
    {
        if (!Sources.TryGetValue(original, out Source source))
        {
            source = new Source();
            source.Pixels = StripedIcons.ReadPixels(original, MaxSize, out source.Width, out source.Height, out source.PixelsPerUnit);
            source.Shape = StripedIcons.VisibleShape(source.Pixels, out source.Opaque);
            source.Silhouette = DeclutterRules.Silhouette(source.Shape, source.Width, source.Height);
            Sources[original] = source;
        }
        byte[] shape = DeclutterRules.ApplyStatic(source.Shape, source.Width, source.Height,
            Plugin.MapStaticDetail.Value, Plugin.MapStaticAmount.Value, frame);
        shape = DeclutterRules.AddNoise(shape, source.Silhouette, source.Width, source.Height, Plugin.MapStaticDetail.Value, StripedIcons.NoiseLevel(source.Opaque), frame);
        var pixels = (Color32[])source.Pixels.Clone();
        for (int i = 0; i < pixels.Length; i++)
        {
            if (shape[i] == source.Shape[i]) continue;
            byte s = shape[i]; // White, so the game tints it like the icon.
            pixels[i] = source.Opaque ? new Color32(s, s, s, 255) : new Color32(255, 255, 255, s); // Black is the see-through part of the opaque ones.
        }
        return StripedIcons.MakeSprite(original.name + "_Static", pixels, source.Width, source.Height, source.PixelsPerUnit);
    }

    private static void Clear()
    {
        foreach (UnitMapIcon icon in Active.Keys)
            if (icon != null && icon.iconImage != null) icon.iconImage.overrideSprite = null;
        Active.Clear();
    }

    private static void DestroySprites()
    {
        foreach (Sprite sprite in Sprites.Values)
        {
            if (sprite == null) continue;
            Object.Destroy(sprite.texture);
            Object.Destroy(sprite);
        }
        Sprites.Clear();
    }

    internal static void Dispose()
    {
        Clear();
        DestroySprites();
        Sources.Clear();
    }
}
