using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using Rewired;

namespace HudDeclutter;

/// <summary>
/// Adds the mod's buttons to the game's own Flight Controls screen, so they can be bound to a gamepad,
/// HOTAS or keyboard. Same approach as ArcadeCam.
/// </summary>
[HarmonyPatch(typeof(InputManager_Base), "Awake")]
internal static class RewiredPatch
{
    private static void Prefix(InputManager_Base __instance)
    {
        try
        {
            Plugin.CycleActionId = Register(__instance.userData, Plugin.ActionCycle, "HUD Declutter Cycle Mode");
            Plugin.PeekActionId = Register(__instance.userData, Plugin.ActionPeek, "HUD Declutter Show All (Hold)");
        }
        catch (Exception e) { Plugin.Logger.LogError($"Could not add controls: {e}"); }
    }

    private static int Register(object userData, string name, string label)
    {
        var categories = Field<IList>(userData, "actionCategories");
        var actions = Field<IList>(userData, "actions");
        if (categories == null || actions == null) throw new MissingMemberException("Rewired user data has changed");

        int category = -1;
        foreach (object c in categories)
            if (string.Equals(Property<string>(c, "name"), "flight", StringComparison.OrdinalIgnoreCase)) category = Property<int>(c, "id");
        if (category < 0) throw new InvalidOperationException("Flight controls category not found");

        var used = new HashSet<int>();
        int highest = 0;
        foreach (object a in actions)
        {
            int existing = Property<int>(a, "id");
            if (Property<string>(a, "name") == name) return existing; // The input manager woke up twice.
            used.Add(existing);
            highest = Math.Max(highest, existing);
        }

        int id = DeclutterRules.StableActionId(name);
        if (used.Contains(id))
        {
            Plugin.Logger.LogWarning($"Action id {id} for {name} is taken; using {highest + 1}. Its binding may be lost if other mods change.");
            id = highest + 1;
        }

        var action = (InputAction)Activator.CreateInstance(typeof(InputAction), true);
        void Set(string property, object value) => AccessTools.Property(typeof(InputAction), property).SetValue(action, value, null);
        Set("id", id);
        Set("name", name);
        Set("type", InputActionType.Button);
        Set("descriptiveName", label);
        Set("categoryId", category);
        AccessTools.Field(typeof(InputAction), "_userAssignable").SetValue(action, true);
        actions.Add(action);

        object map = Field<object>(userData, "actionCategoryMap");
        if (map != null) AccessTools.Method(map.GetType(), "AddAction", new[] { typeof(int), typeof(int) })?.Invoke(map, new object[] { category, id });
        return id;
    }

    private static T Field<T>(object o, string name) => (T)(AccessTools.Field(o.GetType(), name)?.GetValue(o) ?? default(T));
    private static T Property<T>(object o, string name) => (T)(AccessTools.Property(o.GetType(), name)?.GetValue(o) ?? default(T));
}
