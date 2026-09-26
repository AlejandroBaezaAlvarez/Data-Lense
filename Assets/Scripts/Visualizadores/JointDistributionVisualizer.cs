using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

public class JointDistributionVisualizer : MonoBehaviour, IDataVisualizer
{
    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    public GameObject cubePrefab;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;

    [Header("Configuration")]
    public string columnX;
    public string columnZ;
    [Range(3, 12)] public int numBins = 7; // NxN grid (default 7x7)
    public float footprint = 1.6f;
    public float height = 1.2f;
    public float cellWidthRatio = 0.75f;
    public bool useLogDensity = true;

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

    private GameObject labelCanvas;
    private RectTransform labelCanvasRect;
    // The three tallest cells are usually neighbours, so their three-line labels
    // landed on top of each other and only the last one drawn could be read.
    private readonly List<(Transform anchor, RectTransform label, int priority)> activeLabels
        = new List<(Transform, RectTransform, int)>();
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();
    private const int ChromePriority = int.MaxValue;

    private GameObject promptCanvas;
    private readonly List<ColumnField> fields = new List<ColumnField>();

    // Empty bins keep a tile in this colour: dark enough to sit clearly below the
    // low end of the density ramp, so "nothing here" never reads as "a little here".
    private static readonly Color EmptyCellColor = new Color(0.10f, 0.10f, 0.13f, 1f);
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
            Debug.Log("[Tracking] JointDistributionVisualizer connected to UnifiedTrackable");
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
        foreach (ColumnField field in fields)
        {
            if (field.reactivate && field.input != null)
            {
                field.reactivate = false;
                field.input.ActivateInputField();
            }
        }

