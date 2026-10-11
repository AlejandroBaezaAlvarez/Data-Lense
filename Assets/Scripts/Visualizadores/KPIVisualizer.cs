using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

public class KPIVisualizer : MonoBehaviour, IDataVisualizer
{
    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    public GameObject spherePrefab;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;

    [Header("Configuration")]
    public string[] columns;
    public float footprint = 1.6f;
    public float archHeight = 0.55f;
    public float baseSphereScale = 0.14f;
    [Tooltip("Fraction of the available gap between neighboring spheres that the largest one can occupy. With many columns the gap shrinks and spheres shrink with it, so they don't overlap each other.")]
    [Range(0.15f, 0.6f)] public float radiusToSpacingRatio = 0.35f;
    [Tooltip("Absolute radius cap: even if there is a lot of gap (few columns), no sphere grows larger than this.")]
    public float maxSphereRadius = 0.16f;
    [Tooltip("If exactly 2 columns are entered, adds an extra sphere with the ratio between them (sum of 1st / sum of 2nd).")]
    public bool includeRatio = true;
    // The four stat switches are also the checkboxes of the column prompt, so a
    // choice made there carries over to the next time the prompt opens.
    [Tooltip("Show the Sum KPI of each column. Turn off when the columns are measures (temperatures, percentages, rates...) whose total means nothing.")]
    public bool showSum = true;
    [Tooltip("Show the Mean KPI of each column.")]
    public bool showMean = true;
    [Tooltip("Show the Max KPI of each column.")]
    public bool showMax = true;
    [Tooltip("Show the Min KPI of each column.")]
    public bool showMin = true;
    [Tooltip("A column whose name contains any of these words is treated as non-additive: its Sum KPI is labelled as not meaningful.")]
    public string[] nonSummableKeywords = { "efficiency", "temperature", "temp", "pressure", "vibration", "humidity",
                                            "rate", "ratio", "percent", "pct", "rpm", "index", "score", "level", "speed", "avg", "mean" };

    [Header("Colors by KPI type (no target defined)")]
    public Color colorTotal = new Color(0.11f, 0.62f, 0.46f);
    public Color colorMean = new Color(0.22f, 0.54f, 0.86f);
    public Color colorMax = new Color(0.36f, 0.75f, 0.34f);
    public Color colorMin = new Color(0.90f, 0.33f, 0.24f);
    public Color colorRatio = new Color(0.76f, 0.50f, 0.14f);

    [Header("Colors when a target IS defined (see Targets)")]
    public Color colorAboveTarget = new Color(0.23f, 0.43f, 0.07f);
    public Color colorBelowTarget = new Color(0.64f, 0.18f, 0.18f);

    [System.Serializable]
    public class KpiTarget
    {
        public string columnName;
        [Tooltip("Leave at 0 if you don't want to set a target for the Total of this column.")]
        public double targetTotal;
        [Tooltip("Leave at 0 if you don't want to set a target for the Mean of this column.")]
        public double targetMean;
    }
    [Header("Optional targets (leave at 0 fields that do not apply)")]
    public List<KpiTarget> targets = new List<KpiTarget>();

