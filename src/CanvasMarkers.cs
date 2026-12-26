using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace HudDeclutter;

/// <summary>
/// Applies the result to the classic canvas HUD, once per frame after all markers have been placed.
///
/// Two choices matter here. It works through the CanvasRenderer alpha and overrideSprite, because the
/// game rewrites image.color, image.sprite and image.enabled constantly and compares against
/// image.sprite. And it runs after the whole of UpdateMarkers, because NO_Optimisation replaces that
/// loop and re-enables images itself; hooking HUDUnitMarker.UpdatePosition would flicker with it.
/// </summary>
internal static class CanvasMarkers
{
    private static readonly AccessTools.FieldRef<CombatHUD, List<HUDUnitMarker>> Markers =
        AccessTools.FieldRefAccess<CombatHUD, List<HUDUnitMarker>>("markers");
    private static readonly AccessTools.FieldRef<HUDUnitMarker, bool> Maximized = AccessTools.FieldRefAccess<HUDUnitMarker, bool>("maximized");
    private static readonly AccessTools.FieldRef<HUDUnitMarker, bool> Flashing = AccessTools.FieldRefAccess<HUDUnitMarker, bool>("flashing");
    private static readonly AccessTools.FieldRef<HUDUnitMarker, float> TimeCreated = AccessTools.FieldRefAccess<HUDUnitMarker, float>("timeCreated");
    private static readonly AccessTools.FieldRef<HUDUnitMarker, float> FullSizeRange = AccessTools.FieldRefAccess<HUDUnitMarker, float>("customRange");
    private static bool _touched;

    internal static void Apply(CombatHUD hud)
    {
        if (!Plugin.Enabled)
        {
            if (_touched) Restore(hud);
            return;
        }
        if (!hud.drawUnitMarkers || hud.aircraft == null) return;
        _touched = true;
        try { IncomingMissiles.Reveal(hud, Markers(hud)); }
        catch (Exception e) { Plugin.Report("incoming missiles", e); }

        float pixelsPerScale = 0f;
        foreach (HUDUnitMarker marker in Markers(hud))
        {
            // Disabled means behind the camera or suppressed by the game, so there is nothing to draw.
            if (marker?.image == null || marker.unit == null || !marker.image.enabled) continue;
            try
            {
                // The game only resizes one marker per frame, so a missile that has just locked on could stay a dot for many seconds.
                if (!Maximized(marker) && Flashing(marker) && !marker.selected && UnitTracker.IsIncomingMissile(marker.unit, hud.aircraft))
                    RestoreSize(hud, marker);
                KeepFullSize(hud, marker, UnitTracker.IsOwnMissile(marker.unit, hud.aircraft));
                UnitState state = UnitTracker.Update(marker.unit, hud.aircraft,
                    marker.selected, Flashing(marker), !Maximized(marker), Time.timeSinceLevelLoad - TimeCreated(marker));
                if (pixelsPerScale <= 0f) pixelsPerScale = PixelsPerScale(marker.image);
                Draw(hud, marker, state, pixelsPerScale);
            }
            catch (Exception e)
            {
                // Per marker, and falling back to visible: a fault on one icon must never leave another, such as an incoming missile, hidden.
                Plugin.Report("canvas marker", e);
                marker.image.canvasRenderer.SetAlpha(1f);
                marker.image.overrideSprite = null;
            }
        }
    }

    /// <summary>
    /// The game shrinks icons beyond a range to dots. Making that range endless keeps the icon at the size it has
    /// up close, however the game or another mod updates it.
    /// </summary>
    private static void KeepFullSize(CombatHUD hud, HUDUnitMarker marker, bool keep)
    {
        // Applying the HUD options resets the range, so this is checked every frame.
        if (float.IsPositiveInfinity(FullSizeRange(marker)) == keep) return;
        FullSizeRange(marker) = keep ? float.PositiveInfinity : SceneSingleton<HUDOptions>.i.CheckMaximizeIcon(marker.unit);
        RestoreSize(hud, marker);
    }

