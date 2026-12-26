using System;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace HudDeclutter;

/// <summary>
/// Applies the result to the 3D HUD (the game's default). Its markers are drawn on the GPU from one
/// MarkerInput per on-screen unit, so changing that struct is all it takes.
/// </summary>
[HarmonyPatch(typeof(PhysicalHUDMarkerManager), "SetupMarkerForUnit")]
internal static class PhysicalMarkersPatch
{
    private static void Postfix(Unit unit, FactionMode mode, ref PhysicalHUDMarkerManager.MarkerInput __result,
        float ___markerSizeFactor, float ___markerScaleMultiplier)
    {
        if (!Plugin.Enabled) return;
        try
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud == null || hud.aircraft == null || unit == null) return;
            UnitState state = UnitTracker.Update(unit, hud.aircraft, __result.isSelected == 1, __result.isFlashing == 1,
                __result.isMinimized == 1, Time.timeSinceLevelLoad - __result.firstSpottedTime);

            if (__result.isMinimized == 1 && UnitTracker.IsOwnMissile(unit, hud.aircraft))
            {
                // As the game sets up a full-size icon.
                __result.isMinimized = 0;
                __result.baseIconSize = unit.definition.iconSize;
                __result.iconIndex = PhysicalHUDMarkerAtlas.GetSliceIndex(
                    mode == FactionMode.Enemy ? unit.definition.hostileIcon : unit.definition.friendlyIcon);
            }
            if (state.Hidden)
            {
                __result.drawState = 0; // The marker job skips these.
                return;
            }
            __result.color.w *= state.DrawAlpha;
            Style(ref __result, state, mode, ___markerSizeFactor * ___markerScaleMultiplier);
        }
        catch (Exception e) { Plugin.Report("3D HUD markers", e); }
    }

    private static void Style(ref PhysicalHUDMarkerManager.MarkerInput marker, UnitState state, FactionMode mode, float iconScale)
    {
        // As in the game's marker job: dots are baseIconSize pixels and icons baseIconSize * 30, at 1080p.
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        float height = cam != null && cam.mainCamera != null ? cam.mainCamera.pixelHeight : 1080f;
        float pixelsPerSize = Mathf.Max(0.01f, iconScale * height / 1080f);
        bool dot = marker.isMinimized == 1;
        Look look = state.Look;
        if (look.IsPixel)
        {
            marker.isMinimized = 1; // Dot sizing: exact, with no shrinking over distance.
            marker.baseIconSize = (look.Shrink == ShrinkEffect.Pixel1x1 ? 1f : 2f) / pixelsPerSize;
            marker.iconIndex = StripedIcons.SolidSlice >= 0 ? StripedIcons.SolidSlice : 0;
            return; // Too small to show stripes or static.
        }
        if (look.Shrink == ShrinkEffect.Minimize && !dot)
        {
            bool enemy = mode == FactionMode.Enemy;
            dot = true;
            marker.isMinimized = 1;
            marker.baseIconSize = enemy ? 6f : 3f;
            marker.iconIndex = PhysicalHUDMarkerAtlas.GetSliceIndex(
                enemy ? GameAssets.i.minimizedHostileSprite : GameAssets.i.minimizedFriendlySprite);
        }
        if (!look.Striped && !look.Cut && !look.Static) return;
        if (dot && look.Striped) marker.baseIconSize *= Plugin.StripedDotScale.Value;
        float pixels = marker.baseIconSize * pixelsPerSize * (dot ? 1f : 30f);
        if (!dot && marker.distanceFalloff == 1) pixels *= Mathf.Lerp(1f, 0.45f, state.Facts.Distance * 4E-05f - 0.5f);
        marker.iconIndex = StripedIcons.ForAtlas(marker.iconIndex, pixels, look.Striped, look.Cut, look.Static);
    }
}

/// <summary>Adds the striped icons right after the game builds its icon atlas, before anything uses it.</summary>
[HarmonyPatch(typeof(PhysicalHUDMarkerAtlas), nameof(PhysicalHUDMarkerAtlas.Generate))]
internal static class MarkerAtlasPatch
{
    private static void Postfix(ref Texture2DArray ___textureArray)
    {
        try { StripedIcons.ExtendAtlas(ref ___textureArray); }
        catch (Exception e) { Plugin.Report("striped icon atlas (no stripes or static on the 3D HUD)", e); }
    }
}
