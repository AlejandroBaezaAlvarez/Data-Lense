using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

public class KMeansClusteringVisualizer : MonoBehaviour, IDataVisualizer
{
    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    public GameObject spherePrefab;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;

    [Header("Configuration")]
    public string columnX;
    public string columnY;
    public string columnZ;
    [Range(2, 10)] public int numClusters = 3;
    [Tooltip("How many times the grouping is run from a different K-Means++ seeding, " +
             "keeping the one with the tightest groups. Lloyd only reaches a local " +
             "optimum, so more runs means a better grouping at a proportional cost.")]
    [Range(1, 20)] public int kmeansRestarts = 5;
    public float footprint = 0.85f;
    [Tooltip("Y-axis (height) scale separate from horizontal footprint, so the chart ceiling doesn't appear disproportionately high relative to the floor.")]
    public float heightScale = 0.45f;
    public float pointSize = 0.04f;
    [Tooltip("So a few extreme values don't crush the rest against one side of the space, each axis range is calculated between these percentiles instead of strict min/max (0 = strict min/max). Values outside that range are not clamped flat any more: see Outlier Margin.")]
    [Range(0f, 20f)] public float percentilRecorte = 5f;
    [Tooltip("Extra room outside the percentile range, as a fraction of the footprint, where out-of-range values are compressed instead of being stacked flat against the wall. 0 = the old hard clamp.")]
    [Range(0f, 0.3f)] public float outlierMargin = 0.12f;
    [Tooltip("How much bigger the spheres of a small group are drawn compared to the biggest group. 1 = every group the same size. Only kicks in when the groups are unbalanced.")]
    [Range(1f, 4f)] public float smallClusterBoost = 2.5f;
    [Tooltip("Number of points for which Point Size is intended. With more rows than this, spheres automatically shrink to avoid clutter.")]
    public float pointCountReference = 20f;
    [Tooltip("No matter how many points there are, spheres never shrink below this multiple of Point Size.")]
    [Range(0.15f, 1f)] public float minPointSizeMultiplier = 0.35f;
    [Tooltip("Same logic as OutlierVisualizer: footprint grows with row count, capped here.")]
    public float gridMaxGrow = 1.15f;

    private List<GameObject> spawned = new List<GameObject>();
    private GridFloorDrawer gridFloorDrawer;
    private UnifiedTrackable unifiedTrackable;
    private bool renderPending;
    private bool isAnimating;
    private float animElapsed;
    private float animDuration = 1.1f;
    private float animMaxDelay;
    private readonly Vector3 animCenter = new Vector3(0f, 0.15f, 0f);
    private class AnimInfo { public GameObject go; public Vector3 start; public Vector3 target; public Vector3 startScale; public Vector3 targetScale; public float delay; }
    private readonly List<AnimInfo> animInfos = new List<AnimInfo>();

    private GameObject labelCanvas;
    private RectTransform labelCanvasRect;
    private readonly List<(Transform anchor, RectTransform label)> activeLabels = new List<(Transform, RectTransform)>();
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();

    private GameObject promptCanvas;
    private readonly List<ColumnField> fields = new List<ColumnField>();
    private TMP_InputField panelKInput;
    private UnityEngine.UI.Image panelKInputBg;
    private Color panelKInputBgBaseColor;