    private static void Draw(CombatHUD hud, HUDUnitMarker marker, UnitState state, float pixelsPerScale)
    {
        Image image = marker.image;
        CanvasRenderer renderer = image.canvasRenderer;
        float alpha = state.DrawAlpha;
        if (!Mathf.Approximately(renderer.GetAlpha(), alpha)) renderer.SetAlpha(alpha);

        Look look = state.Look;
        bool dot = !Maximized(marker);
        float dotScale = state.Facts.Side == Side.Friendly ? 3f : 6f; // The game's own dot sizes.
        float? scale = null;
        Sprite replacement = null;
        if (look.IsPixel)
        {
            // Too small to show stripes or static.
            scale = (look.Shrink == ShrinkEffect.Pixel1x1 ? 1f : 2f) / pixelsPerScale;
            replacement = StripedIcons.Solid;
        }
        else
        {
            if (look.Shrink == ShrinkEffect.Minimize)
            {
                dot = true;
                scale = dotScale;
                replacement = state.Facts.Side == Side.Friendly ? GameAssets.i.minimizedFriendlySprite : GameAssets.i.minimizedHostileSprite;
            }
            if (look.Striped && dot && Plugin.StripedDotScale.Value > 1f) scale = dotScale * Plugin.StripedDotScale.Value;
            if (look.Striped || look.Cut || look.Static)
                replacement = StripedIcons.ForCanvas(replacement != null ? replacement : image.sprite,
                    (scale ?? image.transform.localScale.x) * pixelsPerScale, look.Striped, look.Cut, look.Static, marker.unit.persistentID.Id);
        }

        if (scale.HasValue) image.transform.localScale = scale.Value * Vector3.one;
        else if (state.CanvasResized) RestoreSize(hud, marker);
        state.CanvasResized = scale.HasValue;
        SetOverride(image, replacement);
    }

    /// <summary>Screen pixels covered by a marker at local scale 1. The same for all: one prefab, one parent.</summary>
    private static float PixelsPerScale(Image image)
    {
        Canvas canvas = image.canvas;
        if (canvas == null) return 1f;
        canvas = canvas.rootCanvas;
        float canvasScale = canvas.transform.lossyScale.x;
        float inCanvas = canvasScale > 0f ? image.transform.parent.lossyScale.x / canvasScale : 1f;
        return Mathf.Max(0.01f, image.rectTransform.rect.width * inCanvas * canvas.scaleFactor);
    }

    // Image.overrideSprite's getter falls back to the normal sprite, so "no override" reads as that sprite.
    private static void SetOverride(Image image, Sprite replacement)
    {
        if (image.overrideSprite != (replacement != null ? replacement : image.sprite)) image.overrideSprite = replacement;
    }

    private static void RestoreSize(CombatHUD hud, HUDUnitMarker marker)
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (marker.selected || cam == null || hud.aircraft == null || hud.aircraft.NetworkHQ == null)
        {
            // SelectMarker has already set the size, or there is nothing to measure against.
            return;
        }
        marker.UpdateVisibility(hud.aircraft.NetworkHQ, cam.transform.GlobalPosition());
    }

    internal static void Restore(CombatHUD hud)
    {
        _touched = false;
        if (hud == null) return;
        IncomingMissiles.Restore(hud);
        foreach (HUDUnitMarker marker in Markers(hud))
        {
            if (marker?.image == null) continue;
            marker.image.canvasRenderer.SetAlpha(1f);
            marker.image.overrideSprite = null;
            if (marker.unit != null) KeepFullSize(hud, marker, false);
            UnitState state = UnitTracker.Get(marker.unit);
            if (state == null || !state.CanvasResized) continue;
            state.CanvasResized = false;
            RestoreSize(hud, marker);
        }
    }
}

[HarmonyPatch(typeof(CombatHUD), "UpdateMarkers")]
internal static class CanvasMarkersPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(CombatHUD __instance)
    {
        try { CanvasMarkers.Apply(__instance); }
        catch (Exception e) { Plugin.Report("canvas markers", e); }
    }
}
