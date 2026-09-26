using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

/// <summary>
/// PredictiveVisualizer — visualizador de predicción de tendencia en AR.
/// Muestra la serie histórica igual que TrendVisualizer, y extiende
/// la curva con una predicción por regresión lineal simple con banda
/// de confianza (±1 desviación típica de residuos).
/// Sigue exactamente el mismo patrón de código que TrendVisualizer.
/// </summary>
public class PredictiveVisualizer : MonoBehaviour, IDataVisualizer
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    public GameObject markerPrefab;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;

    [Header("Configuration")]
    public string columnToAnalyze;
    public float footprint    = 1.6f;
    public float heightScale  = 0.9f;
    [Range(2, 20)] public int smoothSteps = 8;
    public float ribbonWidth  = 0.05f;
    public float bandWidth    = 0.018f;

    // True when the series was sorted by the date column. When false the X axis is
    // row order, the forecast is an extrapolation of an ordering that carries no
    // meaning, and the header says so.
    private bool isChronological;

    [Header("Prediction")]
    [Tooltip("Número de puntos a predecir (% respecto a los datos históricos).")]
    [Range(0.1f, 1f)] public float predictionRatio = 0.30f;

    [Header("Colors — historical")]
    public Color colorHistLow  = new Color(0.36f, 0.62f, 0.86f);
    public Color colorHistHigh = new Color(0.11f, 0.62f, 0.46f);

    [Header("Colors — prediction")]
    public Color colorPredLine  = new Color(0.95f, 0.62f, 0.07f);
    public Color colorPredBand  = new Color(0.95f, 0.62f, 0.07f, 0.25f);
    public Color colorMarkerMax = new Color(0.85f, 0.36f, 0.19f);
    public Color colorMarkerMin = new Color(0.22f, 0.54f, 0.86f);
    public float markerScale    = 0.14f;

    [Header("Animation")]
    public float drawDuration   = 3f;
    [Tooltip("Máx puntos renderizados. Si hay más filas, se promedian por bucket.")]
    public int maxRenderPoints  = 120;
    public float depthStretch   = 0.8f;

    // ── Callback ──────────────────────────────────────────────────────────────
    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }

    // ── Private state ─────────────────────────────────────────────────────────

    private LineRenderer ribbonHist;
    private LineRenderer ribbonPred;
    private LineRenderer ribbonBandHigh;
    private LineRenderer ribbonBandLow;

    private readonly List<GameObject> spawned     = new List<GameObject>();
    private GridFloorDrawer           gridFloorDrawer;
    private UnifiedTrackable          unifiedTrackable;
    private bool                      renderPending;

    private bool          isAnimHist;
    private bool          isAnimPred;
    private float         animElapsed;
    private float         animTotalDuration;
    private List<Vector3> fullHistPoints;
    private List<Vector3> fullPredPoints;
    private List<Vector3> fullBandHighPoints;
    private List<Vector3> fullBandLowPoints;

    private GameObject   maxMarkerGo;
    private GameObject   minMarkerGo;
    private RectTransform maxLabelRt;
    private RectTransform minLabelRt;
    private int fineIdxMax;
    private int fineIdxMin;

    private GameObject    labelCanvas;
    private RectTransform labelCanvasRect;
    private readonly List<(Transform anchor, RectTransform label)> activeLabels
        = new List<(Transform, RectTransform)>();
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();

    // ── Prompt ────────────────────────────────────────────────────────────────
    private GameObject    promptCanvas;
    private TMP_InputField promptInput;
    private TMP_InputField predPointsInput;
    private TMP_Text      promptStatus;
    private Image         promptInputBg;
    private Color         promptInputBgBaseColor;
    private RectTransform suggestionsContainer;
    private readonly List<GameObject> suggestionButtons = new List<GameObject>();
    private readonly List<Image>      suggestionImages  = new List<Image>();
    private readonly List<string>     currentSuggestions = new List<string>();
    private int  selectedSuggestion = -1;
    private bool reactivatePrompt;

    private static readonly Color SuggestionNormalColor   = new Color(0.16f, 0.16f, 0.20f, 1f);
    private static readonly Color SuggestionSelectedColor = new Color(0.50f, 0.50f, 0.50f, 1f);
    private static readonly Color FocusedFieldColor       = new Color(0.15f, 0.60f, 1.00f, 0.35f);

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
            Debug.Log("[Tracking] PredictiveVisualizer connected to UnifiedTrackable");
        }
    }

    void OnDestroy()
    {
        if (unifiedTrackable != null)
            unifiedTrackable.OnTrackingChanged -= OnTrackingChanged;
        if (labelCanvas != null) Destroy(labelCanvas);
        DestroyLine(ref ribbonHist);
        DestroyLine(ref ribbonPred);
        DestroyLine(ref ribbonBandHigh);
        DestroyLine(ref ribbonBandLow);
    }

    void Update()
    {
        // Every visualizer lives on the same GameObject, so all of them tick every
        // frame even though Main_Menu only ever activates one. isActiveViz already
        // tracked which one that is and nothing outside OnTrackingChanged read it.
        if (!isActiveViz) return;
        if (isAnimHist || isAnimPred) UpdateDrawAnimation();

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
                if (EventSystem.current != null)
                    EventSystem.current.SetSelectedGameObject(promptInput.gameObject);
                promptInput.ActivateInputField();
                promptInput.Select();
            }
            return;
        }

        if (promptInput == null || !promptInput.isFocused) return;
        if (suggestionsContainer == null || !suggestionsContainer.gameObject.activeSelf) return;

        bool downPressed = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
        bool upPressed   = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;
        if (downPressed) MoveSuggestionSelection(1);
        else if (upPressed) MoveSuggestionSelection(-1);
    }

    // Same reason as Update(): all the visualizers share one GameObject, so an
    // inactive one would keep repositioning labels it no longer owns.
    void LateUpdate() { if (isActiveViz) UpdateLabelPositions(); }

    // ── Tracking ──────────────────────────────────────────────────────────────

    private void OnTrackingChanged(bool isTracked)
    {
        if (!isActiveViz) return;
        if (showQuality) return;
        if (isTracked)
        {
            Debug.Log("[Tracking] PredictiveVisualizer TRACKED");
            if (renderPending && !string.IsNullOrEmpty(columnToAnalyze))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] PredictiveVisualizer LOST");
            Clear();
        }
    }

    // ── Entry point ───────────────────────────────────────────────────────────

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
        if (promptCanvas != null) { Destroy(promptCanvas); promptCanvas = null; }
        promptInput = null; predPointsInput = null; promptStatus = null;
        ClearSuggestions(); suggestionsContainer = null;
    }

    private void CancelPrompt()
    {
        ClosePrompt();
        onCancel?.Invoke();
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

    // ── Prompt UI — identical pattern to TrendVisualizer ─────────────────────

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("PredictiveColumnPrompt");
        var canvas   = canvasGo.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode          = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution  = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight   = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        var bg = CreateRect(canvasGo.transform, "Background");
        Stretch(bg); bg.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.60f);

        var panel = CreateRect(canvasGo.transform, "Panel");
        AnchorCenter(panel, new Vector2(640, 470), Vector2.zero);
        panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.10f, 0.16f, 0.98f);

        var title = CreateRect(panel, "Title");
        title.anchorMin = new Vector2(0f, 1f); title.anchorMax = new Vector2(1f, 1f);
        title.pivot = new Vector2(0.5f, 1f);
        title.sizeDelta = new Vector2(-40, 48); title.anchoredPosition = new Vector2(0f, -18f);
        var titleTxt = title.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Predictive trend:"; titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center; titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        var subtitle = CreateRect(panel, "Subtitle");
        subtitle.anchorMin = new Vector2(0f, 1f); subtitle.anchorMax = new Vector2(1f, 1f);
        subtitle.pivot = new Vector2(0.5f, 1f);
        subtitle.sizeDelta = new Vector2(-60, 44); subtitle.anchoredPosition = new Vector2(0f, -76f);
        var subTxt = subtitle.gameObject.AddComponent<TextMeshProUGUI>();
        subTxt.text = "Historical series (blue→green) + linear regression forecast (orange) with confidence band.";
        subTxt.fontSize = 15; subTxt.alignment = TextAlignmentOptions.Center;
        subTxt.color = new Color(0.75f, 0.75f, 0.80f, 1f);
        AssignDefaultFont(subTxt);

        var inputGo = new GameObject("InputField", typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(520, 64), new Vector2(0f, 68f));
        var inputBg = inputGo.AddComponent<Image>();
        inputBg.color = new Color(1f, 1f, 1f, 0.16f);

        var textArea = new GameObject("Text Area", typeof(RectTransform));
        textArea.transform.SetParent(inputRt, false);
        var taRt = textArea.GetComponent<RectTransform>();
        taRt.anchorMin = Vector2.zero; taRt.anchorMax = Vector2.one;
        taRt.sizeDelta = new Vector2(-16, -8); taRt.anchoredPosition = Vector2.zero;
        textArea.AddComponent<RectMask2D>();

        var placeholder = CreateText(taRt, "Placeholder", "sales, temperature...", 24,
            TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.70f));
        var textTxt = CreateText(taRt, "Text", columnToAnalyze ?? "", 24,
            TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = textTxt; input.placeholder = placeholder;
        input.textViewport = taRt; input.text = columnToAnalyze ?? "";
        input.onSubmit.AddListener(_ => OnPromptSubmit());
        input.onValueChanged.AddListener(OnPromptTextChanged);
        input.customCaretColor = true; input.caretColor = new Color(0.95f, 0.62f, 0.07f);
        input.caretWidth = 3; input.caretBlinkRate = 0.85f;
        promptInput = input; promptInputBg = inputBg; promptInputBgBaseColor = inputBg.color;
        input.onSelect.AddListener(_ => OnPromptFocus(true));
        input.onDeselect.AddListener(_ => OnPromptFocus(false));

        var ptsLabelGo = new GameObject("PtsLabel", typeof(RectTransform));
        ptsLabelGo.transform.SetParent(panel, false);
        var ptsLabelRt = ptsLabelGo.GetComponent<RectTransform>();
        AnchorCenter(ptsLabelRt, new Vector2(560, 26), new Vector2(0f, 0f));
        var ptsLabelTxt = ptsLabelGo.AddComponent<TextMeshProUGUI>();
        ptsLabelTxt.text = "Points to forecast (% of the series):"; ptsLabelTxt.fontSize = 17;
        ptsLabelTxt.alignment = TextAlignmentOptions.Center; ptsLabelTxt.color = new Color(0.85f, 0.85f, 0.90f, 1f);
        AssignDefaultFont(ptsLabelTxt);

        var ptsGo = new GameObject("PredPointsInput", typeof(RectTransform));
        ptsGo.transform.SetParent(panel, false);
        var ptsRt = ptsGo.GetComponent<RectTransform>();
        AnchorCenter(ptsRt, new Vector2(300, 48), new Vector2(0f, -48f));
        var ptsBg = ptsGo.AddComponent<Image>();
        ptsBg.color = new Color(1f, 1f, 1f, 0.16f);

        var ptsTa = new GameObject("TA", typeof(RectTransform));
        ptsTa.transform.SetParent(ptsRt, false);
        var ptsTaRt = ptsTa.GetComponent<RectTransform>();
        ptsTaRt.anchorMin = Vector2.zero; ptsTaRt.anchorMax = Vector2.one;
        ptsTaRt.sizeDelta = new Vector2(-16, -8); ptsTaRt.anchoredPosition = Vector2.zero;
        ptsTa.AddComponent<RectMask2D>();

        var ptsTxt = CreateText(ptsTaRt, "T",
            Mathf.RoundToInt(predictionRatio * 100f).ToString(), 22,
            TextAlignmentOptions.Center, Color.white);

        predPointsInput = ptsGo.AddComponent<TMP_InputField>();
        predPointsInput.textComponent = ptsTxt;
        predPointsInput.textViewport = ptsTaRt;
        predPointsInput.text = Mathf.RoundToInt(predictionRatio * 100f).ToString();
        predPointsInput.contentType = TMP_InputField.ContentType.IntegerNumber;
        predPointsInput.characterLimit = 3;

        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0.5f); statusRt.anchorMax = new Vector2(1f, 0.5f);
        statusRt.pivot = new Vector2(0.5f, 0.5f);
        statusRt.sizeDelta = new Vector2(-40, 44); statusRt.anchoredPosition = new Vector2(0f, -105f);
        promptStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        promptStatus.text = ""; promptStatus.fontSize = 16;
        promptStatus.alignment = TextAlignmentOptions.Center;
        promptStatus.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(promptStatus);

        var analyzeBtn = CreateButton(panel, "Analyze", "Predict", 20);
        AnchorCenter(analyzeBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(-110f, -170f));
        analyzeBtn.onClick.AddListener(OnConfirm);

        var cancelBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(110f, -170f));
        cancelBtn.onClick.AddListener(CancelPrompt);

        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f); suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f);
        suggRt.sizeDelta = new Vector2(520, 0); suggRt.anchoredPosition = new Vector2(0f, 28f);
        suggRt.gameObject.SetActive(false); suggestionsContainer = suggRt;

        return canvasGo;
    }

    // ── Autocomplete ──────────────────────────────────────────────────────────

    private void OnPromptTextChanged(string value)
    {
        RefreshSuggestions(value);
        WarnIfBinary(value);
    }

    /// <summary>
    /// Fitting a straight line through zeros and ones and extending it forwards
    /// produces a forecast of fractional "faulty" values, with a confidence band
    /// around a quantity that only ever takes two values.
    /// </summary>
    private void WarnIfBinary(string value)
    {
        if (promptStatus == null) return;
        string name = (value ?? "").Trim();
        bool known = name.Length > 0 && dataProcessor != null && dataProcessor.HasData &&
                     dataProcessor.NumericData != null && dataProcessor.NumericData.ContainsKey(name);
        if (!known || VisualizerUX.CountDistinct(dataProcessor.NumericData[name], 3) > 2)
        {
            if (promptStatus.color == VisualizerUX.WarningText) promptStatus.text = "";
            return;
        }

        promptStatus.color = VisualizerUX.WarningText;
        promptStatus.text = "'" + name + "' has only two values: a straight line through them " +
                            "forecasts numbers the column can never take.";
    }

    private void RefreshSuggestions(string value)
    {
        ClearSuggestions();
        string term = (value ?? "").Trim().ToLowerInvariant();
        if (suggestionsContainer == null || dataProcessor == null || !dataProcessor.HasData || term.Length == 0)
        {
            suggestionsContainer?.gameObject.SetActive(false); return;
        }

        var matches = dataProcessor.Columns
            .Where(c => !string.IsNullOrEmpty(c) && c.ToLowerInvariant().Contains(term))
            .Take(5).ToList();

        if (matches.Count == 0) { suggestionsContainer.gameObject.SetActive(false); return; }

        suggestionsContainer.gameObject.SetActive(true);
        suggestionsContainer.sizeDelta = new Vector2(520, matches.Count * 40);

        for (int i = 0; i < matches.Count; i++)
        {
            Button btn = CreateButton(suggestionsContainer, "Suggestion", matches[i], 18);
            btn.transition = Selectable.Transition.None;
            RectTransform btnRt = btn.GetComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0f, 1f); btnRt.anchorMax = new Vector2(1f, 1f);
            btnRt.pivot = new Vector2(0.5f, 1f); btnRt.sizeDelta = new Vector2(0f, 40f);
            btnRt.anchoredPosition = new Vector2(0f, -i * 40f);
            Image img = btn.GetComponent<Image>(); img.color = SuggestionNormalColor;
            string captured = matches[i];
            btn.onClick.AddListener(() => ApplySuggestion(captured));
            var hover = btn.gameObject.AddComponent<SuggestionHover>();
            int ci = i; hover.index = ci;
            hover.onHover = idx => { selectedSuggestion = idx; UpdateSuggestionHighlight(); };
            suggestionButtons.Add(btn.gameObject); suggestionImages.Add(img);
        }

        currentSuggestions.Clear(); currentSuggestions.AddRange(matches);
        selectedSuggestion = -1; UpdateSuggestionHighlight();
    }

    private void UpdatePlaceholderFromColumns()
    {
        if (promptInput?.placeholder == null || dataProcessor == null || !dataProcessor.HasData) return;
        var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
        if (cols.Count > 0)
            (promptInput.placeholder as TextMeshProUGUI).text = string.Join(", ", cols);
    }

    private void MoveSuggestionSelection(int delta)
    {
        if (currentSuggestions.Count == 0) return;
        selectedSuggestion = (selectedSuggestion + delta + currentSuggestions.Count) % currentSuggestions.Count;
        UpdateSuggestionHighlight();
    }

    private void UpdateSuggestionHighlight()
    {
        for (int i = 0; i < suggestionImages.Count; i++)
            if (suggestionImages[i] != null)
                suggestionImages[i].color = i == selectedSuggestion ? SuggestionSelectedColor : SuggestionNormalColor;
    }

    private void OnPromptSubmit()
    {
        if (currentSuggestions.Count > 0 && selectedSuggestion >= 0 && selectedSuggestion < currentSuggestions.Count)
        { ApplySuggestion(currentSuggestions[selectedSuggestion]); return; }
        OnConfirm();
    }

    private void ApplySuggestion(string col)
    {
        if (promptInput != null) { promptInput.text = col; promptInput.caretPosition = col.Length; reactivatePrompt = true; }
        ClearSuggestions();
    }

    private void ClearSuggestions()
    {
        foreach (var go in suggestionButtons) if (go != null) Destroy(go);
        suggestionButtons.Clear(); suggestionImages.Clear(); currentSuggestions.Clear();
        selectedSuggestion = -1; suggestionsContainer?.gameObject.SetActive(false);
    }

    private void OnPromptFocus(bool focused)
    {
        if (promptInputBg == null) return;
        promptInputBg.color = focused ? FocusedFieldColor : promptInputBgBaseColor;
    }

    private void OnConfirm()
    {
        string col = (promptInput != null ? promptInput.text : "").Trim();
        if (!dataProcessor.HasData) { ShowPromptError("No data loaded."); return; }
        if (col.Length == 0) { ShowPromptError("Enter a column name."); return; }
        if (!dataProcessor.NumericData.ContainsKey(col))
        { ShowPromptError($"Column '{col}' does not exist or is not numeric."); return; }
        if (dataProcessor.NumericData[col].Length < 4)
        { ShowPromptError("At least 4 rows are needed for prediction."); return; }
        int pct;
        if (predPointsInput == null || !int.TryParse((predPointsInput.text ?? "").Trim(), out pct) || pct < 5 || pct > 100)
        { ShowPromptError("Enter a value between 5 and 100."); return; }
        predictionRatio = pct / 100f;
        ClosePrompt();
        SetColumnAndRender(col);
    }

    private void ShowPromptError(string msg)
    {
        if (promptStatus != null) promptStatus.color = VisualizerUX.ErrorText;
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
    }

    // ── Regression ────────────────────────────────────────────────────────────

    /// <summary>
    /// Least-squares fit of y against its own index, plus the two numbers the drawing
    /// needs to be honest about it: r2 (how much of the variation the line explains --
    /// without it an extrapolation of pure noise looks exactly like a real trend) and
    /// sxx (the spread of x, which is what makes a prediction interval widen with
    /// distance from the centre of the data).
    /// </summary>
    private static void LinearRegression(double[] y, out double slope, out double intercept,
                                         out double rmse, out double r2, out double sxx)
    {
        int n = y.Length;
        double sumX = 0, sumY = 0, sumXX = 0, sumXY = 0;
        for (int i = 0; i < n; i++)
        {
            sumX  += i;
            sumY  += y[i];
            sumXX += (double)i * i;
            sumXY += i * y[i];
        }
        double meanX = sumX / n;
        double meanY = sumY / n;
        sxx = sumXX - n * meanX * meanX;

        double denom = n * sumXX - sumX * sumX;
        if (System.Math.Abs(denom) < 1e-12) { slope = 0; intercept = meanY; rmse = 0; r2 = 0; return; }

        slope     = (n * sumXY - sumX * sumY) / denom;
        intercept = (sumY - slope * sumX) / n;

        double ss = 0, sst = 0;
        for (int i = 0; i < n; i++)
        {
            double residual = y[i] - (slope * i + intercept);
            ss  += residual * residual;
            sst += (y[i] - meanY) * (y[i] - meanY);
        }
        // n-2 degrees of freedom: a line costs two of them, and with few points
        // dividing by n understates the scatter that the band is supposed to show.
        rmse = System.Math.Sqrt(ss / System.Math.Max(1, n - 2));
        r2   = sst > 1e-12 ? 1.0 - ss / sst : 0.0;
    }

    // ── Render ────────────────────────────────────────────────────────────────

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData || string.IsNullOrEmpty(columnToAnalyze)
            || !dataProcessor.NumericData.ContainsKey(columnToAnalyze))
        {
            Debug.LogError("[Predictive] No data or column not numeric.");
            return;
        }

        double[] rawValues = dataProcessor.NumericData[columnToAnalyze];
        if (rawValues == null || rawValues.Length == 0) { Debug.LogWarning("Columna vacía, abortando render."); return; }
        if (rawValues.Length < 4) return;

        // The regression below fits value against position, so the positions have to
        // mean something. Row order does not: version de-duplication regroups rows
        // and class rebalancing rebuilds the list as training-then-validation, so
        // the old extrapolation was extending an arbitrary permutation of the data.
        int[] timeOrder = dataProcessor.GetChronologicalOrder();
        isChronological = timeOrder != null;
        rawValues = DataProcessor.ApplyOrder(rawValues, timeOrder);

        bool normalized = dataProcessor.normalizeData;

        // ── Downsample ───────────────────────────────────────────────────────
        if (maxRenderPoints <= 1) maxRenderPoints = 2;
        double[] histValues;
        if (rawValues.Length > maxRenderPoints)
        {
            int buckets = maxRenderPoints;
            histValues  = new double[buckets];
            float bSize = rawValues.Length / (float)buckets;
            for (int b = 0; b < buckets; b++)
            {
                int start = Mathf.FloorToInt(b * bSize);
                int end   = Mathf.Max(start + 1, Mathf.Min(rawValues.Length, Mathf.FloorToInt((b + 1) * bSize)));
                double sum = 0; for (int k = start; k < end; k++) sum += rawValues[k];
                histValues[b] = sum / (end - start);
            }
        }
        else histValues = rawValues;

        int nHist      = histValues.Length;
        int nPred      = Mathf.Max(2, Mathf.RoundToInt(nHist * predictionRatio));
        int nTotal     = nHist + nPred;

        // ── Regresión lineal sobre históricos ────────────────────────────────
        LinearRegression(histValues, out double slope, out double intercept,
                         out double rmse, out double r2, out double sxx);

        // The fit runs on the bucket means, and averaging destroys variance: the RMSE
        // of the fit against those means understates how far real rows sit from the
        // line, which made the band far too narrow on exactly the files big enough to
        // need resampling. Measure the residuals against the raw rows instead.
        if (rawValues.Length > nHist)
        {
            double bSizeRaw = rawValues.Length / (double)nHist;
            double ssRaw = 0;
            for (int r = 0; r < rawValues.Length; r++)
            {
                int b = Mathf.Clamp((int)(r / bSizeRaw), 0, nHist - 1);
                double residual = rawValues[r] - (slope * b + intercept);
                ssRaw += residual * residual;
            }
            rmse = System.Math.Sqrt(ssRaw / System.Math.Max(1, rawValues.Length - 2));
        }

        // generar puntos predichos
        double[] predValues = new double[nPred];
        for (int i = 0; i < nPred; i++)
            predValues[i] = slope * (nHist + i) + intercept;

        // ── Escala robusta (percentiles P5-P95 del total) ────────────────────
        double[] allValues = histValues.Concat(predValues).ToArray();
        double[] sorted    = (double[])allValues.Clone();
        System.Array.Sort(sorted);
        double p5  = sorted[Mathf.Clamp(Mathf.FloorToInt(0.05f * (sorted.Length - 1)), 0, sorted.Length - 1)];
        double p95 = sorted[Mathf.Clamp(Mathf.FloorToInt(0.95f * (sorted.Length - 1)), 0, sorted.Length - 1)];
        double range = p95 - p5;
        if (range <= 1e-6) { p5 = sorted[0]; range = sorted[sorted.Length - 1] - p5; if (range <= 1e-6) range = 1; }

        float spacing = footprint / (nTotal - 1);

        // ── Floor grid ───────────────────────────────────────────────────────
        if (gridFloorDrawer != null)
        {
            float sp   = footprint / 8f;
            float bw   = sp * 0.75f;
            float gW   = footprint + bw * 2f;
            float gD   = (bw * 4f + 0.15f) * depthStretch;
            gridFloorDrawer.Redraw(gW, gD);
        }

        // ── Historical base points ────────────────────────────────────────────
        Vector3[] histBase = new Vector3[nHist];
        for (int i = 0; i < nHist; i++)
        {
            float norm = Mathf.Clamp01((float)((histValues[i] - p5) / range));
            histBase[i] = new Vector3(i * spacing - footprint / 2f, 0.05f + norm * heightScale, 0f);
        }

        // ── Predicted base points + confidence band ───────────────────────────
        Vector3[] predBase     = new Vector3[nPred];
        Vector3[] bandHighBase = new Vector3[nPred];
        Vector3[] bandLowBase  = new Vector3[nPred];

        // 95% prediction interval for a new observation at x:
        //     rmse * sqrt(1 + 1/n + (x - xbar)^2 / Sxx)
        // The band used to be `rmse * (1 + i * 0.08)`: a made-up 8% per step that did
        // not depend on the sample size or on how spread the x values were, so it was
        // not an interval in any statistical sense -- just a wedge that happened to
        // open. This one widens because the line is less certain away from the centre
        // of the data, which is the actual reason a forecast gets vaguer.
        double xbar = (nHist - 1) * 0.5;
        bool bandClipped = false;
        for (int i = 0; i < nPred; i++)
        {
            double x  = nHist + i;
            double se = sxx > 1e-12
                ? rmse * System.Math.Sqrt(1.0 + 1.0 / nHist + (x - xbar) * (x - xbar) / sxx)
                : rmse;
            float bandY = (float)(1.96 * se / range) * heightScale;

            float norm  = Mathf.Clamp01((float)((predValues[i] - p5) / range));
            predBase[i] = new Vector3((nHist + i) * spacing - footprint / 2f, 0.05f + norm * heightScale, 0f);

            float hi = predBase[i].y + bandY;
            float lo = predBase[i].y - bandY;
            if (hi > 0.05f + heightScale || lo < 0.05f) bandClipped = true;
            bandHighBase[i] = new Vector3(predBase[i].x, Mathf.Min(hi, 0.05f + heightScale), 0f);
            bandLowBase[i]  = new Vector3(predBase[i].x, Mathf.Max(lo, 0.05f), 0f);
        }

        // ── Smooth interpolation ──────────────────────────────────────────────
        fullHistPoints     = Interpolate(histBase, smoothSteps);
        fullPredPoints     = Interpolate(predBase, smoothSteps);
        fullBandHighPoints = Interpolate(bandHighBase, smoothSteps);
        fullBandLowPoints  = Interpolate(bandLowBase, smoothSteps);

        // añadir el último punto histórico al inicio de la predicción para
        // que la línea predictiva arranque exactamente donde termina la histórica
        fullPredPoints.Insert(0, fullHistPoints[fullHistPoints.Count - 1]);
        fullBandHighPoints.Insert(0, fullHistPoints[fullHistPoints.Count - 1]);
        fullBandLowPoints.Insert(0, fullHistPoints[fullHistPoints.Count - 1]);

        // ── Crear LineRenderers ───────────────────────────────────────────────
        Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");

        ribbonHist = CreateLine("RibbonHistorical", ribbonWidth, shader);
        var gradHist = new Gradient();
        gradHist.SetKeys(
            new[] { new GradientColorKey(colorHistLow, 0f), new GradientColorKey(colorHistHigh, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        ribbonHist.colorGradient = gradHist;
        ribbonHist.positionCount = Mathf.Min(2, fullHistPoints.Count);
        for (int k = 0; k < ribbonHist.positionCount; k++) ribbonHist.SetPosition(k, fullHistPoints[k]);

        ribbonPred = CreateLine("RibbonPrediction", ribbonWidth, shader);
        var gradPred = new Gradient();
        gradPred.SetKeys(
            new[] { new GradientColorKey(colorPredLine, 0f), new GradientColorKey(colorPredLine, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.5f, 1f) });
        ribbonPred.colorGradient = gradPred;
        ribbonPred.positionCount = 0;

        ribbonBandHigh = CreateLine("BandHigh", bandWidth, shader);
        ribbonBandHigh.material.color = colorPredBand;
        ribbonBandHigh.positionCount  = 0;

        ribbonBandLow = CreateLine("BandLow", bandWidth, shader);
        ribbonBandLow.material.color = colorPredBand;
        ribbonBandLow.positionCount  = 0;

        // ── Marcadores max/min ────────────────────────────────────────────────
        int idxMax = 0, idxMin = 0;
        for (int i = 1; i < nHist; i++)
        {
            if (histValues[i] > histValues[idxMax]) idxMax = i;
            if (histValues[i] < histValues[idxMin]) idxMin = i;
        }
        fineIdxMax = Mathf.Clamp(idxMax * smoothSteps, 0, fullHistPoints.Count - 1);
        fineIdxMin = Mathf.Clamp(idxMin * smoothSteps, 0, fullHistPoints.Count - 1);
        if (idxMax == nHist - 1) fineIdxMax = fullHistPoints.Count - 1;
        if (idxMin == nHist - 1) fineIdxMin = fullHistPoints.Count - 1;

        maxMarkerGo = CreateMarker(histBase[idxMax], colorMarkerMax,
            "Max: " + VisualizerUX.FormatSmart(histValues[idxMax], normalized));
        maxLabelRt = activeLabels.Count > 0 ? activeLabels[activeLabels.Count - 1].label : null;

        if (idxMin != idxMax)
        {
            minMarkerGo = CreateMarker(histBase[idxMin], colorMarkerMin,
                "Min: " + VisualizerUX.FormatSmart(histValues[idxMin], normalized));
            minLabelRt = activeLabels.Count > 0 ? activeLabels[activeLabels.Count - 1].label : null;
        }
        SetMarkerVisible(maxMarkerGo, maxLabelRt, false);
        SetMarkerVisible(minMarkerGo, minLabelRt, false);

        // ── Etiquetas de eje ──────────────────────────────────────────────────
        double predMean = predValues.Average();
        // "trend: up" on a line that explains nothing is the most misleading thing
        // this view can say, so the strength of the fit travels with the direction.
        string trend = r2 < 0.05
            ? "→ no usable trend (the line explains almost none of the variation)"
            : (slope > 0 ? "↑ upward" : slope < 0 ? "↓ downward" : "→ flat");
        // The old "confidence: high/medium/low" compared rmse against the p5..p95
        // span of history AND prediction together. A steeper slope threw the predicted
        // values further out, which widened that span, which lowered rmse/range: the
        // wilder the extrapolation, the higher the confidence it reported. R^2 and the
        // RMSE itself say the same thing without the feedback loop, and in units the
        // reader can check against the axis.

        string stepWord = isChronological ? "Point" : "Row";
        CreateTick(new Vector3(-footprint / 2f, 0.02f, 0.14f), stepWord + " 1");
        CreateTick(new Vector3(histBase[nHist - 1].x, 0.02f, 0.14f), $"{stepWord} {rawValues.Length} (last)");
        CreateTick(new Vector3(footprint / 2f, 0.02f, 0.14f),
            $"Pred +{Mathf.RoundToInt(predictionRatio * 100f)}%");

        CreateTick(new Vector3(-footprint / 2f - 0.13f, 0.05f, 0f),
            "Low " + VisualizerUX.FormatSmart(p5, normalized));
        // Same fix as TrendVisualizer: this tick marks a height on the axis, so it
        // prints the value at that height. It used to say "Mean <histMean>" while
        // sitting at the midpoint of the p5..p95 span, two different numbers.
        CreateTick(new Vector3(-footprint / 2f - 0.13f, 0.05f + heightScale * 0.5f, 0f),
            "Mid " + VisualizerUX.FormatSmart(p5 + 0.5 * range, normalized));
        CreateTick(new Vector3(-footprint / 2f - 0.13f, 0.05f + heightScale, 0f),
            "High " + VisualizerUX.FormatSmart(p95, normalized));

        CreateTick(new Vector3(0f, 0.05f + heightScale + 0.34f, 0f),
            $"{columnToAnalyze} | N={rawValues.Length} | trend: {trend}"
            + VisualizerUX.OrderNote(isChronological, dataProcessor != null ? dataProcessor.updateColumn : null)
            + VisualizerUX.LowCardinalityNote(VisualizerUX.CountDistinct(rawValues, 3),
                                              nHist > 0 ? rawValues.Length / nHist : 1));
        CreateTick(new Vector3(0f, 0.05f + heightScale + 0.20f, 0f),
            $"Forecast: {VisualizerUX.FormatSmart(predMean, normalized)} avg · slope {VisualizerUX.FormatSmart(slope, normalized)}/{stepWord.ToLowerInvariant()} · R²={r2:0.00} · RMSE={VisualizerUX.FormatSmart(rmse, normalized)}"
            + $" · shaded = 95% prediction interval" + (bandClipped ? " (clipped at the frame)" : ""));

        // zone labels, each centered over its own area so they never overlap
        CreateTickColored(new Vector3(histBase[nHist / 2].x, 0.02f, -0.06f), "History", colorHistHigh);
        CreateTickColored(new Vector3(histBase[nHist - 1].x + (nPred * spacing) * 0.5f, 0.02f, -0.06f), "Prediction", colorPredLine);

        // ── Animación ─────────────────────────────────────────────────────────
        animTotalDuration = drawDuration > 0.01f ? drawDuration
            : Mathf.Clamp(fullHistPoints.Count * 0.008f, 1.5f, 6f);
        animElapsed = 0f;
        isAnimHist  = true;
        isAnimPred  = false;
        CreateQualityToggle();

        Debug.Log($"[Predictive] Render: {nHist} historical + {nPred} predicted points | slope={slope:F4} | RMSE={rmse:F4}");
    }

    // ── Animation ─────────────────────────────────────────────────────────────

    private void UpdateDrawAnimation()
    {
        animElapsed += Time.deltaTime;
        float t = Mathf.Clamp01(animElapsed / Mathf.Max(0.01f, animTotalDuration));

        if (isAnimHist)
        {
            // fase 1: dibujar histórico
            int showCount = Mathf.Clamp(Mathf.FloorToInt(Mathf.Lerp(2f, fullHistPoints.Count, t)), 2, fullHistPoints.Count);
            if (ribbonHist != null && ribbonHist.positionCount != showCount)
            {
                ribbonHist.positionCount = showCount;
                for (int k = 0; k < showCount; k++) ribbonHist.SetPosition(k, fullHistPoints[k]);
            }

            int drawn = showCount - 1;
            if (maxMarkerGo != null && !maxMarkerGo.activeSelf && drawn >= fineIdxMax)
                SetMarkerVisible(maxMarkerGo, maxLabelRt, true);
            if (minMarkerGo != null && !minMarkerGo.activeSelf && drawn >= fineIdxMin)
                SetMarkerVisible(minMarkerGo, minLabelRt, true);

            if (t >= 1f)
            {
                isAnimHist  = false;
                isAnimPred  = true;
                animElapsed = 0f;
                SetMarkerVisible(maxMarkerGo, maxLabelRt, true);
                SetMarkerVisible(minMarkerGo, minLabelRt, true);
            }
        }
        else if (isAnimPred)
        {
            // fase 2: dibujar predicción y banda
            float tPred     = Mathf.Clamp01(animElapsed / Mathf.Max(0.01f, animTotalDuration * 0.6f));
            int showPred    = Mathf.Clamp(Mathf.FloorToInt(Mathf.Lerp(1f, fullPredPoints.Count, tPred)), 1, fullPredPoints.Count);

            if (ribbonPred     != null) SetLinePoints(ribbonPred,     fullPredPoints,     showPred);
            if (ribbonBandHigh != null) SetLinePoints(ribbonBandHigh, fullBandHighPoints, showPred);
            if (ribbonBandLow  != null) SetLinePoints(ribbonBandLow,  fullBandLowPoints,  showPred);

            if (tPred >= 1f) isAnimPred = false;
        }
    }

    private static void SetLinePoints(LineRenderer lr, List<Vector3> pts, int count)
    {
        count = Mathf.Clamp(count, 1, pts.Count);
        if (lr.positionCount != count) lr.positionCount = count;
        for (int k = 0; k < count; k++) lr.SetPosition(k, pts[k]);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static List<Vector3> Interpolate(Vector3[] pts, int steps)
    {
        var result = new List<Vector3>();
        for (int i = 0; i < pts.Length - 1; i++)
            for (int s = 0; s < steps; s++)
            {
                float t  = s / (float)steps;
                float t2 = (1f - Mathf.Cos(t * Mathf.PI)) * 0.5f;
                float y  = pts[i].y * (1f - t2) + pts[i + 1].y * t2;
                result.Add(new Vector3(Mathf.Lerp(pts[i].x, pts[i + 1].x, t), y, 0f));
            }
        if (pts.Length > 0) result.Add(pts[pts.Length - 1]);
        return result;
    }

    private LineRenderer CreateLine(string name, float width, Shader shader)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.material        = VisualizerUX.CreateMaterial(shader);
        lr.useWorldSpace   = false;
        lr.numCornerVertices = 6;
        lr.numCapVertices  = 6;
        lr.startWidth      = width;
        lr.endWidth        = width;
        spawned.Add(go);
        return lr;
    }

    private void DestroyLine(ref LineRenderer lr)
    {
        // The line owns a runtime material; Destroy alone leaked one per ribbon,
        // and this visualizer builds four of them on every render.
        if (lr != null) { VisualizerUX.DestroyWithMaterials(lr.gameObject); lr = null; }
    }

    private void CreateTick(Vector3 localPos, string text)
    {
        var anchor = new GameObject("TickAnchor");
        anchor.transform.SetParent(transform, false);
        anchor.transform.localPosition = localPos;
        spawned.Add(anchor);
        CreateLabel(anchor.transform, text);
    }

    private void CreateTickColored(Vector3 localPos, string text, Color color)
    {
        var anchor = new GameObject("TickAnchor");
        anchor.transform.SetParent(transform, false);
        anchor.transform.localPosition = localPos;
        spawned.Add(anchor);
        CreateLabel(anchor.transform, text, color);
    }

    private GameObject CreateMarker(Vector3 localPos, Color color, string text)
    {
        if (markerPrefab == null) return null;
        var marker = Instantiate(markerPrefab, transform);
        marker.transform.localPosition = localPos;
        marker.transform.localScale    = Vector3.one * markerScale;
        var rend = marker.GetComponent<Renderer>();
        if (rend != null) rend.material.color = color;
        spawned.Add(marker);
        CreateLabel(marker.transform, text);
        return marker;
    }

    private void SetMarkerVisible(GameObject marker, RectTransform label, bool visible)
    {
        if (marker != null && marker.activeSelf != visible) marker.SetActive(visible);
        if (label  != null && label.gameObject.activeSelf != visible) label.gameObject.SetActive(visible);
    }

    private void CreateLabel(Transform anchor, string text, Color? textColor = null)
    {
        EnsureLabelCanvas();
        var rt = new GameObject("PredLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg    = CreateRect(rt, "BG"); Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.75f); bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "T");
        txtRt.anchorMin = new Vector2(0.04f, 0.10f); txtRt.anchorMax = new Vector2(0.96f, 0.90f);
        txtRt.sizeDelta = Vector2.zero; txtRt.anchoredPosition = Vector2.zero;

        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text; txt.fontSize = VisualizerUX.LabelFontSize;
        txt.alignment = TextAlignmentOptions.Center; txt.color = textColor ?? Color.white;
        txt.raycastTarget = false; AssignDefaultFont(txt);

        VisualizerUX.FitLabelBox(txt, rt, 120f);
        activeLabels.Add((anchor, rt));
    }

    private void EnsureLabelCanvas()
    {
        if (labelCanvas != null) return;
        labelCanvas = new GameObject("PredLabelCanvas");
        var c = labelCanvas.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay; c.sortingOrder = 50;
        var s = labelCanvas.AddComponent<CanvasScaler>();
        s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        s.referenceResolution = new Vector2(1920, 1080); s.matchWidthOrHeight = 0.5f;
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
            if (label == maxLabelRt && (maxMarkerGo == null || !maxMarkerGo.activeSelf)) continue;
            if (label == minLabelRt && (minMarkerGo == null || !minMarkerGo.activeSelf)) continue;
            Vector3 sp = cam.WorldToScreenPoint(VisualizerUX.LabelWorldPosition(anchor, scale));
            bool on = sp.z > 0f;
            if (on)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(labelCanvasRect, sp, null, out Vector2 lp);
                label.anchoredPosition = lp;
                declutter.Add(label, 0);
            }
            else if (label.gameObject.activeSelf) label.gameObject.SetActive(false);
        }
        declutter.Resolve();
    }

    public void ResetSelection() { columnToAnalyze = ""; renderPending = false; }
    public void Clear()
    {
        isAnimHist = isAnimPred = false;
        animElapsed = 0f;
        renderPending = false;
        if (showQuality)
        {
            showQuality = false;
            if (dataQualityVisualizer != null) dataQualityVisualizer.Clear();
        }
        if (gridFloorDrawer != null) gridFloorDrawer.ClearGrid();
        DestroyQualityToggle();
        fullHistPoints = fullPredPoints = fullBandHighPoints = fullBandLowPoints = null;
        maxMarkerGo = minMarkerGo = null; maxLabelRt = minLabelRt = null;

        VisualizerUX.DestroySpawned(spawned);

        DestroyLine(ref ribbonHist);
        DestroyLine(ref ribbonPred);
        DestroyLine(ref ribbonBandHigh);
        DestroyLine(ref ribbonBandLow);

        foreach (var (_, label) in activeLabels) if (label != null) Destroy(label.gameObject);
        activeLabels.Clear();
    }

    // ── Static UI helpers (mismos que TrendVisualizer) ────────────────────────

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

    private class SuggestionHover : MonoBehaviour, IPointerEnterHandler
    {
        public System.Action<int> onHover;
        public int index;
        public void OnPointerEnter(PointerEventData e) => onHover?.Invoke(index);
    }
}
