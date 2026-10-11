using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DataLense.Tracking;

/// <summary>
/// DataQualityVisualizer — AR data quality visualizer.
/// Shows 3D towers per column: height = % of valid data,
/// color = green/yellow/red by imputation threshold.
/// Floating global panel with whole-dataset metrics.
/// Follows exactly the same pattern as OutlierVisualizer.
/// </summary>
public class DataQualityVisualizer : MonoBehaviour, IDataVisualizer
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [Header("References")]
    public DataProcessor dataProcessor;
    public GameObject columnPrefab;   // cubo simple 1x1x1 sin scripts

    [Header("Layout")]
    [Tooltip("Gap between towers in meters.")]
    public float spacing = 0.5f;
    [Tooltip("Max height of a tower with 100% quality.")]
    public float maxTowerHeight = 0.55f;
    [Tooltip("Width of each tower.")]
    public float towerWidth = 0.14f;

    [Header("Thresholds")]
    [Tooltip("Above this quality % the tower is green.")]
    [Range(0f, 1f)] public float greenThreshold = 0.85f;
    [Tooltip("Above this % the tower is yellow (below → red).")]
    [Range(0f, 1f)] public float yellowThreshold = 0.60f;

    [Header("Animation")]
    public float riseSpeed = 2.2f;
    public float riseDelay = 0.09f;   // seconds between columns

    [Header("Colors")]
    // Quality ramp. This was a green/amber/red traffic light, the one place left in
    // the project that still encoded an ordered scale on the red-green axis: the old
    // green and amber sat at relative luminance 0.64 and 0.65, so they differed by
    // hue alone, on exactly the axis a deuteranope cannot see. "Good" and "warning"
    // were the same swatch for ~5% of men.
    // The hues still read as red/yellow/green in normal vision, but luminance now
    // climbs with quality (0.22 -> 0.66 -> 0.75), which survives greyscale,
    // deuteranopia and the washed-out pass-through of an AR device.
    // The warning colour was an amber (0.85, 0.50, 0.05) that the legend called
    // "yellow"; it is now a golden yellow so the two agree.
    public Color colorGreen  = new Color(0.45f, 0.85f, 0.65f);  // good    — lum 0.75
    public Color colorYellow = new Color(0.85f, 0.66f, 0.05f);  // warning — lum 0.66
    public Color colorRed    = new Color(0.62f, 0.11f, 0.09f);  // bad     — lum 0.22
    // MNAR is a category, not a rung on that ladder, so it is separated on the
    // blue-yellow axis instead: no colour-vision type confuses it with the ramp.
    public Color colorMNAR   = new Color(0.65f, 0.35f, 0.95f);

    // ── Callback (same as the other visualizers) ─────────────────────────────
    public System.Action onCancel;

    // This visualizer has no column prompt and no column selection: it always
    // renders the whole quality report. It still joins IDataVisualizer so
    // Main_Menu can tear it down with the rest instead of special-casing it.
    [HideInInspector] public bool isActiveViz;

    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }

    public void ClosePrompt() { }
    public void ResetSelection() { }

    // ── Private state ─────────────────────────────────────────────────────────

    private readonly List<GameObject>   towers       = new List<GameObject>();
    private readonly List<GameObject>   floatSpheres = new List<GameObject>();
    private readonly List<TowerData>    towerData    = new List<TowerData>();

    private GameObject controlsCanvas;
    private GameObject globalPanelCanvas;

    private UnifiedTrackable unifiedTrackable;
    private bool renderPending;
    private bool isAnimating;
    // Whether a report is up on screen. isActiveViz is not enough on its own here:
    // the decision tree, Sankey, network and predictive visualizers all open this
    // one as a sub-panel from their quality toggle, and in that case isActiveViz
    // belongs to the host.
    private bool showing;
    private GridFloorDrawer gridFloorDrawer;

    private static readonly Color SuggestionNormalColor   = new Color(0.16f, 0.16f, 0.20f, 1f);
    private static readonly Color SuggestionSelectedColor = new Color(0.50f, 0.50f, 0.50f, 1f);

    // ── Inner data class ──────────────────────────────────────────────────────

    private class TowerData
    {
        public string colName;
        public float  quality;       // 0-1 (1 = no imputation)
        public float  missingPct;    // % of original nulls
        public string missingType;   // MCAR / MAR / MNAR / None
        public string imputeMethod;  // Mean / Median / RF / Mode / Dropped / None
        public int    outlierCount;
        public string colType;       // Numeric / Categorical / Date
        public bool   likelyId;
        public Color  barColor;
        public GameObject go;
        public float  targetScaleY;
        public float  currentScaleY;
        public float  animDelay;
    }

    // ── Unity lifecycle ───────────────────────────────────────────────────────

    void Awake()
    {
        // One GridFloorDrawer is shared by every visualizer. GetComponent alone
        // silently returned null for any visualizer that did not happen to sit on
        // the same GameObject as it, and the floor just never appeared.
        gridFloorDrawer = GetComponent<GridFloorDrawer>();
        if (gridFloorDrawer == null) gridFloorDrawer = GetComponentInChildren<GridFloorDrawer>(true);
        if (gridFloorDrawer == null) gridFloorDrawer = Object.FindAnyObjectByType<GridFloorDrawer>();
        if (GetComponent<VisualizacionOrbit>() == null)
            gameObject.AddComponent<VisualizacionOrbit>();

        unifiedTrackable = GetComponentInParent<UnifiedTrackable>();
        if (unifiedTrackable == null)
            unifiedTrackable = Object.FindAnyObjectByType<UnifiedTrackable>();

        if (unifiedTrackable != null)
        {
            unifiedTrackable.OnTrackingChanged += OnTrackingChanged;
            Debug.Log("[Quality] DataQualityVisualizer connected to UnifiedTrackable");
        }
    }

    void OnDestroy()
    {
        if (unifiedTrackable != null)
            unifiedTrackable.OnTrackingChanged -= OnTrackingChanged;

        Clear();
        if (controlsCanvas   != null) Destroy(controlsCanvas);
        if (globalPanelCanvas != null) Destroy(globalPanelCanvas);
    }

    void Update()
    {
        if (!isAnimating) return;

        bool allDone = true;
        for (int i = 0; i < towerData.Count; i++)
        {
            var td = towerData[i];
            if (td.go == null) continue;
            if (td.currentScaleY >= td.targetScaleY) continue;

            float delay = td.animDelay;
            if (Time.time < delay) { allDone = false; continue; }

            td.currentScaleY = Mathf.MoveTowards(td.currentScaleY, td.targetScaleY, riseSpeed * Time.deltaTime);
            float h = td.currentScaleY * maxTowerHeight;
            td.go.transform.localScale    = new Vector3(towerWidth, Mathf.Max(0.001f, h), towerWidth);
            td.go.transform.localPosition = new Vector3(td.go.transform.localPosition.x, h * 0.5f, td.go.transform.localPosition.z);

            if (td.currentScaleY < td.targetScaleY) allDone = false;
        }

        // animate floating spheres
        for (int i = 0; i < floatSpheres.Count; i++)
        {
            if (floatSpheres[i] == null) continue;
            var pos = floatSpheres[i].transform.localPosition;
            pos.y = towerData[i].currentScaleY * maxTowerHeight + 0.08f
                    + Mathf.Sin(Time.time * 1.8f + i * 1.3f) * 0.015f;
            floatSpheres[i].transform.localPosition = pos;
        }

        if (allDone) isAnimating = false;
    }

    // ── Tracking ──────────────────────────────────────────────────────────────

    private void OnTrackingChanged(bool isTracked)
    {
        // The other twelve visualizers guard this with isActiveViz; this one could
        // not, because it is also opened as a sub-panel by four of them, so it had
        // no guard at all. That is how a screen you had already left came back: the
        // marker dropping out and returning re-ran Render() here — towers, panel and
        // its own floor — straight over whichever visualizer was showing, and the
        // grid and base left underneath were the part that stayed.
        if (!showing) return;

        if (isTracked)
        {
            Debug.Log("[Quality] DataQualityVisualizer TRACKED");
            if (renderPending)
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Quality] DataQualityVisualizer LOST");
        }

        SetARObjectsVisible(isTracked);
        if (controlsCanvas    != null) controlsCanvas.SetActive(isTracked);
        if (globalPanelCanvas != null) globalPanelCanvas.SetActive(isTracked);
        if (gridFloorDrawer   != null) gridFloorDrawer.enabled = isTracked;
    }

    private void SetARObjectsVisible(bool visible)
    {
        foreach (var t in towers)       if (t != null) t.SetActive(visible);
        foreach (var s in floatSpheres) if (s != null) s.SetActive(visible);
    }

    // ── Entry point — called by MenuManager ──────────────────────────────────

    /// <summary>
    /// Entry point: MenuManager calls this just like ShowColumnPrompt()
    /// on the other visualizers. No column selection needed — it uses
    /// all DataProcessor data directly.
    /// </summary>
    public void ShowQualityReport()
    {
        if (dataProcessor == null || !dataProcessor.HasData)
        {
            Debug.LogWarning("[Quality] No processed data yet.");
            return;
        }

        TriggerRender();
    }

    // ── Render ────────────────────────────────────────────────────────────────

    private void TriggerRender()
    {
        showing = true;
        renderPending = true;
        if (unifiedTrackable != null && unifiedTrackable.IsTracked)
        {
            renderPending = false;
            Render();
        }
    }

    public void Render()
    {
        if (dataProcessor == null || !dataProcessor.HasData)
        {
            Debug.LogWarning("[Quality] DataQualityVisualizer.Render() without data.");
            return;
        }

        Clear();
        BuildTowerData();
        SpawnTowers();
        float totalWidth = towerData.Count > 1 ? (towerData.Count - 1) * spacing : 0f;
        if (gridFloorDrawer != null)
        {
            gridFloorDrawer.Redraw(totalWidth + 0.6f, 0.9f);
            gridFloorDrawer.enabled = unifiedTrackable == null || unifiedTrackable.IsTracked;
        }
        BuildGlobalPanel();
        BuildControls();

        isAnimating = true;
        Debug.Log($"[Quality] Render: {towerData.Count} columns shown.");
    }

    // ── Build tower data from DataProcessor ──────────────────────────────────

    private void BuildTowerData()
    {
        towerData.Clear();
        var dp = dataProcessor;

        // numeric + categorical columns (excludes obvious IDs)
        var cols = dp.Columns
            .Where(c => !dp.LikelyIdColumns.Contains(c))
            .ToList();

        float startTime = Time.time;

        for (int i = 0; i < cols.Count; i++)
        {
            string col = cols[i];

            // quality = 1 - % of imputed cells
            float missingPct = dp.MissingPercent.TryGetValue(col, out double mp) ? (float)mp : 0f;
            float quality    = 1f - missingPct;

            // missingness type
            string missingType = "None";
            if (dp.MissingClassification.TryGetValue(col, out MissingType mt))
                missingType = mt.ToString();

            // imputation method
            string imputeMethod = "None";
            if (dp.ImputationInfo.TryGetValue(col, out ImputeMethod im))
                imputeMethod = im.ToString();

            // outliers
            int outlierCount = 0;
            if (dp.OutlierInfo.TryGetValue(col, out List<int> outList))
                outlierCount = outList.Count;

            // tipo de columna
            string colType = "Unknown";
            if (dp.ColumnTypes.TryGetValue(col, out ColumnType ct))
                colType = ct.ToString();

            // color: MNAR has its own color (special signal)
            Color barColor;
            if (missingType == "MNAR")
                barColor = colorMNAR;
            else if (quality >= greenThreshold)
                barColor = colorGreen;
            else if (quality >= yellowThreshold)
                barColor = colorYellow;
            else
                barColor = colorRed;

            towerData.Add(new TowerData
            {
                colName      = col,
                quality      = Mathf.Clamp01(quality),
                missingPct   = missingPct,
                missingType  = missingType,
                imputeMethod = imputeMethod,
                outlierCount = outlierCount,
                colType      = colType,
                likelyId     = dp.LikelyIdColumns.Contains(col),
                barColor     = barColor,
                targetScaleY = Mathf.Clamp01(quality),
                currentScaleY= 0f,
                animDelay    = startTime + i * riseDelay,
            });
        }
    }

    // The tower prefab's material (Blue.mat, URP Lit) has emission switched on in
    // pure blue, and emission is ADDED to the base colour: the yellow towers came
    // out pink, the red ones magenta, and none matched the legend. Emission is
    // turned off on this visualizer's own copy only; the shared asset is untouched.
    private static void SetFlatColor(Material mat, Color c)
    {
        mat.color = c;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
        mat.DisableKeyword("_EMISSION");
        if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
    }

    // ── Spawn 3D towers ───────────────────────────────────────────────────────

    private void SpawnTowers()
    {
        if (columnPrefab == null)
        {
            Debug.LogError("[Quality] columnPrefab not assigned in the Inspector.");
            return;
        }

        int n = towerData.Count;
        float totalWidth = (n - 1) * spacing;
        float startX = -totalWidth * 0.5f;

        for (int i = 0; i < n; i++)
        {
            var td = towerData[i];
            float x = startX + i * spacing;

            // ── Tower ──
            GameObject tower = Instantiate(columnPrefab, transform);
            tower.transform.localScale    = new Vector3(towerWidth, 0.001f, towerWidth);
            tower.transform.localPosition = new Vector3(x, 0f, 0f);

            var rend = tower.GetComponent<Renderer>();
            if (rend != null)
            {
                var mat = VisualizerUX.CreateMaterial(rend.sharedMaterial);
                SetFlatColor(mat, td.barColor);
                rend.material = mat;
            }

            td.go = tower;
            towers.Add(tower);

            // ── Floating sphere on top (shows missingness type) ──
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.transform.SetParent(transform);
            sphere.transform.localScale    = Vector3.one * towerWidth * 0.55f;
            sphere.transform.localPosition = new Vector3(x, 0.001f, 0f);
            Destroy(sphere.GetComponent<SphereCollider>());

            var sRend = sphere.GetComponent<Renderer>();
            if (sRend != null)
            {
                var sMat = VisualizerUX.CreateMaterial(sRend.sharedMaterial);
                // sphere color by missingness type
                SetFlatColor(sMat, td.missingType == "MNAR"   ? colorMNAR  :
                                   td.missingType == "MAR"    ? colorYellow :
                                                                colorGreen);
                sRend.material = sMat;
            }

            floatSpheres.Add(sphere);

            // ── 3D label: name + % ──
            BuildTowerLabel(td, x);
        }
    }

    private void BuildTowerLabel(TowerData td, float x)
    {
        // WorldSpace canvas anchored to the tower
        var go   = new GameObject("QLabel_" + td.colName);
        var cvs  = go.AddComponent<Canvas>();
        cvs.renderMode = RenderMode.WorldSpace;
        go.AddComponent<CanvasScaler>();
        go.transform.SetParent(transform);

        float labelY = td.targetScaleY * maxTowerHeight + 0.14f;
        go.transform.localPosition = new Vector3(x, labelY, -towerWidth * 0.5f - 0.01f);
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale    = Vector3.one * 0.003f;

        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(120f, 70f);

        // semi-transparent background
        var bg   = new GameObject("BG");
        bg.transform.SetParent(go.transform, false);
        var bgImg = bg.AddComponent<Image>();
        bgImg.color = new Color(0.05f, 0.08f, 0.15f, 0.85f);
        var bgRT = bg.GetComponent<RectTransform>();
        bgRT.anchorMin = Vector2.zero; bgRT.anchorMax = Vector2.one;
        bgRT.offsetMin = Vector2.zero; bgRT.offsetMax = Vector2.zero;

        // column name
        var nameGO  = new GameObject("Name");
        nameGO.transform.SetParent(go.transform, false);
        var nameTxt = nameGO.AddComponent<TextMeshProUGUI>();
        nameTxt.text      = td.colName.Length > 12 ? td.colName.Substring(0, 11) + "…" : td.colName;
        nameTxt.fontSize  = 14f;
        nameTxt.color     = Color.white;
        nameTxt.alignment = TextAlignmentOptions.Center;
        var nameRT = nameGO.GetComponent<RectTransform>();
        nameRT.anchorMin = new Vector2(0f, 0.55f); nameRT.anchorMax = Vector2.one;
        nameRT.offsetMin = new Vector2(4f, 0f);    nameRT.offsetMax = new Vector2(-4f, -2f);

        // quality percent
        var pctGO  = new GameObject("Pct");
        pctGO.transform.SetParent(go.transform, false);
        var pctTxt = pctGO.AddComponent<TextMeshProUGUI>();
        pctTxt.text      = Mathf.RoundToInt(td.quality * 100f) + "%";
        pctTxt.fontSize  = 18f;
        pctTxt.fontStyle = FontStyles.Bold;
        pctTxt.color     = td.barColor;
        pctTxt.alignment = TextAlignmentOptions.Center;
        var pctRT = pctGO.GetComponent<RectTransform>();
        pctRT.anchorMin = new Vector2(0f, 0f);    pctRT.anchorMax = new Vector2(1f, 0.52f);
        pctRT.offsetMin = new Vector2(4f, 2f);    pctRT.offsetMax = new Vector2(-4f, 0f);

        // missingness type (small badge)
        if (td.missingType != "None" && td.missingType != "MCAR")
        {
            var badgeGO  = new GameObject("Badge");
            badgeGO.transform.SetParent(go.transform, false);
            var badgeTxt = badgeGO.AddComponent<TextMeshProUGUI>();
            badgeTxt.text      = td.missingType;
            badgeTxt.fontSize  = 10f;
            badgeTxt.color     = td.missingType == "MNAR" ? colorMNAR : colorYellow;
            badgeTxt.alignment = TextAlignmentOptions.Right;
            var badgeRT = badgeGO.GetComponent<RectTransform>();
            badgeRT.anchorMin = new Vector2(0f, -0.22f); badgeRT.anchorMax = new Vector2(1f, 0.0f);
            badgeRT.offsetMin = new Vector2(4f, 0f);     badgeRT.offsetMax = new Vector2(-4f, 0f);
        }

        towers.Add(go);
    }

    // ── Global panel: métricas del dataset ────────────────────────────────────

    private void BuildGlobalPanel()
    {
        if (globalPanelCanvas != null) Destroy(globalPanelCanvas);

        var dp = dataProcessor;

        // compute global metrics
        float avgQuality = towerData.Count > 0
            ? towerData.Average(td => td.quality)
            : 1f;

        int totalRows   = dp.Rows?.Count ?? 0;
        int trainCount  = dp.TrainIindexs?.Count ?? 0;
        int valCount    = dp.ValidationIindexs?.Count ?? 0;
        int droppedCols = dp.DroppedColumns?.Count ?? 0;
        int imputedNum  = dp.ImputedNumericCells;
        int imputedCat  = dp.ImputedCategoricalCells;
        int totalOutliers = towerData.Sum(td => td.outlierCount);
        int mnarCols    = towerData.Count(td => td.missingType == "MNAR");
        int marCols     = towerData.Count(td => td.missingType == "MAR");
        int redCols     = towerData.Count(td => td.quality < yellowThreshold);

        // WorldSpace canvas anchored to the center, raised above everything else
        globalPanelCanvas = new GameObject("QualityGlobalPanel");
        var cvs = globalPanelCanvas.AddComponent<Canvas>();
        cvs.renderMode = RenderMode.WorldSpace;
        globalPanelCanvas.AddComponent<CanvasScaler>();
        globalPanelCanvas.AddComponent<GraphicRaycaster>();
        globalPanelCanvas.transform.SetParent(transform);
        globalPanelCanvas.transform.localPosition = new Vector3(0f, maxTowerHeight + 0.62f, -0.12f);
        globalPanelCanvas.transform.localRotation = Quaternion.identity;
        globalPanelCanvas.transform.localScale    = Vector3.one * 0.0024f;

        var panelRT = globalPanelCanvas.GetComponent<RectTransform>();
        panelRT.sizeDelta = new Vector2(480f, 180f);

        // panel background
        var bgGO  = new GameObject("PanelBG");
        bgGO.transform.SetParent(globalPanelCanvas.transform, false);
        var bgImg = bgGO.AddComponent<Image>();
        bgImg.color = new Color(0.04f, 0.07f, 0.14f, 0.92f);
        var bgRT = bgGO.GetComponent<RectTransform>();
        bgRT.anchorMin = Vector2.zero; bgRT.anchorMax = Vector2.one;
        bgRT.offsetMin = Vector2.zero; bgRT.offsetMax = Vector2.zero;

        // top color line (global quality indicator)
        var lineGO  = new GameObject("TopLine");
        lineGO.transform.SetParent(globalPanelCanvas.transform, false);
        var lineImg = lineGO.AddComponent<Image>();
        lineImg.color = avgQuality >= greenThreshold ? colorGreen :
                        avgQuality >= yellowThreshold ? colorYellow : colorRed;
        var lineRT = lineGO.GetComponent<RectTransform>();
        lineRT.anchorMin = new Vector2(0f, 1f); lineRT.anchorMax = Vector2.one;
        lineRT.offsetMin = Vector2.zero; lineRT.offsetMax = new Vector2(0f, -4f);
        lineRT.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 4f);
        lineRT.anchoredPosition = new Vector2(0f, -2f);

        // title
        AddPanelText(globalPanelCanvas.transform, "Dataset Quality",
            new Vector2(0f, 0.78f), new Vector2(1f, 1f),
            16f, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);

        // global reliability
        string reliabilityStr = Mathf.RoundToInt(avgQuality * 100f) + "% estimated global reliability";
        Color  reliabilityColor = avgQuality >= greenThreshold ? colorGreen :
                                  avgQuality >= yellowThreshold ? colorYellow : colorRed;
        AddPanelText(globalPanelCanvas.transform, reliabilityStr,
            new Vector2(0f, 0.58f), new Vector2(1f, 0.80f),
            22f, FontStyles.Bold, reliabilityColor, TextAlignmentOptions.Center);

        // metrics grid — two rows of three columns
        string[] labels = {
            $"{totalRows:N0} total rows",
            $"{trainCount:N0} train · {valCount:N0} validation",
            $"{droppedCols} dropped cols",
            $"{imputedNum + imputedCat} imputed cells",
            $"{totalOutliers} outliers detected",
            $"{mnarCols} MNAR · {marCols} MAR · {redCols} critical cols"
        };

        float rowH = 0.16f;
        float[] rowY = { 0.44f, 0.26f };
        for (int r = 0; r < 2; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                int idx = r * 3 + c;
                float x0 = c / 3f;
                float x1 = (c + 1) / 3f;
                float y0 = rowY[r];
                float y1 = y0 + rowH;
                Color tc = idx == 5 && redCols > 0 ? colorRed :
                           idx == 5 && mnarCols > 0 ? colorMNAR : Color.white;
                AddPanelText(globalPanelCanvas.transform, labels[idx],
                    new Vector2(x0, y0), new Vector2(x1, y1),
                    11f, FontStyles.Normal, tc, TextAlignmentOptions.Center);
            }
        }

        // color legend
        // The thresholds come from the fields that actually decide the colours:
        // they are configurable, and a legend with the numbers written into it
        // announces 85/60 while the towers are drawn on whatever the Inspector says.
        int greenPct  = Mathf.RoundToInt(greenThreshold * 100f);
        int yellowPct = Mathf.RoundToInt(yellowThreshold * 100f);
        string legendStr = "original CSV quality · before imputation\n"
            + $"green ≥ {greenPct}%   yellow ≥ {yellowPct}%   red < {yellowPct}%   purple = MNAR";
        AddPanelText(globalPanelCanvas.transform, legendStr,
            new Vector2(0f, 0f), new Vector2(1f, 0.20f),
            10f, FontStyles.Normal, new Color(0.7f, 0.7f, 0.8f, 1f), TextAlignmentOptions.Center);
    }

    // Screen-space button that opens the full processing summary. The Dataset
    // Quality panel itself is a world-space canvas floating over the marker, where a
    // button is hard to hit, so this sits at the bottom centre, just above the
    // "Data quality view" switch. controlsCanvas already follows tracking and Clear.
    private void BuildControls()
    {
        if (controlsCanvas != null) Destroy(controlsCanvas);
        controlsCanvas = new GameObject("QualityControlsCanvas");
        var c = controlsCanvas.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay; c.sortingOrder = 60;
        var s = controlsCanvas.AddComponent<CanvasScaler>();
        s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        s.referenceResolution = new Vector2(1920, 1080); s.matchWidthOrHeight = 0.5f;
        controlsCanvas.AddComponent<GraphicRaycaster>();

        var btn = VisualizerUI.CreateButton(controlsCanvas.transform, "ProcessingSummary", "Processing summary", 17);
        var rt = btn.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0f);
        rt.sizeDelta = new Vector2(280f, 48f);
        rt.anchoredPosition = new Vector2(0f, 76f);
        btn.onClick.AddListener(() => ProcessingSummaryPanel.Toggle(dataProcessor));
    }

    private static void AddPanelText(Transform parent, string text,
        Vector2 anchorMin, Vector2 anchorMax,
        float size, FontStyles style, Color color, TextAlignmentOptions align)
    {
        var go  = new GameObject("PText");
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text      = text;
        tmp.fontSize  = size;
        tmp.fontStyle = style;
        tmp.color     = color;
        tmp.alignment = align;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
        rt.offsetMin = new Vector2(6f, 2f); rt.offsetMax = new Vector2(-6f, -2f);
    }

    // ── Clear ─────────────────────────────────────────────────────────────────

    public void Clear()
    {
        showing = false;
        renderPending = false;
        // Towers and spheres each carry a material this visualizer instantiated;
        // a plain Destroy left every one of them behind, once per render.
        foreach (var t in towers)       VisualizerUX.DestroyWithMaterials(t);
        foreach (var s in floatSpheres) VisualizerUX.DestroyWithMaterials(s);
        towers.Clear();
        floatSpheres.Clear();
        towerData.Clear();
        isAnimating = false;

        if (globalPanelCanvas != null) { Destroy(globalPanelCanvas); globalPanelCanvas = null; }
        if (controlsCanvas    != null) { Destroy(controlsCanvas);    controlsCanvas    = null; }
        ProcessingSummaryPanel.Hide();
        if (gridFloorDrawer   != null) gridFloorDrawer.ClearGrid();
    }
}
