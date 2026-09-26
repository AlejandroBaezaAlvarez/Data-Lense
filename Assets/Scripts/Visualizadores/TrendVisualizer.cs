using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

public class TrendVisualizer : MonoBehaviour, IDataVisualizer
{
    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;
    [Tooltip("Sphere prefab used to mark the maximum and minimum of the series.")]
    public GameObject markerPrefab;

    [Header("Configuration")]
    public string columnToAnalyze;
    public float footprint = 1.6f;
    public float heightScale = 0.9f;
    [Range(2, 20)] public int smoothSteps = 8;
    public float ribbonWidth = 0.05f;
    public Color colorLow = new Color(0.36f, 0.62f, 0.86f);
    public Color colorHigh = new Color(0.11f, 0.62f, 0.46f);
    public Color colorMarkerHigh = new Color(0.85f, 0.36f, 0.19f);
    public Color colorMarkerLow = new Color(0.22f, 0.54f, 0.86f);
    public float markerScale = 0.14f;

    private LineRenderer ribbonRenderer;
    private List<GameObject> spawned = new List<GameObject>();
    private GridFloorDrawer gridFloorDrawer;
    private UnifiedTrackable unifiedTrackable;
    private bool renderPending;

    [Header("Animation")]
    public float drawDuration = 3f;
    [Tooltip("Max points drawn. If data has more rows, values are averaged per bucket so the curve doesn't get overcrowded.")]
    public int maxRenderPoints = 120;
    [Tooltip("Depth stretch for the floor grid/base (Z, up-down). 1 = current narrow strip.")]
    public float depthStretch = 0.8f;
    private bool isAnimating;
    private float animElapsed;
    private float animTotalDuration;
    private List<Vector3> fullPoints;
    private GameObject maxMarkerGo;
    private GameObject minMarkerGo;
    private RectTransform maxLabelRt;
    private RectTransform minLabelRt;
    private int fineIdxMax;
    private int fineIdxMin;

    private GameObject labelCanvas;
    private RectTransform labelCanvasRect;
    private readonly List<(Transform anchor, RectTransform label)> activeLabels = new List<(Transform, RectTransform)>();
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();

    // True when the series being drawn was sorted by the date column; false when
    // the X axis is just the row order and therefore not a time axis at all.
    private bool isChronological;

