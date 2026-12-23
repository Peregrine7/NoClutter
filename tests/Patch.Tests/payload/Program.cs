using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

static class Program
{
    static int _failed;

    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            foreach (string dir in new[] { args[0], args[1] })
            {
                string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        try { Run(args[2]); }
        catch (Exception e) { _failed++; Console.WriteLine("FAIL " + e); }
        Console.WriteLine(_failed == 0 ? "patch tests passed" : _failed + " patch tests failed");
        Console.Out.Flush();
        return _failed == 0 ? 0 : 1;
    }

    static void Test(string name, Action body)
    {
        try { body(); Console.WriteLine("ok   " + name); }
        catch (Exception e) { _failed++; Console.WriteLine("FAIL " + name + ": " + (e.InnerException ?? e)); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string modPath)
    {
        Console.WriteLine("runtime: Mono " + (Type.GetType("Mono.Runtime") != null) + ", " + Environment.Version);
        Assembly mod = Assembly.LoadFrom(modPath);
        var harmony = new Harmony("HudDeclutter.Tests");
        foreach (string patch in new[] { "RewiredPatch", "CanvasMarkersPatch", "PhysicalMarkersPatch", "MarkerAtlasPatch", "TargetSelectPatch", "CheckExclusionsPatch", "PhysicalObjectivesPatch", "PhysicalObjectiveItemPatch", "CanvasObjectivesPatch" })
            Test("apply " + patch, () =>
            {
                var patched = harmony.CreateClassProcessor(mod.GetType("HudDeclutter." + patch, true)).Patch();
                if (patched == null || patched.Count != 1) throw new Exception("expected one patched method");
            });
        Test("private marker fields", () => RuntimeHelpers.RunClassConstructor(mod.GetType("HudDeclutter.CanvasMarkers", true).TypeHandle));

        foreach (string type in new[] { "PhysicalObjectivesPatch", "CanvasObjectivesPatch" })
            Test("private objective members, " + type, () => RuntimeHelpers.RunClassConstructor(mod.GetType("HudDeclutter." + type, true).TypeHandle));
        Test("private HUD text field", () => RuntimeHelpers.RunClassConstructor(mod.GetType("HudDeclutter.ModeIndicator", true).TypeHandle));

        // The 3D HUD hook edits a large struct returned by value, which some runtimes get wrong when
        // detoured. The real method needs a running engine, so a stand-in with the same shape is used.
        Test("large struct result can be edited", () =>
        {
            harmony.Patch(AccessTools.Method(typeof(StandIn), "Setup"), postfix: new HarmonyMethod(typeof(Program), nameof(EditResult)));
            var frame = new StandIn.Frame { now = 7f };
            var r = new StandIn { Id = 42 }.Call(ref frame);
            if (r.persistentId != 42 || r.firstSpottedTime != 7f || r.iconIndex != 99 || r.color.w != 0.25f || r.distanceFalloff != 1)
                throw new Exception($"got id={r.persistentId} time={r.firstSpottedTime} icon={r.iconIndex} alpha={r.color.w} falloff={r.distanceFalloff}");
        });
    }

    static void EditResult(Unit unit, FactionMode mode, ref PhysicalHUDMarkerManager.MarkerInput __result)
    {
        if (mode != FactionMode.Enemy) throw new Exception("arguments shifted");
        __result.iconIndex = 99;
        __result.color.w *= 0.25f;
    }
}

class StandIn
{
    public struct Frame { public float now; public Vector3 view; public GlobalPosition position; }
    public uint Id;

    public PhysicalHUDMarkerManager.MarkerInput Call(ref Frame frame) =>
        Setup(ref frame, null, true, 1, default, default, FactionMode.Enemy);

    [MethodImpl(MethodImplOptions.NoInlining)]
    PhysicalHUDMarkerManager.MarkerInput Setup(ref Frame frame, Unit unit, bool observed, byte drawState, Vector3 worldPos, GlobalPosition knownPos, FactionMode mode) =>
        new PhysicalHUDMarkerManager.MarkerInput { color = new Vector4(1, 1, 1, 1), firstSpottedTime = frame.now, persistentId = Id, iconIndex = 3, drawState = drawState, distanceFalloff = 1 };
}
