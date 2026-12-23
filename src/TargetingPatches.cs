using HarmonyLib;

namespace HudDeclutter;

/// <summary>
/// Stops the HUD select button from locking icons that are hidden. The 3D HUD needs this most: with no
/// visible icon near the reticle, the game falls back to searching every tracked unit.
/// </summary>
[HarmonyPatch(typeof(CombatHUD), "TargetSelect")]
internal static class TargetSelectPatch
{
    internal static bool Selecting;
    private static void Prefix() => Selecting = true;
    private static void Finalizer() => Selecting = false; // Runs even if the game's method throws.
}

/// <summary>The map uses this check too, so it only changes while the HUD is selecting.</summary>
[HarmonyPatch(typeof(TargetListSelector), nameof(TargetListSelector.CheckExclusions))]
internal static class CheckExclusionsPatch
{
    private static void Postfix(Unit u, ref bool __result)
    {
        if (__result || !TargetSelectPatch.Selecting || !Plugin.Enabled || Plugin.Peeking || Plugin.TargetHidden.Value) return;
        __result = UnitTracker.Get(u)?.Hidden == true;
    }
}