    [Header("Grid size source")]
    [Tooltip("Only used to borrow the grid footprint so both charts sit on the same floor.")]
    public DistributionVisualizer distributionVisualizer;
    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }

    // ── Column prompt (single field, same as in Distribution) ────────
    private GameObject promptCanvas;
    private TMP_InputField promptInput;
    private TMP_Text promptStatus;
    private UnityEngine.UI.Image promptInputBg;
    private Color promptInputBgBaseColor;
    private RectTransform suggestionsContainer;
    private readonly List<GameObject> suggestionButtons = new List<GameObject>();
    private readonly List<UnityEngine.UI.Image> suggestionImages = new List<UnityEngine.UI.Image>();
    private readonly List<string> currentSuggestions = new List<string>();
    private int selectedSuggestion = -1;
    private bool reactivatePrompt;
    private string defaultPlaceholderText = "";

    private static readonly Color SuggestionNormalColor = new Color(0.16f, 0.16f, 0.2f, 1f);
    private static readonly Color SuggestionSelectedColor = new Color(0.5f, 0.5f, 0.5f, 1f);
    private static readonly Color FocusedFieldColor = new Color(0.15f, 0.6f, 1f, 0.35f);

    void Awake()
    {
        // One GridFloorDrawer is shared by every visualizer. GetComponent alone
        // silently returned null for any visualizer that did not happen to sit on
        // the same GameObject as it, and the floor just never appeared.
        gridFloorDrawer = GetComponent<GridFloorDrawer>();
        if (gridFloorDrawer == null) gridFloorDrawer = GetComponentInChildren<GridFloorDrawer>(true);
        if (gridFloorDrawer == null) gridFloorDrawer = Object.FindAnyObjectByType<GridFloorDrawer>();
        if (distributionVisualizer == null) distributionVisualizer = GetComponent<DistributionVisualizer>();
        if (GetComponent<VisualizacionOrbit>() == null) gameObject.AddComponent<VisualizacionOrbit>();
        unifiedTrackable = GetComponentInParent<UnifiedTrackable>();
        if (unifiedTrackable == null) unifiedTrackable = Object.FindAnyObjectByType<UnifiedTrackable>();
        if (unifiedTrackable != null)
        {
            unifiedTrackable.OnTrackingChanged += OnTrackingChanged;
            Debug.Log("[Tracking] TrendVisualizer connected to UnifiedTrackable");
        }
    }

    void OnDestroy()
    {
        if (unifiedTrackable != null) unifiedTrackable.OnTrackingChanged -= OnTrackingChanged;
        if (labelCanvas != null) Destroy(labelCanvas);
        if (ribbonRenderer != null) Destroy(ribbonRenderer.gameObject);
    }

    void Update()
    {
        // Every visualizer lives on the same GameObject, so all of them tick every
        // frame even though Main_Menu only ever activates one. isActiveViz already
        // tracked which one that is and nothing outside OnTrackingChanged read it.
        if (!isActiveViz) return;
        if (isAnimating) UpdateDrawAnimation();
        if (reactivatePrompt && promptInput != null)
        {
            reactivatePrompt = false;
            promptInput.ActivateInputField();
            promptInput.MoveTextEnd(false);
        }

        bool tabPressed = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        if (tabPressed && promptCanvas != null && promptInput != null)
        {
            if (!promptInput.isFocused)
            {
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(promptInput.gameObject);
                promptInput.ActivateInputField();
                promptInput.Select();
            }
            return;
        }

        if (promptInput == null || !promptInput.isFocused) return;
        if (suggestionsContainer == null || !suggestionsContainer.gameObject.activeSelf) return;

        bool downPressed = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
        bool upPressed = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;

        if (downPressed) MoveSuggestionSelection(1);
        else if (upPressed) MoveSuggestionSelection(-1);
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
            Debug.Log("[Tracking] TrendVisualizer TRACKED");
            if (renderPending || !string.IsNullOrEmpty(columnToAnalyze))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] TrendVisualizer LOST");
            Clear();
        }
    }

    public void SetColumnAndRender(string column)
    {
        columnToAnalyze = column;
        renderPending = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked) { renderPending = false; Render(); }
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

    // ── Opening / closing the prompt ────────────────────────────────────────

    public void ShowColumnPrompt()
    {
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnToAnalyze) || !dataProcessor.NumericData.ContainsKey(columnToAnalyze))
            columnToAnalyze = "";
        if (promptCanvas != null) Destroy(promptCanvas);
        promptCanvas = BuildPrompt();
        UpdatePlaceholderFromColumns();
    }

    public void ClosePrompt()
    {
        if (promptCanvas != null)
        {
            Destroy(promptCanvas);
            promptCanvas = null;
        }
        promptInput = null;
        promptStatus = null;
        ClearSuggestions();
        suggestionsContainer = null;
    }

    private void CancelPrompt()
    {
        ClosePrompt();
        if (onCancel != null) onCancel();
    }

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("TrendColumnPrompt");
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
        AnchorCenter(panel, new Vector2(600, 360), Vector2.zero);
        var panelImg = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.98f);

        var title = CreateRect(panel, "Title");
        title.anchorMin = new Vector2(0f, 1f);
        title.anchorMax = new Vector2(1f, 1f);
        title.pivot = new Vector2(0.5f, 1f);
        title.sizeDelta = new Vector2(-40, 44);
        title.anchoredPosition = new Vector2(0f, -18f);
        var titleTxt = title.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Trend by row order:";
        titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center;
        titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        var subtitle = CreateRect(panel, "Subtitle");
        subtitle.anchorMin = new Vector2(0f, 1f);
        subtitle.anchorMax = new Vector2(1f, 1f);
        subtitle.pivot = new Vector2(0.5f, 1f);
        subtitle.sizeDelta = new Vector2(-60, 26);
        subtitle.anchoredPosition = new Vector2(0f, -70f);
        var subtitleTxt = subtitle.gameObject.AddComponent<TextMeshProUGUI>();
        subtitleTxt.text = "Drawn in file order. Not a date axis unless you sort by date.";
        subtitleTxt.fontSize = 16;
        subtitleTxt.alignment = TextAlignmentOptions.Center;
        subtitleTxt.color = new Color(0.75f, 0.75f, 0.8f, 1f);
        AssignDefaultFont(subtitleTxt);

        var inputGo = new GameObject("InputField", typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(500, 64), new Vector2(0f, 36f));
        var inputBg = inputGo.AddComponent<UnityEngine.UI.Image>();
        inputBg.color = new Color(1f, 1f, 1f, 0.16f);

        var textArea = new GameObject("Text Area", typeof(RectTransform));
        textArea.transform.SetParent(inputRt, false);
        var taRt = textArea.GetComponent<RectTransform>();
        taRt.anchorMin = Vector2.zero;
        taRt.anchorMax = Vector2.one;
        taRt.sizeDelta = new Vector2(-16, -8);
        taRt.anchoredPosition = Vector2.zero;
        textArea.AddComponent<RectMask2D>();

        var placeholder = CreateText(taRt, "Placeholder", "sales, temperature...", 24, TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.7f));
        var textTxt = CreateText(taRt, "Text", columnToAnalyze ?? "", 24, TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = textTxt;
        input.placeholder = placeholder;
        input.textViewport = taRt;
        input.text = columnToAnalyze ?? "";
        input.onSubmit.AddListener(_ => OnPromptSubmit());
        input.onValueChanged.AddListener(OnPromptTextChanged);
        input.customCaretColor = true;
        input.caretColor = Color.cyan;
        input.caretWidth = 3;
        input.caretBlinkRate = 0.85f;
        promptInput = input;
        promptInputBg = inputBg;
        promptInputBgBaseColor = inputBg.color;
        input.onSelect.AddListener(_ => OnPromptFocus(true));
        input.onDeselect.AddListener(_ => OnPromptFocus(false));

        // Its own row between the field and the buttons. Anchored to the bottom edge
        // it used to grow up into them, and since the buttons are built afterwards they
        // drew on top: a two-line message simply disappeared behind them.
        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0.5f);
        statusRt.anchorMax = new Vector2(1f, 0.5f);
        statusRt.pivot = new Vector2(0.5f, 0.5f);
        statusRt.sizeDelta = new Vector2(-40, 48);
        statusRt.anchoredPosition = new Vector2(0f, -40f);
        promptStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        promptStatus.text = "";
        promptStatus.fontSize = 16;
        promptStatus.alignment = TextAlignmentOptions.Center;
        promptStatus.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(promptStatus);

        var analizarBtn = CreateButton(panel, "Analyze", "Analyze", 20);
        AnchorCenter(analizarBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(-110f, -120f));
        analizarBtn.onClick.AddListener(OnConfirm);

        var cancelarBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelarBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(110f, -120f));
        cancelarBtn.onClick.AddListener(CancelPrompt);

        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f);
        suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f);
        suggRt.sizeDelta = new Vector2(500, 0);
        suggRt.anchoredPosition = new Vector2(0f, 0f);
        suggRt.gameObject.SetActive(false);
        suggestionsContainer = suggRt;

        return canvasGo;
    }

    // ── Autocomplete ─────────────────────────────────────────────────────

    private void OnPromptTextChanged(string value)
    {
        RefreshSuggestions(value);
        WarnIfBinary(value);
    }

    /// <summary>
    /// A binary column is accepted by every check here — it is numeric and it has
    /// rows — and then draws a convincing curve that is really the share of ones
    /// per bucket. Say it while there is still a chance to pick another column.
    /// </summary>
    private void WarnIfBinary(string value)
    {
        if (promptStatus == null) return;
        string name = (value ?? "").Trim();
        if (name.Length == 0 || dataProcessor == null || !dataProcessor.HasData ||
            dataProcessor.NumericData == null || !dataProcessor.NumericData.ContainsKey(name))
        {
            if (promptStatus.color == VisualizerUX.WarningText) promptStatus.text = "";
            return;
        }

        double[] values = dataProcessor.NumericData[name];
        if (VisualizerUX.CountDistinct(values, 3) > 2)
        {
            if (promptStatus.color == VisualizerUX.WarningText) promptStatus.text = "";
            return;
        }

        promptStatus.color = VisualizerUX.WarningText;
        promptStatus.text = "'" + name + "' has only two values: the curve shows the share " +
                            "per block of rows, not the series.";
    }

    private void RefreshSuggestions(string value)
    {
        ClearSuggestions();

        string term = (value ?? "").Trim().ToLowerInvariant();
        if (suggestionsContainer == null || dataProcessor == null || !dataProcessor.HasData || term.Length == 0)
        {
            if (suggestionsContainer != null) suggestionsContainer.gameObject.SetActive(false);
            return;
        }

        List<string> matches = dataProcessor.Columns
            .Where(c => !string.IsNullOrEmpty(c) && c.ToLowerInvariant().Contains(term))
            .Take(5)
            .ToList();

        if (matches.Count == 0)
        {
            suggestionsContainer.gameObject.SetActive(false);
            return;
        }

        suggestionsContainer.gameObject.SetActive(true);
        suggestionsContainer.sizeDelta = new Vector2(500, matches.Count * 40);

        for (int i = 0; i < matches.Count; i++)
        {
            Button btn = CreateButton(suggestionsContainer, "Suggestion", matches[i], 18);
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
            btn.onClick.AddListener(() => ApplySuggestion(captured));

            var hover = btn.gameObject.AddComponent<SuggestionHover>();
            int capturedIndex = i;
            hover.index = capturedIndex;
            hover.onHover = idx =>
            {
                selectedSuggestion = idx;
                UpdateSuggestionHighlight();
            };

            suggestionButtons.Add(btn.gameObject);
            suggestionImages.Add(img);
        }

        currentSuggestions.Clear();
        currentSuggestions.AddRange(matches);
        selectedSuggestion = -1;
        UpdateSuggestionHighlight();
    }

    private void UpdatePlaceholderFromColumns()
    {
        if (promptInput == null || promptInput.placeholder == null || dataProcessor == null || !dataProcessor.HasData) return;
        defaultPlaceholderText = (promptInput.placeholder as TextMeshProUGUI).text;
        var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
        if (cols.Count > 0)
            (promptInput.placeholder as TextMeshProUGUI).text = string.Join(", ", cols);
    }

    private void MoveSuggestionSelection(int delta)
    {
        if (currentSuggestions.Count == 0) return;
        int newIndex = selectedSuggestion + delta;
        if (newIndex < 0) newIndex = currentSuggestions.Count - 1;
        if (newIndex >= currentSuggestions.Count) newIndex = 0;
        selectedSuggestion = newIndex;
        UpdateSuggestionHighlight();
    }

    private void UpdateSuggestionHighlight()
    {
        for (int i = 0; i < suggestionImages.Count; i++)
        {
            if (suggestionImages[i] != null)
            {
                suggestionImages[i].color = i == selectedSuggestion ? SuggestionSelectedColor : SuggestionNormalColor;
            }
        }
    }

    private void OnPromptSubmit()
    {
        if (currentSuggestions.Count > 0 && selectedSuggestion >= 0 && selectedSuggestion < currentSuggestions.Count)
        {
            ApplySuggestion(currentSuggestions[selectedSuggestion]);
            return;
        }
        OnConfirm();
    }

    private void ApplySuggestion(string col)
    {
        if (promptInput != null)
        {
            promptInput.text = col;
            promptInput.caretPosition = col.Length;
            reactivatePrompt = true;
        }
        ClearSuggestions();
    }

    private void ClearSuggestions()
    {
        foreach (GameObject go in suggestionButtons)
        {
            if (go != null) Destroy(go);
        }
        suggestionButtons.Clear();
        suggestionImages.Clear();
        currentSuggestions.Clear();
        selectedSuggestion = -1;
        if (suggestionsContainer != null) suggestionsContainer.gameObject.SetActive(false);
    }

    private void OnPromptFocus(bool focused)
    {
        if (promptInputBg == null) return;
        promptInputBg.color = focused ? FocusedFieldColor : promptInputBgBaseColor;
        if (promptInput == null || promptInput.placeholder == null) return;
        else if (string.IsNullOrEmpty(promptInput.text))
        {
            var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
            if (cols.Count > 0)
                (promptInput.placeholder as TextMeshProUGUI).text = string.Join(", ", cols);
        }
    }

    // ── Confirmation: validation and render ───────────────────────────────────

    private void OnConfirm()
    {
        string nombre = (promptInput != null ? promptInput.text : "").Trim();

        if (!dataProcessor.HasData)
        {
            ShowPromptError("No data loaded. Load a file first.");
            return;
        }
        if (nombre.Length == 0)
        {
            ShowPromptError("Enter the column name.");
            return;
        }
        if (!dataProcessor.NumericData.ContainsKey(nombre))
        {
            ShowPromptError("Column '" + nombre + "' does not exist or is not numeric.");
            return;
        }
        if (dataProcessor.NumericData[nombre].Length < 2)
        {
            ShowPromptError("At least 2 rows are needed to draw the trend.");
            return;
        }

        ClosePrompt();

        // Main_Menu.ClearAllVisualizers() already tears every visualizer down
        // through IDataVisualizer before this one is shown, so clearing a
        // hand-picked list of siblings here was both redundant and incomplete:
        // it named five of the thirteen and had to be re-wired in the Inspector
        // every time a visualizer was added.
        SetColumnAndRender(nombre);
    }

    private void ShowPromptError(string msg)
    {
        if (promptStatus != null) promptStatus.color = VisualizerUX.ErrorText;
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
    }

    // ── Trend ribbon rendering ──────────────────────────────────────

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData || string.IsNullOrEmpty(columnToAnalyze) || !dataProcessor.NumericData.ContainsKey(columnToAnalyze))
        {
            Debug.LogError("No data or column '" + columnToAnalyze + "' is not numeric.");
            return;
        }

        double[] valoresRaw = dataProcessor.NumericData[columnToAnalyze];
        if (valoresRaw == null || valoresRaw.Length == 0) { Debug.LogWarning("Columna vacía, abortando render."); return; }
        if (valoresRaw.Length < 2) return;

        // Order the series by the date column. Row order is NOT file order once the
        // pipeline has run (version de-duplication regroups rows, rebalancing
        // rebuilds the list as training-then-validation), so drawing a "trend"
        // against the array index was drawing it against an arbitrary permutation.
        int[] timeOrder = dataProcessor.GetChronologicalOrder();
        isChronological = timeOrder != null;
        valoresRaw = DataProcessor.ApplyOrder(valoresRaw, timeOrder);

        bool normalized = dataProcessor != null && dataProcessor.normalizeData;

        // ── Adapt to data size: downsample by averaging so the curve never gets overcrowded ──
        if (maxRenderPoints <= 1) maxRenderPoints = 2;
        double[] valores;
        if (valoresRaw.Length > maxRenderPoints)
        {
            int buckets = maxRenderPoints;
            valores = new double[buckets];
            float bucketSize = valoresRaw.Length / (float)buckets;
            for (int b = 0; b < buckets; b++)
            {
                int start = Mathf.FloorToInt(b * bucketSize);
                int end = Mathf.FloorToInt((b + 1) * bucketSize);
                end = Mathf.Max(start + 1, Mathf.Min(valoresRaw.Length, end));
                double sum = 0;
                for (int k = start; k < end; k++) sum += valoresRaw[k];
                valores[b] = sum / (end - start);
            }
        }
        else valores = valoresRaw;

        // ── Robust Y scaling (percentiles) so outliers don't squash the main curve ──
        double[] sorted = (double[])valores.Clone();
        System.Array.Sort(sorted);
        double p5 = sorted[Mathf.Clamp(Mathf.FloorToInt(0.05f * (sorted.Length - 1)), 0, sorted.Length - 1)];
        double p95 = sorted[Mathf.Clamp(Mathf.FloorToInt(0.95f * (sorted.Length - 1)), 0, sorted.Length - 1)];
        double rangeRobust = p95 - p5;
        if (rangeRobust <= 1e-6)
        {
            p5 = sorted[0];
            rangeRobust = sorted[sorted.Length - 1] - p5;
            if (rangeRobust <= 1e-6) rangeRobust = 1;
        }

        int n = valores.Length;
        float spacing = footprint / (n - 1);

        float gridWidth;
        float gridDepth;
        if (distributionVisualizer != null)
        {
            gridWidth = distributionVisualizer.GridWidth;
            gridDepth = distributionVisualizer.GridDepth * depthStretch;
        }
        else
        {
            float sp = footprint / 8f;
            float bw = sp * 0.75f;
            gridWidth = footprint + bw * 2f;
            gridDepth = (bw * 4f + 0.15f) * depthStretch;
        }

        if (gridFloorDrawer != null) gridFloorDrawer.Redraw(gridWidth, gridDepth);

        // One base point per (possibly resampled) row, clamped to [0,1] so outliers sit at the edge
        // instead of flattening everything else.
        Vector3[] puntosBase = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            float normalizado = Mathf.Clamp01((float)((valores[i] - p5) / rangeRobust));
            puntosBase[i] = new Vector3(i * spacing - footprint / 2f, 0.05f + normalizado * heightScale, 0f);
        }

        // Subdivide each segment with cosine interpolation so the ribbon
        // flows in smooth curves instead of a straight zigzag between points.
        List<Vector3> puntosFinos = new List<Vector3>();
        for (int i = 0; i < n - 1; i++)
        {
            for (int s = 0; s < smoothSteps; s++)
            {
                float t = s / (float)smoothSteps;
                float y = CosineInterp(puntosBase[i].y, puntosBase[i + 1].y, t);
                float x = Mathf.Lerp(puntosBase[i].x, puntosBase[i + 1].x, t);
                puntosFinos.Add(new Vector3(x, y, 0f));
            }
        }
        puntosFinos.Add(puntosBase[n - 1]);
        fullPoints = puntosFinos;

        GameObject cintaGo = new GameObject("Ribbon");
        cintaGo.transform.SetParent(transform, false);
        ribbonRenderer = cintaGo.AddComponent<LineRenderer>();
        ribbonRenderer.material = VisualizerUX.CreateMaterial(VisualizerUX.DefaultLineShader());
        ribbonRenderer.useWorldSpace = false;
        ribbonRenderer.numCornerVertices = 6;
        ribbonRenderer.numCapVertices = 6;
        ribbonRenderer.startWidth = ribbonWidth;
        ribbonRenderer.endWidth = ribbonWidth;
        int startCount = Mathf.Min(2, puntosFinos.Count);
        ribbonRenderer.positionCount = startCount;
        for (int k = 0; k < startCount; k++) ribbonRenderer.SetPosition(k, puntosFinos[k]);

        Gradient gradiente = new Gradient();
        gradiente.SetKeys(
            new[] { new GradientColorKey(colorLow, 0f), new GradientColorKey(colorHigh, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        ribbonRenderer.colorGradient = gradiente;

        // Markers at the peak and valley of the series (hidden until the draw reaches them).
        int idxMax = 0, idxMin = 0;
        for (int i = 1; i < n; i++)
        {
            if (valores[i] > valores[idxMax]) idxMax = i;
            if (valores[i] < valores[idxMin]) idxMin = i;
        }
        fineIdxMax = Mathf.Clamp(idxMax * smoothSteps, 0, puntosFinos.Count - 1);
        fineIdxMin = Mathf.Clamp(idxMin * smoothSteps, 0, puntosFinos.Count - 1);
        if (idxMax == n - 1) fineIdxMax = puntosFinos.Count - 1;
        if (idxMin == n - 1) fineIdxMin = puntosFinos.Count - 1;

        maxMarkerGo = CreateMarker(puntosBase[idxMax], colorMarkerHigh, "Max: " + VisualizerUX.FormatSmart(valores[idxMax], normalized));
        maxLabelRt = activeLabels.Count > 0 ? activeLabels[activeLabels.Count - 1].label : null;
        if (idxMin != idxMax)
        {
            minMarkerGo = CreateMarker(puntosBase[idxMin], colorMarkerLow, "Min: " + VisualizerUX.FormatSmart(valores[idxMin], normalized));
            minLabelRt = activeLabels.Count > 0 ? activeLabels[activeLabels.Count - 1].label : null;
        }
        SetMarkerVisible(maxMarkerGo, maxLabelRt, false);
        SetMarkerVisible(minMarkerGo, minLabelRt, false);

        // The three Y ticks are axis positions, so each one prints the value at its
        // own height. The middle one used to be labelled "Mean" and print the median
        // of the resampled series, while sitting at the midpoint of the p5..p95 axis:
        // a different statistic from the one named, at a height that only matches it
        // when the column happens to be symmetric. The real mean and median are in
        // the header below, computed on the full series.
        double axisMid = p5 + 0.5 * rangeRobust;
        CreateTick(new Vector3(-footprint / 2f, 0.02f, 0.12f), "Row 1");
        // X ticks name real rows. The middle one used to print the resampled index
        // over the raw total ("Row 61/8400"), two different units in one label.
        CreateTick(new Vector3(0f, 0.02f, 0.12f), "Row " + (valoresRaw.Length / 2 + 1));
        CreateTick(new Vector3(footprint / 2f, 0.02f, 0.12f), "Row " + valoresRaw.Length
            + (valoresRaw.Length != n ? " (" + n + " points, each an average)" : ""));
        CreateTick(new Vector3(-footprint / 2f - 0.12f, 0.05f, 0f), "Low " + VisualizerUX.FormatSmart(p5, normalized));
        CreateTick(new Vector3(-footprint / 2f - 0.12f, 0.05f + 0.5f * heightScale, 0f), "Mid " + VisualizerUX.FormatSmart(axisMid, normalized));
        CreateTick(new Vector3(-footprint / 2f - 0.12f, 0.05f + heightScale, 0f), "High " + VisualizerUX.FormatSmart(p95, normalized));
        CreateTick(new Vector3(0f, 0.05f + heightScale + 0.32f, 0f),
            VisualizerUX.Header(columnToAnalyze, valoresRaw.Length, valoresRaw.Average(), VisualizerUX.Median(valoresRaw), normalized)
            + VisualizerUX.OrderNote(isChronological, dataProcessor != null ? dataProcessor.updateColumn : null)
            + VisualizerUX.LowCardinalityNote(VisualizerUX.CountDistinct(valoresRaw, 3),
                                              n > 0 ? valoresRaw.Length / n : 1));
        CreateTick(new Vector3(footprint * 0.5f, 0.05f + heightScale + 0.18f, 0f),
            valoresRaw.Length != n
                ? string.Format("Average of {0} to {1} points | clipped scale, extremes at edge | color = progress, not value", valoresRaw.Length, n)
                : "Clipped scale, extremes at edge | color = progress, not value");

        // Progressive draw animation.
        animTotalDuration = Mathf.Clamp(puntosFinos.Count * 0.008f, 1.5f, Mathf.Max(drawDuration, 1.5f));
        if (drawDuration > 0.01f) animTotalDuration = drawDuration;
        animElapsed = 0f;
        isAnimating = true;
        CreateQualityToggle();
    }

    private void CreateTick(Vector3 localPos, string text)
    {
        var anchor = new GameObject("TickAnchor");
        anchor.transform.SetParent(transform, false);
        anchor.transform.localPosition = localPos;
        spawned.Add(anchor);
        CreateLabel(anchor.transform, text);
    }

    private void UpdateDrawAnimation()
    {
        if (ribbonRenderer == null || fullPoints == null || fullPoints.Count < 2) { isAnimating = false; return; }
        animElapsed += Time.deltaTime;
        float t = Mathf.Clamp01(animElapsed / Mathf.Max(0.01f, animTotalDuration));
        int showCount = Mathf.Clamp(Mathf.FloorToInt(Mathf.Lerp(2f, fullPoints.Count, t)), 2, fullPoints.Count);
        if (ribbonRenderer.positionCount != showCount)
        {
            ribbonRenderer.positionCount = showCount;
            for (int k = 0; k < showCount; k++) ribbonRenderer.SetPosition(k, fullPoints[k]);
        }
        int drawnFine = showCount - 1;
        if (maxMarkerGo != null && !maxMarkerGo.activeSelf && drawnFine >= fineIdxMax)
            SetMarkerVisible(maxMarkerGo, maxLabelRt, true);
        if (minMarkerGo != null && !minMarkerGo.activeSelf && drawnFine >= fineIdxMin)
            SetMarkerVisible(minMarkerGo, minLabelRt, true);
        if (t >= 1f)
        {
            isAnimating = false;
            SetMarkerVisible(maxMarkerGo, maxLabelRt, true);
            SetMarkerVisible(minMarkerGo, minLabelRt, true);
        }
    }

    private void SetMarkerVisible(GameObject marker, RectTransform label, bool visible)
    {
        if (marker != null && marker.activeSelf != visible) marker.SetActive(visible);
        if (label != null && label.gameObject.activeSelf != visible) label.gameObject.SetActive(visible);
    }

    private static float CosineInterp(float a, float b, float t)
    {
        float t2 = (1f - Mathf.Cos(t * Mathf.PI)) * 0.5f;
        return a * (1f - t2) + b * t2;
    }

    private GameObject CreateMarker(Vector3 localPos, Color color, string text)
    {
        if (markerPrefab == null) return null;

        GameObject marker = Instantiate(markerPrefab, transform);
        marker.transform.localPosition = localPos;
        marker.transform.localScale = Vector3.one * markerScale;
        Renderer rend = marker.GetComponent<Renderer>();
        if (rend != null) rend.material.color = color;
        spawned.Add(marker);

        CreateLabel(marker.transform, text);
        return marker;
    }

    private void CreateLabel(Transform anchor, string text)
    {
        EnsureLabelCanvas();

        var rt = new GameObject("TrendLabel", typeof(RectTransform)).GetComponent<RectTransform>();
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
        AssignDefaultFont(txt);

        VisualizerUX.FitLabelBox(txt, rt, 110f);

        activeLabels.Add((anchor, rt));
    }

    private void EnsureLabelCanvas()
    {
        if (labelCanvas != null) return;
        labelCanvas = new GameObject("TrendLabelCanvas");
        var canvas = labelCanvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = labelCanvas.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        labelCanvas.AddComponent<GraphicRaycaster>();
        labelCanvasRect = labelCanvas.GetComponent<RectTransform>();
    }

    private void UpdateLabelPositions()
    {
        Camera cam = Camera.main;
        if (cam == null || labelCanvasRect == null) return;

        float scale = transform.lossyScale.y;
        declutter.Begin();
        foreach (var (anchor, label) in activeLabels)
        {
            if (anchor == null || label == null) continue;
            // Keep max/min labels hidden until their marker is revealed by the draw animation.
            if (label == maxLabelRt && (maxMarkerGo == null || !maxMarkerGo.activeSelf)) continue;
            if (label == minLabelRt && (minMarkerGo == null || !minMarkerGo.activeSelf)) continue;
            Vector3 screenPos = cam.WorldToScreenPoint(VisualizerUX.LabelWorldPosition(anchor, scale));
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
        fullPoints = null;
        maxMarkerGo = null;
        minMarkerGo = null;
        maxLabelRt = null;
        minLabelRt = null;
        VisualizerUX.DestroySpawned(spawned);
        if (ribbonRenderer != null)
        {
            VisualizerUX.DestroyWithMaterials(ribbonRenderer.gameObject);
            ribbonRenderer = null;
        }
        foreach (var (_, label) in activeLabels) if (label != null) Destroy(label.gameObject);
        activeLabels.Clear();
    }

    // ── UI helpers shared with other visualizers ────────────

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
        if (ribbonRenderer != null) ribbonRenderer.gameObject.SetActive(visible);
        if (labelCanvas != null) labelCanvas.SetActive(visible);
        if (gridFloorDrawer != null) gridFloorDrawer.enabled = visible;
    }

    private static void Stretch(RectTransform rt) => VisualizerUI.Stretch(rt);

    private static void AnchorCenter(RectTransform rt, Vector2 size, Vector2 position) => VisualizerUI.AnchorCenter(rt, size, position);

    private static RectTransform CreateRect(Transform parent, string name) => VisualizerUI.CreateRect(parent, name);

    private static TMP_Text CreateText(Transform parent, string name, string value, float fontSize, TextAlignmentOptions alignment, Color color) => VisualizerUI.CreateText(parent, name, value, fontSize, alignment, color);

    private static Button CreateButton(Transform parent, string name, string label, float fontSize) => VisualizerUI.CreateButton(parent, name, label, fontSize);

    private static void AssignDefaultFont(TMP_Text txt) => VisualizerUI.AssignDefaultFont(txt);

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
