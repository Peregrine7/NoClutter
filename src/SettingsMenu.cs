using System;
using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;

namespace HudDeclutter;

/// <summary>
/// The controls used in Configuration Manager. Each draws its whole row, label and reset button
/// included, because the menu's own label column leaves too little room for a row of buttons.
/// The number of controls must not depend on a value that can change mid-frame, or IMGUI's layout breaks.
/// </summary>
internal static class SettingsMenu
{
    private const float LabelWidth = 150f, FieldWidth = 48f, UnitWidth = 26f;
    private static readonly Color Selected = new Color(0.35f, 0.9f, 0.45f);
    private static GUIStyle _note;
    private static string _typed, _typedIn;

    /// <summary>A row of buttons, one per value of the enum.</summary>
    /// <param name="rule">Only used by Custom mode: faded in the others, and clicking it switches to Custom.</param>
    internal static Action<ConfigEntryBase> Choice(string name, string[] labels, int columns, bool rule) => entry =>
    {
        using (new Fade(rule))
        using (new GUILayout.HorizontalScope())
        {
            Label(entry, name);
            Buttons(entry, labels, columns, rule);
            Reset(entry);
        }
    };

    /// <param name="scale">What the shown number is multiplied by: 100 for a percentage.</param>
    /// <param name="wide">Gives small values more of the slider.</param>
    internal static Action<ConfigEntryBase> Slider(string name, float min, float max, float step, string unit, float scale, bool wide) => entry =>
    {
        using (new GUILayout.HorizontalScope())
        {
            Label(entry, name);
            Number(entry, min, max, step, scale, wide);
            GUILayout.Label(unit, GUILayout.Width(UnitWidth));
            Reset(entry);
        }
    };

    internal static Action<ConfigEntryBase> Toggle(string name) => entry =>
    {
        using (new GUILayout.HorizontalScope())
        {
            Label(entry, name);
            bool on = (bool)entry.BoxedValue;
            if (GUILayout.Toggle(on, on ? " On" : " Off", GUILayout.ExpandWidth(true)) != on) entry.BoxedValue = !on;
            Reset(entry);
        }
    };

