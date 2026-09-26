using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

public class OutlierVisualizer : MonoBehaviour, IDataVisualizer
{
    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    public GameObject spherePrefab;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;

    [Header("Configuration")]
    public float footprint = 1f;
    public float height = 1.2f;
    public float sphereScale = 0.65f;

    [Tooltip("Clearance between spheres in the 'only outliers' grid. 1 = spheres just touch, 1.15 = 15% air.")]
    public float focusGridGap = 1.15f;
    [Tooltip("Grid shape (width/height). 1 = square, 1.5 = landscape like a screen.")]
    public float gridAspect = 1.4f;

    [Tooltip("Reference ball count: with this row count the area does not grow (the example uses 20).")]
    public float gridReferenceCount = 20f;

    [Tooltip("Area growth cap for large files (1 = never grows). Small values like 1.6 keep everything inside the bounds.")]
    public float gridMaxGrow = 1.6f;

    [Tooltip("Maximum spheres drawn. Every outlier is always shown; the normal rows " +
             "are sampled evenly to stay under this. 0 = no limit (slow on large files).")]
    public int maxRenderPoints = 4000;

    [Tooltip("How much bigger an outlier sphere may get in the 'only outliers' grid. " +
             "With the normal cloud gone there is room to grow; this caps it.")]
    public float focusMaxBoost = 2f;

    [Tooltip("Hard ceiling for a sphere in the 'only outliers' grid, as a share of the " +
             "shorter side of the floor. Keeps a handful of outliers from becoming globes.")]
    public float focusMaxDiameterFraction = 0.18f;

    [Tooltip("Spacing cap in the 'only outliers' grid, in sphere diameters. " +
             "2 = up to one whole diameter of air between neighbours.")]
    public float focusMaxSpread = 2.2f;
    [Header("Vertical spread")]
    [Tooltip("0 = height is the plain linear value scale. 1 = height follows each value's rank, " +
             "so equal-sized groups of rows get equal vertical spacing. In between blends the two: " +
             "raise it when a skewed column stacks every ball on one line.")]
    [Range(0f, 1f)] public float verticalSpread = 0.65f;

    [Tooltip("Share of the total height each tail band takes when that tail exists. " +
             "0.16 = the middle stretch keeps about two thirds of the column.")]
    [Range(0.05f, 0.35f)] public float tailBandFraction = 0.16f;

    public Color colorNormalLow = new Color(0.2f, 0.4f, 1f);   // blue
    public Color colorNormalHigh = new Color(0.2f, 1f, 0.6f);  // green
    public Color colorOutlier = new Color(1f, 0.15f, 0.15f);   // intense red
    [Tooltip("Rows the Isolation Forest flagged as anomalous in the combination of " +
             "every numeric column. Okabe-Ito reddish-purple, chosen to stay apart " +
             "from the red of the column outliers for colour-blind viewers.")]
    public Color colorIsolationForest = new Color(0.80f, 0.47f, 0.65f);  // #CC79A7

    [Header("Hover highlight")]
    public float dimBrightness = 0.15f;
    public Color hoverDimColor = new Color(0.82f, 0.82f, 0.85f, 0.35f);
    public float fadeSpeed = 8f;
    public float labelScreenGap = 70f;
    public float hoverScreenRadius = 30f;

    // ------------------------------------------------
    // NUEVO: Configuración de columnas para etiquetas
    // ------------------------------------------------
    [Header("Outlier labels")]
    [Tooltip("Columns shown on hover. Empty = use the analyzed column.")]
    public string[] labelColumns = new string[0];

    private List<GameObject> spawned = new List<GameObject>();
    private readonly List<(Transform anchor, RectTransform label)> titleLabels = new List<(Transform, RectTransform)>();
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();

    private string columnToAnalyze;

    // Main prompt (column selection to analyze) - already existed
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

    // ------------------------------------------------
    // NEW: Label configuration prompt
    // ------------------------------------------------
    private GameObject labelConfigPromptCanvas;
    private TMP_InputField labelConfigInput;
    private TMP_Text labelConfigStatus;
    private UnityEngine.UI.Image labelConfigInputBg;
    private Color labelConfigInputBgBaseColor;
    private RectTransform labelConfigSuggestionsContainer;
    private readonly List<GameObject> labelConfigSuggestionButtons = new List<GameObject>();
    private readonly List<UnityEngine.UI.Image> labelConfigSuggestionImages = new List<UnityEngine.UI.Image>();
    private readonly List<string> labelConfigCurrentSuggestions = new List<string>();
    private int labelConfigSelectedSuggestion = -1;
    private bool labelConfigReactivate;
    private bool labelConfigCollapseSelectionPending;
    private bool labelConfigPendingComma;
    private string labelConfigCommaBase = "";
    private bool labelConfigSuppressChange;
    private string labelConfigDefaultPlaceholderText = "";

