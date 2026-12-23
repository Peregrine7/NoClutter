using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HudDeclutter;

// Mission objective markers: arrow or dot, area circle, and the name and distance text. All parts are
// always treated together.

/// <summary>Hides them on the 3D HUD. The game turns them back on itself when its own update next runs.</summary>
[HarmonyPatch(typeof(PhysicalObjectiveOverlay), "LateUpdate")]
internal static class PhysicalObjectivesPatch
{
    private static readonly Action<PhysicalObjectiveOverlay> HideAll =
        AccessTools.MethodDelegate<Action<PhysicalObjectiveOverlay>>(AccessTools.Method(typeof(PhysicalObjectiveOverlay), "HideAll"));

    private static bool Prefix(PhysicalObjectiveOverlay __instance)
    {
        if (Plugin.ObjectiveOpacity > 0f) return true;
        try
        {
            HideAll(__instance);
            return false;
        }
        catch (Exception e)
        {
            Plugin.Report("3D HUD objectives", e);
            return true;
        }
    }
}

/// <summary>Dims them on the 3D HUD.</summary>
[HarmonyPatch(typeof(PhysicalObjectiveOverlayItem), nameof(PhysicalObjectiveOverlayItem.UpdateOverlay))]
internal static class PhysicalObjectiveItemPatch
{
    /// <summary>The theme owns these colours, so remember its opacity and notice when it sets a new one.</summary>
    private sealed class Tint
    {
        private float _original, _written = -1f;

        public bool Next(float current, float opacity, out float alpha)
        {
            if (current != _written) _original = current;
            alpha = _written = _original * opacity;
            return alpha != current;
        }
    }

    private sealed class Tints { public readonly Tint Pointer = new Tint(), Dot = new Tint(), Text = new Tint(); }

    private static readonly ConditionalWeakTable<PhysicalObjectiveOverlayItem, Tints> Items =
        new ConditionalWeakTable<PhysicalObjectiveOverlayItem, Tints>();

    private static void Postfix(PhysicalObjectiveOverlayItem __instance, MeshRenderer ___objectivePointer, MeshRenderer ___objectiveDot,
        MeshRenderer ___sizeIndicator, TextMeshPro ___objectiveInfo)
    {
        try
        {
            float opacity = Plugin.ObjectiveOpacity;
            if (opacity >= 1f && !Items.TryGetValue(__instance, out _)) return; // Never dimmed, nothing to undo.
            Tints tints = Items.GetOrCreateValue(__instance);
            Apply(___objectivePointer, tints.Pointer, opacity);
            Apply(___objectiveDot, tints.Dot, opacity);
            // The game sets the circle's opacity afresh each time it is shown, so this one just scales it.
            if (___sizeIndicator.enabled && opacity < 1f) ___sizeIndicator.SetAlpha(___sizeIndicator.GetColor().a * opacity);

            Color color = ___objectiveInfo.color;
            if (!tints.Text.Next(color.a, opacity, out float alpha)) return;
            color.a = alpha;
            ___objectiveInfo.color = color;
        }
        catch (Exception e) { Plugin.Report("3D HUD objective dimming", e); }
    }

    private static void Apply(MeshRenderer renderer, Tint tint, float opacity)
    {
        Color color = renderer.HasPropertyBlock() ? renderer.GetColor() : renderer.sharedMaterial.GetColor(PhysicalHUDApp.BaseColorId);
        if (!tint.Next(color.a, opacity, out float alpha)) return;
        color.a = alpha;
        renderer.SetColor(color);
    }
}

/// <summary>
/// Both on the classic HUD. NO_Optimisation replaces this update and re-enables the images itself, so
/// this adds a CanvasGroup to each part instead of touching anything the game or that mod sets.
/// </summary>
[HarmonyPatch(typeof(ObjectiveOverlayManager), "Update")]
internal static class CanvasObjectivesPatch
{
    private static readonly AccessTools.FieldRef<ObjectiveOverlay, Image>[] Images =
    {
        AccessTools.FieldRefAccess<ObjectiveOverlay, Image>("objectivePointer"),
        AccessTools.FieldRefAccess<ObjectiveOverlay, Image>("objectiveDot"),
        AccessTools.FieldRefAccess<ObjectiveOverlay, Image>("sizeIndicator")
    };
    private static readonly AccessTools.FieldRef<ObjectiveOverlay, TextMeshProUGUI> Text =
        AccessTools.FieldRefAccess<ObjectiveOverlay, TextMeshProUGUI>("objectiveInfo");
    private static readonly ConditionalWeakTable<ObjectiveOverlay, CanvasGroup[]> Groups = new ConditionalWeakTable<ObjectiveOverlay, CanvasGroup[]>();

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(List<ObjectiveOverlay> ___overlays)
    {
        try
        {
            float opacity = Plugin.ObjectiveOpacity;
            foreach (ObjectiveOverlay overlay in ___overlays)
            {
                if (overlay == null) continue;
                if (!Groups.TryGetValue(overlay, out CanvasGroup[] groups))
                {
                    if (opacity >= 1f) continue;
                    Groups.Add(overlay, groups = AddGroups(overlay));
                }
                foreach (CanvasGroup group in groups)
                    if (group != null && group.alpha != opacity) group.alpha = opacity;
            }
        }
        catch (Exception e) { Plugin.Report("classic HUD objectives", e); }
    }

    private static CanvasGroup[] AddGroups(ObjectiveOverlay overlay)
    {
        var parts = new HashSet<GameObject> { Text(overlay).gameObject };
        foreach (AccessTools.FieldRef<ObjectiveOverlay, Image> field in Images) parts.Add(field(overlay).gameObject);
        // A part inside another would be dimmed twice, so only take the outermost ones.
        parts.RemoveWhere(part =>
        {
            for (Transform t = part.transform.parent; t != null; t = t.parent)
                if (parts.Contains(t.gameObject)) return true;
            return false;
        });
        var groups = new List<CanvasGroup>();
        foreach (GameObject part in parts)
            groups.Add(part.TryGetComponent(out CanvasGroup existing) ? existing : part.AddComponent<CanvasGroup>());
        return groups.ToArray();
    }
}
