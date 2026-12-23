using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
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
        try { Run(args[2]); Menu(args[2], Path.GetDirectoryName(args[1])); }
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
        foreach (string patch in new[] { "RewiredPatch", "CanvasMarkersPatch", "PhysicalMarkersPatch", "MarkerAtlasPatch", "TargetSelectPatch", "CheckExclusionsPatch", "PhysicalObjectivesPatch", "PhysicalObjectiveItemPatch", "CanvasObjectivesPatch", "PhysicalGearFilterPatch" })
            Test("apply " + patch, () =>
            {
                var patched = harmony.CreateClassProcessor(mod.GetType("HudDeclutter." + patch, true)).Patch();
                if (patched == null || patched.Count != 1) throw new Exception("expected one patched method");
            });
        Test("private hidden field", () => RuntimeHelpers.RunClassConstructor(mod.GetType("HudDeclutter.IncomingMissiles", true).TypeHandle));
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

    /// <summary>Builds the settings from a copy of the installed config, then reads them the way Configuration Manager does.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Menu(string modPath, string bepInEx)
    {
        string temp = Path.Combine(Path.GetTempPath(), "HudDeclutterTests");
        Directory.CreateDirectory(temp);
        MethodInfo setPath = AccessTools.Method(typeof(Paths), "SetExecutablePath");
        setPath.Invoke(null, setPath.GetParameters().Select((p, i) => i == 0 ? Path.Combine(temp, "game.exe") : i == 1 ? temp : p.HasDefaultValue ? p.DefaultValue : null).ToArray());
        string copy = Path.Combine(temp, "HudDeclutter.cfg"), installed = Path.Combine(bepInEx, "config", "HudDeclutter.cfg");
        File.Delete(copy);
        var saved = new Dictionary<string, string>();
        if (File.Exists(installed)) { File.Copy(installed, copy); saved = Values(copy); }

        Type plugin = Assembly.LoadFrom(modPath).GetType("HudDeclutter.Plugin", true);
        var config = new ConfigFile(copy, true);
        AccessTools.Method(plugin, "BindConfig").Invoke(null, new object[] { config });
        config.Save();
        Test("every setting is bound", () =>
        {
            foreach (FieldInfo field in plugin.GetFields(BindingFlags.Static | BindingFlags.NonPublic).Where(f => typeof(ConfigEntryBase).IsAssignableFrom(f.FieldType)))
                if (field.GetValue(null) == null) throw new Exception(field.Name + " is not");
            if (((Array)AccessTools.Field(plugin, "CustomRules").GetValue(null)).Cast<object>().Any(r => r == null)) throw new Exception("a size rule is not");
        });
        Test($"saved values are kept ({saved.Count})", () =>
        {
            Dictionary<string, string> now = Values(copy);
            foreach (var pair in saved)
                if (!now.TryGetValue(pair.Key, out string value) || value != pair.Value) throw new Exception($"{pair.Key}: {pair.Value} became {value ?? "missing"}");
        });

        Test("own missiles are recognised", () =>
        {
            // No engine here, so these are bare objects that were never constructed.
            T Make<T>() => (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
            Aircraft me = Make<Aircraft>(), wingman = Make<Aircraft>();
            me.persistentID = new PersistentID { Id = 7 };
            wingman.persistentID = new PersistentID { Id = 8 };
            Missile mine = Make<Missile>(), theirs = Make<Missile>();
            mine.ownerID = me.persistentID;
            theirs.ownerID = wingman.persistentID;
            var option = (ConfigEntry<bool>)AccessTools.Field(plugin, "OwnMissilesFull").GetValue(null);
            MethodInfo method = AccessTools.Method(plugin.Assembly.GetType("HudDeclutter.UnitTracker", true), "IsOwnMissile");
            void Expect(string what, bool expected, Unit unit, Aircraft aircraft)
            {
                if ((bool)method.Invoke(null, new object[] { unit, aircraft }) != expected) throw new Exception(what);
            }
            if (!option.Value) throw new Exception("should be on by default");
            Expect("mine", true, mine, me);
            Expect("a wingman's", false, theirs, me);
            Expect("an aircraft", false, wingman, me);
            Expect("no aircraft", false, mine, null);
            option.Value = false;
            Expect("switched off", false, mine, me);
            option.Value = true;
        });

        string menuPath = Directory.GetFiles(Path.Combine(bepInEx, "plugins"), "ConfigurationManager.dll", SearchOption.AllDirectories).FirstOrDefault();
        if (menuPath == null) { Console.WriteLine("skip settings menu: Configuration Manager is not installed"); return; }
        Test("settings menu layout", () =>
        {
            Type type = Assembly.LoadFrom(menuPath).GetTypes().First(t => t.Name == "ConfigSettingEntry");
            object Get(object o, string name) => AccessTools.Property(type, name).GetValue(o, null);
            var all = config.Select(p => Activator.CreateInstance(type, p.Value, null)).ToList();
            var shown = all.Where(s => !Equals(Get(s, "Browsable"), false)).ToList();
            if (all.Count - shown.Count != 6) throw new Exception("expected only the 6 distances to be folded into other rows");
            foreach (var category in shown.GroupBy(s => (string)Get(s, "Category")))
            {
                var rows = category.OrderByDescending(s => (int)Get(s, "Order")).ToList();
                Console.WriteLine($"     {category.Key}: {string.Join(", ", rows.Select(s => ((string)Get(s, "DispName")).Trim()))}");
                if (rows.Any(s => Get(s, "CustomDrawer") == null || !(bool)Get(s, "HideSettingName") || !(bool)Get(s, "HideDefaultButton"))) throw new Exception("a row lost its control");
                if (rows.Select(s => Get(s, "DispName")).Distinct().Count() != rows.Count) throw new Exception("duplicate name");
                if (rows.Any(s => Equals(Get(s, "IsAdvanced"), true)) != (category.Key == "Advanced")) throw new Exception("advanced settings are mixed in");
            }
        });
        Test("numbers survive the slider and text box", () =>
        {
            Type menu = plugin.Assembly.GetType("HudDeclutter.SettingsMenu", true);
            object Call(string name, params object[] args) => AccessTools.Method(menu, name).Invoke(null, args);
            foreach (float km in new[] { 0f, 0.1f, 1.3f, 10f, 12f, 35f, 100f, 200f })
            {
                float back = (float)Call("FromSlider", Call("ToSlider", km, 0f, 200f, true), 0f, 200f, 0.1f, true);
                var parsed = new[] { Call("Text", km, 1f), 0f, 200f, 1f, 0f };
                if (Math.Abs(back - km) > 0.001f || !(bool)Call("TryParse", parsed) || Math.Abs((float)parsed[4] - km) > 0.001f) throw new Exception($"{km} became {back} / {parsed[4]}");
            }
            for (int percent = 2; percent <= 100; percent++)
            {
                var parsed = new[] { Call("Text", percent / 100f, 100f), 0.02f, 1f, 100f, 0f };
                if ((string)parsed[0] != percent.ToString() || !(bool)Call("TryParse", parsed) || Math.Abs((float)parsed[4] - percent / 100f) > 0.0001f) throw new Exception($"{percent}% became {parsed[0]} / {parsed[4]}");
            }
            foreach (string bad in new[] { "", "-", "abc", "201" })
                if ((bool)Call("TryParse", bad, 0f, 200f, 1f, 0f)) throw new Exception($"accepted '{bad}'");
        });
    }

    static Dictionary<string, string> Values(string path)
    {
        var values = new Dictionary<string, string>();
        string section = "";
        foreach (string line in File.ReadAllLines(path).Select(l => l.Trim()))
            if (line.StartsWith("[")) section = line;
            else if (line.Length > 0 && line[0] != '#') values[section + line.Substring(0, line.IndexOf('=')).Trim()] = line.Substring(line.IndexOf('=') + 1).Trim();
        return values;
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
