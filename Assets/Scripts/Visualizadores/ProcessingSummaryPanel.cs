using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// "Processing summary": the DATA QUALITY REPORT that used to reach only the Unity
/// console, shown in the app as a scrollable overlay. The text comes from
/// DataProcessor.BuildProcessingSummary, so this class is only the window.
/// One instance at a time; opened from the file menu (Main_Menu) and from the
/// data quality view (DataQualityVisualizer).
/// </summary>
public static class ProcessingSummaryPanel
{
    private static GameObject canvasGo;

    public static bool IsOpen => canvasGo != null;

    public static void Toggle(DataProcessor dp)
    {
        if (IsOpen) Hide(); else Show(dp);
    }

    public static void Hide()
    {
        if (canvasGo != null) Object.Destroy(canvasGo);
        canvasGo = null;
    }

    public static void Show(DataProcessor dp)
    {
        Hide();
        if (dp == null) return;

        canvasGo = new GameObject("ProcessingSummaryCanvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Above the preprocess panel (250) and every visualizer prompt (100).
        canvas.sortingOrder = 400;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        // Dim backdrop; clicking it closes the panel.
        var bg = VisualizerUI.CreateRect(canvasGo.transform, "Backdrop");
        VisualizerUI.Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
        bg.gameObject.AddComponent<Button>().onClick.AddListener(Hide);

        var panel = VisualizerUI.CreateRect(canvasGo.transform, "Panel");
        VisualizerUI.AnchorCenter(panel, new Vector2(1180f, 900f), Vector2.zero);
        panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.10f, 0.16f, 0.98f);

        var title = VisualizerUI.CreateText(panel, "Title", "Processing summary", 28, TextAlignmentOptions.Left, Color.white);
        title.fontStyle = FontStyles.Bold;
        var titleRt = title.rectTransform;
        titleRt.anchorMin = new Vector2(0f, 1f); titleRt.anchorMax = new Vector2(1f, 1f);
        titleRt.pivot = new Vector2(0.5f, 1f);
        titleRt.sizeDelta = new Vector2(-220f, 50f);
        titleRt.anchoredPosition = new Vector2(-80f, -16f);

        var close = VisualizerUI.CreateButton(panel, "Close", "Close", 20);
        var closeRt = close.GetComponent<RectTransform>();
        closeRt.anchorMin = closeRt.anchorMax = closeRt.pivot = new Vector2(1f, 1f);
        closeRt.sizeDelta = new Vector2(140f, 48f);
        closeRt.anchoredPosition = new Vector2(-16f, -16f);
        close.onClick.AddListener(Hide);

        // Scrollable body: a masked viewport and a content rect that grows with the text.
        var viewport = VisualizerUI.CreateRect(panel, "Viewport");
        viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(24f, 20f);
        viewport.offsetMax = new Vector2(-24f, -80f);
        viewport.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.03f);
        viewport.gameObject.AddComponent<RectMask2D>();

        var content = VisualizerUI.CreateRect(viewport, "Content");
        content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = Vector2.zero;
        content.anchoredPosition = Vector2.zero;
        var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(16, 16, 12, 12);
        layout.childControlHeight = true; layout.childControlWidth = true;
        layout.childForceExpandHeight = false; layout.childForceExpandWidth = true;

        var body = VisualizerUI.CreateRect(content, "Body");
        var txt = body.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = dp.BuildProcessingSummary();
        txt.fontSize = 19;
        txt.color = Color.white;
        txt.alignment = TextAlignmentOptions.TopLeft;
        txt.richText = true;
        txt.textWrappingMode = TextWrappingModes.Normal;
        txt.raycastTarget = false;
        VisualizerUI.AssignDefaultFont(txt);

        var scroll = panel.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 34f;
    }
}
