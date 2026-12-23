using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HudDeclutter;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, "HUD Declutter", MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    internal const string ActionCycle = "HudDeclutter_CycleMode";
    internal const string ActionPeek = "HudDeclutter_Peek";
    internal static int CycleActionId = -1, PeekActionId = -1;

    internal static new ManualLogSource Logger;
    internal static ConfigEntry<DeclutterMode> Mode;
    internal static ConfigEntry<float> DimLightOpacity, DimOpacity, DimHeavyOpacity, PixelOpacity, FadeSeconds;
    internal static ConfigEntry<StripePattern> Pattern;
    internal static ConfigEntry<StripeStyle> Style;
    internal static ConfigEntry<float> StripeGapOpacity, StripeSpacing, StripeThickness, StripedDotScale;
    internal static ConfigEntry<PulseTarget> Pulse;
    internal static ConfigEntry<float> StripeScrollSpeed, PulseSpeed, PulseDepth;
    internal static ConfigEntry<float> IndicatorSeconds, IndicatorSize, IndicatorHeight;
    internal static ConfigEntry<float> SurfaceCloseKm, SurfaceFarKm, SurfaceDistantKm, AirCloseKm, AirFarKm, AirDistantKm;
    internal static ConfigEntry<float> UnknownAfterSeconds, FocusAngle, NewContactSeconds;
    internal static ConfigEntry<int> MaxIcons;
    internal static ConfigEntry<ThreatProtection> Threats;
    internal static ConfigEntry<float> ThreatRangeMultiplier;
    internal static ConfigEntry<bool> TargetHidden, MapStaticEnabled;
    internal static ConfigEntry<DimEffect> CustomObjectives, CustomClose, CustomFar, CustomDistant;
    internal static ConfigEntry<TerrainEffect> CustomTerrain;
    internal static ConfigEntry<UnknownEffect> CustomUnknown;
    internal static ConfigEntry<float> MapStaticAmount, MapStaticSpeed;
    internal static ConfigEntry<int> MapStaticDetail;
    private static readonly ConfigEntry<ShrinkEffect>[] CustomRules = new ConfigEntry<ShrinkEffect>[DeclutterRules.RuleCount];

    internal static RuleSet ActiveRules { get; private set; } = new RuleSet();
    internal static Limits ActiveLimits { get; private set; }
    internal static bool Peeking { get; private set; }
    /// <summary>1 is untouched, 0 is hidden.</summary>
    internal static float ObjectiveOpacity => Peeking ? 1f : OpacityOf(DeclutterRules.Objectives(Mode.Value, CustomObjectives.Value));
    internal static float OpacityOf(DimEffect effect) => effect switch
    {
        DimEffect.DimLight => DimLightOpacity.Value,
        DimEffect.Dim => DimOpacity.Value,
        DimEffect.DimHeavy => DimHeavyOpacity.Value,
        DimEffect.Hide => 0f,
        _ => 1f
    };
    internal static bool Enabled => Mode.Value != DeclutterMode.Off;

    private static readonly HashSet<string> Reported = new HashSet<string>();
    private Harmony _harmony;
    private static ModeIndicator _indicator;

    private void Awake()
    {
        Logger = base.Logger;
        BindConfig();
        RefreshRules();
        Config.SettingChanged += OnSettingChanged;

        _indicator = gameObject.AddComponent<ModeIndicator>();

        _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        // Patched one at a time: if a game update breaks one hook the others keep working.
        foreach (Type patch in new[]
                 {
                     typeof(RewiredPatch), typeof(CanvasMarkersPatch), typeof(PhysicalMarkersPatch),
                     typeof(MarkerAtlasPatch), typeof(TargetSelectPatch), typeof(CheckExclusionsPatch),
                     typeof(PhysicalObjectivesPatch), typeof(PhysicalObjectiveItemPatch), typeof(CanvasObjectivesPatch)
                 })
        {
            try { _harmony.CreateClassProcessor(patch).Patch(); }
            catch (Exception e) { Logger.LogError($"{patch.Name} not applied: {e}"); }
        }
        Logger.LogInfo($"HUD Declutter {MyPluginInfo.PLUGIN_VERSION} loaded, mode {Mode.Value}");
    }

    private void BindConfig()
    {
        // 0.3 and earlier had one distance each, under Limits. Take the value over and drop the old entry.
        float Migrate(string oldKey, float fallback)
        {
            ConfigEntry<float> old = Config.Bind("Limits", oldKey, fallback);
            float value = old.Value;
            Config.Remove(old.Definition);
            return value;
        }

        ConfigEntry<float> Range(string section, string key, float value, float min, float max, string text) =>
            Config.Bind(section, key, value, new ConfigDescription(text, new AcceptableValueRange<float>(min, max)));

        Mode = Config.Bind("General", "Mode", DeclutterMode.Standard,
            "Off, Light, Standard and Minimal are built in. Custom uses the 'Custom mode' section; editing anything there switches to it.");
        TargetHidden = Config.Bind("General", "TargetHiddenIcons", false,
            "Let the HUD select button pick units whose icon is hidden. Off by default so you cannot lock something you cannot see. You can always select them on the map.");

        DimOpacity = Range("Appearance", "DimOpacity", 0.25f, 0.02f, 1f, "Opacity for the Dim effect.");
        DimLightOpacity = Range("Appearance", "DimLightOpacity", 0.5f, 0.02f, 1f, "Opacity for the DimLight effect.");
        DimHeavyOpacity = Range("Appearance", "DimHeavyOpacity", 0.1f, 0.02f, 1f, "Opacity for the DimHeavy effect.");
        PixelOpacity = Range("Appearance", "PixelOpacity", 1f, 0.02f, 1f, "Opacity of the Pixel2x2 and Pixel1x1 dots.");
        StripeGapOpacity = Range("Appearance", "StripeGapOpacity", 0.1f, 0f, 1f, "Opacity between the stripes.");
        Pattern = Config.Bind("Appearance", "StripePattern", StripePattern.Diagonal, "Pattern used for units behind terrain.");
        Style = Config.Bind("Appearance", "StripeStyle", StripeStyle.Dashed,
            "Dashed cuts the pattern out of the icon's lines. Hatched keeps the outline and fills its inside with the pattern, which is easier to spot but busier. Dots are always cut.");
        StripeSpacing = Range("Appearance", "StripeSpacing", 9f, 3f, 30f,
            "Roughly how many screen pixels each stripe and its gap take up. Larger is bolder; very small values blur into plain dimming.");
        StripeThickness = Range("Appearance", "StripeThickness", 0.33f, 0.15f, 0.85f, "Share of each stripe and gap that is solid.");
        StripedDotScale = Range("Appearance", "StripedDotScale", 1f, 1f, 4f,
            "Size of the game's small dots when striped. 1 keeps their normal size; raise it to make the stripes easier to see.");
        FadeSeconds = Range("Appearance", "FadeSeconds", 0.25f, 0f, 2f, "How long icons take to fade between states. 0 is instant.");

        StripeScrollSpeed = Range("Animation", "StripeScrollSpeed", 0.75f, 0f, 3f, "How many stripes move past per second on striped icons. 0 keeps them still.");
        Pulse = Config.Bind("Animation", "Pulse", PulseTarget.None, "Which decluttered icons slowly pulse in opacity.");
        PulseSpeed = Range("Animation", "PulseSpeed", 0.5f, 0.1f, 3f, "Pulses per second.");
        PulseDepth = Range("Animation", "PulseDepth", 0.6f, 0.1f, 1f, "How far a pulse fades. 1 fades out completely.");

        IndicatorSeconds = Range("Mode indicator", "Seconds", 2.5f, 0f, 10f, "How long the mode is shown on the HUD after it changes. 0 turns this off.");
        IndicatorSize = Range("Mode indicator", "TextSize", 28f, 10f, 80f, "Text size.");
        IndicatorHeight = Range("Mode indicator", "Height", 0.7f, 0f, 1f, "Position on the screen: 0 is the bottom, 1 the top.");

        MapStaticEnabled = Config.Bind("Map", "UnknownStatic", true,
            "On the map and minimap, show static over units whose position is out of date (the '?' state, see UnknownAfterSeconds). Works in every mode except Off.");
        MapStaticAmount = Range("Map", "StaticAmount", 0.21f, 0.03f, 0.6f, "Average share of the icon missing at any moment, here and on the HUD. It varies by up to a third either way, so 0.21 gives about 15 to 30%.");
        MapStaticSpeed = Range("Map", "StaticSpeed", 8f, 1f, 30f, "How many times per second the static changes, here and on the HUD.");
        MapStaticDetail = Config.Bind("Map", "StaticDetail", 8, new ConfigDescription(
            "How many chunks fit across an icon, here and on the HUD. Higher makes them smaller; on the minimap, much above 8 blurs into plain dimming.", new AcceptableValueRange<int>(4, 24)));

        SurfaceCloseKm = Range("Distances", "SurfaceCloseKm", 1.3f, 0f, 200f,
            "Vehicles, ships and buildings nearer than this are not dimmed. Beyond it the BeyondClose rule applies. Terrain stripes apply at any distance, but TerrainBlocked = Hide only hides beyond this. 0 disables the close band.");
        SurfaceFarKm = Range("Distances", "SurfaceFarKm", 12f, 0f, 200f, "Beyond this the BeyondFar rule applies instead of BeyondClose. 0 disables.");
        SurfaceDistantKm = Range("Distances", "SurfaceDistantKm", Migrate("SurfaceDistanceKm", 20f), 0f, 200f, "Beyond this the Distant rule applies instead. 0 disables.");
        AirCloseKm = Range("Distances", "AirCloseKm", 1.9f, 0f, 200f, "The same, for aircraft and missiles.");
        AirFarKm = Range("Distances", "AirFarKm", 35f, 0f, 200f, "The same, for aircraft and missiles.");
        AirDistantKm = Range("Distances", "AirDistantKm", Migrate("AirDistanceKm", 60f), 0f, 200f, "The same, for aircraft and missiles.");
        UnknownAfterSeconds = Range("Limits", "UnknownAfterSeconds", 10f, 4f, 300f,
            "A unit counts as unknown when the game no longer trusts its position (the '?' state) and nobody has seen it for this long.");
        FocusAngle = Range("Limits", "FocusAngle", 15f, 0f, 90f, "Degrees from the centre of your view beyond which the OutsideFocus rule applies. 0 disables.");
        MaxIcons = Config.Bind("Limits", "MaxIcons", 40, new ConfigDescription(
            "Icons in view beyond the nearest this many count as crowded. Protected units do not use up places. 0 disables.",
            new AcceptableValueRange<int>(0, 500)));
        NewContactSeconds = Range("Limits", "NewContactSeconds", 4f, 0f, 30f, "New contacts are shown normally for this long.");

        Threats = Config.Bind("Threats", "ThreatProtection", ThreatProtection.NeverHidden,
            "For enemies that can hurt you and are within reach. Full: never altered. NeverHidden: never dimmed, shrunk or hidden, but still striped behind terrain and shown with static when their position is out of date. None: no exemption. "
            + "Selected targets, missiles your warning system sees and radars locked onto you are always shown in full, whatever this says.");
        ThreatRangeMultiplier = Range("Threats", "ThreatRangeMultiplier", 1.25f, 0.5f, 5f,
            "An enemy is a threat within its longest anti-air weapon range times this.");

        RuleSet defaults = DeclutterRules.ForMode(DeclutterMode.Custom);
        CustomClose = Config.Bind("Custom mode", "BeyondClose", defaults.BeyondClose, "Dimming for units between the Close and Far distances.");
        CustomFar = Config.Bind("Custom mode", "BeyondFar", defaults.BeyondFar, "Dimming for units between the Far and Distant distances.");
        CustomDistant = Config.Bind("Custom mode", "Distant", defaults.Distant, "Dimming for units beyond the Distant distance.");
        CustomTerrain = Config.Bind("Custom mode", "TerrainBlocked", defaults.TerrainBlocked, "Units with terrain between them and your aircraft, at any distance. Hide only hides them past the Close distance; nearer ones are striped.");
        CustomUnknown = Config.Bind("Custom mode", "UnknownPosition", defaults.UnknownPosition, "Units whose position is out of date (the '?' state).");
        string[] text =
        {
            "Units the game already shows as a small dot.",
            "Enemies your selected weapon cannot damage.",
            "Icons away from the centre of your view.",
            "Icons beyond the nearest MaxIcons.",
            "Friendly aircraft.", "Friendly vehicles and ships.", "Friendly buildings, including helipads and hangars.", "Friendly missiles and bombs.",
            "Enemy buildings.", "Units belonging to no faction."
        };
        CustomObjectives = Config.Bind("Custom mode", "Objectives", DimEffect.Hide,
            "Mission objective markers on the HUD: the arrow or dot, the area circle, and the name and distance text, all together. They stay on the map.");
        for (int i = 0; i < CustomRules.Length; i++)
            CustomRules[i] = Config.Bind("Custom mode", ((Rule)i).ToString(), defaults.Shrink[i],
                text[i] + " Changes the icon's size only. If several of these size rules match, the strongest wins, in the order listed: Normal, Minimize, Pixel2x2, Pixel1x1, Hide.");
    }

    private static void OnSettingChanged(object sender, SettingChangedEventArgs args)
    {
        if (args.ChangedSetting.Definition.Section == "Custom mode" && Mode.Value != DeclutterMode.Custom)
            Mode.Value = DeclutterMode.Custom;
        RefreshRules();
        if (args.ChangedSetting == Mode && _indicator != null) _indicator.Show(Mode.Value);
        if (args.ChangedSetting == Pattern || args.ChangedSetting == Style || args.ChangedSetting == StripeThickness || args.ChangedSetting == StripeGapOpacity)
            StripedIcons.QueueRebuild();
        if (args.ChangedSetting == MapStaticAmount || args.ChangedSetting == MapStaticDetail)
        {
            StripedIcons.QueueRebuild();
            MapStatic.QueueRebuild();
        }
    }

    private static void RefreshRules()
    {
        RuleSet rules = DeclutterRules.ForMode(Mode.Value);
        if (Mode.Value == DeclutterMode.Custom)
        {
            rules.BeyondClose = CustomClose.Value;
            rules.BeyondFar = CustomFar.Value;
            rules.Distant = CustomDistant.Value;
            rules.TerrainBlocked = CustomTerrain.Value;
            rules.UnknownPosition = CustomUnknown.Value;
            for (int i = 0; i < CustomRules.Length; i++) rules.Shrink[i] = CustomRules[i].Value;
        }
        ActiveRules = rules;
        ActiveLimits = new Limits
        {
            Surface = Metres(SurfaceCloseKm, SurfaceFarKm, SurfaceDistantKm),
            Air = Metres(AirCloseKm, AirFarKm, AirDistantKm),
            FocusAngle = FocusAngle.Value,
            Threats = Threats.Value
        };
    }

    private static DistanceLimits Metres(ConfigEntry<float> close, ConfigEntry<float> far, ConfigEntry<float> distant) =>
        new DistanceLimits { Close = close.Value * 1000f, Far = far.Value * 1000f, Distant = distant.Value * 1000f };

    private void Update()
    {
        try { StripedIcons.Poll(); }
        catch (Exception e) { Report("stripe pattern", e); }
        try { MapStatic.Poll(); }
        catch (Exception e) { Report("map static", e); }
        try { PollInput(); }
        catch (Exception e) { Report("input", e); }
    }

    private static void PollInput()
    {
        Rewired.Player input = GameManager.playerInput;
        if (input == null || !GameManager.flightControlsEnabled)
        {
            Peeking = false;
            return;
        }
        Peeking = PeekActionId >= 0 && input.GetButton(PeekActionId);
        if (CycleActionId < 0 || !input.GetButtonDown(CycleActionId)) return;
        Mode.Value = (DeclutterMode)(((int)Mode.Value + 1) % Enum.GetValues(typeof(DeclutterMode)).Length);
    }

    /// <summary>Hooks run every frame for every icon, so each distinct failure is logged once, not thousands of times.</summary>
    internal static void Report(string where, Exception e)
    {
        if (Reported.Add(where + e.GetType().Name)) Logger.LogError($"{where}: {e}");
    }

    private void OnDestroy()
    {
        Config.SettingChanged -= OnSettingChanged;
        _harmony?.UnpatchSelf();
        CanvasMarkers.Restore(SceneSingleton<CombatHUD>.i);
        UnitTracker.Reset(null);
        StripedIcons.Dispose();
        MapStatic.Dispose();
        if (_indicator != null) Destroy(_indicator);
    }
}
