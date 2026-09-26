using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

public class DistributionVisualizer : MonoBehaviour, IDataVisualizer
{
    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    public GameObject cubePrefab;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;

    [Header("Configuration")]
    public string columnToAnalyze;
    [Range(MinBins, MaxBins)] public int numBins = 8;
    public const int MinBins = 4, MaxBins = 20;

    [Tooltip("Pick the bin count from the data (Freedman-Diaconis) instead of using " +
             "the fixed value above. The prompt exposes this as the Auto button.")]
    public bool autoBins = true;
    public float footprint = 1.6f;
    public float height = 1.2f;
    // Bars of a histogram belong edge to edge: the X axis is continuous, and a gap
    // between bars is the convention for separate categories, which is not what a
    // bin is. 0.98 leaves a hairline so neighbours stay countable. Set it back to
    // 0.75 in the Inspector for the old spaced look.
    public float barWidthRatio = 0.98f;

    public float GridWidth => footprint + (footprint / Mathf.Max(1, numBins) * barWidthRatio) * 2f;
    public float GridDepth => (footprint / Mathf.Max(1, numBins) * barWidthRatio) * 4f + 0.15f;

    private List<GameObject> spawned = new List<GameObject>();
    private GridFloorDrawer gridFloorDrawer;
    private UnifiedTrackable unifiedTrackable;
    private bool renderPending;
    private bool isAnimating;
    private float animElapsed;
    private float animDuration = 1.1f;
    private float animMaxDelay;
    private class AnimBar { public GameObject go; public Vector3 targetPos; public Vector3 targetScale; public float delay; }
    private readonly List<AnimBar> animBars = new List<AnimBar>();
    private GameObject promptCanvas;
    private readonly List<ColumnField> fields = new List<ColumnField>();
    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }
    // Empty bins keep a tile in this colour, clearly below the low end of the
    // density ramp so "no rows here" never reads as "a few rows here".
    private static readonly Color EmptyBinColor = new Color(0.10f, 0.10f, 0.13f, 1f);
    private static readonly Color SuggestionNormalColor = new Color(0.16f, 0.16f, 0.2f, 1f);
    private static readonly Color SuggestionSelectedColor = new Color(0.5f, 0.5f, 0.5f, 1f);
    private static readonly Color FocusedFieldColor = new Color(0.08f, 0.35f, 0.6f, 0.9f);

    private GameObject labelCanvas;
    private RectTransform labelCanvasRect;
    // One entry per label. overBar tells a bar (whose text must clear the top
    // cap, so half its scaled height is added) from the flat anchors used by the
    // axis ticks, summary and legend: those have no volume, and adding half of
    // their unit scale is what pushed those labels far above their real spot.
    private class LabelEntry
    {
        public Transform anchor;
        public RectTransform rect;
        public bool overBar;
        public int priority;   // higher = placed first and never moved aside
        public int order;      // creation order, breaks ties so nothing flickers
        public float depth;
    }

    private const int ChromePriority = int.MaxValue;      // ticks, summary, legend
    private const float LabelGap = 4f;                    // breathing room between boxes, canvas units
    private const float LabelMaxLift = 170f;              // give up (hide) past this much stacking

    private readonly List<LabelEntry> activeLabels = new List<LabelEntry>();
    private readonly List<LabelEntry> visibleLabels = new List<LabelEntry>();
    private readonly List<Rect> placedLabelRects = new List<Rect>();
    private readonly List<RectTransform> labelOrder = new List<RectTransform>();

    void Awake()
    {
        // One GridFloorDrawer is shared by every visualizer. GetComponent alone
        // silently returned null for any visualizer that did not happen to sit on
        // the same GameObject as it, and the floor just never appeared.
        gridFloorDrawer = GetComponent<GridFloorDrawer>();
        if (gridFloorDrawer == null) gridFloorDrawer = GetComponentInChildren<GridFloorDrawer>(true);
        if (gridFloorDrawer == null) gridFloorDrawer = Object.FindAnyObjectByType<GridFloorDrawer>();
        if (GetComponent<VisualizacionOrbit>() == null) gameObject.AddComponent<VisualizacionOrbit>();
        unifiedTrackable = GetComponentInParent<UnifiedTrackable>();
        if (unifiedTrackable == null) unifiedTrackable = Object.FindAnyObjectByType<UnifiedTrackable>();
        if (unifiedTrackable != null)
        {
            unifiedTrackable.OnTrackingChanged += OnTrackingChanged;
            Debug.Log("[Tracking] DistributionVisualizer connected to UnifiedTrackable");
        }
    }

    void OnDestroy()
    {
        if (unifiedTrackable != null) unifiedTrackable.OnTrackingChanged -= OnTrackingChanged;
        if (labelCanvas != null) Destroy(labelCanvas);
    }

    void Update()
    {
        // Every visualizer lives on the same GameObject, so all of them tick every
        // frame even though Main_Menu only ever activates one. isActiveViz already
        // tracked which one that is and nothing outside OnTrackingChanged read it.
        if (!isActiveViz) return;
        if (isAnimating)
        {
            animElapsed += Time.deltaTime;
            bool allDone = animElapsed >= animDuration + animMaxDelay;
            foreach (var a in animBars)
            {
                if (a.go == null) continue;
                float localT = Mathf.Clamp01((animElapsed - a.delay) / animDuration);
                if (localT <= 0f) continue;
                float eased = 1f - Mathf.Pow(1f - localT, 3f);
                float h = Mathf.Lerp(0.01f, a.targetScale.y, eased);
                a.go.transform.localScale = new Vector3(a.targetScale.x, h, a.targetScale.z);
                a.go.transform.localPosition = new Vector3(a.targetPos.x, h * 0.5f, a.targetPos.z);
                if (localT >= 1f) { a.go.transform.localScale = a.targetScale; a.go.transform.localPosition = a.targetPos; }
            }
            if (allDone) isAnimating = false;
        }
        foreach (ColumnField f in fields) if (f.reactivate && f.input != null) { f.reactivate = false; f.input.ActivateInputField(); }
        if (promptCanvas != null && fields.Count > 0 && Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame)
        {
            var ordered = new System.Collections.Generic.List<TMP_InputField>();
            foreach (var f in fields) if (f.input != null) ordered.Add(f.input);
            if (ordered.Count > 0)
            {
                int idx = -1; for (int i = 0; i < ordered.Count; i++) if (ordered[i].isFocused) { idx = i; break; }
                int nxt = idx < 0 ? 0 : (idx + 1) % ordered.Count;
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(ordered[nxt].gameObject);
                ordered[nxt].ActivateInputField(); ordered[nxt].Select(); return;
            }
        }
        ColumnField focused = null; foreach (var fld in fields) if (fld.input != null && fld.input.isFocused) { focused = fld; break; }
        if (focused != null && focused.suggestionsContainer != null && focused.suggestionsContainer.gameObject.activeSelf)
        {
            bool down = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
            bool up = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;
            if (down) MoveSuggestionSelection(focused, 1); else if (up) MoveSuggestionSelection(focused, -1);
        }
    }
    // Same reason as Update(): all the visualizers share one GameObject, so an
    // inactive one would keep repositioning labels it no longer owns.
    void LateUpdate() { if (isActiveViz) UpdateLabelPositions(); }

    private void OnTrackingChanged(bool isTracked)
    {
        if (!isActiveViz) return;
        if (showQuality) return;
        if (isTracked)
        {
            Debug.Log("[Tracking] DistributionVisualizer TRACKED");
            if (renderPending || !string.IsNullOrEmpty(columnToAnalyze))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] DistributionVisualizer LOST");
            Clear();
        }
    }

    public void SetColumnAndRender(string column)
    {
        columnToAnalyze = column;
        renderPending = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked)
        {
            renderPending = false;
            Render();
        }
    }

    public bool TryRerenderCurrentColumn()
    {
        if (dataProcessor != null && dataProcessor.HasData && !string.IsNullOrEmpty(columnToAnalyze) && dataProcessor.NumericData.ContainsKey(columnToAnalyze))
        {
            SetColumnAndRender(columnToAnalyze);
            return true;
        }
        return false;
    }

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData || !dataProcessor.NumericData.ContainsKey(columnToAnalyze))
        {
            Debug.LogError("No data or column '" + columnToAnalyze + "' is not numeric.");
            return;
        }

        double[] values = dataProcessor.NumericData[columnToAnalyze];
        if (values == null || values.Length == 0) { Debug.LogWarning("Columna vacía, abortando render."); return; }
        double min = values.Min();
        double max = values.Max();
        double range = max - min;
        if (range <= 0) range = 1;

        // Resolved before anything reads numBins: GridWidth and GridDepth derive
        // from it and TrendVisualizer borrows them for its own floor, so the value
        // has to be settled for the whole render rather than recomputed per use.
        if (autoBins) numBins = VisualizerUX.SuggestBinCount(values, MinBins, MaxBins);

        int[] counts = new int[numBins];
        for (int i = 0; i < values.Length; i++)
        {
            int bin = Mathf.Clamp((int)((values[i] - min) / range * numBins), 0, numBins - 1);
            counts[bin]++;
        }
        int maxCount = Mathf.Max(1, counts.Max());

        float spacing = footprint / numBins;
        float barWidth = spacing * barWidthRatio;
        float gridWidth = numBins * spacing + barWidth * 2f;
        float gridDepth = barWidth * 4f + 0.15f;

        if (gridFloorDrawer != null)
        {
            gridFloorDrawer.Redraw(gridWidth, gridDepth);
        }

        animBars.Clear();
        int total = values.Length;
        bool normalized = dataProcessor != null && dataProcessor.normalizeData;
        int modeBin = 0;
        for (int m = 1; m < numBins; m++) if (counts[m] > counts[modeBin]) modeBin = m;
        double meanVal = values.Average();
        double medianVal = VisualizerUX.Median(values);
        // Kept so the top-3 labels below can anchor to the bars they name.
        var barObjects = new GameObject[numBins];
        for (int i = 0; i < numBins; i++)
        {
            int count = counts[i];
            float normalizado = count / (float)maxCount;
            // An empty bin draws no bar at all. `Mathf.Max(0.02f, ...)` gave a bin
            // holding zero rows the same stub as a bin holding one, and in a
            // distribution a genuine gap is part of the shape.
            float alturaBarra = count > 0 ? Mathf.Max(0.02f, normalizado * height) : 0f;

            Vector3 posicion = new Vector3(
                (i - (numBins - 1) * 0.5f) * spacing,
                alturaBarra / 2f,
                0f
            );
            Vector3 targetScale = new Vector3(barWidth, alturaBarra, barWidth);

            GameObject barra = Instantiate(cubePrefab, transform);
            barra.transform.localPosition = new Vector3(posicion.x, 0.005f, posicion.z);
            barra.transform.localScale = new Vector3(barWidth, 0.01f, barWidth);

            // An empty bin keeps a flat dark tile: it still marks where the gap is,
            // and it can never be mistaken for a bar.
            Color colorFinal = count > 0 ? ColorPorDensidad(normalizado) : EmptyBinColor;
            Renderer rend = barra.GetComponent<Renderer>();
            rend.material.color = colorFinal;

            if (count > 0 && normalizado > 0.95f)
            {
                rend.material.EnableKeyword("_EMISSION");
                rend.material.SetColor("_EmissionColor", colorFinal * 0.8f);
            }

            spawned.Add(barra);
            barObjects[i] = barra;
            if (count > 0)
            {
                float delay = numBins > 1 ? (i / (float)(numBins - 1)) * 0.45f : 0f;
                animBars.Add(new AnimBar { go = barra, targetPos = posicion, targetScale = targetScale, delay = delay });
            }
            else
            {
                barra.transform.localScale = new Vector3(barWidth, 0.006f, barWidth);
                barra.transform.localPosition = new Vector3(posicion.x, 0.003f, posicion.z);
            }
        }

        // Only the three fullest bins get a label. Every bin used to get one, which
        // cannot work however well they are decluttered: at numBins=20 that is twenty
        // three-line boxes of roughly 150 px each, some 3000 px of label, over a
        // histogram that is maybe 800 px wide on screen. The declutterer then shifted
        // them until they hit MaxShift and hid the rest, so what you actually saw was
        // a vertical pile of four or five boxes and fifteen missing ones.
        // Three is what the sibling views settled on (JointDistributionVisualizer
        // labels its top 3 cells, OutlierVisualizer caps its labels too), and the bin
        // ranges that the per-bin labels used to carry are now on the X axis below.
        var byCount = new List<int>();
        for (int i = 0; i < numBins; i++) byCount.Add(i);
        byCount.Sort((a, b) => counts[b].CompareTo(counts[a]));
        for (int k = 0; k < Mathf.Min(3, byCount.Count); k++)
        {
            int i = byCount[k];
            if (counts[i] <= 0) continue;
            double binMin = min + i * range / numBins;
            double binMax = min + (i + 1) * range / numBins;
            string prefix = i == modeBin ? "★ Mode\n" : "";
            CreateBarLabel(barObjects[i].transform, string.Format("{0}{1} to {2}\nn={3} ({4})",
                prefix, VisualizerUX.FormatSmart(binMin, normalized), VisualizerUX.FormatSmart(binMax, normalized),
                counts[i], VisualizerUX.Pct(counts[i], total)), true, counts[i]);
        }

        // X axis. With per-bin labels gone this is the only thing left saying what the
        // horizontal axis is, so it has to be here rather than implied.
        float xTickZ = barWidth * 1.4f;
        CreateBarLabel(VisualizerUX.Anchor(transform, spawned, new Vector3(-footprint * 0.5f, 0.02f, xTickZ), "XTickMin"),
            VisualizerUX.FormatSmart(min, normalized), false, ChromePriority);
        CreateBarLabel(VisualizerUX.Anchor(transform, spawned, new Vector3(0f, 0.02f, xTickZ), "XTickMid"),
            VisualizerUX.FormatSmart(min + range * 0.5, normalized), false, ChromePriority);
        CreateBarLabel(VisualizerUX.Anchor(transform, spawned, new Vector3(footprint * 0.5f, 0.02f, xTickZ), "XTickMax"),
            VisualizerUX.FormatSmart(max, normalized), false, ChromePriority);

        float yTickX = -footprint * 0.5f - barWidth * 1.2f;
        var a0 = VisualizerUX.Anchor(transform, spawned, new Vector3(yTickX, 0.02f, 0f), "YTick0");
        var a1 = VisualizerUX.Anchor(transform, spawned, new Vector3(yTickX, height * 0.5f, 0f), "YTickMid");
        var a2 = VisualizerUX.Anchor(transform, spawned, new Vector3(yTickX, height, 0f), "YTickMax");
        CreateBarLabel(a0, "0", false, ChromePriority);
        CreateBarLabel(a1, "n=" + Mathf.RoundToInt(maxCount * 0.5f), false, ChromePriority);
        CreateBarLabel(a2, "n=" + maxCount + " (max)", false, ChromePriority);
        var sumAnchor = VisualizerUX.Anchor(transform, spawned, new Vector3(footprint * 0.5f + barWidth, height + 0.1f, 0f), "DistSummary");
        CreateBarLabel(sumAnchor, VisualizerUX.Header(columnToAnalyze, total, meanVal, medianVal, normalized)
            + " | " + numBins + (autoBins ? " bars (auto)" : " bars"), false, ChromePriority);
        var legAnchor = VisualizerUX.Anchor(transform, spawned, new Vector3(-footprint * 0.5f, 0.02f, 0.3f), "DistLegend");
        CreateBarLabel(legAnchor, "Dark=few Bright=many | ★=fullest bar | flat tile = empty bin", false, ChromePriority);
        isAnimating = true;
        animElapsed = 0f;
        animMaxDelay = 0.45f;
        CreateQualityToggle();
    }

    private static Color ColorPorDensidad(float normalizado)
    {
        return VisualizerUX.DensityColor(normalizado);
    }

    private void CreateBarLabel(Transform anchor, string text, bool overBar, int priority)
    {
        if (labelCanvas == null)
        {
            labelCanvas = BuildLabelCanvas();
            labelCanvasRect = labelCanvas.GetComponent<RectTransform>();
        }

        var rt = new GameObject("BinLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "Background");
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<UnityEngine.UI.Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.85f);
        bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "Text");
        Stretch(txtRt);

        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = VisualizerUX.LabelFontSize;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        txt.raycastTarget = false;
        txt.textWrappingMode = TextWrappingModes.NoWrap;
        txt.overflowMode = TextOverflowModes.Overflow;
        AssignDefaultFont(txt);
        txt.ForceMeshUpdate();

        VisualizerUX.FitLabelBox(txt, rt, 110f);

        activeLabels.Add(new LabelEntry { anchor = anchor, rect = rt, overBar = overBar, priority = priority, order = activeLabels.Count });
    }

    private GameObject BuildLabelCanvas()
    {
        var canvasGo = new GameObject("DistributionLabelCanvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();
        return canvasGo;
    }

    private void UpdateLabelPositions()
    {
        Camera cam = Camera.main;
        if (cam == null || labelCanvasRect == null) return;

        float visScale = transform.lossyScale.y;
        float pad = 0.12f * Mathf.Max(0.2f, visScale);
        visibleLabels.Clear();
        foreach (var entry in activeLabels)
        {
            if (entry.anchor == null || entry.rect == null) continue;
            float lift = entry.overBar ? entry.anchor.lossyScale.y * 0.5f : 0f;
            Vector3 worldPos = entry.anchor.position + Vector3.up * (lift + pad);
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z <= 0f)
            {
                if (entry.rect.gameObject.activeSelf) entry.rect.gameObject.SetActive(false);
                continue;
            }
            RectTransformUtility.ScreenPointToLocalPointInRectangle(labelCanvasRect, screenPos, null, out Vector2 localPoint);
            entry.rect.anchoredPosition = localPoint;
            entry.depth = screenPos.z;
            visibleLabels.Add(entry);
        }
        ResolveLabelOverlaps();
    }

    // Short bars leave their labels at nearly the same screen height, so the boxes
    // of neighbouring bins used to sit on top of each other. Place them by priority
    // (chrome first, then the fullest bins, then whatever is closest to the camera)
    // and nudge each remaining label straight up until it clears the ones already
    // placed; anything that would need an absurd lift is hidden instead of covering
    // a label that has a legitimate spot.
    private void ResolveLabelOverlaps()
    {
        visibleLabels.Sort((a, b) =>
        {
            if (a.priority != b.priority) return b.priority.CompareTo(a.priority);
            // Head-on the camera gives every bar the same depth, so without the
            // creation order as a last tiebreaker the sort would shuffle each frame.
            if (!Mathf.Approximately(a.depth, b.depth)) return a.depth.CompareTo(b.depth);
            return a.order.CompareTo(b.order);
        });

        placedLabelRects.Clear();
        for (int i = 0; i < visibleLabels.Count; i++)
        {
            var entry = visibleLabels[i];
            Vector2 size = entry.rect.sizeDelta;
            Vector2 pos = entry.rect.anchoredPosition;
            float lifted = 0f;

            // One pass per already placed box is enough: every pass clears at least
            // the topmost blocker, and a box can only be blocked by those below it.
            for (int pass = 0; pass <= placedLabelRects.Count; pass++)
            {
                Rect box = LabelBox(pos, size);
                float shift = 0f;
                for (int p = 0; p < placedLabelRects.Count; p++)
                {
                    Rect other = placedLabelRects[p];
                    if (box.Overlaps(other)) shift = Mathf.Max(shift, other.yMax - box.yMin);
                }
                if (shift <= 0f) break;
                pos.y += shift;
                lifted += shift;
            }

            bool fits = lifted <= LabelMaxLift;
            if (fits)
            {
                entry.rect.anchoredPosition = pos;
                placedLabelRects.Add(LabelBox(pos, size));
            }
            if (entry.rect.gameObject.activeSelf != fits) entry.rect.gameObject.SetActive(fits);
        }

        ApplyLabelDrawOrder();
    }

    private static Rect LabelBox(Vector2 center, Vector2 size)
    {
        return new Rect(center.x - size.x * 0.5f - LabelGap, center.y - size.y * 0.5f - LabelGap,
                        size.x + LabelGap * 2f, size.y + LabelGap * 2f);
    }

    // Highest priority draws last (on top). Reordering the hierarchy dirties the
    // canvas, so only touch it when the order actually changed.
    private void ApplyLabelDrawOrder()
    {
        bool same = labelOrder.Count == visibleLabels.Count;
        if (same)
        {
            for (int i = 0; i < visibleLabels.Count; i++)
            {
                if (labelOrder[i] == visibleLabels[i].rect) continue;
                same = false;
                break;
            }
        }
        if (same) return;

        labelOrder.Clear();
        for (int i = visibleLabels.Count - 1; i >= 0; i--) visibleLabels[i].rect.SetAsLastSibling();
        for (int i = 0; i < visibleLabels.Count; i++) labelOrder.Add(visibleLabels[i].rect);
    }

    public void ShowColumnPrompt()
    {
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnToAnalyze) || !dataProcessor.NumericData.ContainsKey(columnToAnalyze))
            columnToAnalyze = "";
        if (promptCanvas != null) Destroy(promptCanvas);
        fields.Clear();
        promptCanvas = BuildPrompt();
        foreach (var fld in fields) UpdatePlaceholderFromColumns(fld);
    }
    public void ClosePrompt()
    {
        if (promptCanvas != null) { Destroy(promptCanvas); promptCanvas = null; }
        fields.Clear();
    }
    private void CancelPrompt() { ClosePrompt(); if (onCancel != null) onCancel(); }
    public void ResetSelection() { columnToAnalyze = ""; renderPending = false; }
    public void Clear()
    {
        isAnimating = false;
        if (showQuality)
        {
            showQuality = false;
            if (dataQualityVisualizer != null) dataQualityVisualizer.Clear();
        }
        animElapsed = 0f;
        renderPending = false;
        if (gridFloorDrawer != null) gridFloorDrawer.ClearGrid();
        DestroyQualityToggle();
        animBars.Clear();
        VisualizerUX.DestroySpawned(spawned);
        foreach (var entry in activeLabels) if (entry.rect != null) Destroy(entry.rect.gameObject);
        activeLabels.Clear();
        visibleLabels.Clear();
        placedLabelRects.Clear();
        labelOrder.Clear();
    }

    // ----------------------- PROMPT MODIFICADO -----------------------
    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("DistributionPrompt");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        var bg = CreateRect(canvasGo.transform, "Background");
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<UnityEngine.UI.Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.6f);

        // Panel 560x300. The layout below is spaced against a half-height of 150:
        //   title     98..138   input   20..92    status    -9..13
        //   Bars row -62..-18   buttons -138..-82  floor   -150
        // Same footprint as the panel in OutlierVisualizer it was copied from, but this
        // one also carries a "Bars:" preset row, so the input had been pushed up to y=76
        // without anything else moving: it reached y=112 while the title still ran down to
        // y=94 and covered its lower half, and the button row at y=-142 hung 20 px out of
        // the bottom of the panel.
        var panel = CreateRect(canvasGo.transform, "Panel");
        AnchorCenter(panel, new Vector2(560, 300), Vector2.zero);
        var panelImg = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.98f);

        // T�tulo: igual que OutlierVisualizer
        var title = CreateRect(panel, "Title");
        title.anchorMin = new Vector2(0f, 1f);
        title.anchorMax = new Vector2(1f, 1f);
        title.pivot = new Vector2(0.5f, 1f);
        title.sizeDelta = new Vector2(-40, 40);
        title.anchoredPosition = new Vector2(0f, -12f);
        var titleTxt = title.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Column to analyze:";
        titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center;
        titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        // Campo de entrada (sin etiqueta separada)
        // Status sits directly under the input now, not between the Bars row and the
        // buttons. It is the error line for the column name, so next to the field it
        // reports on is where it belongs, and moving it there is what freed the 34 px
        // that let the Bars row drop clear of the text box.
        fields.Add(CreateColumnField(panel, new Vector2(0f, 56f), new Vector2(0f, 2f), new Vector2(0f, 16f), columnToAnalyze));

        // Bin count: Auto plus a few presets. A free number box would only invite
        // values the histogram cannot draw, and the useful range is short enough
        // that four presets cover it.
        var bLbl = CreateRect(panel, "BinsLabel");
        bLbl.anchorMin = new Vector2(0.5f, 0.5f); bLbl.anchorMax = new Vector2(0.5f, 0.5f);
        bLbl.pivot = new Vector2(0.5f, 0.5f); bLbl.sizeDelta = new Vector2(150, 24);
        bLbl.anchoredPosition = new Vector2(-185f, -40f);
        var bLblTxt = bLbl.gameObject.AddComponent<TextMeshProUGUI>();
        bLblTxt.text = "Bars:"; bLblTxt.fontSize = 18;
        bLblTxt.color = new Color(0.85f, 0.85f, 0.90f, 1f);
        bLblTxt.alignment = TextAlignmentOptions.Left; AssignDefaultFont(bLblTxt);

        binButtons.Clear();
        binButtonValues.Clear();
        float bx = -70f;
        foreach (int preset in BinPresets)
        {
            string caption = preset == 0 ? "Auto" : preset.ToString();
            float w = preset == 0 ? 74f : 52f;
            var btn = CreateButton(panel, "Bins" + caption, caption, 18);
            AnchorCenter(btn.GetComponent<RectTransform>(), new Vector2(w, 44f), new Vector2(bx, -40f));
            bx += w + 8f;
            int value = preset;
            btn.onClick.AddListener(() =>
            {
                autoBins = value == 0;
                if (value > 0) numBins = value;
                UpdateBinButtons();
            });
            binButtons.Add(btn.GetComponent<UnityEngine.UI.Image>());
            binButtonValues.Add(preset);
        }
        UpdateBinButtons();

        // Botones: mismo tama�o y posici�n que OutlierVisualizer
        var analyzeBtn = CreateButton(panel, "Analyze", "Analyze", 20);
        AnchorCenter(analyzeBtn.GetComponent<RectTransform>(), new Vector2(190, 56), new Vector2(-100f, -110f));
        analyzeBtn.onClick.AddListener(OnConfirm);

        var cancelBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelBtn.GetComponent<RectTransform>(), new Vector2(190, 56), new Vector2(100f, -110f));
        cancelBtn.onClick.AddListener(CancelPrompt);

        return canvasGo;
    }

    // CreateColumnField adaptado: sin label, status anclado abajo, sugerencias en posici�n
    private ColumnField CreateColumnField(Transform panel, Vector2 inputPos, Vector2 statusPos, Vector2 suggPos, string initialValue)
    {
        var field = new ColumnField();

        // Input
        var inputGo = new GameObject("InputField", typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(480, 72), inputPos);
        var inputBg = inputGo.AddComponent<UnityEngine.UI.Image>();
        inputBg.color = new Color(1f, 1f, 1f, 0.16f);

        var textArea = new GameObject("Text Area", typeof(RectTransform));
        textArea.transform.SetParent(inputRt, false);
        var taRt = textArea.GetComponent<RectTransform>();
        taRt.anchorMin = Vector2.zero; taRt.anchorMax = Vector2.one; taRt.sizeDelta = new Vector2(-16, -8); taRt.anchoredPosition = Vector2.zero;
        textArea.AddComponent<RectMask2D>();

        var placeholder = CreateText(taRt, "Placeholder", "Enter column name...", 24, TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.7f));
        var textTxt = CreateText(taRt, "Text", initialValue, 24, TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = textTxt; input.placeholder = placeholder; input.textViewport = taRt; input.text = initialValue;
        input.onSubmit.AddListener(_ => OnPromptSubmit(field));
        input.onValueChanged.AddListener(v => RefreshSuggestions(field, v));
        input.customCaretColor = true; input.caretColor = Color.cyan; input.caretWidth = 3; input.caretBlinkRate = 0.85f;
        field.input = input; field.inputBg = inputBg; field.inputBgBaseColor = inputBg.color;
        input.onSelect.AddListener(_ => OnFieldFocus(field, true));
        input.onDeselect.AddListener(_ => OnFieldFocus(field, false));

        // Status (igual que OutlierVisualizer: anclado abajo)
        // Anchored to the bottom edge this grew straight into the buttons, which
        // are created afterwards and therefore drawn on top. Its own row instead.
        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0.5f);
        statusRt.anchorMax = new Vector2(1f, 0.5f);
        statusRt.pivot = new Vector2(0.5f, 0.5f);
        // 22, not 34: it is one line of 16 pt text, and the 12 px of slack it used to
        // carry were 12 px the Bars row below it could not have.
        statusRt.sizeDelta = new Vector2(-40, 22);
        statusRt.anchoredPosition = statusPos;
        field.status = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        field.status.text = "";
        field.status.fontSize = 16;
        field.status.alignment = TextAlignmentOptions.Center;
        field.status.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(field.status);

        // Sugerencias
        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f);
        suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f);
        suggRt.sizeDelta = new Vector2(480, 0);
        suggRt.anchoredPosition = suggPos;
        suggRt.gameObject.SetActive(false);
        field.suggestionsContainer = suggRt;

        return field;
    }

    // El resto de m�todos (OnPromptSubmit, OnConfirm, RefreshSuggestions, etc.) se mantienen igual
    // Solo se ajusta la visibilidad de algunos para que el c�digo compile.
    // Incluyo todos los m�todos auxiliares que ya exist�an, sin cambios.

    private void OnPromptSubmit(ColumnField field) { if (field.currentSuggestions.Count > 0 && field.selectedSuggestion >= 0 && field.selectedSuggestion < field.currentSuggestions.Count) { ApplySuggestion(field.currentSuggestions[field.selectedSuggestion], field); return; } OnConfirm(); }
    private void OnConfirm()
    {
        string col = fields.Count > 0 && fields[0].input != null ? fields[0].input.text.Trim() : columnToAnalyze;
        if (!dataProcessor.HasData) { ShowPromptError(fields[0], "No data loaded."); return; }
        if (!dataProcessor.NumericData.ContainsKey(col)) { ShowPromptError(fields[0], "Column '" + col + "' does not exist or is not numeric."); return; }
        columnToAnalyze = col; ClosePrompt(); SetColumnAndRender(columnToAnalyze);
    }
    private void ShowPromptError(ColumnField field, string msg) { if (field != null && field.status != null) field.status.text = msg; else Debug.LogError(msg); }
    private void RefreshSuggestions(ColumnField field, string value)
    {
        ClearSuggestions(field);
        string query = value == null ? "" : value.Trim().ToLowerInvariant();
        if (field.suggestionsContainer == null || dataProcessor == null || !dataProcessor.HasData || query.Length == 0) { if (field.suggestionsContainer != null) field.suggestionsContainer.gameObject.SetActive(false); return; }
        var matches = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c) && c.ToLowerInvariant().Contains(query)).Take(5).ToList();
        if (matches.Count == 0) { field.suggestionsContainer.gameObject.SetActive(false); return; }
        field.suggestionsContainer.gameObject.SetActive(true); field.suggestionsContainer.SetAsLastSibling(); field.suggestionsContainer.sizeDelta = new Vector2(480, matches.Count * 40);
        for (int i = 0; i < matches.Count; i++)
        {
            Button btn = CreateButton(field.suggestionsContainer, "Suggestion", matches[i], 18);
            btn.transition = Selectable.Transition.None;
            RectTransform btnRt = btn.GetComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0f, 1f); btnRt.anchorMax = new Vector2(1f, 1f); btnRt.pivot = new Vector2(0.5f, 1f); btnRt.sizeDelta = new Vector2(0f, 40f); btnRt.anchoredPosition = new Vector2(0f, -i * 40f);
            UnityEngine.UI.Image img = btn.GetComponent<UnityEngine.UI.Image>(); img.color = SuggestionNormalColor;
            string cap = matches[i]; btn.onClick.AddListener(() => ApplySuggestion(cap, field));
            var hover = btn.gameObject.AddComponent<SuggestionHover>(); int ci = i; hover.index = ci; hover.onHover = idx => { field.selectedSuggestion = idx; UpdateSuggestionHighlight(field); };
            field.suggestionButtons.Add(btn.gameObject); field.suggestionImages.Add(img);
        }
        field.currentSuggestions.Clear(); field.currentSuggestions.AddRange(matches); field.selectedSuggestion = -1; UpdateSuggestionHighlight(field);
    }
    private void UpdatePlaceholderFromColumns(ColumnField field) { if (field.input == null || field.input.placeholder == null || dataProcessor == null || !dataProcessor.HasData) return; field.defaultPlaceholderText = (field.input.placeholder as TextMeshProUGUI).text; var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList(); if (cols.Count > 0) (field.input.placeholder as TextMeshProUGUI).text = string.Join(", ", cols); }
    private void MoveSuggestionSelection(ColumnField field, int delta) { if (field.currentSuggestions.Count == 0) return; int ni = field.selectedSuggestion + delta; if (ni < 0) ni = field.currentSuggestions.Count - 1; if (ni >= field.currentSuggestions.Count) ni = 0; field.selectedSuggestion = ni; UpdateSuggestionHighlight(field); }
    private void UpdateSuggestionHighlight(ColumnField field) { for (int i = 0; i < field.suggestionImages.Count; i++) if (field.suggestionImages[i] != null) field.suggestionImages[i].color = i == field.selectedSuggestion ? SuggestionSelectedColor : SuggestionNormalColor; }
    private void OnFieldFocus(ColumnField field, bool focused) { if (field == null || field.inputBg == null) return; field.inputBg.color = focused ? FocusedFieldColor : field.inputBgBaseColor; if (field.input == null || field.input.placeholder == null) return; if (string.IsNullOrEmpty(field.input.text)) { var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList(); if (cols.Count > 0) (field.input.placeholder as TextMeshProUGUI).text = string.Join(", ", cols); } }
    private void ApplySuggestion(string col, ColumnField field) { if (field.input != null) { field.input.text = col; field.input.caretPosition = col.Length; field.reactivate = true; } ClearSuggestions(field); }
    private void ClearSuggestions(ColumnField field) { foreach (var go in field.suggestionButtons) if (go != null) Destroy(go); field.suggestionButtons.Clear(); field.suggestionImages.Clear(); field.currentSuggestions.Clear(); field.selectedSuggestion = -1; if (field.suggestionsContainer != null) field.suggestionsContainer.gameObject.SetActive(false); }

    // M�todos auxiliares de UI (sin cambios)
    private void CreateQualityToggle()
    {
        if (qualityToggleCanvas != null) Destroy(qualityToggleCanvas);
        qualityToggleCanvas = new GameObject("QualityToggle");
        var canvas = qualityToggleCanvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;
        var scaler = qualityToggleCanvas.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        qualityToggleCanvas.AddComponent<GraphicRaycaster>();
        var rowGO = new GameObject("QualityRow");
        rowGO.transform.SetParent(qualityToggleCanvas.transform, false);
        var rowRT = rowGO.AddComponent<RectTransform>();
        rowRT.anchorMin = new Vector2(0f, 0f);
        rowRT.anchorMax = new Vector2(0f, 0f);
        rowRT.pivot = new Vector2(0f, 0f);
        rowRT.anchoredPosition = new Vector2(20f, 20f);
        rowRT.sizeDelta = new Vector2(360f, 42f);
        var rowImg = rowGO.AddComponent<Image>();
        rowImg.color = new Color(0.12f, 0.12f, 0.17f, 0.92f);
        rowImg.raycastTarget = true;
        var tgGO = new GameObject("Toggle");
        tgGO.transform.SetParent(rowGO.transform, false);
        var tgRT = tgGO.AddComponent<RectTransform>();
        tgRT.anchorMin = new Vector2(0f, 0.5f);
        tgRT.anchorMax = new Vector2(0f, 0.5f);
        tgRT.pivot = new Vector2(0f, 0.5f);
        tgRT.anchoredPosition = new Vector2(14f, 0f);
        tgRT.sizeDelta = new Vector2(32f, 32f);
        var bg = tgGO.AddComponent<Image>();
        bg.color = new Color(0.9f, 0.9f, 0.9f, 1f);
        var chkGO = new GameObject("Checkmark");
        chkGO.transform.SetParent(tgGO.transform, false);
        var chkRT = chkGO.AddComponent<RectTransform>();
        chkRT.anchorMin = Vector2.zero;
        chkRT.anchorMax = Vector2.one;
        chkRT.sizeDelta = Vector2.zero;
        chkRT.anchoredPosition = Vector2.zero;
        var chk = chkGO.AddComponent<Image>();
        chk.color = Color.green;
        var toggle = tgGO.AddComponent<Toggle>();
        toggle.targetGraphic = bg;
        toggle.graphic = chk;
        toggle.isOn = false;
        var lblGO = new GameObject("Label");
        lblGO.transform.SetParent(rowGO.transform, false);
        var lblRT = lblGO.AddComponent<RectTransform>();
        lblRT.anchorMin = new Vector2(0f, 0f);
        lblRT.anchorMax = new Vector2(1f, 1f);
        lblRT.pivot = new Vector2(0f, 0.5f);
        lblRT.anchoredPosition = new Vector2(52f, 0f);
        lblRT.sizeDelta = new Vector2(-58f, 0f);
        var lbl = lblGO.AddComponent<TextMeshProUGUI>();
        lbl.text = "Dataset quality";
        lbl.fontSize = 20;
        lbl.alignment = TextAlignmentOptions.Left;
        lbl.color = Color.white;
        lbl.raycastTarget = false;
        if (TMP_Settings.defaultFontAsset != null) lbl.font = TMP_Settings.defaultFontAsset;
        toggle.onValueChanged.AddListener(OnQualityToggle);
    }

    private void DestroyQualityToggle()
    {
        if (qualityToggleCanvas != null) { Destroy(qualityToggleCanvas); qualityToggleCanvas = null; }
    }

    private void OnQualityToggle(bool on)
    {
        showQuality = on;
        SetMainVisibility(!on);
        if (dataQualityVisualizer == null) return;
        if (on) dataQualityVisualizer.ShowQualityReport();
        else
        {
            dataQualityVisualizer.Clear();
            if (spawned.Count == 0) TryRerenderCurrentColumn();
        }
    }

    private void SetMainVisibility(bool visible)
    {
        foreach (var go in spawned) if (go != null) go.SetActive(visible);
        if (labelCanvas != null) labelCanvas.SetActive(visible);
        if (gridFloorDrawer != null) gridFloorDrawer.enabled = visible;
    }

    private static void Stretch(RectTransform rt) => VisualizerUI.Stretch(rt);
    private static void AnchorCenter(RectTransform rt, Vector2 size, Vector2 position) => VisualizerUI.AnchorCenter(rt, size, position);
    private static RectTransform CreateRect(Transform parent, string name) => VisualizerUI.CreateRect(parent, name);
    private static TMP_Text CreateText(Transform parent, string name, string value, float fontSize, TextAlignmentOptions alignment, Color color) => VisualizerUI.CreateText(parent, name, value, fontSize, alignment, color);
    private static Button CreateButton(Transform parent, string name, string label, float fontSize) => VisualizerUI.CreateButton(parent, name, label, fontSize);
    private static void AssignDefaultFont(TMP_Text txt) => VisualizerUI.AssignDefaultFont(txt);

    // Clases internas
    // Bin presets offered in the prompt. 0 is the Auto entry.
    private static readonly int[] BinPresets = { 0, 6, 10, 14, 20 };
    private static readonly Color BinOnColor = new Color(0.25f, 0.42f, 1f, 1f);
    private static readonly Color BinOffColor = new Color(0.16f, 0.16f, 0.20f, 1f);
    private readonly List<UnityEngine.UI.Image> binButtons = new List<UnityEngine.UI.Image>();
    private readonly List<int> binButtonValues = new List<int>();

    private void UpdateBinButtons()
    {
        for (int i = 0; i < binButtons.Count; i++)
        {
            if (binButtons[i] == null) continue;
            bool on = binButtonValues[i] == 0 ? autoBins : (!autoBins && numBins == binButtonValues[i]);
            binButtons[i].color = on ? BinOnColor : BinOffColor;
        }
    }

    private class ColumnField { public TMP_InputField input; public UnityEngine.UI.Image inputBg; public Color inputBgBaseColor; public TMP_Text status; public RectTransform suggestionsContainer; public readonly List<GameObject> suggestionButtons = new List<GameObject>(); public readonly List<UnityEngine.UI.Image> suggestionImages = new List<UnityEngine.UI.Image>(); public readonly List<string> currentSuggestions = new List<string>(); public int selectedSuggestion = -1; public bool reactivate; public string defaultPlaceholderText = ""; }
    private class SuggestionHover : MonoBehaviour, IPointerEnterHandler { public System.Action<int> onHover; public int index; public void OnPointerEnter(PointerEventData eventData) { if (onHover != null) onHover(index); } }
}