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
    private const string CustomSection = "Custom mode";
    private const float MaxKm = 200f;
    internal static int CycleActionId = -1, PeekActionId = -1;

    internal static new ManualLogSource Logger;
    internal static ConfigEntry<DeclutterMode> Mode;
    internal static ConfigEntry<float> DimLightOpacity, DimOpacity, DimHeavyOpacity, PixelOpacity, FadeSeconds;
    internal static ConfigEntry<StripePattern> Pattern;
    internal static ConfigEntry<StripeStyle> Style;
    internal static ConfigEntry<float> StripeGapOpacity, StripeSpacing, StripeThickness, StripedDotScale, LockedCutSize;
    internal static ConfigEntry<PulseTarget> Pulse;
    internal static ConfigEntry<float> StripeScrollSpeed, PulseSpeed, PulseDepth;
    internal static ConfigEntry<float> IndicatorSeconds, IndicatorSize, IndicatorHeight;
    internal static ConfigEntry<float> SurfaceCloseKm, SurfaceFarKm, SurfaceDistantKm, AirCloseKm, AirFarKm, AirDistantKm;
    internal static ConfigEntry<float> UnknownAfterSeconds, FocusAngle, NewContactSeconds;
    internal static ConfigEntry<int> MaxIcons;
    internal static ConfigEntry<ThreatProtection> Threats;
    internal static ConfigEntry<float> ThreatRangeMultiplier;
    internal static ConfigEntry<bool> TargetHidden, MapStaticEnabled, OwnMissilesFull, OnlyApproachingMissiles;
    internal static ConfigEntry<ShrinkEffect> OtherMissilesSize;
    internal static ConfigEntry<DimEffect> OtherMissilesDim;
    internal static ConfigEntry<float> ApproachAngle;
    internal static ConfigEntry<DimEffect> CustomObjectives, CustomClose, CustomFar, CustomDistant;
    internal static ConfigEntry<TerrainEffect> CustomTerrain;
    internal static ConfigEntry<UnknownEffect> CustomUnknown;
    internal static ConfigEntry<float> MapStaticAmount, MapStaticSpeed, NoiseOpacity;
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
        BindConfig(Config);
        RefreshRules();
        Config.SettingChanged += OnSettingChanged;

        _indicator = gameObject.AddComponent<ModeIndicator>();

        _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        // Patched one at a time: if a game update breaks one hook the others keep working.
        foreach (Type patch in new[]
                 {
                     typeof(RewiredPatch), typeof(CanvasMarkersPatch), typeof(PhysicalMarkersPatch),
                     typeof(MarkerAtlasPatch), typeof(TargetSelectPatch), typeof(CheckExclusionsPatch),
                     typeof(PhysicalObjectivesPatch), typeof(PhysicalObjectiveItemPatch), typeof(CanvasObjectivesPatch),
                     typeof(PhysicalGearFilterPatch)
                 })
        {
            try { _harmony.CreateClassProcessor(patch).Patch(); }
            catch (Exception e) { Logger.LogError($"{patch.Name} not applied: {e}"); }
        }
        Logger.LogInfo($"HUD Declutter {MyPluginInfo.PLUGIN_VERSION} loaded, mode {Mode.Value}");
    }

    /// <summary>
    /// Section and key say where a setting is stored and must stay as they are, or saved values are lost.
    /// Where it appears in the menu is separate: the current category, in the order bound here.
    /// </summary>
    internal static void BindConfig(ConfigFile config)
    {
        string category = "";
        int order = 0;
        ConfigurationManagerAttributes Menu(string name, Action<ConfigEntryBase> drawer, bool advanced) => new ConfigurationManagerAttributes
        {
            Category = category, DispName = name, Order = --order, CustomDrawer = drawer, IsAdvanced = advanced,
            HideSettingName = true, HideDefaultButton = true
        };
        ConfigEntry<T> Choice<T>(string section, string key, string name, T value, string[] labels, string text, int columns = 5, bool advanced = false, string note = null)
        {
            Action<ConfigEntryBase> drawer = SettingsMenu.Choice(name, labels, columns, section == CustomSection);
            if (note != null) drawer = SettingsMenu.WithNote(note, drawer);
            return config.Bind(section, key, value, new ConfigDescription(text, null, Menu(name, drawer, advanced)));
        }
        ConfigEntry<float> Slider(string section, string key, string name, float value, float min, float max, float step, string unit, string text, bool wide = false, bool advanced = false) =>
            config.Bind(section, key, value, new ConfigDescription(text, new AcceptableValueRange<float>(min, max),
                Menu(name, SettingsMenu.Slider(name, min, max, step, unit, unit == "%" ? 100f : 1f, wide), advanced)));
        ConfigEntry<int> Whole(string section, string key, string name, int value, int min, int max, string text, bool wide = false) =>
            config.Bind(section, key, value, new ConfigDescription(text, new AcceptableValueRange<int>(min, max),
                Menu(name, SettingsMenu.Slider(name, min, max, 1f, "", 1f, wide), false)));
        ConfigEntry<bool> Toggle(string section, string key, string name, bool value, string text) =>
            config.Bind(section, key, value, new ConfigDescription(text, null, Menu(name, SettingsMenu.Toggle(name), false)));
        // Not listed on its own: shown as part of its band's row.
        ConfigEntry<float> Km(string key, float value, string text) =>
            config.Bind("Distances", key, value, new ConfigDescription(text, new AcceptableValueRange<float>(0f, MaxKm), new ConfigurationManagerAttributes { Browsable = false }));
        // 0.3 and earlier had one distance each, under Limits. Take the value over and drop the old entry.
        float Migrate(string oldKey, float fallback)
        {
            ConfigEntry<float> old = config.Bind("Limits", oldKey, fallback);
            float value = old.Value;
            config.Remove(old.Definition);
            return value;
        }

        string[] dim = { "Normal", "Light", "Medium", "Heavy", "Hide" }, shrink = { "Normal", "Dot", "2x2 px", "1 px", "Hide" };
        RuleSet defaults = DeclutterRules.ForMode(DeclutterMode.Custom);
        void Size(Rule rule, string name, string text) =>
            CustomRules[(int)rule] = Choice(CustomSection, rule.ToString(), name, defaults[rule], shrink,
                text + " Changes the icon's size only. If several size rules match, the strongest wins: Normal, Minimize (the game's small dot), Pixel2x2, Pixel1x1, Hide.");

        SurfaceCloseKm = Km("SurfaceCloseKm", 1.3f,
            "Vehicles, ships and buildings nearer than this are not dimmed. Beyond it the BeyondClose rule applies. Terrain stripes apply at any distance, but TerrainBlocked = Hide only hides beyond this. 0 disables the close band.");
        SurfaceFarKm = Km("SurfaceFarKm", 12f, "Vehicles, ships and buildings: beyond this the BeyondFar rule applies instead of BeyondClose. 0 disables.");
        SurfaceDistantKm = Km("SurfaceDistantKm", Migrate("SurfaceDistanceKm", 20f), "Vehicles, ships and buildings: beyond this the Distant rule applies instead. 0 disables.");
        AirCloseKm = Km("AirCloseKm", 10f, "The same, for aircraft and missiles.");
        AirFarKm = Km("AirFarKm", 35f, "The same, for aircraft and missiles.");
        AirDistantKm = Km("AirDistantKm", Migrate("AirDistanceKm", 100f), "The same, for aircraft and missiles.");

        category = "Mode";
        Mode = config.Bind("General", "Mode", DeclutterMode.Standard, new ConfigDescription(
            "Off, Light, Standard and Minimal are built in. Custom uses the 'Custom mode' section; editing anything there switches to it.",
            null, Menu("Mode", SettingsMenu.ModePicker("Mode"), false)));
        TargetHidden = Toggle("General", "TargetHiddenIcons", "Select hidden icons", false,
            "Let the HUD select button pick units whose icon is hidden. Off by default so you cannot lock something you cannot see. You can always select them on the map.");

        category = "Distance: dims icons";
        ConfigEntry<DimEffect> Band(string key, string name, DimEffect value, ConfigEntry<float> surface, ConfigEntry<float> air, string text) =>
            config.Bind(CustomSection, key, value, new ConfigDescription(text, null, Menu(name, SettingsMenu.Band(name, surface, air, MaxKm, dim), false)));
        CustomClose = Band("BeyondClose", "Beyond close", defaults.BeyondClose, SurfaceCloseKm, AirCloseKm, "Dimming for units between the Close and Far distances. Nearer ones are never dimmed.");
        CustomFar = Band("BeyondFar", "Beyond far", defaults.BeyondFar, SurfaceFarKm, AirFarKm, "Dimming for units between the Far and Distant distances.");
        CustomDistant = Band("Distant", "Beyond distant", defaults.Distant, SurfaceDistantKm, AirDistantKm, "Dimming for units beyond the Distant distance.");
        DimLightOpacity = Slider("Appearance", "DimLightOpacity", "Light opacity", 0.5f, 0.02f, 1f, 0.01f, "%", "Opacity for the DimLight effect.");
        DimOpacity = Slider("Appearance", "DimOpacity", "Medium opacity", 0.25f, 0.02f, 1f, 0.01f, "%", "Opacity for the Dim effect.");
        DimHeavyOpacity = Slider("Appearance", "DimHeavyOpacity", "Heavy opacity", 0.1f, 0.02f, 1f, 0.01f, "%", "Opacity for the DimHeavy effect.");

        category = "Behind terrain: stripes icons";
        CustomTerrain = Choice(CustomSection, "TerrainBlocked", "Behind terrain", defaults.TerrainBlocked, new[] { "Normal", "Striped", "Hide" },
            "Units with terrain between them and your aircraft, at any distance. Hide only hides them past the Close distance; nearer ones are striped.");
        Pattern = Choice("Appearance", "StripePattern", "Pattern", StripePattern.Diagonal, new[] { "Diagonal", "Reversed", "Horizontal", "Vertical", "Cross-hatch", "Checker" },
            "Pattern used for units behind terrain.", 3);
        Style = Choice("Appearance", "StripeStyle", "Style", StripeStyle.Dashed, new[] { "Dashed", "Hatched" },
            "Dashed cuts the pattern out of the icon's lines. Hatched keeps the outline and fills its inside with the pattern, which is easier to spot but busier. Dots are always cut.");
        StripeThickness = Slider("Appearance", "StripeThickness", "Stripe thickness", 0.33f, 0.15f, 0.85f, 0.01f, "%", "Share of each stripe and gap that is solid.");
        StripeGapOpacity = Slider("Appearance", "StripeGapOpacity", "Gap opacity", 0.1f, 0f, 1f, 0.01f, "%", "Opacity between the stripes.");
        LockedCutSize = Slider("Appearance", "LockedCutSize", "Cuts on locked targets", 0.2f, 0f, 0.5f, 0.01f, "%", "Anything you lock, and missiles locked onto you, stay at full size and brightness but get thin cuts while behind terrain. This is the share of the icon cut away. 0 turns them off, as does setting 'Behind terrain' to Normal.");
        StripeScrollSpeed = Slider("Animation", "StripeScrollSpeed", "Scroll speed", 0.75f, 0f, 3f, 0.05f, "/s", "How many stripes move past per second on striped icons. 0 keeps them still.");

        category = "Out-of-date position: static";
        CustomUnknown = Choice(CustomSection, "UnknownPosition", "On the HUD", defaults.UnknownPosition, new[] { "Normal", "Static", "Hide" },
            "Units whose position is out of date (the '?' state).");
        MapStaticEnabled = Toggle("Map", "UnknownStatic", "On the map", true,
            "On the map and minimap, show static over units whose position is out of date (the '?' state, see UnknownAfterSeconds). Works in every mode except Off.");
        UnknownAfterSeconds = Slider("Limits", "UnknownAfterSeconds", "Not seen for", 10f, 4f, 300f, 1f, "s",
            "A unit counts as unknown when the game no longer trusts its position (the '?' state) and nobody has seen it for this long.", true);
        MapStaticAmount = Slider("Map", "StaticAmount", "Amount missing", 0.21f, 0.03f, 0.6f, 0.01f, "%", "Average share of the icon missing at any moment, on the map and the HUD. It varies by up to a third either way, so 0.21 gives about 15 to 30%.");
        NoiseOpacity = Slider("Map", "NoiseOpacity", "Added noise", 0.1f, 0f, 0.5f, 0.01f, "%", "Faint squares scattered over the icon's shape, on top of the missing chunks, on the map and the HUD. This is their opacity compared with the icon's; they take its colour. 0 turns them off.");
        MapStaticSpeed = Slider("Map", "StaticSpeed", "Changes", 8f, 1f, 30f, 1f, "/s", "How many times per second the static changes, on the map and the HUD.");
        MapStaticDetail = Whole("Map", "StaticDetail", "Detail", 8, 4, 24,
            "How many chunks fit across an icon, on the map and the HUD. Higher makes them smaller; on the minimap, much above 8 blurs into plain dimming.");

        category = "Unit types and objectives";
        Size(Rule.FriendlyAircraft, "Friendly aircraft", "Friendly aircraft.");
        Size(Rule.FriendlySurface, "Friendly vehicles, ships", "Friendly vehicles and ships.");
        Size(Rule.FriendlyBuildings, "Friendly buildings", "Friendly buildings, including helipads and hangars.");
        Size(Rule.FriendlyMissiles, "Friendly missiles", "Friendly missiles and bombs. Your own are exempt while 'Own missiles always full' is on.");
        Size(Rule.EnemyBuildings, "Enemy buildings", "Enemy buildings.");
        Size(Rule.Neutral, "Neutral units", "Units belonging to no faction.");
        CustomObjectives = Choice(CustomSection, "Objectives", "Objectives", DimEffect.Hide, dim,
            "Mission objective markers on the HUD: the arrow or dot, the area circle, and the name and distance text, all together. They stay on the map.");

        category = "Situational";
        Size(Rule.WrongWeapon, "Wrong weapon for it", "Enemies your selected weapon cannot damage.");
        Size(Rule.GameMinimized, "Already a small dot", "Units the game already shows as a small dot.");
        Size(Rule.OutsideFocus, "Away from view centre", "Icons away from the centre of your view.");
        FocusAngle = Slider("Limits", "FocusAngle", "    further than", 15f, 0f, 90f, 1f, "°", "Degrees from the centre of your view beyond which the OutsideFocus rule applies. 0 disables.");
        Size(Rule.Crowded, "Too many icons", "Icons beyond the nearest MaxIcons.");
        MaxIcons = Whole("Limits", "MaxIcons", "    more than", 40, 0, 500,
            "Icons in view beyond the nearest this many count as crowded. Protected units do not use up places. 0 disables.", true);

        category = "Threats and missiles";
        Threats = Choice("Threats", "ThreatProtection", "Other threats", ThreatProtection.NeverHidden, new[] { "Always full", "Never hidden", "No exemption" },
            "For enemies that can hurt you and are within reach. Full: never altered. NeverHidden: never dimmed, shrunk or hidden, but still striped behind terrain and shown with static when their position is out of date. None: no exemption. "
            + "Whatever this says, missiles aimed at you (flashing yellow) are always shown in full, on the map too and with the landing gear down. So are selected targets and radars locked onto you.",
            note: "Missiles aimed at you (flashing yellow) are always shown in full, even with the landing gear down. No setting here changes that; only Off mode returns to the game's own behaviour.");
        OwnMissilesFull = Toggle("Threats", "OwnMissilesFull", "Own missiles always full", true,
            "Missiles, bombs and rockets you fired are always shown at full size and brightness, however far away, behind terrain, and with the landing gear down. Overrides the friendly missiles rule for them. Works in every mode except Off.");
        OnlyApproachingMissiles = Toggle("Threats", "OnlyApproachingMissiles", "Only missiles facing you", true,
            "Keep an enemy missile fully visible only while it points roughly towards you with no terrain in between. Other enemy missiles get the size and dimming below, and follow the distance, terrain and other rules like any other unit. "
            + "Missiles locked onto you (flashing yellow) always keep their full size and brightness, whichever way they point and even behind terrain. Works in every mode except Off.");
        ApproachAngle = Slider("Threats", "ApproachAngle", "    facing within", 45f, 5f, 180f, 1f, "°",
            "How far from pointing straight at you a missile can be and still count as facing you. Used while 'Only missiles facing you' is on.");
        OtherMissilesSize = Choice("Threats", "OtherMissilesSize", "    others: size", ShrinkEffect.Pixel2x2, shrink,
            "Size of enemy missiles that are not facing you or are behind terrain, while 'Only missiles facing you' is on. If another size rule also matches, the strongest wins.");
        OtherMissilesDim = Choice("Threats", "OtherMissilesDim", "    others: dimming", DimEffect.DimLight, dim,
            "Dimming of enemy missiles that are not facing you or are behind terrain, while 'Only missiles facing you' is on. If distance dims them more, that is used instead.");
        ThreatRangeMultiplier = Slider("Threats", "ThreatRangeMultiplier", "Threat range", 1.25f, 0.5f, 5f, 0.05f, "x",
            "An enemy is a threat within its longest anti-air weapon range times this.");
        NewContactSeconds = Slider("Limits", "NewContactSeconds", "Show new contacts for", 4f, 0f, 30f, 0.5f, "s", "New contacts are shown normally for this long.");

        category = "Advanced";
        FadeSeconds = Slider("Appearance", "FadeSeconds", "Fade time", 0.25f, 0f, 2f, 0.05f, "s", "How long icons take to fade between states. 0 is instant.", advanced: true);
        PixelOpacity = Slider("Appearance", "PixelOpacity", "Pixel dot opacity", 1f, 0.02f, 1f, 0.01f, "%", "Opacity of the Pixel2x2 and Pixel1x1 dots.", advanced: true);
        StripeSpacing = Slider("Appearance", "StripeSpacing", "Stripe spacing", 9f, 3f, 30f, 0.5f, "px",
            "Roughly how many screen pixels each stripe and its gap take up. Larger is bolder; very small values blur into plain dimming.", advanced: true);
        StripedDotScale = Slider("Appearance", "StripedDotScale", "Striped dot size", 1f, 1f, 4f, 0.1f, "x",
            "Size of the game's small dots when striped. 1 keeps their normal size; raise it to make the stripes easier to see.", advanced: true);
        Pulse = Choice("Animation", "Pulse", "Pulse", PulseTarget.None, new[] { "None", "Striped", "Dimmed", "Pixel dots", "All", "Static" }, "Which decluttered icons slowly pulse in opacity.", 3, true);
        PulseSpeed = Slider("Animation", "PulseSpeed", "Pulse speed", 0.5f, 0.1f, 3f, 0.05f, "/s", "Pulses per second.", advanced: true);
        PulseDepth = Slider("Animation", "PulseDepth", "Pulse depth", 0.6f, 0.1f, 1f, 0.01f, "%", "How far a pulse fades. 1 fades out completely.", advanced: true);
        IndicatorSeconds = Slider("Mode indicator", "Seconds", "Show mode name for", 2.5f, 0f, 10f, 0.5f, "s", "How long the mode is shown on the HUD after it changes. 0 turns this off.", advanced: true);
        IndicatorSize = Slider("Mode indicator", "TextSize", "Mode name size", 28f, 10f, 80f, 1f, "", "Text size.", advanced: true);
        IndicatorHeight = Slider("Mode indicator", "Height", "Mode name height", 0.7f, 0f, 1f, 0.01f, "%", "Position on the screen: 0 is the bottom, 1 the top.", advanced: true);
    }

    private static void OnSettingChanged(object sender, SettingChangedEventArgs args)
    {
        if (args.ChangedSetting.Definition.Section == CustomSection && Mode.Value != DeclutterMode.Custom)
            Mode.Value = DeclutterMode.Custom;
        RefreshRules();
        if (args.ChangedSetting == Mode && _indicator != null) _indicator.Show(Mode.Value);
        if (args.ChangedSetting == Pattern || args.ChangedSetting == Style || args.ChangedSetting == StripeThickness || args.ChangedSetting == StripeGapOpacity || args.ChangedSetting == LockedCutSize)
            StripedIcons.QueueRebuild();
        if (args.ChangedSetting == MapStaticAmount || args.ChangedSetting == MapStaticDetail || args.ChangedSetting == NoiseOpacity)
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
            Threats = Threats.Value,
            OnlyApproachingMissiles = OnlyApproachingMissiles.Value,
            OtherMissilesSize = OtherMissilesSize.Value,
            OtherMissilesDim = OtherMissilesDim.Value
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