    // Configuration button
    private GameObject controlsCanvas;
    private Toggle outliersOnlyToggle;
    private bool showOnlyOutliers;
    private bool isAnimating;
    private float animElapsed;
    private float animDuration = 1.1f;
    private float animMaxDelay;
    private readonly Vector3 animCenter = new Vector3(0f, 0.15f, 0f);
    private float lastSpacing = 0.1f;
    private float lastGridWidth;
    private float lastGridDepth;

    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }

    private static readonly Color SuggestionNormalColor = new Color(0.16f, 0.16f, 0.2f, 1f);
    private static readonly Color SuggestionSelectedColor = new Color(0.5f, 0.5f, 0.5f, 1f);
    private static readonly Color FocusedFieldColor = new Color(0.15f, 0.6f, 1f, 0.35f);

    private UnifiedTrackable unifiedTrackable;
    private bool renderPending;
    private GridFloorDrawer gridFloorDrawer;
    // One reusable hover label instead of one GameObject per outlier. Only a single
    // label is ever on screen, so building one per outlier bought nothing and forced
    // a hard cap on how many could exist: every outlier past that cap silently was
    // not a hover target at all, which in the 'only outliers' view is most of the
    // grid, since that view shows every outlier while the cap stayed at a few hundred.
    private GameObject hoverLabel;
    private RectTransform hoverLabelRect;
    private TMP_Text hoverLabelText;
    private int hoverLabelRow = -1;
    [Header("GPU Instancing")]
    [Tooltip("Gradient steps used to bucket normal-point colors for instanced draws.")]
    public int instancedColorBuckets = 32;
    private Mesh instancedMesh;
    private Material instancedNormalMat;
    private Material instancedHoveredNormalMat;
    private Material instancedOutlierMat;
    private Material instancedDimmedMat;
    private readonly List<Matrix4x4> matrices = new List<Matrix4x4>();
    private readonly List<Vector4> colors = new List<Vector4>();
    private readonly List<InstancedPoint> points = new List<InstancedPoint>();
    private readonly List<List<int>> normalBuckets = new List<List<int>>();
    private readonly List<Color> bucketColors = new List<Color>();
    private readonly List<int> outlierIndices = new List<int>();
    private static readonly Matrix4x4[] batchArray = new Matrix4x4[1023];
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private MaterialPropertyBlock bucketProperties;
    private MaterialPropertyBlock hoverProperties;
    private float fadeLevel = 1f;
    private int hoveredPointIndex = -1;
    private bool instancesVisible = true;
    private GameObject labelCanvas;
    private RectTransform labelCanvasRect;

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
            Debug.Log("[Tracking] OutlierVisualizer connected to UnifiedTrackable");
        }
    }

    void OnDestroy()
    {
        if (unifiedTrackable != null)
        {
            unifiedTrackable.OnTrackingChanged -= OnTrackingChanged;
        }
        if (labelCanvas != null) Destroy(labelCanvas);
        if (controlsCanvas != null) Destroy(controlsCanvas);
        if (instancedNormalMat != null) Destroy(instancedNormalMat);
        if (instancedHoveredNormalMat != null) Destroy(instancedHoveredNormalMat);
        if (instancedOutlierMat != null) Destroy(instancedOutlierMat);
        if (instancedDimmedMat != null) Destroy(instancedDimmedMat);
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
            for (int i = 0; i < points.Count; i++)
            {
                InstancedPoint p = points[i];
                float localT = Mathf.Clamp01((animElapsed - p.animDelay) / animDuration);
                float eased;
                if (p.targetDiameter < p.animStartDiameter)
                    eased = localT * localT * localT;
                else
                    eased = localT <= 0f ? 0f : 1f - Mathf.Pow(1f - localT, 3f);
                p.currentPos = Vector3.LerpUnclamped(p.animStartPos, p.targetPos, eased);
                p.currentDiameter = Mathf.LerpUnclamped(p.animStartDiameter, p.targetDiameter, eased);
                points[i] = p;
            }
            RebuildInstanceMatrices();
            if (allDone)
            {
                isAnimating = false;
                RebuildInstanceMatrices();
            }
        }
        DrawInstanced();
        // Reactivate focus on main prompt
        if (reactivatePrompt && promptInput != null)
        {
            reactivatePrompt = false;
            promptInput.ActivateInputField();
        }

        // Reactivate focus on label configuration prompt
        if (labelConfigReactivate && labelConfigInput != null)
        {
            labelConfigReactivate = false;
            labelConfigInput.ActivateInputField();
            labelConfigCollapseSelectionPending = true;
        }
        else if (labelConfigCollapseSelectionPending && labelConfigInput != null)
        {
            labelConfigCollapseSelectionPending = false;
            labelConfigInput.MoveTextEnd(false);
        }

        bool tabPressed = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        if (tabPressed)
        {
            if (promptCanvas != null && promptInput != null)
            {
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(promptInput.gameObject);
                promptInput.ActivateInputField();
                promptInput.Select();
                return;
            }
            if (labelConfigPromptCanvas != null && labelConfigInput != null)
            {
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(labelConfigInput.gameObject);
                labelConfigInput.ActivateInputField();
                labelConfigInput.Select();
                return;
            }
        }

        // Keyboard navigation in main prompt
        if (promptInput != null && promptInput.isFocused)
        {
            if (suggestionsContainer != null && suggestionsContainer.gameObject.activeSelf)
            {
                bool down = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
                bool up = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;
                if (down) MoveSuggestionSelection(1);
                else if (up) MoveSuggestionSelection(-1);
            }
        }

        // Keyboard navigation in label prompt
        if (labelConfigInput != null && labelConfigInput.isFocused)
        {
            if (labelConfigSuggestionsContainer != null && labelConfigSuggestionsContainer.gameObject.activeSelf)
            {
                bool down = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
                bool up = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;
                if (down) MoveLabelConfigSuggestionSelection(1);
                else if (up) MoveLabelConfigSuggestionSelection(-1);
            }
        }
    }

    void LateUpdate()
    {
        if (!isActiveViz) return;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked)
        {
            UpdateHoverLabels();
            UpdateTitleLabels();
        }
    }

    private void OnTrackingChanged(bool isTracked)
    {
        if (!isActiveViz) return;
        if (showQuality) return;
        if (isTracked)
        {
            Debug.Log("[Tracking] OutlierVisualizer TRACKED");
            if (renderPending)
            {
                renderPending = false;
                Render();
            }
            else
            {
                SetVisualizationVisibility(true);
            }
        }
        else
        {
            Debug.Log("[Tracking] OutlierVisualizer LOST");
            SetVisualizationVisibility(false);
        }
    }

    private void SetVisualizationVisibility(bool visible)
    {
        instancesVisible = visible;
        foreach (var go in spawned)
        {
            if (go != null) go.SetActive(visible);
        }
        if (labelCanvas != null) labelCanvas.SetActive(visible);
        if (controlsCanvas != null) controlsCanvas.SetActive(visible);
        if (qualityToggleCanvas != null) qualityToggleCanvas.SetActive(visible);
        if (gridFloorDrawer != null) gridFloorDrawer.enabled = visible;
    }

    // ------------------------------------------------------------
    //  MAIN PROMPT (select column to analyze)
    // ------------------------------------------------------------

    public void ShowColumnPrompt()
    {
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnToAnalyze) || !dataProcessor.NumericData.ContainsKey(columnToAnalyze))
            columnToAnalyze = "";
        if (promptCanvas != null) Destroy(promptCanvas);
        promptCanvas = BuildPrompt();
        UpdatePlaceholderFromColumns();
    }

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("OutlierColumnPrompt");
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
        AnchorCenter(panel, new Vector2(560, 300), Vector2.zero);
        var panelImg = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.98f);

        var title = CreateRect(panel, "Title");
        title.anchorMin = new Vector2(0f, 1f);
        title.anchorMax = new Vector2(1f, 1f);
        title.pivot = new Vector2(0.5f, 1f);
        title.sizeDelta = new Vector2(-40, 40);
        title.anchoredPosition = new Vector2(0f, -16f);
        var titleTxt = title.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Column to analyze:";
        titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center;
        titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        var inputGo = new GameObject("InputField", typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(480, 72), new Vector2(0f, 28f));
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

        var placeholder = CreateText(taRt, "Placeholder", "Enter column name...", 24, TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.7f));
        var textTxt = CreateText(taRt, "Text", columnToAnalyze, 24, TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = textTxt;
        input.placeholder = placeholder;
        input.textViewport = taRt;
        input.text = columnToAnalyze;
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

        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0f);
        statusRt.anchorMax = new Vector2(1f, 0f);
        statusRt.pivot = new Vector2(0.5f, 0f);
        statusRt.sizeDelta = new Vector2(-40, 30);
        statusRt.anchoredPosition = new Vector2(0f, 14f);
        promptStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        promptStatus.text = "";
        promptStatus.fontSize = 16;
        promptStatus.alignment = TextAlignmentOptions.Center;
        promptStatus.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(promptStatus);

        var analizarBtn = CreateButton(panel, "Analyze", "Analyze", 20);
        AnchorCenter(analizarBtn.GetComponent<RectTransform>(), new Vector2(190, 56), new Vector2(-100f, -62f));
        analizarBtn.onClick.AddListener(OnConfirm);

        var cancelarBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelarBtn.GetComponent<RectTransform>(), new Vector2(190, 56), new Vector2(100f, -62f));
        cancelarBtn.onClick.AddListener(CancelPrompt);

        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f);
        suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f);
        suggRt.sizeDelta = new Vector2(480, 0);
        suggRt.anchoredPosition = new Vector2(0f, -14f);
        suggRt.gameObject.SetActive(false);
        suggestionsContainer = suggRt;

        return canvasGo;
    }

    private void OnPromptTextChanged(string value)
    {
        RefreshSuggestions(value);
        WarnIfLowCardinality(value);
    }

    /// <summary>
    /// Tukey fences are quartiles apart, so a column with a handful of distinct
    /// values has q1 == q3, an IQR of zero and fences that collapse onto the median:
    /// every row that is not the most common value is then reported as an outlier.
    /// With a 0/1 column that means labelling 10% of the file an anomaly.
    /// </summary>
    private void WarnIfLowCardinality(string value)
    {
        if (promptStatus == null) return;
        string name = (value ?? "").Trim();
        if (name.Length == 0 || dataProcessor == null || !dataProcessor.HasData ||
            dataProcessor.NumericData == null || !dataProcessor.NumericData.ContainsKey(name))
        {
            if (promptStatus.color == VisualizerUX.WarningText) promptStatus.text = "";
            return;
        }

        int distinct = VisualizerUX.CountDistinct(dataProcessor.NumericData[name], 5);
        if (distinct > 4)
        {
            if (promptStatus.color == VisualizerUX.WarningText) promptStatus.text = "";
            return;
        }

        promptStatus.color = VisualizerUX.WarningText;
        promptStatus.text = "'" + name + "' has " + distinct + " distinct values: the IQR collapses " +
                            "and everything off the median counts as an outlier.";
    }

    private void RefreshSuggestions(string value)
    {
        ClearSuggestions();

        string query = value == null ? "" : value.Trim().ToLowerInvariant();
        if (suggestionsContainer == null || dataProcessor == null || !dataProcessor.HasData || query.Length == 0)
        {
            if (suggestionsContainer != null) suggestionsContainer.gameObject.SetActive(false);
            return;
        }

        List<string> matches = dataProcessor.Columns
            .Where(c => !string.IsNullOrEmpty(c) && c.ToLowerInvariant().Contains(query))
            .Take(5)
            .ToList();

        if (matches.Count == 0)
        {
            suggestionsContainer.gameObject.SetActive(false);
            return;
        }

        suggestionsContainer.gameObject.SetActive(true);
        suggestionsContainer.sizeDelta = new Vector2(480, matches.Count * 40);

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

    private void OnConfirm()
    {
        string col = promptInput != null ? promptInput.text.Trim() : columnToAnalyze;
        if (!dataProcessor.HasData)
        {
            ShowPromptError("No data loaded.");
            return;
        }
        if (string.IsNullOrEmpty(col) || !dataProcessor.NumericData.ContainsKey(col))
        {
            ShowPromptError("Column '" + col + "' does not exist or is not numeric.");
            return;
        }
        columnToAnalyze = col;
        ClosePrompt();
        TriggerRender();
    }

    private void ShowPromptError(string msg)
    {
        if (promptStatus != null) promptStatus.color = VisualizerUX.ErrorText;
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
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
        promptInput = null;
        promptStatus = null;
        ClearSuggestions();
        suggestionsContainer = null;
    }

    // ------------------------------------------------------------
    //  NEW: LABEL CONFIGURATION PROMPT
    // ------------------------------------------------------------

    public void ShowLabelConfigPrompt()
    {
        if (labelConfigPromptCanvas != null) Destroy(labelConfigPromptCanvas);
        labelConfigPromptCanvas = BuildLabelConfigPrompt();
        UpdateLabelConfigPlaceholder();
    }

    private GameObject BuildLabelConfigPrompt()
    {
        var canvasGo = new GameObject("OutlierLabelConfigPrompt");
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
        AnchorCenter(panel, new Vector2(640, 320), Vector2.zero);
        var panelImg = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.98f);

        var title = CreateRect(panel, "Title");
        title.anchorMin = new Vector2(0f, 1f);
        title.anchorMax = new Vector2(1f, 1f);
        title.pivot = new Vector2(0.5f, 1f);
        title.sizeDelta = new Vector2(-40, 44);
        title.anchoredPosition = new Vector2(0f, -18f);
        var titleTxt = title.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Columns to show in label:";
        titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center;
        titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        var subtitle = CreateRect(panel, "Subtitle");
        subtitle.anchorMin = new Vector2(0f, 1f);
        subtitle.anchorMax = new Vector2(1f, 1f);
        subtitle.pivot = new Vector2(0.5f, 1f);
        subtitle.sizeDelta = new Vector2(-60, 26);
        subtitle.anchoredPosition = new Vector2(0f, -64f);
        var subtitleTxt = subtitle.gameObject.AddComponent<TextMeshProUGUI>();
        subtitleTxt.text = "Separate by commas. Empty = show only the analyzed column";
        subtitleTxt.fontSize = 16;
        subtitleTxt.alignment = TextAlignmentOptions.Center;
        subtitleTxt.color = new Color(0.75f, 0.75f, 0.8f, 1f);
        AssignDefaultFont(subtitleTxt);

        var inputGo = new GameObject("InputField", typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(560, 72), new Vector2(0f, 8f));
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

        string initialValue = labelColumns != null ? string.Join(", ", labelColumns) : "";
        var placeholder = CreateText(taRt, "Placeholder", "equipment, location, id...", 24, TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.7f));
        var textTxt = CreateText(taRt, "Text", initialValue, 24, TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = textTxt;
        input.placeholder = placeholder;
        input.textViewport = taRt;
        input.text = initialValue;
        input.onSubmit.AddListener(_ => OnLabelConfigSubmit());
        input.onValueChanged.AddListener(OnLabelConfigTextChanged);
        input.customCaretColor = true;
        input.caretColor = Color.cyan;
        input.caretWidth = 3;
        input.caretBlinkRate = 0.85f;
        labelConfigInput = input;
        labelConfigInputBg = inputBg;
        labelConfigInputBgBaseColor = inputBg.color;
        input.onSelect.AddListener(_ => OnLabelConfigFocus(true));
        input.onDeselect.AddListener(_ => OnLabelConfigFocus(false));

        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0f);
        statusRt.anchorMax = new Vector2(1f, 0f);
        statusRt.pivot = new Vector2(0.5f, 0f);
        statusRt.sizeDelta = new Vector2(-40, 30);
        statusRt.anchoredPosition = new Vector2(0f, 12f);
        labelConfigStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        labelConfigStatus.text = "";
        labelConfigStatus.fontSize = 16;
        labelConfigStatus.alignment = TextAlignmentOptions.Center;
        labelConfigStatus.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(labelConfigStatus);

        var aceptarBtn = CreateButton(panel, "Confirm", "Confirm", 20);
        AnchorCenter(aceptarBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(-110f, -78f));
        aceptarBtn.onClick.AddListener(OnLabelConfigConfirm);

        var cancelarBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelarBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(110f, -78f));
        cancelarBtn.onClick.AddListener(OnLabelConfigCancel);

        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f);
        suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f);
        suggRt.sizeDelta = new Vector2(560, 0);
        suggRt.anchoredPosition = new Vector2(0f, -30f);
        suggRt.gameObject.SetActive(false);
        labelConfigSuggestionsContainer = suggRt;

        return canvasGo;
    }

    private void OnLabelConfigTextChanged(string value) =>
        SuggestionUtils.OnInputChanged(labelConfigInput, ref labelConfigPendingComma, ref labelConfigCommaBase, ref labelConfigSuppressChange, value, RefreshLabelConfigSuggestions);

    private void RefreshLabelConfigSuggestions(string value)
    {
        ClearLabelConfigSuggestions();

        string term = SuggestionUtils.GetCurrentTerm(value, out _).Trim().ToLowerInvariant();
        if (labelConfigSuggestionsContainer == null || dataProcessor == null || !dataProcessor.HasData || term.Length == 0)
        {
            if (labelConfigSuggestionsContainer != null) labelConfigSuggestionsContainer.gameObject.SetActive(false);
            return;
        }

        var yaEscritas = new HashSet<string>(
            value.Split(',').Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0));

        List<string> matches = dataProcessor.Columns
            .Where(c => !string.IsNullOrEmpty(c)
                     && c.ToLowerInvariant().Contains(term)
                     && !yaEscritas.Contains(c.ToLowerInvariant()))
            .Take(5)
            .ToList();

        if (matches.Count == 0)
        {
            labelConfigSuggestionsContainer.gameObject.SetActive(false);
            return;
        }

        labelConfigSuggestionsContainer.gameObject.SetActive(true);
        labelConfigSuggestionsContainer.sizeDelta = new Vector2(560, matches.Count * 40);

        for (int i = 0; i < matches.Count; i++)
        {
            Button btn = CreateButton(labelConfigSuggestionsContainer, "Suggestion", matches[i], 18);
            btn.transition = Selectable.Transition.None;
            RectTransform btnRt = btn.GetComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0f, 1f);
            btnRt.anchorMax = new Vector2(1f, 1f);
            btnRt.pivot = new Vector2(0.5f, 1f);
            btnRt.sizeDelta = new Vector2(0f, 40f);
            btnRt.anchoredPosition = new Vector2(0f, -i * 40f);
            var img = btn.GetComponent<UnityEngine.UI.Image>();
            img.color = SuggestionNormalColor;
            string captured = matches[i];
            btn.onClick.AddListener(() => ApplyLabelConfigSuggestion(captured));

            var hover = btn.gameObject.AddComponent<SuggestionHover>();
            int idx = i;
            hover.index = idx;
            hover.onHover = (selectedIdx) => { labelConfigSelectedSuggestion = selectedIdx; UpdateLabelConfigSuggestionHighlight(); };

            labelConfigSuggestionButtons.Add(btn.gameObject);
            labelConfigSuggestionImages.Add(img);
        }

        labelConfigCurrentSuggestions.Clear();
        labelConfigCurrentSuggestions.AddRange(matches);
        labelConfigSelectedSuggestion = -1;
        UpdateLabelConfigSuggestionHighlight();
    }

    private void UpdateLabelConfigPlaceholder()
    {
        if (labelConfigInput == null || labelConfigInput.placeholder == null || dataProcessor == null || !dataProcessor.HasData) return;
        labelConfigDefaultPlaceholderText = (labelConfigInput.placeholder as TextMeshProUGUI).text;
        var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
        if (cols.Count > 0)
            (labelConfigInput.placeholder as TextMeshProUGUI).text = string.Join(", ", cols);
    }

    private void MoveLabelConfigSuggestionSelection(int delta)
    {
        if (labelConfigCurrentSuggestions.Count == 0) return;
        int newIndex = labelConfigSelectedSuggestion + delta;
        if (newIndex < 0) newIndex = labelConfigCurrentSuggestions.Count - 1;
        if (newIndex >= labelConfigCurrentSuggestions.Count) newIndex = 0;
        labelConfigSelectedSuggestion = newIndex;
        UpdateLabelConfigSuggestionHighlight();
    }

    private void UpdateLabelConfigSuggestionHighlight()
    {
        for (int i = 0; i < labelConfigSuggestionImages.Count; i++)
        {
            if (labelConfigSuggestionImages[i] != null)
            {
                labelConfigSuggestionImages[i].color = i == labelConfigSelectedSuggestion ? SuggestionSelectedColor : SuggestionNormalColor;
            }
        }
    }

    private void OnLabelConfigSubmit()
    {
        if (labelConfigCurrentSuggestions.Count > 0 && labelConfigSelectedSuggestion >= 0 && labelConfigSelectedSuggestion < labelConfigCurrentSuggestions.Count)
        {
            ApplyLabelConfigSuggestion(labelConfigCurrentSuggestions[labelConfigSelectedSuggestion]);
            return;
        }
        OnLabelConfigConfirm();
    }

    private void ApplyLabelConfigSuggestion(string col)
    {
        if (labelConfigInput != null)
        {
            SuggestionUtils.ApplySuggestion(labelConfigInput, col, out labelConfigPendingComma, out labelConfigCommaBase);
            labelConfigReactivate = true;
        }
        ClearLabelConfigSuggestions();
    }

    private void ClearLabelConfigSuggestions()
    {
        foreach (GameObject go in labelConfigSuggestionButtons)
        {
            if (go != null) Destroy(go);
        }
        labelConfigSuggestionButtons.Clear();
        labelConfigSuggestionImages.Clear();
        labelConfigCurrentSuggestions.Clear();
        labelConfigSelectedSuggestion = -1;
        if (labelConfigSuggestionsContainer != null) labelConfigSuggestionsContainer.gameObject.SetActive(false);
    }

    private void OnLabelConfigFocus(bool focused)
    {
        if (labelConfigInputBg == null) return;
        labelConfigInputBg.color = focused ? FocusedFieldColor : labelConfigInputBgBaseColor;
        if (labelConfigInput == null || labelConfigInput.placeholder == null) return;
        else if (string.IsNullOrEmpty(labelConfigInput.text))
        {
            var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
            if (cols.Count > 0)
                (labelConfigInput.placeholder as TextMeshProUGUI).text = string.Join(", ", cols);
        }
    }

    private void OnLabelConfigConfirm()
    {
        string raw = labelConfigInput != null ? labelConfigInput.text : "";
        var nombres = raw.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        foreach (string col in nombres)
        {
            if (!dataProcessor.Columns.Contains(col))
            {
                ShowLabelConfigError("Column '" + col + "' does not exist.");
                return;
            }
        }

        labelColumns = nombres.ToArray();
        CloseLabelConfigPrompt();
        RefreshOutlierLabels();
    }

    private void OnLabelConfigCancel()
    {
        CloseLabelConfigPrompt();
    }

    private void TriggerRender()
    {
        renderPending = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked)
        {
            renderPending = false;
            Render();
        }
    }

    private void CloseLabelConfigPrompt()
    {
        if (labelConfigPromptCanvas != null)
        {
            Destroy(labelConfigPromptCanvas);
            labelConfigPromptCanvas = null;
        }
        labelConfigInput = null;
        labelConfigStatus = null;
        ClearLabelConfigSuggestions();
        labelConfigSuggestionsContainer = null;
    }

    private void ShowLabelConfigError(string msg)
    {
        if (labelConfigStatus != null) labelConfigStatus.text = msg;
        else Debug.LogError(msg);
    }

    // ------------------------------------------------------------
    //  RENDER AND OUTLIER LOGIC (no relevant changes)
    // ------------------------------------------------------------

    public void Render()
    {
        Clear();

        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnToAnalyze) || !dataProcessor.NumericData.ContainsKey(columnToAnalyze))
        {
            Debug.LogError("No data or column '" + columnToAnalyze + "' is not numeric.");
            return;
        }

        double[] values = dataProcessor.NumericData[columnToAnalyze];
        if (values == null || values.Length == 0) { Debug.LogWarning("Columna vacía, abortando render."); return; }
        List<int> outliers = GetOutlierIndices(values, out double upper, out double lower);
        var outlierSet = new HashSet<int>(outliers);

        // Isolation Forest rows: anomalous in the COMBINATION of every numeric
        // column, so they are not outliers of the column on screen and must not
        // join outlierSet -- that set drives the red colour, the 1.9x size and the
        // outlier count in the header, and merging would misreport all three.
        var ifSet = new HashSet<int>();
        if (dataProcessor.useIsolationForest)
        {
            foreach (int r in dataProcessor.IsolationForestOutlierRows)
                if (r >= 0 && r < values.Length) ifSet.Add(r);
        }
        int ifTotal = ifSet.Count;

        // Every outlier is always rendered; the normal points are subsampled
        // evenly once the row count passes maxRenderPoints. Rendering all of them
        // meant a 100k-row file built 100k instanced points AND a UI GameObject per
        // outlier, and FindNearestPointOnScreen then walked every one of them, with
        // a WorldToScreenPoint each, on every single frame.
        List<int> renderIndices = BuildRenderIndices(values.Length, outlierSet, ifSet, out int ifShown);
        int n = renderIndices.Count;
        bool subsampled = n < values.Length;
        if (subsampled)
        {
            Debug.Log("[Outlier] " + values.Length + " rows: showing all " + outliers.Count +
                      " outliers plus an even sample of the rest (" + n + " points).");
        }

        float aspect = Mathf.Max(0.2f, gridAspect);
        int cols = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(n * aspect)));
        int rows = Mathf.Max(1, Mathf.CeilToInt((float)n / cols));

        float areaScale = Mathf.Sqrt((float)n / Mathf.Max(1f, gridReferenceCount));
        areaScale = Mathf.Clamp(areaScale, 1f, Mathf.Max(1f, gridMaxGrow));
        float effectiveFootprint = footprint * areaScale;
        float spacing = effectiveFootprint / Mathf.Max(cols, rows);
        lastSpacing = spacing;
        lastGridWidth = (cols - 1) * spacing;
        lastGridDepth = (rows - 1) * spacing;

        if (gridFloorDrawer != null)
        {
            gridFloorDrawer.Redraw(lastGridWidth, lastGridDepth);
        }

        double minData = values.Min();
        double maxData = values.Max();
        float lowerF = (float)lower;
        float upperF = (float)upper;

        // The vertical axis is split: the middle stretch is the linear scale between
        // the IQR fences, and each tail gets its own compressed band so a single
        // extreme value cannot flatten everything else.
        //
        // Only the HIGH tail used to get a band. Low outliers were detected (both
        // fences are tested) and drawn in the outlier colour at 1.9x size, but placed
        // inside the normal scale, which then stretched down to reach them -- so one
        // low extreme squashed the whole distribution, which is the exact problem the
        // high band exists to avoid. Both tails are handled the same way now.
        bool hasHigh = maxData > upper + 1e-9;
        bool hasLow  = minData < lower - 1e-9;
        float tailFrac = Mathf.Clamp(tailBandFraction, 0.05f, 0.35f);
        float bandBottom = hasLow  ? height * tailFrac : 0f;
        float bandTop    = hasHigh ? height * (1f - tailFrac) : height;
        float highSpan = hasHigh ? (float)(maxData - upper) : 1f;
        float lowSpan  = hasLow  ? (float)(lower - minData) : 1f;

        // Height mapping. The bands alone do not decide how the picture reads: on a
        // skewed column the fences sit far from the bulk and the tail is dominated by
        // one extreme, so a plain linear map inside each band stacks every normal ball
        // on one line and every outlier on another -- "todas o abajo o arriba". Two
        // corrections, both taken from this file's own numbers:
        //   * the middle stretch spans the range the in-fence values really occupy,
        //     not the fence range, so no height is spent on empty scale;
        //   * each band blends that linear map with a rank map, which gives equal-sized
        //     groups of rows equal vertical spacing whatever the shape of the column.
        // verticalSpread = 0 restores the pure value scale.
        float spread = Mathf.Clamp01(verticalSpread);
        const float seamInset = 0.08f;
        var normalVals = new List<float>(n);
        var highVals = new List<float>();
        var lowVals = new List<float>();
        for (int i = 0; i < n; i++)
        {
            float v = (float)values[renderIndices[i]];
            if (hasHigh && v > upperF) highVals.Add(v);
            else if (hasLow && v < lowerF) lowVals.Add(v);
            else normalVals.Add(v);
        }
        float[] normalSorted = normalVals.ToArray();
        float[] highSorted = highVals.ToArray();
        float[] lowSorted = lowVals.ToArray();
        System.Array.Sort(normalSorted);
        System.Array.Sort(highSorted);
        System.Array.Sort(lowSorted);

        // Real extent of the in-fence values, falling back to the fences when the
        // sample happens to hold none of them.
        float normalMin = normalSorted.Length > 0 ? normalSorted[0] : (hasLow ? lowerF : (float)minData);
        float normalMax = normalSorted.Length > 0 ? normalSorted[normalSorted.Length - 1] : upperF;
        float rangoNormal = normalMax - normalMin;

        points.Clear();
        matrices.Clear();
        colors.Clear();
        outlierIndices.Clear();
        normalBuckets.Clear();
        bucketColors.Clear();
        int buckets = Mathf.Max(1, instancedColorBuckets);
        for (int b = 0; b < buckets; b++) normalBuckets.Add(new List<int>());

        for (int i = 0; i < n; i++)
        {
            int origI = renderIndices[i];
            int row = i / cols;
            int col = i % cols;

            float valor = (float)values[origI];
            float altura;
            float normalizado;
            if (hasHigh && valor > upperF)
            {
                float lin = highSpan > 1e-6f ? (valor - upperF) / highSpan : 0f;
                // Inset from the seam: under rank spread the smallest outlier always
                // lands at t=0, which would sit it on top of the tallest normal ball.
                float t = seamInset + (1f - seamInset) * SpreadT(highSorted, valor, lin, spread);
                altura = bandTop + t * (height - bandTop);
                normalizado = 1f;
            }
            else if (hasLow && valor < lowerF)
            {
                float lin = lowSpan > 1e-6f ? (lowerF - valor) / lowSpan : 0f;
                float t = SpreadT(lowSorted, valor, 1f - lin, spread);
                altura = bandBottom * t * (1f - seamInset);
                normalizado = 0f;
            }
            else
            {
                float vc = Mathf.Clamp(valor, normalMin, normalMax);
                float lin = rangoNormal > 1e-9f ? (vc - normalMin) / rangoNormal : 0.5f;
                normalizado = SpreadT(normalSorted, vc, lin, spread);
                altura = bandBottom + normalizado * (bandTop - bandBottom);
            }

            bool esOutlier = outlierSet.Contains(origI);
            bool esIF = ifSet.Contains(origI);
            float diametro = spacing * sphereScale;
            // A row that is both keeps the larger univariate size and takes the
            // purple, so the rarer fact is the one the colour tells.
            if (esOutlier) diametro *= 1.9f;
            else if (esIF) diametro *= 1.3f;

            Vector3 posicion = new Vector3(
                (col - (cols - 1) * 0.5f) * spacing,
                altura + diametro * 0.5f,
                (row - (rows - 1) * 0.5f) * spacing
            );

            Color colorFinal = esIF
                ? colorIsolationForest
                : esOutlier
                    ? colorOutlier
                    : Color.Lerp(colorNormalLow, colorNormalHigh, normalizado);

            float delay = n > 1 ? (i / (float)(n - 1)) * 0.45f : 0f;
            points.Add(new InstancedPoint
            {
                targetPos = posicion,
                currentPos = animCenter,
                animStartPos = animCenter,
                targetDiameter = diametro,
                currentDiameter = 0f,
                animStartDiameter = 0f,
                fullPos = posicion,
                fullDiameter = diametro,
                baseColor = colorFinal,
                baseEmission = esOutlier || esIF ? colorFinal * 1.5f : Color.black,
                isOutlier = esOutlier || esIF,
                rowIndex = origI,
                animDelay = delay
            });
            int pi = points.Count - 1;
            colors.Add(new Vector4(colorFinal.r, colorFinal.g, colorFinal.b, colorFinal.a));

            // IF points go here too, not into normalBuckets: the buckets are drawn
            // with one averaged colour per bucket (see RebuildInstanceMatrices), so
            // a purple sphere dropped in with the normal cloud would have its colour
            // averaged away. This list is drawn per point, and it is also what the
            // "Only outliers" grid and the hover picking walk.
            if (esOutlier || esIF)
            {
                outlierIndices.Add(pi);
            }
            else
            {
                int bucket = Mathf.Clamp(Mathf.FloorToInt(normalizado * buckets), 0, buckets - 1);
                normalBuckets[bucket].Add(pi);
            }
        }

        for (int b = 0; b < buckets; b++)
        {
            Color acc = Color.black;
            int cnt = 0;
            foreach (int pi in normalBuckets[b])
            {
                Vector4 v = colors[pi];
                acc += new Color(v.x, v.y, v.z, v.w);
                cnt++;
            }
            bucketColors.Add(cnt > 0 ? acc / cnt : Color.clear);
        }

        // Header. CreateTitleLabel and its whole update path existed and were never
        // called once, so this view was the only one that named neither its column
        // nor its numbers: how many outliers, where the fences fell and whether the
        // cloud was subsampled all went to Debug.Log, which the person using the app
        // never sees. The IQR note matters most when it is zero, because then the
        // fences sit on the median and everything else is "an outlier".
        bool normalized = dataProcessor != null && dataProcessor.normalizeData;
        double iqrWidth = upper - lower;
        string fences = iqrWidth > 1e-12
            ? "fences " + VisualizerUX.FormatSmart(lower, normalized) + " to " + VisualizerUX.FormatSmart(upper, normalized)
            : "IQR = 0: fences collapsed onto the median, every other value counts as an outlier";
        // The split axis has to be stated. Without it the picture reads as one linear
        // scale, and the tail bands compress a range that can be orders of magnitude
        // wider than the middle stretch.
        string axisNote;
        if (hasHigh && hasLow) axisNote = " | split axis: the top and bottom bands hold the tails, each on its own compressed scale";
        else if (hasHigh)      axisNote = " | split axis: the top band holds values above the upper fence, on its own compressed scale";
        else if (hasLow)       axisNote = " | split axis: the bottom band holds values below the lower fence, on its own compressed scale";
        else                   axisNote = " | single axis";
        // The heights are only a value scale when verticalSpread is 0; past that they
        // are pulled towards rank order to keep a skewed column readable, and the label
        // has to say so or the spacing reads as a difference in value.
        if (spread > 0.01f)
        {
            axisNote += spread >= 0.99f
                ? " | heights follow rank order, not value distance"
                : " | heights " + Mathf.RoundToInt(spread * 100f) + "% pulled towards rank order, so compare positions, not gaps";
        }
        CreateTitleLabel(
            columnToAnalyze + " | N=" + values.Length + " | " + outliers.Count + " outliers ("
            + VisualizerUX.Pct(outliers.Count, values.Length) + ") | " + fences + axisNote
            + " | grid position = row order, not a value"
            + (subsampled ? " | showing every outlier plus a sample of " + n + " points" : "")
            + (ifTotal > 0
                ? " | " + ifShown + " of " + ifTotal + " rows anomalous in full column combination (IF)"
                : ""),
            new Vector3(0f, height + 0.35f, -lastGridDepth * 0.5f - 0.2f));

        // Ticks at the two seams, so the change of scale has a place on the axis.
        float tickX = -lastGridWidth * 0.5f - spacing;
        if (hasHigh)
            CreateTitleLabel("scale changes here — " + VisualizerUX.FormatSmart(upper, normalized) + " (upper fence)",
                new Vector3(tickX, bandTop, -lastGridDepth * 0.5f));
        if (hasLow)
            CreateTitleLabel("scale changes here — " + VisualizerUX.FormatSmart(lower, normalized) + " (lower fence)",
                new Vector3(tickX, bandBottom, -lastGridDepth * 0.5f));

        EnsureInstancedResources();
        RebuildInstanceMatrices();
        isAnimating = true;
        animElapsed = 0f;
        animMaxDelay = n > 1 ? 0.45f : 0f;
        fadeLevel = 1f;
        hoveredPointIndex = -1;
        CreateControlsCanvas();
        if (showOnlyOutliers) ApplyOutlierFilter();
        CreateQualityToggle();
        SetVisualizationVisibility(unifiedTrackable == null || unifiedTrackable.IsTracked);
    }

    // Position of a value inside its band: the linear value scale blended towards the
    // rank scale by 'spread'. Ties share the centre of their group, so repeated values
    // stay on one line instead of being fanned out by their row order. Falls back to
    // the linear position when the band holds fewer than two points.
    private static float SpreadT(float[] sorted, float value, float linear, float spread)
    {
        linear = Mathf.Clamp01(linear);
        if (spread <= 0f || sorted == null || sorted.Length < 2) return linear;

        int lo = 0, hi = sorted.Length;
        while (lo < hi) { int m = (lo + hi) >> 1; if (sorted[m] < value) lo = m + 1; else hi = m; }
        int first = lo;
        hi = sorted.Length;
        while (lo < hi) { int m = (lo + hi) >> 1; if (sorted[m] <= value) lo = m + 1; else hi = m; }
        int last = lo - 1;
        if (last < first) last = first;

        float rank = Mathf.Clamp01((first + last) * 0.5f / (sorted.Length - 1));
        return Mathf.Lerp(linear, rank, Mathf.Clamp01(spread));
    }

    public bool TryRerenderCurrentColumn()
    {
        if (dataProcessor != null && dataProcessor.HasData && !string.IsNullOrEmpty(columnToAnalyze) && dataProcessor.NumericData.ContainsKey(columnToAnalyze))
        {
            TriggerRender();
            return true;
        }
        return false;
    }

    private void ApplyOutlierFilter()
    {
        StartFilterTransition(showOnlyOutliers);
    }

    private void StartFilterTransition(bool onlyOutliers)
    {
        if (points.Count == 0) return;
        int n = points.Count;
        int k = outlierIndices.Count;
        float aspect = Mathf.Max(0.2f, gridAspect);
        int colsF = k > 0 ? Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(k * aspect))) : 1;
        int rowsF = k > 0 ? Mathf.Max(1, Mathf.CeilToInt((float)k / colsF)) : 1;

        // The focus grid holds only the outliers, so nearly the whole floor the full
        // cloud used is free. The spacing used to be derived from the sphere diameter
        // alone and the growth capped at 2x, which on any real file left a small dense
        // clump in the middle of an empty floor: the balls stayed a fraction of a grid
        // step wide, sat at the bare minimum clearance and read as one mass. Size the
        // grid from the room actually available instead and grow the spheres into it,
        // capped so a handful of outliers do not become giant globes.
        float maxDia = 0f;
        for (int j = 0; j < outlierIndices.Count; j++)
            maxDia = Mathf.Max(maxDia, points[outlierIndices[j]].fullDiameter);
        if (maxDia <= 1e-6f) maxDia = lastSpacing * sphereScale;

        float gap = Mathf.Max(1f, focusGridGap);
        float maxBoost = Mathf.Max(1f, focusMaxBoost);
        float maxSpread = Mathf.Max(gap, focusMaxSpread);
        // Room per grid step, measured on the floor the full cloud occupied. The focus
        // grid never has more columns or rows than that one, so this is never tighter
        // than the original spacing.
        float availX = colsF > 1 ? lastGridWidth / (colsF - 1) : Mathf.Max(lastGridWidth, lastSpacing);
        float availZ = rowsF > 1 ? lastGridDepth / (rowsF - 1) : Mathf.Max(lastGridDepth, lastSpacing);
        float avail = Mathf.Max(lastSpacing, Mathf.Min(availX, availZ));
        float boost = Mathf.Clamp(avail / (maxDia * gap), 1f, maxBoost);
        // The ratio alone is not enough: with only a handful of outliers the room per
        // grid step is most of the floor, so every one of them hit the boost cap and a
        // few balls filled the whole scene. Cap the diameter against the floor itself
        // as well, so the grid reads as points on a plane and not as a pile of globes.
        float floorSide = Mathf.Min(Mathf.Max(lastGridWidth, lastSpacing),
                                    Mathf.Max(lastGridDepth, lastSpacing));
        float diaCeiling = floorSide * Mathf.Max(0.01f, focusMaxDiameterFraction);
        if (maxDia * boost > diaCeiling) boost = Mathf.Max(1f, diaCeiling / maxDia);
        float grownDia = maxDia * boost;
        // Clearance floor first, so neighbours can never intersect; the upper bound
        // stops a couple of outliers from being flung to opposite ends of the floor.
        float spacing = Mathf.Clamp(avail, grownDia * gap, grownDia * maxSpread);

        var focusPos = new Dictionary<int, Vector3>();
        var focusDia = new Dictionary<int, float>();
        var focusOrder = new Dictionary<int, int>();
        for (int j = 0; j < outlierIndices.Count; j++)
        {
            int pi = outlierIndices[j];
            InstancedPoint op = points[pi];
            int row = j / colsF;
            int col = j % colsF;
            float baseHeight = op.fullPos.y - op.fullDiameter * 0.5f;
            float nd = op.fullDiameter * boost;
            Vector3 np = new Vector3(
                (col - (colsF - 1) * 0.5f) * spacing,
                baseHeight + nd * 0.5f,
                (row - (rowsF - 1) * 0.5f) * spacing
            );
            focusPos[pi] = np;
            focusDia[pi] = nd;
            focusOrder[pi] = j;
        }
        for (int i = 0; i < points.Count; i++)
        {
            InstancedPoint p = points[i];
            p.animStartPos = p.currentPos;
            p.animStartDiameter = p.currentDiameter;
            if (p.isOutlier)
            {
                if (onlyOutliers && focusPos.TryGetValue(i, out Vector3 fp))
                {
                    p.targetPos = fp;
                    p.targetDiameter = focusDia[i];
                }
                else
                {
                    p.targetPos = p.fullPos;
                    p.targetDiameter = p.fullDiameter;
                }
                int j = focusOrder.TryGetValue(i, out int oj) ? oj : -1;
                if (onlyOutliers)
                    p.animDelay = 0.15f + (j >= 0 && k > 1 ? (j / (float)(k - 1)) * 0.3f : 0f);
                else
                    p.animDelay = (j >= 0 && k > 1 ? (j / (float)(k - 1)) * 0.15f : 0f);
            }
            else
            {
                if (onlyOutliers)
                {
                    p.targetPos = animCenter;
                    p.targetDiameter = 0f;
                    p.animDelay = (n > 1 ? (i / (float)(n - 1)) * 0.25f : 0f);
                }
                else
                {
                    p.targetPos = p.fullPos;
                    p.targetDiameter = p.fullDiameter;
                    p.animDelay = 0.2f + (n > 1 ? (i / (float)(n - 1)) * 0.35f : 0f);
                }
            }
            points[i] = p;
        }
        animElapsed = 0f;
        animMaxDelay = 0.55f;
        isAnimating = true;
        RebuildInstanceMatrices();
    }

    // ------------------------------------------------------------
    //  GPU INSTANCING (no per-point GameObjects)
    // ------------------------------------------------------------

    private void EnsureInstancedResources()
    {
        if (instancedMesh == null && spherePrefab != null)
        {
            var mf = spherePrefab.GetComponent<MeshFilter>();
            if (mf != null) instancedMesh = mf.sharedMesh;
        }
        if (instancedNormalMat == null)
        {
            Material baseMat = null;
            if (spherePrefab != null)
            {
                var r = spherePrefab.GetComponent<Renderer>();
                if (r != null) baseMat = r.sharedMaterial;
            }
            if (baseMat != null) instancedNormalMat = new Material(baseMat);
            else
            {
                Shader s = Shader.Find("Universal Render Pipeline/Lit");
                if (s == null) s = Shader.Find("Standard");
                if (s == null) return;
                instancedNormalMat = new Material(s);
            }
            instancedNormalMat.enableInstancing = true;
        }
        if (instancedHoveredNormalMat == null)
        {
            instancedHoveredNormalMat = new Material(instancedNormalMat);
            instancedHoveredNormalMat.enableInstancing = true;
        }
        if (instancedOutlierMat == null)
        {
            instancedOutlierMat = new Material(instancedNormalMat);
            instancedOutlierMat.enableInstancing = true;
            instancedOutlierMat.color = colorOutlier;
            if (instancedOutlierMat.HasProperty("_EmissionColor"))
            {
                instancedOutlierMat.EnableKeyword("_EMISSION");
                instancedOutlierMat.SetColor("_EmissionColor", colorOutlier * 1.5f);
            }
        }
        if (instancedDimmedMat == null)
        {
            instancedDimmedMat = new Material(instancedNormalMat);
            instancedDimmedMat.SetFloat("_Surface", 1); // 1 = Transparent
            instancedDimmedMat.SetFloat("_Blend", 0); // 0 = Alpha
            instancedDimmedMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            instancedDimmedMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            instancedDimmedMat.SetFloat("_ZWrite", 0);
            instancedDimmedMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            instancedDimmedMat.DisableKeyword("_EMISSION");
            if (instancedDimmedMat.HasProperty("_EmissionColor"))
                instancedDimmedMat.SetColor("_EmissionColor", Color.black);
            instancedDimmedMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            instancedDimmedMat.color = hoverDimColor;
            instancedDimmedMat.enableInstancing = true;
        }
    }

    private void RebuildInstanceMatrices()
    {
        matrices.Clear();
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i];
            matrices.Add(Matrix4x4.TRS(p.currentPos, Quaternion.identity, Vector3.one * Mathf.Max(0.0001f, p.currentDiameter)));
        }
    }

    private void RebuildInstanceColors()
    {
        colors.Clear();
        for (int i = 0; i < points.Count; i++)
        {
            Color c = points[i].baseColor;
            colors.Add(new Vector4(c.r, c.g, c.b, c.a));
        }
    }

    private void DrawInstanced()
    {
        if (!instancesVisible || points.Count == 0 || matrices.Count != points.Count) return;
        if (unifiedTrackable != null && !unifiedTrackable.IsTracked) return;
        EnsureInstancedResources();
        if (instancedMesh == null || instancedNormalMat == null || instancedOutlierMat == null || instancedDimmedMat == null) return;

        Matrix4x4 root = transform.localToWorldMatrix;

        // When any sphere is hovered:
        if (hoveredPointIndex >= 0 && hoveredPointIndex < points.Count)
        {
            InstancedPoint hoveredPoint = points[hoveredPointIndex];

            // 1. Draw the single hovered sphere in full original color and full opacity
            batchArray[0] = root * matrices[hoveredPointIndex];
            if (hoveredPoint.isOutlier)
            {
                Graphics.DrawMeshInstanced(instancedMesh, 0, instancedOutlierMat, batchArray, 1);
            }
            else
            {
                if (instancedHoveredNormalMat != null)
                {
                    if (hoverProperties == null) hoverProperties = new MaterialPropertyBlock();
                    hoverProperties.Clear();
                    SetInstancedColor(hoverProperties, instancedHoveredNormalMat, hoveredPoint.baseColor);
                    Graphics.DrawMeshInstanced(instancedMesh, 0, instancedHoveredNormalMat, batchArray, 1, hoverProperties);
                }
            }

            // 2. Draw all other spheres in pale grey, semi-transparent material
            instancedDimmedMat.color = hoverDimColor;
            int bi = 0;
            for (int i = 0; i < points.Count; i++)
            {
                if (i == hoveredPointIndex) continue;
                if (showOnlyOutliers && !isAnimating && !points[i].isOutlier) continue;

                batchArray[bi++] = root * matrices[i];
                if (bi == 1023)
                {
                    Graphics.DrawMeshInstanced(instancedMesh, 0, instancedDimmedMat, batchArray, bi);
                    bi = 0;
                }
            }
            if (bi > 0)
            {
                Graphics.DrawMeshInstanced(instancedMesh, 0, instancedDimmedMat, batchArray, bi);
            }

            return;
        }

        // Default state (no sphere hovered):
        // All outliers in one red batch (emission on).
        int oi = 0;
        for (int k = 0; k < outlierIndices.Count; k++)
        {
            batchArray[oi++] = root * matrices[outlierIndices[k]];
            if (oi == 1023) { Graphics.DrawMeshInstanced(instancedMesh, 0, instancedOutlierMat, batchArray, oi); oi = 0; }
        }
        if (oi > 0) Graphics.DrawMeshInstanced(instancedMesh, 0, instancedOutlierMat, batchArray, oi);

        // Normals in gradient buckets (skipped when showing only outliers, but kept while the filter animation runs so they shrink out instead of popping).
        //
        // The colour goes through a MaterialPropertyBlock, NOT through
        // instancedNormalMat.color. DrawMeshInstanced does not snapshot material
        // state: the material is read at render time, so mutating .color between
        // batches made every bucket render with the LAST colour assigned and the
        // blue-to-green gradient collapsed into one flat tone.
        if (showOnlyOutliers && !isAnimating) return;
        if (bucketProperties == null) bucketProperties = new MaterialPropertyBlock();
        for (int b = 0; b < normalBuckets.Count && b < bucketColors.Count; b++)
        {
            var bucket = normalBuckets[b];
            if (bucket.Count == 0) continue;
            Color bc = bucketColors[b] * Mathf.Max(0f, fadeLevel);
            bc.a = 1f;
            bucketProperties.Clear();
            SetInstancedColor(bucketProperties, instancedNormalMat, bc);
            int ci = 0;
            for (int k = 0; k < bucket.Count; k++)
            {
                batchArray[ci++] = root * matrices[bucket[k]];
                if (ci == 1023) { Graphics.DrawMeshInstanced(instancedMesh, 0, instancedNormalMat, batchArray, ci, bucketProperties); ci = 0; }
            }
            if (ci > 0) Graphics.DrawMeshInstanced(instancedMesh, 0, instancedNormalMat, batchArray, ci, bucketProperties);
        }
    }

    /// <summary>
    /// Writes a colour into the property block under whichever name the material's
    /// shader uses (URP Lit exposes _BaseColor, the built-in pipeline _Color).
    /// </summary>
    private static void SetInstancedColor(MaterialPropertyBlock block, Material material, Color color)
    {
        if (block == null) return;
        bool wrote = false;
        if (material != null)
        {
            if (material.HasProperty(BaseColorId)) { block.SetColor(BaseColorId, color); wrote = true; }
            if (material.HasProperty(ColorId)) { block.SetColor(ColorId, color); wrote = true; }
        }
        if (!wrote) block.SetColor(BaseColorId, color);
    }

    private void CreateControlsCanvas()
    {
        if (controlsCanvas != null) return;

        controlsCanvas = new GameObject("OutlierControls");
        var canvas = controlsCanvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;

        var scaler = controlsCanvas.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        controlsCanvas.AddComponent<GraphicRaycaster>();

        var toggleRow = new GameObject("OutliersOnlyRow");
        toggleRow.transform.SetParent(controlsCanvas.transform, false);
        var rowRT = toggleRow.AddComponent<RectTransform>();
        rowRT.anchorMin = new Vector2(1f, 0f);
        rowRT.anchorMax = new Vector2(1f, 0f);
        rowRT.pivot = new Vector2(1f, 0f);
        rowRT.anchoredPosition = new Vector2(-20f, 108f);
        rowRT.sizeDelta = new Vector2(300f, 42f);
        var rowImg = toggleRow.AddComponent<UnityEngine.UI.Image>();
        rowImg.color = new Color(0.12f, 0.12f, 0.17f, 0.92f);
        rowImg.raycastTarget = true;

        var tgGO = new GameObject("Toggle");
        tgGO.transform.SetParent(toggleRow.transform, false);
        var tgRT = tgGO.AddComponent<RectTransform>();
        tgRT.anchorMin = new Vector2(0f, 0.5f);
        tgRT.anchorMax = new Vector2(0f, 0.5f);
        tgRT.pivot = new Vector2(0f, 0.5f);
        tgRT.anchoredPosition = new Vector2(14f, 0f);
        tgRT.sizeDelta = new Vector2(32f, 32f);
        var bg = tgGO.AddComponent<UnityEngine.UI.Image>();
        bg.color = new Color(0.9f, 0.9f, 0.9f, 1f);
        var chkGO = new GameObject("Checkmark");
        chkGO.transform.SetParent(tgGO.transform, false);
        var chkRT = chkGO.AddComponent<RectTransform>();
        chkRT.anchorMin = Vector2.zero;
        chkRT.anchorMax = Vector2.one;
        chkRT.sizeDelta = Vector2.zero;
        chkRT.anchoredPosition = Vector2.zero;
        var chk = chkGO.AddComponent<UnityEngine.UI.Image>();
        chk.color = Color.green;
        var toggle = tgGO.AddComponent<Toggle>();
        toggle.targetGraphic = bg;
        toggle.graphic = chk;
        toggle.isOn = showOnlyOutliers;
        var lblGO = new GameObject("Label");
        lblGO.transform.SetParent(toggleRow.transform, false);
        var lblRT = lblGO.AddComponent<RectTransform>();
        lblRT.anchorMin = new Vector2(0f, 0f);
        lblRT.anchorMax = new Vector2(1f, 1f);
        lblRT.pivot = new Vector2(0f, 0.5f);
        lblRT.anchoredPosition = new Vector2(52f, 0f);
        lblRT.sizeDelta = new Vector2(-58f, 0f);
        var lbl = lblGO.AddComponent<TextMeshProUGUI>();
        lbl.text = "Only outliers";
        lbl.fontSize = 20;
        lbl.alignment = TextAlignmentOptions.Left;
        lbl.color = Color.white;
        lbl.raycastTarget = false;
        AssignDefaultFont(lbl);
        outliersOnlyToggle = toggle;
        toggle.onValueChanged.AddListener(v => { showOnlyOutliers = v; ApplyOutlierFilter(); });

        var btnGO = new GameObject("ConfigBtn");
        btnGO.transform.SetParent(controlsCanvas.transform, false);
        var btnRT = btnGO.AddComponent<RectTransform>();
        btnRT.anchorMin = new Vector2(1f, 0f);
        btnRT.anchorMax = new Vector2(1f, 0f);
        btnRT.pivot = new Vector2(1f, 0f);
        btnRT.anchoredPosition = new Vector2(-20f, 20f);
        btnRT.sizeDelta = new Vector2(300f, 78f);

        var img = btnGO.AddComponent<UnityEngine.UI.Image>();
        img.color = new Color(0.25f, 0.42f, 1f, 1f);
        var btn = btnGO.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.ColorTint;
        ColorBlock cb = btn.colors;
        cb.colorMultiplier = 1f;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1.45f, 1.45f, 1.45f, 1f);
        cb.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
        cb.selectedColor = Color.white;
        cb.disabledColor = Color.white;
        btn.colors = cb;

        var txtGO = new GameObject("Label");
        txtGO.transform.SetParent(btnGO.transform, false);
        var txtRT = txtGO.AddComponent<RectTransform>();
        txtRT.anchorMin = Vector2.zero;
        txtRT.anchorMax = Vector2.one;
        txtRT.sizeDelta = Vector2.zero;
        var txt = txtGO.AddComponent<TextMeshProUGUI>();
        txt.text = "Configure Labels";
        txt.fontSize = 30;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        txt.raycastTarget = false;
        AssignDefaultFont(txt);

        btn.onClick.AddListener(ShowLabelConfigPrompt);
    }

    /// <summary>
    /// Row indices to render: every univariate outlier, then as many Isolation
    /// Forest rows as their share of the budget allows, plus an evenly spaced
    /// sample of the normal rows up to <see cref="maxRenderPoints"/>. Returns them
    /// in ascending order so the grid still reads like the file.
    ///
    /// The IF rows need a budget of their own because the forced quantile makes
    /// them a fixed FRACTION of the file rather than however many happen to be
    /// extreme: at 5% of 100k rows that is 5000 on its own, already past
    /// maxRenderPoints. Letting them through unconditionally, the way univariate
    /// outliers are let through, would defeat the cap this method exists to
    /// enforce and leave the normal cloud with no slots at all. They get half of
    /// what is left after the outliers, and <paramref name="ifShown"/> reports how
    /// many survived so the header can admit it.
    /// </summary>
    private List<int> BuildRenderIndices(int rowCount, HashSet<int> outlierSet,
                                         HashSet<int> ifSet, out int ifShown)
    {
        var indices = new List<int>(Mathf.Min(rowCount, Mathf.Max(1, maxRenderPoints)));

        if (maxRenderPoints <= 0 || rowCount <= maxRenderPoints)
        {
            for (int i = 0; i < rowCount; i++) indices.Add(i);
            ifShown = ifSet.Count;
            return indices;
        }

        // Rows in both sets are already guaranteed by the outlier pass, so only
        // the IF-only ones compete for the IF budget.
        var ifOnly = new List<int>();
        int ifAlsoOutlier = 0;
        foreach (int r in ifSet)
        {
            if (outlierSet.Contains(r)) ifAlsoOutlier++;
            else ifOnly.Add(r);
        }
        ifOnly.Sort();

        int afterOutliers = Mathf.Max(0, maxRenderPoints - outlierSet.Count);
        int ifBudget = Mathf.Min(ifOnly.Count, afterOutliers / 2);

        // Deterministic stride, the same idea the normal points use. Picking at
        // random would reshuffle the purple rows on every ApplyOutlierFilter, so
        // they would flicker each time "Only outliers" is toggled.
        var ifPicked = new HashSet<int>();
        if (ifBudget > 0)
        {
            double ifStep = ifOnly.Count > ifBudget ? ifOnly.Count / (double)ifBudget : 1.0;
            double nextIf = 0.0;
            for (int k = 0; k < ifOnly.Count && ifPicked.Count < ifBudget; k++)
            {
                if (k < nextIf) continue;
                ifPicked.Add(ifOnly[k]);
                nextIf += ifStep;
            }
        }
        ifShown = ifPicked.Count + ifAlsoOutlier;

        int normalBudget = Mathf.Max(0, maxRenderPoints - outlierSet.Count - ifPicked.Count);
        // The whole of ifOnly leaves the universe, not just the rows that made the
        // cut: counting the discarded ones as normal candidates would stretch the
        // stride over a universe that still holds them and under-fill the budget.
        int normalCount = Mathf.Max(0, rowCount - outlierSet.Count - ifOnly.Count);
        double step = normalBudget > 0 && normalCount > normalBudget
            ? normalCount / (double)normalBudget
            : 1.0;

        double nextPick = 0.0;
        int normalSeen = 0;
        int normalTaken = 0;
        for (int i = 0; i < rowCount; i++)
        {
            if (outlierSet.Contains(i)) { indices.Add(i); continue; }
            // An IF row that missed the cut is dropped outright. Falling through to
            // the normal branch would draw a multivariate anomaly as an ordinary
            // point, in the ordinary colour.
            if (ifSet.Contains(i))
            {
                if (ifPicked.Contains(i)) indices.Add(i);
                continue;
            }
            if (normalBudget <= 0) { normalSeen++; continue; }
            if (normalSeen >= nextPick && normalTaken < normalBudget)
            {
                indices.Add(i);
                normalTaken++;
                nextPick += step;
            }
            normalSeen++;
        }
        return indices;
    }

    private List<int> GetOutlierIndices(double[] values, out double upper, out double lower)
    {
        double[] sorted = (double[])values.Clone();
        System.Array.Sort(sorted);
        double q1 = Percentile(sorted, 0.25);
        double q3 = Percentile(sorted, 0.75);
        double iqr = q3 - q1;
        upper = q3 + 1.5 * iqr;
        lower = q1 - 1.5 * iqr;

        var result = new List<int>();
        for (int i = 0; i < values.Length; i++)
            if (values[i] > upper || values[i] < lower) result.Add(i);
        return result;
    }

    private double Percentile(double[] sorted, double p)
    {
        double index = p * (sorted.Length - 1);
        int lo = Mathf.FloorToInt((float)index);
        int hi = Mathf.CeilToInt((float)index);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (index - lo) * (sorted[hi] - sorted[lo]);
    }

    // ------------------------------------------------------------
    //  LABELS AND HOVER (MODIFIED)
    // ------------------------------------------------------------

    private string BuildOutlierLabel(int rowIndex)
    {
        if (dataProcessor == null || !dataProcessor.HasData) return "";
        if (rowIndex < 0 || rowIndex >= dataProcessor.Rows.Count) return "";

        var row = dataProcessor.Rows[rowIndex];
        var sb = new System.Text.StringBuilder();

        bool hasAnalyzed = !string.IsNullOrEmpty(columnToAnalyze) && dataProcessor.Columns.Contains(columnToAnalyze);
        if (hasAnalyzed)
        {
            // The stored cell is the working value, which is a Z-score when
            // normalization is on. Show the original units instead.
            double[] display = dataProcessor.GetDisplayValues(columnToAnalyze);
            if (display != null && rowIndex < display.Length)
                sb.Append(columnToAnalyze + ": " + VisualizerUX.FormatSmart(display[rowIndex], false));
            else
                sb.Append(columnToAnalyze + ": " + (row.TryGetValue(columnToAnalyze, out object v) ? v : ""));
        }

        if (labelColumns != null && labelColumns.Length > 0)
        {
            for (int i = 0; i < labelColumns.Length; i++)
            {
                string col = labelColumns[i];
                if (!dataProcessor.Columns.Contains(col)) continue;
                if (hasAnalyzed && col == columnToAnalyze) continue;
                if (sb.Length > 0) sb.Append(" | ");
                // Category name when the column was encoded, original units when
                // it is numeric, raw cell otherwise.
                if (dataProcessor.CategoricalText.ContainsKey(col))
                {
                    sb.Append(col + ": " + dataProcessor.GetCategoryLabel(col, rowIndex));
                }
                else
                {
                    double[] display = dataProcessor.GetDisplayValues(col);
                    if (display != null && rowIndex < display.Length)
                        sb.Append(col + ": " + VisualizerUX.FormatSmart(display[rowIndex], false));
                    else
                        sb.Append(col + ": " + (row.TryGetValue(col, out object v) ? v : ""));
                }
            }
        }

        if (sb.Length > 0) return "★ Outlier row #" + rowIndex + " | " + sb.ToString();
        return "★ Outlier row #" + rowIndex;
    }

    private GameObject BuildLabelCanvas()
    {
        var canvasGo = new GameObject("OutlierLabelCanvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        return canvasGo;
    }

    private GameObject CreateOutlierLabel(string text)
    {
        if (labelCanvas == null)
        {
            labelCanvas = BuildLabelCanvas();
            labelCanvasRect = labelCanvas.GetComponent<RectTransform>();
        }

        var rt = new GameObject("OutlierLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "Background");
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<UnityEngine.UI.Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.72f);
        bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "Text");
        txtRt.anchorMin = new Vector2(0.04f, 0.1f);
        txtRt.anchorMax = new Vector2(0.96f, 0.9f);
        txtRt.sizeDelta = Vector2.zero;
        txtRt.anchoredPosition = Vector2.zero;
        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = 22;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        txt.raycastTarget = false;
        AssignDefaultFont(txt);

        VisualizerUX.FitLabelBox(txt, rt, 90f);

        rt.gameObject.SetActive(false);
        return rt.gameObject;
    }

    private void CreateTitleLabel(string text, Vector3 localPos)
    {
        if (labelCanvas == null)
        {
            labelCanvas = BuildLabelCanvas();
            labelCanvasRect = labelCanvas.GetComponent<RectTransform>();
        }
        Transform anchor = VisualizerUX.Anchor(transform, spawned, localPos, "OutlierTitle");
        var rt = new GameObject("OutlierTitleLabel", typeof(RectTransform)).GetComponent<RectTransform>();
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
        AssignDefaultFont(txt);
        txt.ForceMeshUpdate();
        VisualizerUX.FitLabelBox(txt, rt, 90f, 420f);
        titleLabels.Add((anchor, rt));
    }

    private void UpdateTitleLabels()
    {
        Camera cam = Camera.main;
        if (cam == null || labelCanvasRect == null) return;
        float scale = transform.lossyScale.y;
        declutter.Begin();
        foreach (var (anchor, label) in titleLabels)
        {
            if (anchor == null || label == null) continue;
            Vector3 screenPos = cam.WorldToScreenPoint(VisualizerUX.LabelWorldPosition(anchor, scale, 0.1f));
            bool onScreen = screenPos.z > 0f;
            if (onScreen)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(labelCanvasRect, screenPos, null, out Vector2 lp);
                label.anchoredPosition = lp;
                declutter.Add(label, 0);
            }
            else if (label.gameObject.activeSelf) label.gameObject.SetActive(false);
        }
        declutter.Resolve();
    }

    private void UpdateHoverLabels()
    {
        Camera cam = Camera.main;
        bool active = points.Count > 0 && promptCanvas == null && labelConfigPromptCanvas == null && cam != null && Mouse.current != null;

        int hitIndex = -1;
        if (active)
        {
            Vector2 mousePos = Mouse.current.position.ReadValue();
            hitIndex = FindNearestPointOnScreen(mousePos, cam);
        }

        hoveredPointIndex = active ? hitIndex : -1;

        bool show = false;
        if (hoveredPointIndex >= 0 && hoveredPointIndex < points.Count)
        {
            InstancedPoint hovered = points[hoveredPointIndex];
            Vector3 worldPos = transform.TransformPoint(hovered.currentPos);
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z > 0f)
            {
                EnsureHoverLabel();
                if (hoverLabelRect != null && hoverLabelText != null && labelCanvasRect != null)
                {
                    // Rebuilt only when the row under the cursor changes, so sweeping
                    // across the grid does not re-format the text every frame.
                    if (hoverLabelRow != hovered.rowIndex)
                    {
                        hoverLabelRow = hovered.rowIndex;
                        hoverLabelText.text = BuildOutlierLabel(hovered.rowIndex);
                        VisualizerUX.FitLabelBox(hoverLabelText, hoverLabelRect, 90f);
                    }

                    RectTransformUtility.ScreenPointToLocalPointInRectangle(labelCanvasRect, screenPos, null, out Vector2 localPoint);
                    // The offset has to clear the sphere itself. A fixed 70 units was
                    // fine for the pinhead spheres of the full cloud but landed inside
                    // the ball in the focus grid, where they are several times larger.
                    float offset = labelScreenGap;
                    float worldRadius = hovered.currentDiameter * 0.5f;
                    if (worldRadius > 0.0001f)
                    {
                        Vector3 edgeScreen = cam.WorldToScreenPoint(worldPos + cam.transform.right * worldRadius);
                        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(labelCanvasRect, new Vector2(edgeScreen.x, edgeScreen.y), null, out Vector2 edgeLocal))
                            offset = Mathf.Max(offset, Vector2.Distance(localPoint, edgeLocal) + 28f);
                    }
                    // Keep the box on screen. It hangs under the ball by default, but
                    // a ball near the bottom edge pushed it off the canvas, so the
                    // hover looked like it did nothing at all: flip it above instead.
                    Rect canvasRect = labelCanvasRect.rect;
                    Vector2 half = hoverLabelRect.rect.size * 0.5f;
                    float labelY = localPoint.y - offset;
                    if (labelY - half.y < canvasRect.yMin + 8f) labelY = localPoint.y + offset;
                    hoverLabelRect.anchoredPosition = new Vector2(
                        Mathf.Clamp(localPoint.x, canvasRect.xMin + half.x + 8f, canvasRect.xMax - half.x - 8f),
                        Mathf.Clamp(labelY, canvasRect.yMin + half.y + 8f, canvasRect.yMax - half.y - 8f));
                    show = true;
                }
            }
        }

        if (hoverLabel != null && hoverLabel.activeSelf != show) hoverLabel.SetActive(show);

        UpdateSphereFade(hoveredPointIndex);
    }

    private void EnsureHoverLabel()
    {
        if (hoverLabel != null) return;
        hoverLabel = CreateOutlierLabel("");
        hoverLabelRect = hoverLabel.GetComponent<RectTransform>();
        hoverLabelText = hoverLabel.GetComponentInChildren<TextMeshProUGUI>();
        hoverLabelRow = -1;
    }

    private void UpdateSphereFade(int hoveredIndex)
    {
        if (points.Count == 0) return;

        float target = hoveredIndex >= 0 ? dimBrightness : 1f;
        float speed = Mathf.Max(0.1f, fadeSpeed);
        float next = Mathf.MoveTowards(fadeLevel, target, speed * Time.deltaTime);
        if (Mathf.Abs(next - fadeLevel) < 0.001f && fadeLevel != target) next = target;
        fadeLevel = next;
    }

    private int FindNearestPointOnScreen(Vector2 mousePos, Camera cam)
    {
        // Only outliers are hover targets: a normal point has nothing to read, so
        // picking one would just dim the scene for nothing. Walking outlierIndices
        // instead of every point also keeps this off the hot path on a large file.
        int insideIndex = -1;
        float insideDepth = Mathf.Infinity;
        int nearIndex = -1;
        float nearScore = Mathf.Infinity;

        for (int k = 0; k < outlierIndices.Count; k++)
        {
            int i = outlierIndices[k];
            if (i < 0 || i >= points.Count) continue;
            if (points[i].currentDiameter <= 1e-5f) continue;

            Vector3 worldPos = transform.TransformPoint(points[i].currentPos);
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z <= 0f) continue;

            Vector2 center = new Vector2(screenPos.x, screenPos.y);
            float dist = Vector2.Distance(mousePos, center);

            float projectedRadius = 0f;
            float worldRadius = points[i].currentDiameter * 0.5f;
            if (worldRadius > 0.0001f)
            {
                Vector3 edgeScreenPos = cam.WorldToScreenPoint(worldPos + cam.transform.right * worldRadius);
                projectedRadius = Vector2.Distance(center, new Vector2(edgeScreenPos.x, edgeScreenPos.y));
            }

            // The cursor is on the ball itself: the nearest one to the camera is the
            // one actually visible there, so it wins. Nearest-centre on its own handed
            // the hover to a sphere hidden behind the one under the cursor whenever
            // two of them overlapped on screen.
            if (dist <= projectedRadius)
            {
                if (screenPos.z < insideDepth) { insideDepth = screenPos.z; insideIndex = i; }
                continue;
            }

            // Otherwise a small grab radius, so the pinhead spheres of the full cloud
            // stay reachable without having to land the cursor on the pixel.
            float screenRadius = Mathf.Max(hoverScreenRadius, projectedRadius * 1.15f);
            if (dist > screenRadius) continue;
            float score = dist / screenRadius;
            if (score < nearScore) { nearScore = score; nearIndex = i; }
        }

        return insideIndex >= 0 ? insideIndex : nearIndex;
    }

    public void ResetSelection() { columnToAnalyze = ""; labelColumns = new string[0]; renderPending = false; }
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
        matrices.Clear();
        colors.Clear();
        points.Clear();
        outlierIndices.Clear();
        normalBuckets.Clear();
        bucketColors.Clear();
        hoveredPointIndex = -1;
        fadeLevel = 1f;
        // This used to be a bare spawned.Clear(): the list was emptied but the
        // GameObjects in it were never destroyed, so every render leaked its
        // anchors. Every other visualizer destroyed them.
        VisualizerUX.DestroySpawned(spawned);
        foreach (var (_, label) in titleLabels) if (label != null) Destroy(label.gameObject);
        titleLabels.Clear();

        if (hoverLabel != null) Destroy(hoverLabel);
        hoverLabel = null;
        hoverLabelRect = null;
        hoverLabelText = null;
        hoverLabelRow = -1;

        if (controlsCanvas != null)
        {
            Destroy(controlsCanvas);
            controlsCanvas = null;
            outliersOnlyToggle = null;
        }

        CloseLabelConfigPrompt();
    }

    // ------------------------------------------------------------
    //  UI HELPERS (already existed)
    // ------------------------------------------------------------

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
            if (points.Count == 0) TryRerenderCurrentColumn();
        }
    }

    private void SetMainVisibility(bool visible)
    {
        instancesVisible = visible;
        if (labelCanvas != null) labelCanvas.SetActive(visible);
        if (controlsCanvas != null) controlsCanvas.SetActive(visible);
        if (gridFloorDrawer != null) gridFloorDrawer.enabled = visible;
    }

    private static void Stretch(RectTransform rt) => VisualizerUI.Stretch(rt);

    private static void AnchorCenter(RectTransform rt, Vector2 size, Vector2 position) => VisualizerUI.AnchorCenter(rt, size, position);

    private static RectTransform CreateRect(Transform parent, string name) => VisualizerUI.CreateRect(parent, name);

    private static TMP_Text CreateText(Transform parent, string name, string value, float fontSize, TextAlignmentOptions alignment, Color color) => VisualizerUI.CreateText(parent, name, value, fontSize, alignment, color);

    private static Button CreateButton(Transform parent, string name, string label, float fontSize) => VisualizerUI.CreateButton(parent, name, label, fontSize);

    private static void AssignDefaultFont(TMP_Text txt) => VisualizerUI.AssignDefaultFont(txt);

    // ------------------------------------------------------------
    //  INTERNAL CLASSES
    // ------------------------------------------------------------

    private struct InstancedPoint
    {
        public Vector3 targetPos;
        public Vector3 currentPos;
        public Vector3 animStartPos;
        public float targetDiameter;
        public float currentDiameter;
        public float animStartDiameter;
        public Vector3 fullPos;
        public float fullDiameter;
        public Color baseColor;
        public Color baseEmission;
        public bool isOutlier;
        public int rowIndex;
        public float animDelay;
    }

    // The hover label is built from whatever row is under the cursor, so a change of
    // label columns only has to drop the cached row and let it rebuild.
    private void RefreshOutlierLabels()
    {
        hoverLabelRow = -1;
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