    private static readonly Color SuggestionNormalColor = new Color(0.16f, 0.16f, 0.2f, 1f);
    private static readonly Color SuggestionSelectedColor = new Color(0.5f, 0.5f, 0.5f, 1f);
    private static readonly Color FocusedFieldColor = new Color(0.08f, 0.35f, 0.6f, 0.9f);

    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }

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
            Debug.Log("[Tracking] KMeansClusteringVisualizer connected to UnifiedTrackable");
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
            foreach (var a in animInfos)
            {
                if (a.go == null) continue;
                float localT = Mathf.Clamp01((animElapsed - a.delay) / animDuration);
                if (localT <= 0f) continue;
                float eased = 1f - Mathf.Pow(1f - localT, 3f);
                a.go.transform.localPosition = Vector3.LerpUnclamped(a.start, a.target, eased);
                a.go.transform.localScale = Vector3.LerpUnclamped(a.startScale, a.targetScale, eased);
                if (localT >= 1f) { a.go.transform.localPosition = a.target; a.go.transform.localScale = a.targetScale; }
            }
            if (allDone) isAnimating = false;
        }
        foreach (ColumnField field in fields)
        {
            if (field.reactivate && field.input != null)
            {
                field.reactivate = false;
                field.input.ActivateInputField();
            }
        }

        bool tabPressed = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        if (tabPressed && promptCanvas != null)
        {
            var ordered = new System.Collections.Generic.List<TMP_InputField>();
            foreach (var f in fields) if (f.input != null) ordered.Add(f.input);
            if (panelKInput != null) ordered.Add(panelKInput);
            if (ordered.Count > 0)
            {
                int idx = -1;
                for (int i = 0; i < ordered.Count; i++) if (ordered[i].isFocused) { idx = i; break; }
                int next = idx < 0 ? 0 : (idx + 1) % ordered.Count;
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(ordered[next].gameObject);
                ordered[next].ActivateInputField();
                ordered[next].Select();
                return;
            }
        }

        ColumnField focused = null;
        foreach (ColumnField field in fields)
        {
            if (field.input != null && field.input.isFocused)
            {
                focused = field;
                break;
            }
            if (panelKInput != null && panelKInput.isFocused)
            {
                return;
            }
        }
        if (focused == null) return;

        if (focused.suggestionsContainer == null || !focused.suggestionsContainer.gameObject.activeSelf) return;

        bool downPressed = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
        bool upPressed = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;

        if (downPressed) MoveSuggestionSelection(focused, 1);
        else if (upPressed) MoveSuggestionSelection(focused, -1);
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
            Debug.Log("[Tracking] KMeansClusteringVisualizer TRACKED");
            if (renderPending || (!string.IsNullOrEmpty(columnX) && !string.IsNullOrEmpty(columnY) && !string.IsNullOrEmpty(columnZ)))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] KMeansClusteringVisualizer LOST");
            Clear();
        }
    }

    /// <summary>
    /// Maps a raw value onto 0..1 across the percentile range, and compresses anything
    /// beyond it into a thin band outside those bounds instead of clamping it flat.
    /// A hard Clamp01 stacked every out-of-range row onto the same wall of the cube,
    /// which erased exactly the group k-means separates *because* of those extremes:
    /// the points ended up coincident, so they also got the smallest possible sphere.
    /// The band saturates, so no value can ever escape the drawn area.
    /// </summary>
    private float SoftNormalize(double value, double min, double range)
    {
        float t = (float)((value - min) / range);
        if (outlierMargin <= 0f) return Mathf.Clamp01(t);
        if (t >= 0f && t <= 1f) return t;

        float excess   = t < 0f ? -t : t - 1f;
        float squashed = outlierMargin * (1f - Mathf.Exp(-excess * 3f));
        return t < 0f ? -squashed : 1f + squashed;
    }

    // Percentile with linear interpolation between the two closest sorted values
    // (common method, same as numpy default).
    private static double Percentile(double[] values, double p)
    {
        double[] sorted = (double[])values.Clone();
        System.Array.Sort(sorted);
        if (sorted.Length == 1) return sorted[0];
        double rank = p * (sorted.Length - 1);
        int lower = Mathf.FloorToInt((float)rank);
        int upper = Mathf.CeilToInt((float)rank);
        if (lower == upper) return sorted[lower];
        double frac = rank - lower;
        return sorted[lower] + (sorted[upper] - sorted[lower]) * frac;
    }

    public void SetColumnsAndRender(string colX, string colY, string colZ, int k)
    {
        columnX = colX;
        columnY = colY;
        columnZ = colZ;
        numClusters = Mathf.Clamp(k, 2, 10);
        renderPending = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked)
        {
            renderPending = false;
            Render();
        }
    }

    public bool TryRerenderCurrentSelection()
    {
        if (dataProcessor != null && dataProcessor.HasData && !string.IsNullOrEmpty(columnX) && !string.IsNullOrEmpty(columnY) && !string.IsNullOrEmpty(columnZ) && dataProcessor.NumericData.ContainsKey(columnX) && dataProcessor.NumericData.ContainsKey(columnY) && dataProcessor.NumericData.ContainsKey(columnZ))
        {
            SetColumnsAndRender(columnX, columnY, columnZ, numClusters);
            return true;
        }
        return false;
    }

    public void ShowColumnPrompt()
    {
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnX) || !dataProcessor.NumericData.ContainsKey(columnX)) columnX = "";
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnY) || !dataProcessor.NumericData.ContainsKey(columnY)) columnY = "";
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnZ) || !dataProcessor.NumericData.ContainsKey(columnZ)) columnZ = "";
        if (promptCanvas != null) Destroy(promptCanvas);
        fields.Clear();
        promptCanvas = BuildPrompt();
        foreach (ColumnField field in fields)
        {
            UpdatePlaceholderFromColumns(field);
        }
    }

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData
            || !dataProcessor.NumericData.ContainsKey(columnX)
            || !dataProcessor.NumericData.ContainsKey(columnY)
            || !dataProcessor.NumericData.ContainsKey(columnZ))
        {
            Debug.LogError("Missing valid numeric columns for clustering.");
            return;
        }

        double[] vx = dataProcessor.NumericData[columnX];
        double[] vy = dataProcessor.NumericData[columnY];
        double[] vz = dataProcessor.NumericData[columnZ];
        if (vx == null || vx.Length == 0 || vy == null || vy.Length == 0 || vz == null || vz.Length == 0) { Debug.LogWarning("Columna vacía, abortando render."); return; }
        const int MaxClusterPoints = 1500;
        int kStride = Mathf.Max(1, Mathf.CeilToInt(vx.Length / (float)MaxClusterPoints));
        int n = (vx.Length + kStride - 1) / kStride;
        if (kStride > 1) Debug.LogWarning("KMeans: grouping " + n + " of " + vx.Length + " points (sampling 1/" + kStride + ").");

        double[][] points = new double[n][];
        for (int i = 0; i < n; i++)
        {
            int s = i * kStride;
            points[i] = new double[] { vx[s], vy[s], vz[s] };
        }

        // K efectiva: nunca mas clusters que puntos, asi lo pedido siempre se dibuja.
        int kEff = Mathf.Clamp(numClusters, 2, 10);
        kEff = Mathf.Clamp(kEff, 2, Mathf.Max(2, Mathf.Min(10, n)));
        numClusters = kEff;

        int runsEff = Mathf.Clamp(kmeansRestarts, 1, 20);
        kmeansRestarts = runsEff;
        int[] assignment = KMeansClustering.Cluster(points, kEff, 100, 42, runsEff);

        string[] columnNames = new string[] { columnX, columnY, columnZ };
        string[] descripciones = KMeansClustering.DescribeClusters(points, assignment, numClusters, columnNames);

        double pLow = percentilRecorte / 100.0;
        double pHigh = 1.0 - pLow;
        Vector3 minV = new Vector3((float)Percentile(vx, pLow), (float)Percentile(vy, pLow), (float)Percentile(vz, pLow));
        Vector3 maxV = new Vector3((float)Percentile(vx, pHigh), (float)Percentile(vy, pHigh), (float)Percentile(vz, pHigh));
        Vector3 rangeV = maxV - minV;
        rangeV.x = rangeV.x <= 0 ? 1 : rangeV.x;
        rangeV.y = rangeV.y <= 0 ? 1 : rangeV.y;
        rangeV.z = rangeV.z <= 0 ? 1 : rangeV.z;

        float areaScale = Mathf.Sqrt(n / Mathf.Max(1f, pointCountReference));
        areaScale = Mathf.Clamp(areaScale, 1f, Mathf.Max(1f, gridMaxGrow));
        float footprintEff = footprint * areaScale;

        float densidad = n / Mathf.Max(1f, pointCountReference);
        float multiplicadorTamano = densidad > 1f
            ? Mathf.Clamp(1f / Mathf.Sqrt(densidad), minPointSizeMultiplier, 1f)
            : 1f;
        float pointSizeEfectivo = pointSize * multiplicadorTamano;

        // The outlier band pushes points past +-0.5 of the footprint, so the floor has
        // to cover the widened span or the compressed tail hangs over the edge.
        float spanEff = footprintEff * (1f + 2f * outlierMargin);
        float margen = pointSizeEfectivo * 2.2f;
        if (gridFloorDrawer != null) gridFloorDrawer.Redraw(spanEff + margen, spanEff + margen);

        Color[] clusterColors = new Color[numClusters];
        for (int c = 0; c < numClusters; c++)
            clusterColors[c] = VisualizerUX.ClusterColor(c);

        // A group holding a few percent of the rows is a handful of spheres lost among
        // thousands, so its points are drawn larger. The boost is measured against the
        // biggest group, which makes it a no-op whenever the groups are balanced.
        int[] clusterCounts = new int[numClusters];
        for (int i = 0; i < n; i++) clusterCounts[assignment[i]]++;
        int biggestCluster = 1;
        for (int c = 0; c < numClusters; c++) biggestCluster = Mathf.Max(biggestCluster, clusterCounts[c]);
        float[] clusterBoost = new float[numClusters];
        bool anyBoost = false;
        for (int c = 0; c < numClusters; c++)
        {
            clusterBoost[c] = clusterCounts[c] > 0
                ? Mathf.Clamp(Mathf.Sqrt(biggestCluster / (float)clusterCounts[c]), 1f, smallClusterBoost)
                : 1f;
            if (clusterBoost[c] > 1.05f) anyBoost = true;
        }

        Vector3[] centroidSum = new Vector3[numClusters];
        int[] centroidCount = new int[numClusters];

        Vector3[] posiciones = new Vector3[n];
        GameObject[] esferas = new GameObject[n];

        for (int i = 0; i < n; i++)
        {
            int c = assignment[i];
            float nx = SoftNormalize(points[i][0], minV.x, rangeV.x);
            float ny = SoftNormalize(points[i][1], minV.y, rangeV.y);
            float nz = SoftNormalize(points[i][2], minV.z, rangeV.z);
            Vector3 norm = new Vector3(nx - 0.5f, ny - 0.5f, nz - 0.5f);
            Vector3 pos = new Vector3(norm.x * footprintEff, norm.y * footprintEff * heightScale, norm.z * footprintEff);
            // The outlier band lets ny reach -outlierMargin, which put those spheres
            // underneath the grid floor at y = 0, occluded by it -- hiding exactly the
            // extreme points the band exists to reveal. X and Z were widened via
            // spanEff; Y needs the same room, so lift the plot by the band.
            pos.y += footprintEff * heightScale * (0.5f + outlierMargin);

            GameObject esfera = Instantiate(spherePrefab, transform);
            esfera.transform.localPosition = animCenter;
            esfera.transform.localScale = Vector3.zero;
            esfera.GetComponent<Renderer>().material.color = clusterColors[c];
            spawned.Add(esfera);

            posiciones[i] = pos;
            esferas[i] = esfera;

            centroidSum[c] += pos;
            centroidCount[c]++;
        }

        // One diameter for every point. It used to be per-point, from that point's own
        // nearest-neighbour distance: spheres came out small in dense regions and large
        // in sparse ones, so size was ANTI-correlated with density, and size is read as
        // importance. Nothing in the labels said so either. The spacing still sets the
        // size -- it is what keeps neighbours from intersecting -- but through the tight
        // end of the whole cloud, not point by point, so size now carries no signal at
        // all and only the disclosed small-group boost varies it.
        float diametroMax = pointSizeEfectivo;
        float diametroMin = pointSizeEfectivo * 0.6f;
        var nnDistances = new float[n];
        for (int i = 0; i < n; i++)
        {
            float dMinSq = float.MaxValue;
            for (int j = 0; j < n; j++)
            {
                if (j == i) continue;
                float d = (posiciones[i] - posiciones[j]).sqrMagnitude;
                if (d < dMinSq) dMinSq = d;
            }
            nnDistances[i] = dMinSq < float.MaxValue ? Mathf.Sqrt(dMinSq) : diametroMax;
        }
        // 10th percentile: sized for the crowded part of the cloud, so the tightest
        // neighbours still read as separate spheres.
        var sortedNN = (float[])nnDistances.Clone();
        System.Array.Sort(sortedNN);
        float nnTight = sortedNN[Mathf.Clamp(Mathf.FloorToInt(0.10f * (n - 1)), 0, n - 1)];
        float diametroBase = Mathf.Clamp(nnTight * 0.9f, diametroMin, diametroMax);
        for (int i = 0; i < n; i++)
        {
            // The boost deliberately breaks the no-overlap rule for a small group,
            // which is the only way its few spheres read at all; the title says so.
            float diametro = diametroBase * clusterBoost[assignment[i]];
            float delay = n > 1 ? (i / (float)(n - 1)) * 0.45f : 0f;
            animInfos.Add(new AnimInfo { go = esferas[i], start = animCenter, target = posiciones[i], startScale = Vector3.zero, targetScale = Vector3.one * diametro, delay = delay });
        }

        for (int c = 0; c < numClusters; c++)
        {
            if (centroidCount[c] == 0) continue;
            Vector3 centroidPos = centroidSum[c] / centroidCount[c];

            GameObject centroide = Instantiate(spherePrefab, transform);
            centroide.transform.localPosition = animCenter;
            centroide.transform.localScale = Vector3.zero;
            animInfos.Add(new AnimInfo { go = centroide, start = animCenter, target = centroidPos, startScale = Vector3.zero, targetScale = Vector3.one * (pointSizeEfectivo * 2.2f), delay = 0.45f });
            Renderer rend = centroide.GetComponent<Renderer>();
            rend.material.color = clusterColors[c];
            rend.material.EnableKeyword("_EMISSION");
            rend.material.SetColor("_EmissionColor", clusterColors[c] * 1.2f);
            spawned.Add(centroide);

            CreateLabel(centroide.transform, "Group " + (c + 1) + " (n=" + centroidCount[c] + ", " + VisualizerUX.Pct(centroidCount[c], n) + ")\n" + descripciones[c]);
        }
        bool normalized = dataProcessor != null && dataProcessor.normalizeData;
        CreateLabel(VisualizerUX.Anchor(transform, spawned, new Vector3(0f, footprintEff * heightScale + 0.45f, 0f), "KMeansTitle"), "Groups " + columnX + " x " + columnY + " x " + columnZ + " | K=" + numClusters + " | N=" + n + (kStride > 1 ? " (sample 1/" + kStride + " of " + vx.Length + ")" : "") + " | k-means++" + (runsEff > 1 ? ", best of " + runsEff + " runs" : ", 1 run") + (normalized ? " | normalized data" : ""));
        CreateLabel(VisualizerUX.Anchor(transform, spawned, new Vector3(-footprintEff * 0.5f, 0.05f, footprintEff * 0.5f + 0.25f), "KMeansAxes"), "X=" + columnX + " Y=" + columnY + " Z=" + columnZ + " | all points drawn the same size (size carries no value) | big ball = group center"
            + (anyBoost ? " | small groups drawn larger" : ""));
        isAnimating = true;
        animElapsed = 0f;
        animMaxDelay = 0.45f;
        CreateQualityToggle();
    }

    private void CreateLabel(Transform anchor, string text)
    {
        if (labelCanvas == null)
        {
            labelCanvas = BuildLabelCanvas();
            labelCanvasRect = labelCanvas.GetComponent<RectTransform>();
        }

        var rt = new GameObject("ClusterLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "Background");
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<UnityEngine.UI.Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.75f);
        bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "Text");
        txtRt.anchorMin = new Vector2(0.04f, 0.1f);
        txtRt.anchorMax = new Vector2(0.96f, 0.9f);
        txtRt.sizeDelta = Vector2.zero;
        txtRt.anchoredPosition = Vector2.zero;

        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = VisualizerUX.LabelFontSize;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        txt.raycastTarget = false;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;

        VisualizerUX.FitLabelBox(txt, rt, 110f);

        activeLabels.Add((anchor, rt));
    }

    private GameObject BuildLabelCanvas()
    {
        var canvasGo = new GameObject("KMeansLabelCanvas");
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

        // localScale.y was the wrong half-height twice over: it ignores the scale of
        // the visualization, and on the empty anchors used for the axis labels it is
        // simply 1, which is not a size at all.
        float scale = transform.lossyScale.y;
        declutter.Begin();
        foreach (var (anchor, label) in activeLabels)
        {
            if (anchor == null || label == null) continue;
            Vector3 screenPos = cam.WorldToScreenPoint(VisualizerUX.LabelWorldPosition(anchor, scale, 0.1f));
            bool onScreen = screenPos.z > 0f;

            if (onScreen)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(labelCanvasRect, screenPos, null, out Vector2 localPoint);
                label.anchoredPosition = localPoint;
                declutter.Add(label, 0);
            }
            else if (label.gameObject.activeSelf) label.gameObject.SetActive(false);
        }
        declutter.Resolve();
    }

    public void ResetSelection() { columnX = ""; columnY = ""; columnZ = ""; renderPending = false; }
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
        animInfos.Clear();
        VisualizerUX.DestroySpawned(spawned);
        foreach (var (_, label) in activeLabels) if (label != null) Destroy(label.gameObject);
        activeLabels.Clear();
    }

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("KMeansPrompt");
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

        var panel = CreateRect(canvasGo.transform, "Panel");
        AnchorCenter(panel, new Vector2(680, 790), Vector2.zero);
        var panelImg = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.98f);

        var title = CreateRect(panel, "Title");
        title.anchorMin = new Vector2(0f, 1f);
        title.anchorMax = new Vector2(1f, 1f);
        title.pivot = new Vector2(0.5f, 1f);
        title.sizeDelta = new Vector2(-40, 44);
        title.anchoredPosition = new Vector2(0f, -18f);
        var titleTxt = title.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "K-Means clustering (3 columns):";
        titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center;
        titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        fields.Add(CreateColumnField(panel,
            "Column X:",
            new Vector2(0f, 205f), new Vector2(0f, 153f), new Vector2(0f, 125f), new Vector2(0f, 119f),
            columnX));

        fields.Add(CreateColumnField(panel,
            "Column Y:",
            new Vector2(0f, 93f), new Vector2(0f, 41f), new Vector2(0f, 13f), new Vector2(0f, 7f),
            columnY));

        fields.Add(CreateColumnField(panel,
            "Column Z:",
            new Vector2(0f, -19f), new Vector2(0f, -71f), new Vector2(0f, -99f), new Vector2(0f, -105f),
            columnZ));

        var kLabelRt = CreateRect(panel, "KLabel");
        AnchorCenter(kLabelRt, new Vector2(560, 26), new Vector2(0f, -133f));
        var kLabelTxt = kLabelRt.gameObject.AddComponent<TextMeshProUGUI>();
        kLabelTxt.text = "Number of clusters (K):";
        kLabelTxt.fontSize = 20;
        kLabelTxt.alignment = TextAlignmentOptions.Left;
        kLabelTxt.color = new Color(0.85f, 0.85f, 0.9f, 1f);
        AssignDefaultFont(kLabelTxt);

        var kInputGo = new GameObject("KInput", typeof(RectTransform));
        kInputGo.transform.SetParent(panel, false);
        var kInputRt = kInputGo.GetComponent<RectTransform>();
        AnchorCenter(kInputRt, new Vector2(540, 54), new Vector2(0f, -185f));
        var kInputBg = kInputGo.AddComponent<UnityEngine.UI.Image>();
        kInputBg.color = new Color(0f, 0f, 0f, 1f);
        panelKInputBg = kInputBg;
        panelKInputBgBaseColor = kInputBg.color;

        var kTextArea = new GameObject("Text Area", typeof(RectTransform));
        kTextArea.transform.SetParent(kInputRt, false);
        var kTaRt = kTextArea.GetComponent<RectTransform>();
        kTaRt.anchorMin = Vector2.zero;
        kTaRt.anchorMax = Vector2.one;
        kTaRt.sizeDelta = new Vector2(-16, -8);
        kTaRt.anchoredPosition = Vector2.zero;
        kTextArea.AddComponent<RectMask2D>();

        var kPlaceholder = CreateText(kTaRt, "Placeholder", "Enter K (2-10)...", 24, TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.7f));
        var kTextTxt = CreateText(kTaRt, "Text", numClusters.ToString(), 24, TextAlignmentOptions.Left, Color.white);

        var kInput = kInputGo.AddComponent<TMP_InputField>();
        kInput.textComponent = kTextTxt;
        kInput.placeholder = kPlaceholder;
        kInput.textViewport = kTaRt;
        kInput.text = numClusters.ToString();
        kInput.customCaretColor = true;
        kInput.caretColor = Color.cyan;
        kInput.caretWidth = 3;
        kInput.caretBlinkRate = 0.85f;
        kInput.contentType = TMP_InputField.ContentType.IntegerNumber;
        kInput.onSelect.AddListener(_ => OnKInputFocus(true));
        kInput.onDeselect.AddListener(_ => OnKInputFocus(false));
        panelKInput = kInput;

        // Restarts: presets rather than a second number box. The useful values span
        // one order of magnitude and the only thing a free number buys is a wait.
        var rLabelRt = CreateRect(panel, "RestartsLabel");
        AnchorCenter(rLabelRt, new Vector2(560, 26), new Vector2(0f, -236f));
        var rLabelTxt = rLabelRt.gameObject.AddComponent<TextMeshProUGUI>();
        rLabelTxt.text = "Runs (keep the tightest grouping):";
        rLabelTxt.fontSize = 20;
        rLabelTxt.alignment = TextAlignmentOptions.Left;
        rLabelTxt.color = new Color(0.85f, 0.85f, 0.9f, 1f);
        AssignDefaultFont(rLabelTxt);

        restartButtons.Clear();
        restartButtonValues.Clear();
        float rx = -138f;
        foreach (int preset in RestartPresets)
        {
            var btn = CreateButton(panel, "Runs" + preset, preset.ToString(), 18);
            AnchorCenter(btn.GetComponent<RectTransform>(), new Vector2(84f, 44f), new Vector2(rx, -282f));
            rx += 92f;
            int value = preset;
            btn.onClick.AddListener(() =>
            {
                kmeansRestarts = value;
                UpdateRestartButtons();
            });
            restartButtons.Add(btn.GetComponent<UnityEngine.UI.Image>());
            restartButtonValues.Add(preset);
        }
        UpdateRestartButtons();

        var analizarBtn = CreateButton(panel, "Analyze", "Analyze", 20);
        AnchorCenter(analizarBtn.GetComponent<RectTransform>(), new Vector2(200, 54), new Vector2(-110f, -344f));
        analizarBtn.onClick.AddListener(OnConfirm);

        var cancelarBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelarBtn.GetComponent<RectTransform>(), new Vector2(200, 54), new Vector2(110f, -344f));
        cancelarBtn.onClick.AddListener(CancelPrompt);

        return canvasGo;
    }

    private ColumnField CreateColumnField(Transform panel, string label, Vector2 labelPos, Vector2 inputPos, Vector2 statusPos, Vector2 suggPos, string initialValue)
    {
        var field = new ColumnField();

        var labelRt = CreateRect(panel, "Label");
        AnchorCenter(labelRt, new Vector2(560, 26), labelPos);
        var labelTxt = labelRt.gameObject.AddComponent<TextMeshProUGUI>();
        labelTxt.text = label;
        labelTxt.fontSize = 20;
        labelTxt.alignment = TextAlignmentOptions.Left;
        labelTxt.color = new Color(0.85f, 0.85f, 0.9f, 1f);
        AssignDefaultFont(labelTxt);

        var inputGo = new GameObject("InputField", typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(540, 54), inputPos);
        var inputBg = inputGo.AddComponent<UnityEngine.UI.Image>();
        inputBg.color = new Color(0f, 0f, 0f, 1f);

        var textArea = new GameObject("Text Area", typeof(RectTransform));
        textArea.transform.SetParent(inputRt, false);
        var taRt = textArea.GetComponent<RectTransform>();
        taRt.anchorMin = Vector2.zero;
        taRt.anchorMax = Vector2.one;
        taRt.sizeDelta = new Vector2(-16, -8);
        taRt.anchoredPosition = Vector2.zero;
        textArea.AddComponent<RectMask2D>();

        var placeholder = CreateText(taRt, "Placeholder", "Enter column name...", 24, TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.7f));
        var textTxt = CreateText(taRt, "Text", initialValue, 24, TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = textTxt;
        input.placeholder = placeholder;
        input.textViewport = taRt;
        input.text = initialValue;
        input.onSubmit.AddListener(_ => OnPromptSubmit(field));
        input.onValueChanged.AddListener(value => RefreshSuggestions(field, value));
        input.customCaretColor = true;
        input.caretColor = Color.cyan;
        input.caretWidth = 3;
        input.caretBlinkRate = 0.85f;
        field.input = input;
        field.inputBg = inputBg;
        field.inputBgBaseColor = inputBg.color;
        input.onSelect.AddListener(_ => OnFieldFocus(field, true));
        input.onDeselect.AddListener(_ => OnFieldFocus(field, false));

        var statusRt = CreateRect(panel, "Status");
        AnchorCenter(statusRt, new Vector2(540, 20), statusPos);
        field.status = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        field.status.text = "";
        field.status.fontSize = 14;
        field.status.alignment = TextAlignmentOptions.Center;
        field.status.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(field.status);

        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f);
        suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f);
        suggRt.sizeDelta = new Vector2(540, 0);
        suggRt.anchoredPosition = suggPos;
        suggRt.gameObject.SetActive(false);
        field.suggestionsContainer = suggRt;

        return field;
    }

    private void OnPromptSubmit(ColumnField field)
    {
        if (field.currentSuggestions.Count > 0 && field.selectedSuggestion >= 0 && field.selectedSuggestion < field.currentSuggestions.Count)
        {
            ApplySuggestion(field.currentSuggestions[field.selectedSuggestion], field);
            return;
        }
        OnConfirm();
    }

    private void OnConfirm()
    {
        string colX = fields.Count > 0 && fields[0].input != null ? fields[0].input.text.Trim() : columnX;
        string colY = fields.Count > 1 && fields[1].input != null ? fields[1].input.text.Trim() : columnY;
        string colZ = fields.Count > 2 && fields[2].input != null ? fields[2].input.text.Trim() : columnZ;

        if (!dataProcessor.HasData)
        {
            ShowPromptError(fields[0], "No data loaded.");
            return;
        }

        bool ok = true;
        if (!dataProcessor.NumericData.ContainsKey(colX))
        {
            ShowPromptError(fields[0], "Column X '" + colX + "' does not exist or is not numeric.");
            ok = false;
        }
        else
        {
            columnX = colX;
        }

        if (!dataProcessor.NumericData.ContainsKey(colY))
        {
            ShowPromptError(fields[1], "Column Y '" + colY + "' does not exist or is not numeric.");
            ok = false;
        }
        else
        {
            columnY = colY;
        }

        if (!dataProcessor.NumericData.ContainsKey(colZ))
        {
            ShowPromptError(fields[2], "Column Z '" + colZ + "' does not exist or is not numeric.");
            ok = false;
        }
        else
        {
            columnZ = colZ;
        }

        if (!ok) return;

        // Repeating an axis collapses the cloud onto a line or a plane, and the
        // clusters that come out describe that collapse, not the data.
        string repeated = VisualizerUX.FirstDuplicate(new[] { colX, colY, colZ });
        if (repeated != null)
        {
            ShowPromptError(fields[2], $"'{repeated}' is used on more than one axis: the three must be different.");
            return;
        }

        int k = numClusters;
        var kField = panelKInput;
        string kText = kField != null ? kField.text.Trim() : "";
        if (kField == null || !int.TryParse(kText, out k)) k = 0;
        if (k < 2 || k > 10)
        {
            if (panelKInputBg != null) panelKInputBg.color = new Color(0.6f, 0.15f, 0.15f, 1f);
            ShowPromptError(fields[2], "K must be a number between 2 and 10 (you typed '" + kText + "').");
            return;
        }
        if (panelKInputBg != null) panelKInputBg.color = panelKInputBgBaseColor;

        ClosePrompt();
        SetColumnsAndRender(columnX, columnY, columnZ, k);
    }

    private void ShowPromptError(ColumnField field, string msg)
    {
        if (field != null && field.status != null) field.status.text = msg;
        else Debug.LogError(msg);
    }

    private void CancelPrompt()
    {
        ClosePrompt();
        if (onCancel != null) onCancel();
    }

    public void ClosePrompt()
    {
        if (promptCanvas != null)
        {
            Destroy(promptCanvas);
            promptCanvas = null;
        }
        fields.Clear();
        panelKInput = null;
        panelKInputBg = null;
    }

    private void RefreshSuggestions(ColumnField field, string value)
    {
        ClearSuggestions(field);

        string query = value == null ? "" : value.Trim().ToLowerInvariant();
        if (field.suggestionsContainer == null || dataProcessor == null || !dataProcessor.HasData || query.Length == 0)
        {
            if (field.suggestionsContainer != null) field.suggestionsContainer.gameObject.SetActive(false);
            return;
        }

        List<string> matches = dataProcessor.Columns
            .Where(c => !string.IsNullOrEmpty(c) && c.ToLowerInvariant().Contains(query))
            .Take(5)
            .ToList();

        if (matches.Count == 0)
        {
            field.suggestionsContainer.gameObject.SetActive(false);
            return;
        }

        field.suggestionsContainer.gameObject.SetActive(true);
        field.suggestionsContainer.SetAsLastSibling();
        field.suggestionsContainer.sizeDelta = new Vector2(540, matches.Count * 40);

        for (int i = 0; i < matches.Count; i++)
        {
            Button btn = CreateButton(field.suggestionsContainer, "Suggestion", matches[i], 18);
            btn.transition = Selectable.Transition.None;
            RectTransform btnRt = btn.GetComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0f, 1f);
            btnRt.anchorMax = new Vector2(1f, 1f);
            btnRt.pivot = new Vector2(0.5f, 1f);
            btnRt.sizeDelta = new Vector2(0f, 40f);
            btnRt.anchoredPosition = new Vector2(0f, -i * 40f);
            UnityEngine.UI.Image img = btn.GetComponent<UnityEngine.UI.Image>();
            img.color = SuggestionNormalColor;
            string captured = matches[i];
            btn.onClick.AddListener(() => ApplySuggestion(captured, field));

            var hover = btn.gameObject.AddComponent<SuggestionHover>();
            int capturedIndex = i;
            hover.index = capturedIndex;
            hover.onHover = idx =>
            {
                field.selectedSuggestion = idx;
                UpdateSuggestionHighlight(field);
            };

            field.suggestionButtons.Add(btn.gameObject);
            field.suggestionImages.Add(img);
        }

        field.currentSuggestions.Clear();
        field.currentSuggestions.AddRange(matches);
        field.selectedSuggestion = -1;
        UpdateSuggestionHighlight(field);
    }

    private void UpdatePlaceholderFromColumns(ColumnField field)
    {
        if (field.input == null || field.input.placeholder == null || dataProcessor == null || !dataProcessor.HasData) return;
        field.defaultPlaceholderText = (field.input.placeholder as TextMeshProUGUI).text;
        var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
        if (cols.Count > 0)
            (field.input.placeholder as TextMeshProUGUI).text = string.Join(", ", cols);
    }

    private void MoveSuggestionSelection(ColumnField field, int delta)
    {
        if (field.currentSuggestions.Count == 0) return;
        int newIndex = field.selectedSuggestion + delta;
        if (newIndex < 0) newIndex = field.currentSuggestions.Count - 1;
        if (newIndex >= field.currentSuggestions.Count) newIndex = 0;
        field.selectedSuggestion = newIndex;
        UpdateSuggestionHighlight(field);
    }

    private void UpdateSuggestionHighlight(ColumnField field)
    {
        for (int i = 0; i < field.suggestionImages.Count; i++)
        {
            if (field.suggestionImages[i] != null)
            {
                field.suggestionImages[i].color = i == field.selectedSuggestion ? SuggestionSelectedColor : SuggestionNormalColor;
            }
        }
    }

    private void OnFieldFocus(ColumnField field, bool focused)
    {
        if (field == null || field.inputBg == null) return;
        field.inputBg.color = focused ? FocusedFieldColor : field.inputBgBaseColor;
        if (field.input == null || field.input.placeholder == null) return;
        else if (string.IsNullOrEmpty(field.input.text))
        {
            var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
            if (cols.Count > 0)
                (field.input.placeholder as TextMeshProUGUI).text = string.Join(", ", cols);
        }
    }

    private void OnKInputFocus(bool focused)
    {
        if (panelKInputBg == null) return;
        panelKInputBg.color = focused ? FocusedFieldColor : panelKInputBgBaseColor;
    }

    private void ApplySuggestion(string col, ColumnField field)
    {
        if (field.input != null)
        {
            field.input.text = col;
            field.input.caretPosition = col.Length;
            field.reactivate = true;
        }
        ClearSuggestions(field);
    }

    private void ClearSuggestions(ColumnField field)
    {
        foreach (GameObject go in field.suggestionButtons)
        {
            if (go != null) Destroy(go);
        }
        field.suggestionButtons.Clear();
        field.suggestionImages.Clear();
        field.currentSuggestions.Clear();
        field.selectedSuggestion = -1;
        if (field.suggestionsContainer != null) field.suggestionsContainer.gameObject.SetActive(false);
    }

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
            if (spawned.Count == 0) TryRerenderCurrentSelection();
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

    private static readonly int[] RestartPresets = { 1, 5, 10, 20 };
    private static readonly Color RunOnColor = new Color(0.25f, 0.42f, 1f, 1f);
    private static readonly Color RunOffColor = new Color(0.16f, 0.16f, 0.20f, 1f);
    private readonly List<UnityEngine.UI.Image> restartButtons = new List<UnityEngine.UI.Image>();
    private readonly List<int> restartButtonValues = new List<int>();

    private void UpdateRestartButtons()
    {
        for (int i = 0; i < restartButtons.Count; i++)
        {
            if (restartButtons[i] == null) continue;
            restartButtons[i].color = restartButtonValues[i] == kmeansRestarts ? RunOnColor : RunOffColor;
        }
    }

    private class ColumnField
    {
        public TMP_InputField input;
        public UnityEngine.UI.Image inputBg;
        public Color inputBgBaseColor;
        public TMP_Text status;
        public RectTransform suggestionsContainer;
        public readonly List<GameObject> suggestionButtons = new List<GameObject>();
        public readonly List<UnityEngine.UI.Image> suggestionImages = new List<UnityEngine.UI.Image>();
        public readonly List<string> currentSuggestions = new List<string>();
        public int selectedSuggestion = -1;
        public bool reactivate;
        public string defaultPlaceholderText = "";
    }

    private class SuggestionHover : MonoBehaviour, IPointerEnterHandler
    {
        public System.Action<int> onHover;
        public int index;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (onHover != null) onHover(index);
        }
    }
}