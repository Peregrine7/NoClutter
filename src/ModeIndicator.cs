using HarmonyLib;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HudDeclutter;

/// <summary>Briefly shows the mode on the HUD after it changes, however it was changed.</summary>
internal sealed class ModeIndicator : MonoBehaviour
{
    private const float FadeTime = 0.4f;
    private static readonly AccessTools.FieldRef<CombatHUD, TextMeshProUGUI> GameText =
        AccessTools.FieldRefAccess<CombatHUD, TextMeshProUGUI>("targetInfo");
    private TextMeshProUGUI _text;
    private Canvas _canvas;
    private float _hideAt;

    internal void Show(DeclutterMode mode)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (Plugin.IndicatorSeconds.Value <= 0f || hud == null || hud.aircraft == null) return;
        if (_text == null) Create();

        TextMeshProUGUI game = GameText(hud);
        if (game != null) _text.font = game.font; // Match the HUD's own lettering.
        _text.fontSize = Plugin.IndicatorSize.Value;
        _text.color = ThemeManager.Active != null ? ThemeManager.Active.ColorTheme.AllClear : Color.green;
        _text.text = "DECLUTTER: " + mode.ToString().ToUpperInvariant();
        var rect = (RectTransform)_text.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, Plugin.IndicatorHeight.Value);
        rect.anchoredPosition = Vector2.zero;
        _hideAt = Time.unscaledTime + Plugin.IndicatorSeconds.Value;
        _canvas.enabled = true;
    }

    // Its own canvas, so it looks the same with either HUD style and any camera.
    private void Create()
    {
        var root = new GameObject("HudDeclutterIndicator");
        root.transform.SetParent(transform, false);
        _canvas = root.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 100;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;

        var label = new GameObject("Text");
        label.transform.SetParent(root.transform, false);
        _text = label.AddComponent<TextMeshProUGUI>();
        _text.alignment = TextAlignmentOptions.Center;
        _text.raycastTarget = false;
        ((RectTransform)_text.transform).sizeDelta = new Vector2(900f, 80f);
    }

    private void Update()
    {
        if (_canvas == null || !_canvas.enabled) return;
        float left = _hideAt - Time.unscaledTime;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (left <= 0f || hud == null || hud.aircraft == null) _canvas.enabled = false;
        else _text.alpha = Mathf.Clamp01(left / FadeTime);
    }
}