        bool tabPressed = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        if (tabPressed && promptCanvas != null && fields.Count > 0)
        {
            var ordered = new System.Collections.Generic.List<TMP_InputField>();
            foreach (var f in fields) if (f.input != null) ordered.Add(f.input);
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
            Debug.Log("[Tracking] JointDistributionVisualizer TRACKED");
            if (renderPending || (!string.IsNullOrEmpty(columnX) && !string.IsNullOrEmpty(columnZ)))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] JointDistributionVisualizer LOST");
            Clear();
        }
    }

    public void SetColumnsAndRender(string colX, string colZ)
    {
        columnX = colX;
        columnZ = colZ;
        renderPending = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked)
        {
            renderPending = false;
            Render();
        }
    }

    public bool TryRerenderCurrentSelection()
    {
        if (dataProcessor != null && dataProcessor.HasData && !string.IsNullOrEmpty(columnX) && !string.IsNullOrEmpty(columnZ) && dataProcessor.NumericData.ContainsKey(columnX) && dataProcessor.NumericData.ContainsKey(columnZ))
        {
            SetColumnsAndRender(columnX, columnZ);
            return true;
        }
        return false;
    }

    public void ShowColumnPrompt()
    {
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnX) || !dataProcessor.NumericData.ContainsKey(columnX)) columnX = "";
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
        animBars.Clear();
        isAnimating = false;

        if (!dataProcessor.HasData || !dataProcessor.NumericData.ContainsKey(columnX) || !dataProcessor.NumericData.ContainsKey(columnZ))
        {
            Debug.LogError("No data or column is not numeric: '" + columnX + "', '" + columnZ + "'.");
            return;
        }

        double[] valuesX = dataProcessor.NumericData[columnX];
        double[] valuesZ = dataProcessor.NumericData[columnZ];
        if (valuesX == null || valuesX.Length == 0 || valuesZ == null || valuesZ.Length == 0) { Debug.LogWarning("Columna vacía, abortando render."); return; }
        int n = Mathf.Min(valuesX.Length, valuesZ.Length);
        int N = Mathf.Max(2, numBins);

        double minX = valuesX.Min();
        double maxX = valuesX.Max();
        double rangeX = maxX - minX;
        if (rangeX <= 0) rangeX = 1;

        double minZ = valuesZ.Min();
        double maxZ = valuesZ.Max();
        double rangeZ = maxZ - minZ;
        if (rangeZ <= 0) rangeZ = 1;

        var counts = new int[N, N];
        for (int i = 0; i < n; i++)
        {
            int binX = Mathf.Clamp((int)((valuesX[i] - minX) / rangeX * N), 0, N - 1);
            int binZ = Mathf.Clamp((int)((valuesZ[i] - minZ) / rangeZ * N), 0, N - 1);
            counts[binX, binZ]++;
        }

        int maxCount = 1;
        for (int x = 0; x < N; x++)
        {
            for (int z = 0; z < N; z++)
            {
                maxCount = Mathf.Max(maxCount, counts[x, z]);
            }
        }

        float spacing = footprint / N;
        float cellWidth = spacing * cellWidthRatio;

        if (gridFloorDrawer != null)
        {
            gridFloorDrawer.lines = N;
            gridFloorDrawer.Redraw(N * spacing, N * spacing);
        }

        for (int binX = 0; binX < N; binX++)
        {
            for (int binZ = 0; binZ < N; binZ++)
            {
                int count = counts[binX, binZ];
                float normalizado = DensityT(count, maxCount);
                Color colorFinal = count > 0 ? ColorPorDensidad(normalizado) : EmptyCellColor;

                float centroX = (binX - (N - 1) * 0.5f) * spacing;
                float centroZ = (binZ - (N - 1) * 0.5f) * spacing;

                // Heatmap projection on the floor so density stays readable when towers
                // occlude each other. It used to be exactly as wide as the tower standing
                // on it, so the layer meant to survive occlusion was itself hidden by the
                // towers and only appeared from eye level. At full cell width it leaves a
                // visible ring around each tower and the tiles meet edge to edge, which is
                // what makes the grid readable from above.
                GameObject tile = Instantiate(cubePrefab, transform);
                tile.transform.localPosition = new Vector3(centroX, 0.0025f, centroZ);
                tile.transform.localScale = new Vector3(spacing, 0.005f, spacing);
                Renderer tileRend = tile.GetComponent<Renderer>();
                if (tileRend != null) tileRend.material.color = colorFinal;
                spawned.Add(tile);

                // Where the data is absent is part of the shape of a joint distribution,
                // so an empty bin keeps its flat tile and grows no tower: the old
                // floor-height bar was indistinguishable from a bin holding one row.
                if (count <= 0) continue;

                float alturaBarra = Mathf.Max(0.02f, normalizado * height);
                Vector3 posicion = new Vector3(centroX, alturaBarra / 2f, centroZ);
                Vector3 targetScale = new Vector3(cellWidth, alturaBarra, cellWidth);

                GameObject cubo = Instantiate(cubePrefab, transform);
                cubo.transform.localPosition = new Vector3(posicion.x, 0.005f, posicion.z);
                cubo.transform.localScale = new Vector3(cellWidth, 0.01f, cellWidth);

                Renderer rend = cubo.GetComponent<Renderer>();
                rend.material.color = colorFinal;

                if (normalizado > 0.95f) // the cell with the most data (the mode) also glows
                {
                    rend.material.EnableKeyword("_EMISSION");
                    rend.material.SetColor("_EmissionColor", colorFinal * 0.8f);
                }

                spawned.Add(cubo);
                float delay = N > 1 ? (binX / (float)(N - 1)) * 0.45f : 0f;
                animBars.Add(new AnimBar { go = cubo, targetPos = posicion, targetScale = targetScale, delay = delay });
            }
        }

        // Top-3 cells instead of only the mode, plus totals for context.
        var ranked = new List<(int x, int z, int c)>();
        for (int x = 0; x < N; x++) for (int z = 0; z < N; z++) ranked.Add((x, z, counts[x, z]));
        ranked.Sort((a, b) => b.c.CompareTo(a.c));
        bool normalized = dataProcessor != null && dataProcessor.normalizeData;
        string[] medals = { "1st", "2nd", "3rd" };
        for (int k = 0; k < Mathf.Min(3, ranked.Count); k++)
        {
            if (ranked[k].c <= 0) continue;
            double rx0 = minX + ranked[k].x * rangeX / N;
            double rx1 = minX + (ranked[k].x + 1) * rangeX / N;
            double rz0 = minZ + ranked[k].z * rangeZ / N;
            double rz1 = minZ + (ranked[k].z + 1) * rangeZ / N;
            Vector3 p = new Vector3((ranked[k].x - (N - 1) * 0.5f) * spacing, Mathf.Max(0.02f, DensityT(ranked[k].c, maxCount) * height), (ranked[k].z - (N - 1) * 0.5f) * spacing);
            CreateLabel(VisualizerUX.Anchor(transform, spawned, p, "TopCell" + k), string.Format("{0} n={1} ({2})\n{3}: {4} to {5}\n{6}: {7} to {8}", medals[k], ranked[k].c, VisualizerUX.Pct(ranked[k].c, n), columnX, VisualizerUX.FormatSmart(rx0, normalized), VisualizerUX.FormatSmart(rx1, normalized), columnZ, VisualizerUX.FormatSmart(rz0, normalized), VisualizerUX.FormatSmart(rz1, normalized)), ranked[k].c);
        }

        float mitad = (N - 1) * 0.5f * spacing;
        CreateLabel(CreateAxisAnchor(new Vector3(mitad, 0.2f, mitad), "AxisXLabelAnchor"), columnX + ": " + VisualizerUX.FormatSmart(minX, normalized) + " to " + VisualizerUX.FormatSmart(maxX, normalized), ChromePriority);
        CreateLabel(CreateAxisAnchor(new Vector3(-mitad, 0.2f, mitad), "AxisZLabelAnchor"), columnZ + ": " + VisualizerUX.FormatSmart(minZ, normalized) + " to " + VisualizerUX.FormatSmart(maxZ, normalized), ChromePriority);
        CreateLabel(CreateAxisAnchor(new Vector3(0f, height + 0.35f, -mitad), "JointSummary"), columnX + " x " + columnZ + " | N=" + n + " | max n=" + maxCount + (normalized ? " | normalized data" : ""), ChromePriority);
        // Two short lines instead of one long one. The single-line version I put here
        // was ~85 characters, which at this font is a box wider than the whole plot.
        CreateLabel(CreateAxisAnchor(new Vector3(-mitad, 0.05f, -mitad - 0.25f), "JointLegend"),
            "dark = few · bright = many" + (useLogDensity ? " · log scale" : "")
            + "\nheight + color = rows in cell · flat tile = empty", ChromePriority);
        isAnimating = true;
        animElapsed = 0f;
        animMaxDelay = 0.45f;
        CreateQualityToggle();
    }

    // Counts in a joint distribution are usually heavily skewed, and dividing by the
    // busiest cell let that one cell flatten every other bar to nothing: with real
    // data most of the grid rendered as a floor of identical stubs. A log ramp keeps
    // the small-but-not-empty cells visible. Height and colour both go through here,
    // so the two channels can never disagree.
    private float DensityT(int count, int maxCount)
    {
        if (count <= 0 || maxCount <= 0) return 0f;
        if (!useLogDensity) return count / (float)maxCount;
        return Mathf.Log(1f + count) / Mathf.Log(1f + maxCount);
    }

    private static Color ColorPorDensidad(float normalizado)
    {
        return VisualizerUX.DensityColor(normalizado);
    }

    private Transform CreateAxisAnchor(Vector3 localPosition, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = localPosition;
        spawned.Add(go);
        return go.transform;
    }

    private void CreateLabel(Transform anchor, string text, int priority)
    {
        if (labelCanvas == null)
        {
            labelCanvas = BuildLabelCanvas();
            labelCanvasRect = labelCanvas.GetComponent<RectTransform>();
        }

        var rt = new GameObject("JointLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "Background");
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<UnityEngine.UI.Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.75f);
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
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        txt.ForceMeshUpdate();

        VisualizerUX.FitLabelBox(txt, rt, 140f);

        activeLabels.Add((anchor, rt, priority));
    }

    private GameObject BuildLabelCanvas()
    {
        var canvasGo = new GameObject("JointDistributionLabelCanvas");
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

        // The anchors already sit on top of their tower, so all this needs is a
        // margin — but it has to scale with the visualization. A flat 0.12 world
        // units is nothing at the scale this thing is drawn at, so every label was
        // lying directly on the cell it names.
        float margin = 0.12f * Mathf.Max(0.2f, transform.lossyScale.y);

        declutter.Begin();
        foreach (var (anchor, label, priority) in activeLabels)
        {
            if (anchor == null || label == null) continue;
            Vector3 screenPos = cam.WorldToScreenPoint(anchor.position + Vector3.up * margin);
            bool onScreen = screenPos.z > 0f;

            if (onScreen)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(labelCanvasRect, screenPos, null, out Vector2 localPoint);
                label.anchoredPosition = localPoint;
                declutter.Add(label, priority);
            }
            else if (label.gameObject.activeSelf) label.gameObject.SetActive(false);
        }
        declutter.Resolve();
    }

    public void ResetSelection() { columnX = ""; columnZ = ""; renderPending = false; }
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
        foreach (var (_, label, _) in activeLabels) if (label != null) Destroy(label.gameObject);
        activeLabels.Clear();
        declutter.Clear();
    }

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("JointDistributionPrompt");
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
        AnchorCenter(panel, new Vector2(640, 440), Vector2.zero);
        var panelImg = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.98f);

        var title = CreateRect(panel, "Title");
        title.anchorMin = new Vector2(0f, 1f);
        title.anchorMax = new Vector2(1f, 1f);
        title.pivot = new Vector2(0.5f, 1f);
        title.sizeDelta = new Vector2(-40, 44);
        title.anchoredPosition = new Vector2(0f, -18f);
        var titleTxt = title.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Joint distribution of 2 columns:";
        titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center;
        titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        fields.Add(CreateColumnField(panel,
            "Column X (horizontal axis):",
            new Vector2(0f, 100f), new Vector2(0f, 40f), new Vector2(0f, 12f), new Vector2(0f, 4f),
            columnX));

        fields.Add(CreateColumnField(panel,
            "Column Z (depth axis):",
            new Vector2(0f, -24f), new Vector2(0f, -84f), new Vector2(0f, -112f), new Vector2(0f, -120f),
            columnZ));

        var analizarBtn = CreateButton(panel, "Analyze", "Analyze", 20);
        AnchorCenter(analizarBtn.GetComponent<RectTransform>(), new Vector2(200, 54), new Vector2(-110f, -168f));
        analizarBtn.onClick.AddListener(OnConfirm);

        var cancelarBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelarBtn.GetComponent<RectTransform>(), new Vector2(200, 54), new Vector2(110f, -168f));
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
        string colZ = fields.Count > 1 && fields[1].input != null ? fields[1].input.text.Trim() : columnZ;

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

        if (!dataProcessor.NumericData.ContainsKey(colZ))
        {
            ShowPromptError(fields[1], "Column Z '" + colZ + "' does not exist or is not numeric.");
            ok = false;
        }
        else
        {
            columnZ = colZ;
        }

        if (!ok) return;

        // Same column on both axes draws a perfect diagonal ridge that says nothing
        // about the data, only about having typed the name twice.
        if (string.Equals(colX, colZ, System.StringComparison.OrdinalIgnoreCase))
        {
            ShowPromptError(fields[1], "X and Z must be different columns.");
            return;
        }

        ClosePrompt();
        SetColumnsAndRender(columnX, columnZ);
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