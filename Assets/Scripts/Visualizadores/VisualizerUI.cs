using TMPro;
using UnityEngine;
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
}