    private struct KpiEntry
    {
        public string label;
        public string statType; // "Total" | "Mean" | "Maximum" | "Minimum" | "Ratio"
        public string columnName;
        public double value;
    }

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
    // The lift is rewritten once every label has been built and measured (see
    // StaggerLabelRows), so it has to be mutable: a list of tuples could not be
    // updated in place. It is stored in canvas pixels, not in world units.
    private class LabelInfo
    {
        public Transform anchor;
        public RectTransform rect;
        public RectTransform connector;
        public float liftPx;
    }
    private readonly List<LabelInfo> activeLabels = new List<LabelInfo>();
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();
    private const float LabelBaseLiftPx = 14f;


    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }

    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

    // ── Column prompt (single field, comma-separated) ─────────────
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
    private bool collapseSelectionPending;
    private bool pendingComma;
    private string commaBase = "";
    private bool suppressChange;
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
        if (GetComponent<VisualizacionOrbit>() == null) gameObject.AddComponent<VisualizacionOrbit>();
        unifiedTrackable = GetComponentInParent<UnifiedTrackable>();
        if (unifiedTrackable == null) unifiedTrackable = Object.FindAnyObjectByType<UnifiedTrackable>();
        if (unifiedTrackable != null)
        {
            unifiedTrackable.OnTrackingChanged += OnTrackingChanged;
            Debug.Log("[Tracking] KPIVisualizer connected to UnifiedTrackable");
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
        if (reactivatePrompt && promptInput != null)
        {
            reactivatePrompt = false;
            promptInput.ActivateInputField();
            collapseSelectionPending = true;
        }
        else if (collapseSelectionPending && promptInput != null)
        {
            collapseSelectionPending = false;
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
            Debug.Log("[Tracking] KPIVisualizer TRACKED");
            if (renderPending || (columns != null && columns.Length > 0))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] KPIVisualizer LOST");
            Clear();
        }
    }

    public void SetColumnsAndRender(string[] columnNames)
    {
        columns = columnNames;
        renderPending = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked) { renderPending = false; Render(); }
    }

    public bool TryRerenderCurrentSelection()
    {
        if (dataProcessor == null || !dataProcessor.HasData || columns == null || columns.Length < 1) return false;
        foreach (var c in columns)
            if (string.IsNullOrEmpty(c) || !dataProcessor.NumericData.ContainsKey(c)) return false;
        SetColumnsAndRender(columns);
        return true;
    }

    // ── Open / close prompt ────────────────────────────────────────

    public void ShowColumnPrompt()
    {
        if (dataProcessor == null || !dataProcessor.HasData)
            columns = new string[0];
        else if (columns != null)
        {
            var keep = new System.Collections.Generic.List<string>();
            foreach (var c in columns)
                if (!string.IsNullOrEmpty(c) && dataProcessor.NumericData.ContainsKey(c) && !keep.Contains(c)) keep.Add(c);
            columns = keep.ToArray();
        }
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
        var canvasGo = new GameObject("KpiColumnPrompt");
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
        AnchorCenter(panel, new Vector2(640, 380), Vector2.zero);
        var panelImg = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.98f);

        var title = CreateRect(panel, "Title");
        title.anchorMin = new Vector2(0f, 1f);
        title.anchorMax = new Vector2(1f, 1f);
        title.pivot = new Vector2(0.5f, 1f);
        title.sizeDelta = new Vector2(-40, 44);
        title.anchoredPosition = new Vector2(0f, -18f);
        var titleTxt = title.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "KPIs by column:";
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
        subtitleTxt.text = "Choose the statistics to show per column. With 2 columns their ratio is added.";
        subtitleTxt.fontSize = 16;
        subtitleTxt.alignment = TextAlignmentOptions.Center;
        subtitleTxt.color = new Color(0.75f, 0.75f, 0.8f, 1f);
        AssignDefaultFont(subtitleTxt);

        var inputGo = new GameObject("InputField", typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(560, 72), new Vector2(0f, 40f));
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

        string initialValue = columns != null ? string.Join(", ", columns) : "";
        var placeholder = CreateText(taRt, "Placeholder", "sales, ad_spend...", 24, TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.7f));
        var textTxt = CreateText(taRt, "Text", initialValue, 24, TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = textTxt;
        input.placeholder = placeholder;
        input.textViewport = taRt;
        input.text = initialValue;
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

        // One checkbox per statistic, spread evenly under the field. They write
        // straight to the show* fields that Render reads.
        CreateStatCheckbox(panel, "Sum",  showSum,  -210f, v => showSum = v);
        CreateStatCheckbox(panel, "Mean", showMean,  -70f, v => showMean = v);
        CreateStatCheckbox(panel, "Max",  showMax,    70f, v => showMax = v);
        CreateStatCheckbox(panel, "Min",  showMin,   210f, v => showMin = v);

        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0f);
        statusRt.anchorMax = new Vector2(1f, 0f);
        statusRt.pivot = new Vector2(0.5f, 0f);
        statusRt.sizeDelta = new Vector2(-40, 44);
        statusRt.anchoredPosition = new Vector2(0f, 62f);
        promptStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        promptStatus.text = "";
        promptStatus.fontSize = 16;
        promptStatus.alignment = TextAlignmentOptions.Center;
        promptStatus.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(promptStatus);

        var analyzeBtn = CreateButton(panel, "Analyze", "Analyze", 20);
        AnchorCenter(analyzeBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(-110f, -140f));
        analyzeBtn.onClick.AddListener(OnConfirm);

        var cancelBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(110f, -140f));
        cancelBtn.onClick.AddListener(CancelPrompt);

        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f);
        suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f);
        suggRt.sizeDelta = new Vector2(560, 0);
        suggRt.anchoredPosition = new Vector2(0f, 2f);
        suggRt.gameObject.SetActive(false);
        suggestionsContainer = suggRt;

        return canvasGo;
    }

    // Checkbox row in the same style as the "Only outliers" one in OutlierVisualizer:
    // a light box with a green check and the label to its right.
    private static void CreateStatCheckbox(RectTransform panel, string label, bool isOn, float x, UnityEngine.Events.UnityAction<bool> onChanged)
    {
        var row = CreateRect(panel, "Stat_" + label);
        AnchorCenter(row, new Vector2(130, 36), new Vector2(x, -28f));

        var box = CreateRect(row, "Toggle");
        box.anchorMin = box.anchorMax = new Vector2(0f, 0.5f);
        box.pivot = new Vector2(0f, 0.5f);
        box.anchoredPosition = new Vector2(8f, 0f);
        box.sizeDelta = new Vector2(28f, 28f);
        var bg = box.gameObject.AddComponent<UnityEngine.UI.Image>();
        bg.color = new Color(0.9f, 0.9f, 0.9f, 1f);

        var check = CreateRect(box, "Checkmark");
        check.anchorMin = Vector2.zero;
        check.anchorMax = Vector2.one;
        check.sizeDelta = new Vector2(-8f, -8f);
        check.anchoredPosition = Vector2.zero;
        var chk = check.gameObject.AddComponent<UnityEngine.UI.Image>();
        chk.color = Color.green;
        chk.raycastTarget = false;

        var toggle = box.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = bg;
        toggle.graphic = chk;
        toggle.isOn = isOn;
        toggle.onValueChanged.AddListener(onChanged);

        var lbl = CreateText(row, "Label", label, 20, TextAlignmentOptions.Left, Color.white);
        var lblRt = lbl.rectTransform;
        lblRt.anchorMin = Vector2.zero;
        lblRt.anchorMax = Vector2.one;
        lblRt.pivot = new Vector2(0f, 0.5f);
        lblRt.offsetMin = new Vector2(46f, 0f);
        lblRt.offsetMax = Vector2.zero;
        lbl.raycastTarget = false;
    }

    // ── Autocomplete for the last term after the last comma ─────────────

    private void OnPromptTextChanged(string value) =>
        SuggestionUtils.OnInputChanged(promptInput, ref pendingComma, ref commaBase, ref suppressChange, value, RefreshSuggestions);

    private static string GetCurrentTerm(string fullText, out int termStartIndex)
    {
        if (string.IsNullOrEmpty(fullText)) { termStartIndex = 0; return ""; }
        int lastComma = fullText.LastIndexOf(',');
        termStartIndex = lastComma + 1;
        return fullText.Substring(termStartIndex);
    }

    private void RefreshSuggestions(string value)
    {
        ClearSuggestions();

        string term = GetCurrentTerm(value, out _).Trim().ToLowerInvariant();
        if (suggestionsContainer == null || dataProcessor == null || !dataProcessor.HasData || term.Length == 0)
        {
            if (suggestionsContainer != null) suggestionsContainer.gameObject.SetActive(false);
            return;
        }

        var alreadyWritten = new HashSet<string>(
            value.Split(',').Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0));

        List<string> matches = dataProcessor.Columns
            .Where(c => !string.IsNullOrEmpty(c)
                     && c.ToLowerInvariant().Contains(term)
                     && !alreadyWritten.Contains(c.ToLowerInvariant()))
            .Take(5)
            .ToList();

        if (matches.Count == 0) { suggestionsContainer.gameObject.SetActive(false); return; }

        suggestionsContainer.gameObject.SetActive(true);
        suggestionsContainer.sizeDelta = new Vector2(560, matches.Count * 40);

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
            hover.onHover = idx => { selectedSuggestion = idx; UpdateSuggestionHighlight(); };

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
            if (suggestionImages[i] != null)
                suggestionImages[i].color = i == selectedSuggestion ? SuggestionSelectedColor : SuggestionNormalColor;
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
            SuggestionUtils.ApplySuggestion(promptInput, col, out pendingComma, out commaBase);
            reactivatePrompt = true;
        }
        ClearSuggestions();
    }

    private void ClearSuggestions()
    {
        foreach (GameObject go in suggestionButtons) if (go != null) Destroy(go);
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

    // ── Confirmation: parsing, validation and render ───────────────────────────

    private void OnConfirm()
    {
        string raw = promptInput != null ? promptInput.text : "";

        if (!dataProcessor.HasData) { ShowPromptError("No data loaded. Load a file first."); return; }

        // Trailing commas are ignored; a repeated column would only draw its
        // spheres twice, so it is removed and the user is told.
        List<string> names = VisualizerUX.ParseColumnList(raw, out List<string> repeated);
        if (repeated.Count > 0)
        {
            if (promptInput != null) promptInput.text = string.Join(", ", names);
            ShowPromptError(VisualizerUX.RepeatedColumnsNotice(repeated) + ". Press Analyze again.");
            return;
        }

        if (names.Count < 1) { ShowPromptError("Enter at least 1 column."); return; }
        if (!showSum && !showMean && !showMax && !showMin) { ShowPromptError("Select at least 1 statistic."); return; }

        foreach (string name in names)
        {
            if (!dataProcessor.NumericData.ContainsKey(name))
            {
                ShowPromptError("Column '" + name + "' does not exist or is not numeric.");
                return;
            }
        }

        ClosePrompt();

        // Main_Menu.ClearAllVisualizers() already tears every visualizer down
        // through IDataVisualizer before this one is shown, so clearing a
        // hand-picked list of siblings here was both redundant and incomplete:
        // it named five of the thirteen and had to be re-wired in the Inspector
        // every time a visualizer was added.
        SetColumnsAndRender(names.ToArray());
    }

    private void ShowPromptError(string msg)
    {
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
    }

    // ── KPI calculation and arc render ────────────────────────────────

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData || columns == null || columns.Length < 1)
        {
            Debug.LogError("At least 1 numeric column is required to calculate KPIs.");
            return;
        }
        foreach (var col in columns)
        {
            if (!dataProcessor.NumericData.ContainsKey(col))
            {
                Debug.LogError("Column '" + col + "' does not exist or is not numeric.");
                return;
            }
        }

        List<KpiEntry> kpis = new List<KpiEntry>();
        // KPIs are always computed on the ORIGINAL units, never on the Z-scored
        // working copy: the sum and the mean of a standardized column are both ~0
        // by construction, so every tile read "0.00" whenever normalization was on.
        // Hence the literal false handed to FormatSmart below: these numbers carry
        // real units whatever the pipeline did, so they get the units formatting.
        foreach (string col in columns)
        {
            double[] vals = dataProcessor.GetDisplayValues(col);
            if (vals == null || vals.Length == 0) { Debug.LogWarning("Columna vacía, abortando render."); return; }
            double total = vals.Sum();
            double mean = vals.Average();
            double maximum = vals.Max();
            double minimum = vals.Min();

            if (showSum)
                kpis.Add(new KpiEntry
                {
                    label = col + " · Sum" + (IsSummable(col) ? "" : " (not additive: sum not meaningful)"),
                    statType = "Total", columnName = col, value = total
                });
            if (showMean)
                kpis.Add(new KpiEntry { label = col + " · Mean", statType = "Mean", columnName = col, value = mean });
            if (showMax)
                kpis.Add(new KpiEntry { label = col + " · Max", statType = "Maximum", columnName = col, value = maximum });
            if (showMin)
                kpis.Add(new KpiEntry { label = col + " · Min", statType = "Minimum", columnName = col, value = minimum });
        }

        if (includeRatio && columns.Length == 2)
        {
            double s0 = dataProcessor.GetDisplayValues(columns[0]).Sum();
            double s1 = dataProcessor.GetDisplayValues(columns[1]).Sum();
            // Guarded against a near-zero denominator, which is what the sum of a
            // standardized column always is: the ratio used to explode to a
            // meaningless number.
            if (System.Math.Abs(s1) > 1e-9)
            {
                double ratio = s0 / s1;
                kpis.Add(new KpiEntry
                {
                    label = columns[0] + " / " + columns[1] + " · Ratio",
                    statType = "Ratio",
                    columnName = "",
                    value = ratio
                });
            }
        }

        // Value range by KPI type, so each sphere size
        // is compared only against others of the same type (a Total should never
        // compete in size against a Mean, they are different magnitudes).
        var rangeByType = kpis
            .GroupBy(k => k.statType)
            .ToDictionary(g => g.Key, g => (min: g.Min(k => k.value), max: g.Max(k => k.value)));

        int n = kpis.Count;
        if (n == 0) { Debug.LogWarning("No KPI statistic selected, nothing to render."); return; }
        // Actual gap between neighboring spheres along the arc. It is the basis for
        // the radius: with many KPIs this gap shrinks and spheres
        // shrink with it, instead of keeping a fixed size that would make them
        // overlap. With a single sphere there are no neighbors, so we use the
        // full footprint as reference.
        float spacingX = n > 1 ? footprint / (n - 1) : footprint;
        float maxRadiusByGap = Mathf.Min(spacingX * radiusToSpacingRatio, maxSphereRadius);
        // Visibility floor only. The value-to-radius map is anchored at zero (see the
        // loop below), so this must stay small: every unit of floor is magnitude the
        // smallest spheres did not earn. It used to be 0.45 of the max because it was
        // the low end of a Lerp, which is no longer how the size is chosen.
        float minRadius = maxRadiusByGap * 0.10f;

        // Margin so that not even the largest possible sphere (at the
        // end of the arc) sticks out of the floor: without this, the border of the
        // grid coincided with the CENTER of those spheres, not their edge.
        float margin = maxRadiusByGap * 2f;
        if (gridFloorDrawer != null) gridFloorDrawer.Redraw(footprint + margin, footprint * 0.55f + margin);

        // With many KPIs it is the labels, not the spheres, that run out of room:
        // the long form is some 270 px wide while the on-screen gap between
        // neighbours drops below 60 px. Past a handful of KPIs the parts that
        // every single label repeats move to the title, and what is left is
        // stacked in bands so that neighbours never share a line. From 12 spheres
        // on, three bands left labels only three spheres apart on the same line,
        // closer than one label is wide, so they overlapped: the band count grows
        // with n from there (about one band per three spheres, capped at 6).
        bool verboseLabels = n <= 8;
        int labelRows = n <= 4 ? 1 : (n <= 8 ? 2 : (n < 12 ? 3 : Mathf.Clamp(Mathf.CeilToInt(n / 3f), 4, 6)));

        for (int i = 0; i < n; i++)
        {
            KpiEntry k = kpis[i];
            float t = n > 1 ? i / (float)(n - 1) : 0.5f;
            float x = n > 1 ? (t - 0.5f) * footprint : 0f;

            // Radius from the value, anchored at zero, with the AREA proportional to
            // the value -- hence the square root, since the value goes to the radius
            // and the eye reads the disc.
            //
            // This was `Lerp(minRadius, maxRadiusByGap, (v-min)/(max-min))`, which is
            // a rank, not a magnitude: the smallest KPI of a type always came out at
            // 45% of the radius and the largest always at 100%, whether the two values
            // were 10 and 11 or 1 and 1000 -- and 45% vs 100% of the radius is a 4.9x
            // difference in the area the viewer actually compares.
            //
            // A zero baseline needs non-negative values. When a group holds a negative
            // one there is no honest area encoding, so every sphere in it is drawn the
            // same size and the label carries the number.
            var (minV, maxV) = rangeByType[k.statType];
            bool sizeComparable = minV >= 0 && maxV > 0;
            float radius = sizeComparable
                ? Mathf.Max(minRadius, maxRadiusByGap * Mathf.Sqrt(Mathf.Clamp01((float)(k.value / maxV))))
                : Mathf.Lerp(minRadius, maxRadiusByGap, 0.6f);
            // Label lift still tracks rank within the group, so a big KPI's label
            // clears its own sphere; it is not the size encoding any more.
            float normValue = (maxV > minV) ? Mathf.Clamp01((float)((k.value - minV) / (maxV - minV))) : 0.5f;
            // Raise the arc by the radius of this very sphere instead of by the
            // fixed baseSphereScale, so the ones at the ends rest on the floor at
            // any size instead of floating over it once the radius shrinks.
            float y = Mathf.Sin(t * Mathf.PI) * archHeight + radius;

            GameObject sphere = null;
            Vector3 targetPos = new Vector3(x, y, 0f);
            Vector3 targetScale = Vector3.one * radius * 2f;
            if (spherePrefab != null)
            {
                sphere = Instantiate(spherePrefab, transform);
                sphere.transform.localPosition = animCenter;
                sphere.transform.localScale = Vector3.zero;
                Renderer rend = sphere.GetComponent<Renderer>();
                if (rend != null) rend.material.color = ColorFor(k);
                spawned.Add(sphere);
                float delay = n > 1 ? (i / (float)(n - 1)) * 0.45f : 0f;
                animInfos.Add(new AnimInfo { go = sphere, start = animCenter, target = targetPos, startScale = Vector3.zero, targetScale = targetScale, delay = delay });
            }

            string valueText = k.statType == "Ratio" ? FormatRatio(k.value) : VisualizerUX.FormatSmart(k.value, false);
            if (k.statType == "Total" || k.statType == "Mean")
            {
                KpiTarget tgt = targets.FirstOrDefault(t => t.columnName == k.columnName);
                double targetVal = tgt != null ? (k.statType == "Total" ? tgt.targetTotal : tgt.targetMean) : 0;
                if (targetVal > 0)
                {
                    double delta = (k.value - targetVal) / targetVal * 100.0;
                    valueText += string.Format("\nΔ {0:+0.#;-0.#;0}% vs target ({1})", delta, VisualizerUX.FormatSmart(targetVal, false));
                }
            }
            if (verboseLabels)
            {
                if (k.statType != "Ratio")
                    valueText += sizeComparable
                        ? "\n(sphere area is proportional to the value, among " + EsStatName(k.statType) + ")"
                        : "\n(sizes not comparable here: this " + EsStatName(k.statType) + " group holds negative values)";
                int nCount = 0;
                if (!string.IsNullOrEmpty(k.columnName) && dataProcessor.NumericData.ContainsKey(k.columnName)) nCount = dataProcessor.NumericData[k.columnName].Length;
                if (nCount > 0) valueText += " | N=" + nCount;
            }
            CreateLabel(sphere != null ? sphere.transform : transform, k.label + "\n" + valueText, LabelBaseLiftPx, Mathf.Lerp(0.8f, 1f, normValue), true);
        }
        StaggerLabelRows(n, labelRows);
        string titleText = "KPI: " + string.Join(", ", columns);
        if (dataProcessor.NumericData.ContainsKey(columns[0])) titleText += " | N=" + dataProcessor.NumericData[columns[0]].Length;
        if (!verboseLabels) titleText += " | sphere area is proportional to the value, within each stat";
        CreateLabel(VisualizerUX.Anchor(transform, spawned, new Vector3(0f, archHeight + 0.45f, 0f), "KpiTitle"), titleText, 12f);
        var legend = new List<string>();
        if (showSum) legend.Add("Green=sum");
        if (showMean) legend.Add("Blue=mean");
        if (showMax) legend.Add("Light green=max");
        if (showMin) legend.Add("Red=min");
        if (kpis.Any(k => k.statType == "Ratio")) legend.Add("Orange=ratio");
        CreateLabel(VisualizerUX.Anchor(transform, spawned, new Vector3(-footprint * 0.5f, 0.05f, 0.35f), "KpiLegend"), string.Join(" ", legend), 0f);
        isAnimating = true;
        animElapsed = 0f;
        animMaxDelay = n > 1 ? 0.45f : 0f;
        CreateQualityToggle();
    }

    private Color ColorFor(KpiEntry k)
    {
        if (k.statType == "Total" || k.statType == "Mean")
        {
            KpiTarget target = targets.FirstOrDefault(tgt => tgt.columnName == k.columnName);
            if (target != null)
            {
                double targetVal = k.statType == "Total" ? target.targetTotal : target.targetMean;
                if (targetVal > 0)
                    return k.value >= targetVal ? colorAboveTarget : colorBelowTarget;
            }
        }

        switch (k.statType)
        {
            case "Total": return colorTotal;
            case "Mean": return colorMean;
            case "Maximum": return colorMax;
            case "Minimum": return colorMin;
            default: return colorRatio;
        }
    }

    private bool IsSummable(string col)
    {
        if (nonSummableKeywords == null) return true;
        string lower = col.ToLowerInvariant();
        return !nonSummableKeywords.Any(w => !string.IsNullOrEmpty(w) && lower.Contains(w.ToLowerInvariant()));
    }

    private static string FormatValue(double v) => v.ToString("N0", EnUs);
    private static string FormatRatio(double v) => "x" + v.ToString("0.00", EnUs);

    private static string EsStatName(string statType)
    {
        if (statType == "Total") return "sum";
        if (statType == "Mean") return "mean";
        if (statType == "Maximum") return "max";
        if (statType == "Minimum") return "min";
        return statType;
    }

    // liftPx is the separation from the top of the sphere, in canvas pixels.
    // scale shrinks the box for the less prominent KPIs.
    private void CreateLabel(Transform anchor, string text, float liftPx, float scale = 1f, bool leader = false)
    {
        EnsureLabelCanvas();

        var rt = new GameObject("KpiLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        // Bottom-centered pivot: the box grows upwards from the anchored point
        // instead of being centered on it, so its lower half no longer covered
        // the very sphere it belongs to.
        rt.pivot = new Vector2(0.5f, 0f);

        var bg = CreateRect(rt, "Background");
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<UnityEngine.UI.Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.75f);
        bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "Text");
        Stretch(txtRt);

        scale = Mathf.Clamp(scale, 0.6f, 1f);
        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = VisualizerUX.LabelFontSize * scale;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        txt.raycastTarget = false;
        txt.textWrappingMode = TextWrappingModes.NoWrap;
        txt.overflowMode = TextOverflowModes.Overflow;
        AssignDefaultFont(txt);
        txt.ForceMeshUpdate();

        float padX = 20f * scale;
        float padY = 12f * scale;
        VisualizerUX.FitLabelBox(txt, rt, 0f, 360f * scale, padX * 2f, padY * 2f);

        // Leader line from the bottom of the box down to the sphere. Once the
        // labels are stacked in bands this is what says which sphere each one
        // belongs to; StaggerLabelRows resizes it along with the lift.
        RectTransform connector = null;
        if (leader && liftPx > 0f)
        {
            connector = CreateRect(rt, "Connector");
            connector.anchorMin = connector.anchorMax = new Vector2(0.5f, 0f);
            connector.pivot = new Vector2(0.5f, 1f);
            connector.anchoredPosition = Vector2.zero;
            connector.sizeDelta = new Vector2(2f, liftPx);
            var line = connector.gameObject.AddComponent<UnityEngine.UI.Image>();
            line.color = new Color(1f, 1f, 1f, 0.35f);
            line.raycastTarget = false;
        }

        activeLabels.Add(new LabelInfo { anchor = anchor, rect = rt, connector = connector, liftPx = liftPx });
    }

    // Spreads the first `count` labels over `rows` stacked bands, so that two
    // neighbouring spheres never get their labels on the same line. The step is
    // the tallest label plus a margin, measured once they are all built: the
    // previous alternation (i % 2 giving 0.09f or 0f) only ever produced two
    // bands, and each was a small fraction of a label tall, so they overlapped.
    private void StaggerLabelRows(int count, int rows)
    {
        count = Mathf.Min(count, activeLabels.Count);
        if (rows <= 1 || count <= 0) return;

        float tallest = 0f;
        for (int i = 0; i < count; i++)
            if (activeLabels[i].rect != null) tallest = Mathf.Max(tallest, activeLabels[i].rect.sizeDelta.y);
        float step = tallest + 8f;

        for (int i = 0; i < count; i++)
        {
            LabelInfo info = activeLabels[i];
            info.liftPx = LabelBaseLiftPx + (i % rows) * step;
            if (info.connector != null) info.connector.sizeDelta = new Vector2(info.connector.sizeDelta.x, info.liftPx);
        }
    }

    private void EnsureLabelCanvas()
    {
        if (labelCanvas != null) return;
        labelCanvas = new GameObject("KpiLabelCanvas");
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

        declutter.Begin();
        foreach (LabelInfo info in activeLabels)
        {
            if (info.anchor == null || info.rect == null) continue;
            // Only the radius of the sphere is world space. The separation is
            // added in canvas units AFTER projecting: as a world offset (what
            // (0.06f + extraLift) * visScale used to be) it shrank on screen
            // every time the camera pulled back, until every label sat on its ball.
            float sphereRadiusWorld = info.anchor.lossyScale.y * 0.5f;
            Vector3 worldPos = info.anchor.position + Vector3.up * sphereRadiusWorld;
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            bool onScreen = screenPos.z > 0f;

            if (onScreen)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(labelCanvasRect, screenPos, null, out Vector2 localPoint);
                info.rect.anchoredPosition = localPoint + new Vector2(0f, info.liftPx);
                declutter.Add(info.rect, 0);
            }
            else if (info.rect.gameObject.activeSelf) info.rect.gameObject.SetActive(false);
        }
        declutter.Resolve();
    }

    public void ResetSelection() { columns = new string[0]; renderPending = false; }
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
        foreach (LabelInfo info in activeLabels) if (info.rect != null) Destroy(info.rect.gameObject);
        activeLabels.Clear();
    }

    // ── UI helpers shared with other visualizers ────────────

    private void CreateQualityToggle()
    {
        if (qualityToggleCanvas != null) Destroy(qualityToggleCanvas);
        qualityToggleCanvas = VisualizerUI.CreateQualityToggle("QualityToggle", false, OnQualityToggle);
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