    /// <summary>One distance band: where it starts for ground and air units, and how much it dims.</summary>
    internal static Action<ConfigEntryBase> Band(string name, ConfigEntryBase surface, ConfigEntryBase air, float maxKm, string[] labels) => entry =>
    {
        using (new GUILayout.VerticalScope())
        {
            using (new GUILayout.HorizontalScope())
            {
                Label(entry, name);
                GUILayout.Label(new GUIContent("Ground", surface.Description.Description), GUILayout.Width(48f));
                Number(surface, 0f, maxKm, 0.1f, 1f, true);
                GUILayout.Label(new GUIContent("  Air", air.Description.Description), GUILayout.Width(30f));
                Number(air, 0f, maxKm, 0.1f, 1f, true);
                GUILayout.Label("km", GUILayout.Width(UnitWidth));
                Reset(entry, surface, air);
            }
            using (new Fade(true))
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Label("", GUILayout.Width(LabelWidth));
                Buttons(entry, labels, labels.Length, true);
            }
            GUILayout.Space(4f);
        }
    };

    internal static Action<ConfigEntryBase> ModePicker(string name) => entry =>
    {
        using (new GUILayout.VerticalScope())
        {
            using (new GUILayout.HorizontalScope())
            {
                Label(entry, name);
                Buttons(entry, Enum.GetNames(typeof(DeclutterMode)), 5, false);
                Reset(entry);
            }
            Note((DeclutterMode)entry.BoxedValue switch
            {
                DeclutterMode.Off => "The game's normal HUD.",
                DeclutterMode.Light => "Dims distant icons, stripes the ones behind terrain and puts static on out-of-date positions. Hides nothing.",
                DeclutterMode.Standard => "Also hides very distant units, neutral units, friendly buildings and missiles, and objectives.",
                DeclutterMode.Minimal => "Leaves little more than threats and nearby enemies.",
                _ => "Uses the rules you set below."
            } + ((DeclutterMode)entry.BoxedValue == DeclutterMode.Custom ? "" : " The faded rules below belong to Custom mode; click one to switch to it."));
        }
    };

    /// <summary>A choice with a fixed note above it.</summary>
    internal static Action<ConfigEntryBase> WithNote(string note, Action<ConfigEntryBase> drawer) => entry =>
    {
        using (new GUILayout.VerticalScope())
        {
            Note(note);
            drawer(entry);
        }
    };

    private static void Label(ConfigEntryBase entry, string name) =>
        GUILayout.Label(new GUIContent(name, entry.Description.Description), GUILayout.Width(LabelWidth));

    private static void Note(string text)
    {
        _note ??= new GUIStyle(GUI.skin.label) { wordWrap = true, fontStyle = FontStyle.Italic };
        GUILayout.Label(text, _note);
    }

    private static void Buttons(ConfigEntryBase entry, string[] labels, int columns, bool rule)
    {
        Array values = Enum.GetValues(entry.SettingType);
        Color background = GUI.backgroundColor;
        using (new GUILayout.VerticalScope())
            for (int row = 0; row < values.Length; row += columns)
                using (new GUILayout.HorizontalScope())
                    for (int i = row; i < Math.Min(row + columns, values.Length); i++)
                    {
                        object value = values.GetValue(i);
                        bool on = value.Equals(entry.BoxedValue);
                        GUI.backgroundColor = on ? Selected : background;
                        // Equal minimum widths, so the columns line up from one row to the next.
                        bool clicked = GUILayout.Toggle(on, labels[i], GUI.skin.button, GUILayout.MinWidth(10f), GUILayout.ExpandWidth(true)) != on;
                        GUI.backgroundColor = background;
                        if (!clicked) continue;
                        entry.BoxedValue = value;
                        // Changing a rule does this anyway, but clicking the value it already had does not count as a change.
                        if (rule) Plugin.Mode.Value = DeclutterMode.Custom;
                    }
    }

    private static void Number(ConfigEntryBase entry, float min, float max, float step, float scale, bool wide)
    {
        float value = Convert.ToSingle(entry.BoxedValue, CultureInfo.InvariantCulture);
        float position = ToSlider(value, min, max, wide);
        float moved = GUILayout.HorizontalSlider(position, 0f, 1f, GUILayout.MinWidth(40f), GUILayout.ExpandWidth(true));
        if (Math.Abs(moved - position) > 0.0005f) Set(entry, FromSlider(moved, min, max, step, wide));

        // Half-typed text ("1." or nothing) is kept while the box has focus, and applied once it is a valid number.
        string id = entry.Definition.ToString();
        bool typing = GUI.GetNameOfFocusedControl() == id;
        string shown = typing && _typedIn == id ? _typed : Text(value, scale);
        GUI.SetNextControlName(id);
        string text = GUILayout.TextField(shown, GUILayout.Width(FieldWidth));
        if (text != shown)
        {
            _typed = text;
            _typedIn = id;
            if (TryParse(text, min, max, scale, out float number)) Set(entry, number);
        }
        else if (Math.Abs(moved - position) > 0.0005f || !typing && _typedIn == id) _typedIn = null;
    }

    internal static string Text(float value, float scale) => (value * scale).ToString(scale == 1f ? "0.##" : "0", CultureInfo.InvariantCulture);

    internal static bool TryParse(string text, float min, float max, float scale, out float value)
    {
        bool valid = float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        value /= scale;
        return valid && value >= min - 0.0001f && value <= max + 0.0001f;
    }

    internal static float ToSlider(float value, float min, float max, bool wide)
    {
        float share = (value - min) / (max - min);
        return wide ? (float)Math.Sqrt(Math.Max(0f, share)) : share;
    }

    internal static float FromSlider(float position, float min, float max, float step, bool wide)
    {
        double value = min + (max - min) * (wide ? position * position : position);
        return (float)Math.Min(max, Math.Max(min, Math.Round(Math.Round(value / step) * step, 4)));
    }

    private static void Set(ConfigEntryBase entry, float value) =>
        entry.BoxedValue = entry.SettingType == typeof(int) ? (object)(int)Math.Round(value) : value;

    private static void Reset(params ConfigEntryBase[] entries)
    {
        if (!GUILayout.Button("Reset", GUILayout.ExpandWidth(false))) return;
        foreach (ConfigEntryBase entry in entries) entry.BoxedValue = entry.DefaultValue;
        _typedIn = null;
    }

    private readonly struct Fade : IDisposable
    {
        private readonly Color _before;

        internal Fade(bool rule)
        {
            _before = GUI.color;
            if (rule && Plugin.Mode.Value != DeclutterMode.Custom) GUI.color = new Color(_before.r, _before.g, _before.b, _before.a * 0.5f);
        }

        public void Dispose() => GUI.color = _before;
    }
}
