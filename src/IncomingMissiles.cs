using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace HudDeclutter;

/// <summary>
/// With the landing gear down the game hides every icon except aircraft. This keeps missiles aimed at
/// the player, and the player's own if wanted, on the classic HUD, and hides them again once that no longer applies.
/// </summary>
internal static class IncomingMissiles
{
    private static readonly AccessTools.FieldRef<HUDUnitMarker, bool> GameHidden = AccessTools.FieldRefAccess<HUDUnitMarker, bool>("hidden");
    private static readonly HashSet<HUDUnitMarker> Revealed = new HashSet<HUDUnitMarker>();

    internal static void Reveal(CombatHUD hud, List<HUDUnitMarker> markers)
    {
        if (Revealed.Count > 0)
            Revealed.RemoveWhere(m => m.image == null || !UnitTracker.IsAlwaysShown(m.unit, hud.aircraft) && Rehide(m, hud.aircraft));

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || hud.aircraft.NetworkHQ == null) return;
        foreach (HUDUnitMarker marker in markers)
        {
            if (marker == null || !GameHidden(marker) || marker.image == null || !UnitTracker.IsAlwaysShown(marker.unit, hud.aircraft)) continue;
            GameHidden(marker) = false;
            Revealed.Add(marker);
            // Place it now; the game would not until next frame.
            GlobalPosition view = cam.transform.GlobalPosition();
            marker.UpdateVisibility(hud.aircraft.NetworkHQ, view);
            marker.UpdatePosition(hud.aircraft.NetworkHQ, view, cam.transform.forward);
        }
    }

    private static bool Rehide(HUDUnitMarker marker, Aircraft aircraft)
    {
        if (aircraft != null && (aircraft.gearState == LandingGear.GearState.Extending || aircraft.gearState == LandingGear.GearState.LockedExtended))
        {
            GameHidden(marker) = true;
            marker.image.enabled = false;
        }
        return true;
    }

    internal static void Restore(CombatHUD hud)
    {
        foreach (HUDUnitMarker marker in Revealed)
            if (marker.image != null) Rehide(marker, hud.aircraft);
        Revealed.Clear();
    }
}

/// <summary>The same for the 3D HUD, whose loop skips everything that "is Aircraft" fails for while the gear is down.</summary>
[HarmonyPatch(typeof(PhysicalHUDMarkerManager), "LateUpdate")]
internal static class PhysicalGearFilterPatch
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        int found = 0;
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.opcode != OpCodes.Isinst || !Equals(instruction.operand, typeof(Aircraft))) continue;
            // Changed in place, so any branch to it still lands here.
            instruction.opcode = OpCodes.Call;
            instruction.operand = AccessTools.Method(typeof(PhysicalGearFilterPatch), nameof(AircraftOrShownMissile));
            found++;
        }
        // One check for tracked units, one for the player's own side.
        if (found != 2) throw new InvalidOperationException($"expected 2 aircraft checks, found {found}");
        return code;
    }

    /// <summary>Stands in for "unit is Aircraft": anything but null passes.</summary>
    private static object AircraftOrShownMissile(object unit)
    {
        if (unit is Aircraft) return unit;
        if (!Plugin.Enabled || !(unit is Missile missile)) return null;
        try { return UnitTracker.IsAlwaysShown(missile, SceneSingleton<CombatHUD>.i?.aircraft) ? unit : null; }
        catch (Exception e) { Plugin.Report("3D HUD gear filter", e); return null; }
    }
}
