using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// The UI scaffolding every visualizer prompt is built from.
/// <para>
/// These six helpers existed as a private copy inside each of the twelve
/// visualizers — the same rect, the same text, the same button, twelve times over,
/// differing only in a parameter name or whether a child object was called "T" or
/// "Text". That is how the same UI bug kept appearing twelve times: the status
/// message hidden behind the buttons was found in Trends, then in Predictions, then
/// in Distribution, because each one was a copy of the same layout.
/// </para>
/// <para>
/// Each visualizer keeps a one-line private shim so its call sites are unchanged,
/// but the behaviour now lives here, once.
/// </para>
/// </summary>
public static class VisualizerUI
{
    /// <summary>Empty RectTransform parented to <paramref name="parent"/>.</summary>
    public static RectTransform CreateRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    /// <summary>Text filling its parent, with the project font already assigned.</summary>
    public static TMP_Text CreateText(Transform parent, string name, string value,
        float fontSize, TextAlignmentOptions alignment, Color color)
    {
        RectTransform rt = CreateRect(parent, name);
        Stretch(rt);
        var txt = rt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = value;
        txt.fontSize = fontSize;
        txt.alignment = alignment;
        txt.color = color;
        AssignDefaultFont(txt);
        return txt;
    }

    /// <summary>
    /// Blue button with a centred caption. The colour block keeps a white tint with
    /// a brighter highlight, so the base colour can be overridden per button (the
    /// depth and bin selectors use that to show which option is active).
    /// </summary>
    public static Button CreateButton(Transform parent, string name, string label, float fontSize)
    {
        RectTransform rt = CreateRect(parent, name);
        var img = rt.gameObject.AddComponent<Image>();
        img.color = new Color(0.25f, 0.42f, 1f, 1f);

        var btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        ColorBlock cb = btn.colors;
        cb.colorMultiplier = 1f;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1.45f, 1.45f, 1.45f, 1f);
        cb.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
        cb.selectedColor = Color.white;
        cb.disabledColor = Color.white;
        btn.colors = cb;

        TMP_Text txt = CreateText(rt, "Text", label, fontSize, TextAlignmentOptions.Center, Color.white);
        Stretch(txt.rectTransform);
        return btn;
    }

    /// <summary>Makes a rect fill its parent.</summary>
    public static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;
        rt.anchoredPosition = Vector2.zero;
    }

    /// <summary>Fixed-size rect positioned relative to the centre of its parent.</summary>
    public static void AnchorCenter(RectTransform rt, Vector2 size, Vector2 position)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = position;
    }

    public static void AssignDefaultFont(TMP_Text txt)
    {
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
    }

    /// <summary>
    /// The "Data quality view" switch: a pill centred at the bottom of the screen
    /// whose whole surface is the toggle. It started in the decision tree and every
    /// visualizer now uses it, instead of each one drawing its own checkbox row.
    /// Returns the overlay canvas; destroying it removes the switch.
    /// </summary>
    public static GameObject CreateQualityToggle(string name, bool isOn, UnityAction<bool> onChanged)
    {
        var canvasGo = new GameObject(name);
        var cvs = canvasGo.AddComponent<Canvas>();
        cvs.renderMode = RenderMode.ScreenSpaceOverlay; cvs.sortingOrder = 60;
        var sc = canvasGo.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        RectTransform rowRT = CreateRect(canvasGo.transform, "Row");
        rowRT.anchorMin = new Vector2(0.5f, 0f); rowRT.anchorMax = new Vector2(0.5f, 0f);
        rowRT.pivot = new Vector2(0.5f, 0f); rowRT.sizeDelta = new Vector2(280f, 48f);
        rowRT.anchoredPosition = new Vector2(0f, 20f);

        // Off: dark like the rest of the chrome. On: the project's button blue, so
        // the switch shows its state without a checkbox.
        Color offColor = new Color(0.10f, 0.10f, 0.16f, 0.92f);
        Color onColor  = new Color(0.25f, 0.42f, 1f, 1f);

        var bg = rowRT.gameObject.AddComponent<Image>(); bg.color = isOn ? onColor : offColor;
        var toggle = rowRT.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = bg; toggle.isOn = isOn;

        var lbl = CreateText(rowRT, "Lbl", "Data quality view", 17, TextAlignmentOptions.Center, Color.white);
        lbl.raycastTarget = false;

        toggle.onValueChanged.AddListener(on => bg.color = on ? onColor : offColor);
        toggle.onValueChanged.AddListener(onChanged);
        return canvasGo;
    }
}
