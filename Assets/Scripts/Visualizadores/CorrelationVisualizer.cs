using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

public class CorrelationVisualizer : MonoBehaviour, IDataVisualizer
{
    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    public GameObject cubePrefab;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;

    [Header("Configuration")]
    public string[] columns;
    public float footprint = 1.6f;
    public float maxHeight = 1f;
    public float cellWidthRatio = 0.75f;
    [Tooltip("Minimum divisor used to calculate cell size. With few columns (2-4, typical for correlations) it prevents cells from becoming huge by dividing the footprint by too little.")]
    public float minGridDivisions = 5f;
    public Color colorNegative = new Color(0f, 0.45f, 0.70f);  // Okabe-Ito blue, colorblind-safe
    public Color colorZero = new Color(0.79f, 0.80f, 0.82f);      // gris
    public Color colorPositive = new Color(0.83f, 0.37f, 0f);  // Okabe-Ito vermillion, colorblind-safe
    public Color colorDiagonal = new Color(0.35f, 0.35f, 0.38f);  // flat dark tile: r=1 trivial, not a tower

    private List<GameObject> spawned = new List<GameObject>();
    private GridFloorDrawer gridFloorDrawer;
    private UnifiedTrackable unifiedTrackable;
    private bool renderPending;
    private bool isAnimating;
    private float animElapsed;
    private float animDuration = 1.1f;
    private float animMaxDelay;
    private class AnimCube { public GameObject go; public Vector3 targetPos; public Vector3 targetScale; public float delay; }
    private readonly List<AnimCube> animCubes = new List<AnimCube>();

    private GameObject labelCanvas;
    private RectTransform labelCanvasRect;
    // Priority decides who keeps its spot when two boxes land on top of each other.
    // Every label used to be added at priority 0, so the tie was broken by insertion
    // order -- and the cell labels are created first, which meant the header, the axis
    // names and the legend were placed last and were the first to be shoved aside.
    private readonly List<(Transform anchor, RectTransform label, int priority)> activeLabels = new List<(Transform, RectTransform, int)>();
    private const int ChromePriority = int.MaxValue;
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();

    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }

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
            Debug.Log("[Tracking] CorrelationVisualizer connected to UnifiedTrackable");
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
            foreach (var a in animCubes)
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
            Debug.Log("[Tracking] CorrelationVisualizer TRACKED");
            if (renderPending || (columns != null && columns.Length > 0))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] CorrelationVisualizer LOST");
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
        if (dataProcessor == null || !dataProcessor.HasData || columns == null || columns.Length < 2) return false;
        foreach (var c in columns)
            if (string.IsNullOrEmpty(c) || !dataProcessor.NumericData.ContainsKey(c)) return false;
        SetColumnsAndRender(columns);
        return true;
    }

    // ── Opening / closing the prompt ────────────────────────────────────────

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
        var canvasGo = new GameObject("CorrelationColumnPrompt");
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
        titleTxt.text = "Columns to compare:";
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
        subtitleTxt.text = "Separate by commas, e.g.: sales, temperature, advertising spend";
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

        string initialValue = columns != null ? string.Join(", ", columns) : "";
        var placeholder = CreateText(taRt, "Placeholder", "sales, temperature, advertising spend...", 24, TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.7f));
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

        var analizarBtn = CreateButton(panel, "Analyze", "Analyze", 20);
        AnchorCenter(analizarBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(-110f, -110f));
        analizarBtn.onClick.AddListener(OnConfirm);

        var cancelarBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelarBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(110f, -110f));
        cancelarBtn.onClick.AddListener(CancelPrompt);

        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f);
        suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f);
        suggRt.sizeDelta = new Vector2(560, 0);
        suggRt.anchoredPosition = new Vector2(0f, -30f);
        suggRt.gameObject.SetActive(false);
        suggestionsContainer = suggRt;

        return canvasGo;
    }

    // ── Autocomplete on the last term after the last comma ─────────────

    private void OnPromptTextChanged(string value)
    {
        SuggestionUtils.OnInputChanged(promptInput, ref pendingComma, ref commaBase, ref suppressChange, value, RefreshSuggestions);
    }

    /// Returns the fragment of text currently being typed,
    /// i.e., everything after the last comma.
    private static string GetCurrentTerm(string fullText, out int termStartIndex)
    {
        if (string.IsNullOrEmpty(fullText))
        {
            termStartIndex = 0;
            return "";
        }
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

        // Columns already typed before the current comma, to avoid suggesting them again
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
            suggestionsContainer.gameObject.SetActive(false);
            return;
        }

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

    /// Replaces only the term being typed (after the last comma)
    /// with the chosen suggestion, and leaves the cursor ready to continue typing.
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

    // ── Confirmation: parsing, validation and rendering ───────────────────────────

    private void OnConfirm()
    {
        string raw = promptInput != null ? promptInput.text : "";

        if (!dataProcessor.HasData)
        {
            ShowPromptError("No data loaded.");
            return;
        }

        // Split by commas, trim whitespace and discard empty entries
        // (e.g. if the user leaves an extra trailing comma).
        List<string> nombres = (raw ?? "")
            .Split(',')
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

        if (nombres.Count < 2)
        {
            ShowPromptError("Enter at least 2 columns separated by commas.");
            return;
        }

        // Validate one by one to pinpoint exactly which one fails, without
        // closing the dialog, so the user does not have to retype everything.
        foreach (string nombre in nombres)
        {
            if (!dataProcessor.NumericData.ContainsKey(nombre))
            {
                ShowPromptError("Column '" + nombre + "' does not exist or is not numeric.");
                return;
            }
            // Pearson divides by the standard deviations, so a column that never
            // varies has no correlation to report. The formula returns 0 for it,
            // which on screen reads as "no relationship" instead of "cannot be
            // computed" — a whole row and column of honest-looking zeros.
            if (VisualizerUX.IsConstant(dataProcessor.NumericData[nombre]))
            {
                ShowPromptError("Column '" + nombre + "' has a single value: correlation is undefined for a constant column.");
                return;
            }
        }

        string repetida = VisualizerUX.FirstDuplicate(nombres);
        if (repetida != null)
        {
            ShowPromptError("Column '" + repetida + "' is repeated: it would correlate with itself at 1.0.");
            return;
        }

        ClosePrompt();

        // Main_Menu.ClearAllVisualizers() already tears every visualizer down
        // through IDataVisualizer before this one is shown, so clearing a
        // hand-picked list of siblings here was both redundant and incomplete:
        // it named five of the thirteen and had to be re-wired in the Inspector
        // every time a visualizer was added.
        SetColumnsAndRender(nombres.ToArray());
    }

    private void ShowPromptError(string msg)
    {
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
    }

    // ── Correlation grid rendering (unchanged) ─────────────────

    public void Render()
    {
        Clear();
        animCubes.Clear();
        isAnimating = false;

        if (!dataProcessor.HasData || columns == null || columns.Length < 2)
        {
            Debug.LogError("At least 2 numeric columns are required to calculate correlations.");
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

        int n = columns.Length;
        double[,] matriz = new double[n, n];
        for (int i = 0; i < n; i++)
        {
            double[] arrI = dataProcessor.NumericData[columns[i]];
            if (arrI == null || arrI.Length == 0) { Debug.LogWarning("Columna vacía, abortando render."); return; }
        }
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                matriz[i, j] = (i == j) ? 1.0 : VisualizerUX.PearsonCorrelation(
                    dataProcessor.NumericData[columns[i]], dataProcessor.NumericData[columns[j]]);

        // minGridDivisions was a serialized field with a tooltip promising exactly
        // this and no call site at all: the divisor was Mathf.Max(1, n), so a 2-column
        // matrix split the whole footprint into two enormous cells, which is the case
        // the tooltip says it prevents. Set it to 0 in the Inspector for the old
        // fill-the-footprint behaviour.
        float spacing = footprint / Mathf.Max(minGridDivisions, n);
        float cellWidth = spacing * cellWidthRatio;
        float offset = (n - 1) * 0.5f;

        // The floor follows the matrix, which no longer always fills footprint now
        // that minGridDivisions caps the cell size.
        float gridSpan = n * spacing;
        if (gridFloorDrawer != null) gridFloorDrawer.Redraw(gridSpan, gridSpan);

        // Kept so the top-3 labels below can anchor to the cells they name.
        var cellObjects = new GameObject[n, n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                double r = matriz[i, j];
                bool esDiagonal = (i == j);
                // Height is |r|, linearly. It used to be pow(|r|, 0.7) with a 0.12
                // floor "so weak correlations stay visible", but that drew |r|=0.1 at
                // 20% of full height and |r|=0.3 at 43%, and left r=0 as a 12% tower:
                // the order was preserved and every magnitude was overstated, in the
                // one chart whose entire job is comparing strengths by eye. A weak
                // correlation is supposed to look weak; the 0.02 stub is only so a
                // near-zero cell stays clickable and distinct from the diagonal tile.
                float absR = (float)System.Math.Abs(r);
                float altura = esDiagonal
                    ? 0.015f
                    : Mathf.Max(0.02f, absR * maxHeight);

                Vector3 targetPos = new Vector3((i - offset) * spacing, altura / 2f, (j - offset) * spacing);
                Vector3 targetScale = new Vector3(cellWidth, altura, cellWidth);
                GameObject cubo = Instantiate(cubePrefab, transform);
                cubo.transform.localPosition = new Vector3(targetPos.x, 0.005f, targetPos.z);
                cubo.transform.localScale = new Vector3(cellWidth, 0.01f, cellWidth);
                cubo.GetComponent<Renderer>().material.color = esDiagonal ? colorDiagonal : ColorPorCorrelacion((float)r);
                spawned.Add(cubo);
                cellObjects[i, j] = cubo;
                // Misma animación que Distribution: barrido secuencial izquierda→derecha
                float delay = n > 1 ? (i / (float)(n - 1)) * 0.45f : 0f;
                animCubes.Add(new AnimCube { go = cubo, targetPos = targetPos, targetScale = targetScale, delay = delay });
            }
        }

        // Only the three strongest pairs get a label. Labelling every cell meant
        // n(n-1)/2 two-line boxes -- 15 of them at 6 columns, 28 at 8 -- on top of two
        // axis labels per column, and they cannot all fit however well they are
        // decluttered. Pearson is symmetric so only the upper triangle was ever
        // labelled, which halved it and was still far too many.
        // Height and colour already carry r for every cell; what the reader cannot get
        // from the picture is which pairs are the strong ones and what their numbers
        // are, so that is what the labels say.
        var pairs = new List<(int i, int j, double r)>();
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
                pairs.Add((i, j, matriz[i, j]));
        pairs.Sort((a, b) => System.Math.Abs(b.r).CompareTo(System.Math.Abs(a.r)));
        for (int k = 0; k < Mathf.Min(3, pairs.Count); k++)
        {
            var p = pairs[k];
            if (System.Math.Abs(p.r) < 0.01) continue;
            if (cellObjects[p.i, p.j] == null) continue;
            // Priority is the strength, so the strongest pair keeps the spot it earned.
            CreateLabel(cellObjects[p.i, p.j].transform,
                columns[p.i] + " x " + columns[p.j] + "\nr=" + p.r.ToString("0.00"),
                Mathf.RoundToInt((float)System.Math.Abs(p.r) * 1000f));
        }

        float edge = spacing * 0.9f;
        for (int i = 0; i < n; i++)
        {
            CreateAxisLabel(new Vector3((i - offset) * spacing, 0.05f, (n - 1 - offset) * spacing + edge), columns[i]);
            CreateAxisLabel(new Vector3((0 - offset) * spacing - edge, 0.05f, (i - offset) * spacing), columns[i]);
        }
        // Diverging legend so height + color can be read as a value.
        float legX = footprint * 0.5f + cellWidth;
        AddLegendSwatch(new Vector3(legX, 0.5f, -footprint * 0.3f), cellWidth, "-1", colorNegative);
        AddLegendSwatch(new Vector3(legX, 0.25f, 0f), cellWidth, "0", colorZero);
        AddLegendSwatch(new Vector3(legX, 0.5f, footprint * 0.3f), cellWidth, "+1", colorPositive);
        int nRows = 0;
        if (dataProcessor.NumericData.ContainsKey(columns[0])) nRows = dataProcessor.NumericData[columns[0]].Length;
        CreateAxisLabel(new Vector3(0f, maxHeight + 0.35f, -footprint * 0.5f - 0.2f), "Pearson correlation r | N=" + nRows + " | height = |r|, linear | color = sign and strength | the 3 strongest pairs are labelled");
        CreateAxisLabel(new Vector3(0f, 0.05f, footprint * 0.5f + 0.35f), "Diagonal = 1 (same column) | tall red tower = rise together");
        isAnimating = true;
        animElapsed = 0f;
        animMaxDelay = 0.45f;
        CreateQualityToggle();
    }

    private Color ColorPorCorrelacion(float r) =>
        r >= 0 ? Color.Lerp(colorZero, colorPositive, Mathf.Min(1f, r))
               : Color.Lerp(colorZero, colorNegative, Mathf.Min(1f, -r));

    private void EnsureLabelCanvas()
    {
        if (labelCanvas != null) return;
        labelCanvas = new GameObject("CorrelationLabelCanvas");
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

    private void CreateLabel(Transform anchor, string text, int priority)
    {
        EnsureLabelCanvas();

        var rt = new GameObject("CorrLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "Background");
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<UnityEngine.UI.Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.75f);
        bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "Texto");
        txtRt.anchorMin = new Vector2(0.04f, 0.1f);
        txtRt.anchorMax = new Vector2(0.96f, 0.9f);
        txtRt.sizeDelta = Vector2.zero;
        txtRt.anchoredPosition = Vector2.zero;

        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = 16;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        txt.raycastTarget = false;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;

        VisualizerUX.FitLabelBox(txt, rt, 120f);

        activeLabels.Add((anchor, rt, priority));
    }

    private void CreateAxisLabel(Vector3 localPos, string text, int priority = ChromePriority)
    {
        GameObject anchorGo = new GameObject("AxisAnchor");
        anchorGo.transform.SetParent(transform, false);
        anchorGo.transform.localPosition = localPos;
        spawned.Add(anchorGo);

        EnsureLabelCanvas();

        var rt = new GameObject("AxisLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "Background");
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<UnityEngine.UI.Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.75f);
        bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "Texto");
        txtRt.anchorMin = new Vector2(0.04f, 0.1f);
        txtRt.anchorMax = new Vector2(0.96f, 0.9f);
        txtRt.sizeDelta = Vector2.zero;
        txtRt.anchoredPosition = Vector2.zero;

        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = 14;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        txt.raycastTarget = false;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;

        VisualizerUX.FitLabelBox(txt, rt, 110f);

        activeLabels.Add((anchorGo.transform, rt, priority));
    }

    private void CreateSmallCellLabel(Transform anchor, string text, int priority = ChromePriority)
    {
        EnsureLabelCanvas();
        var rt = new GameObject("CorrValue", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        var txt = rt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = 13;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = new Color(1f, 1f, 1f, 0.92f);
        txt.raycastTarget = false;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        rt.sizeDelta = new Vector2(64f, 26f);
        activeLabels.Add((anchor, rt, priority));
    }

    private void AddLegendSwatch(Vector3 localPos, float cellWidth, string text, Color color)
    {
        GameObject sw = Instantiate(cubePrefab, transform);
        sw.transform.localPosition = new Vector3(localPos.x, 0.02f, localPos.z);
        sw.transform.localScale = new Vector3(cellWidth * 0.5f, 0.04f, cellWidth * 0.5f);
        var r = sw.GetComponent<Renderer>();
        if (r != null) r.material.color = color;
        spawned.Add(sw);
        CreateAxisLabel(localPos + Vector3.up * 0.14f, text);
    }

    private void UpdateLabelPositions()
    {
        Camera cam = Camera.main;
        if (cam == null || labelCanvasRect == null) return;
        float scale = transform.lossyScale.y;
        declutter.Begin();
        foreach (var (anchor, label, priority) in activeLabels)
        {
            if (anchor == null || label == null) continue;
            Vector3 screenPos = cam.WorldToScreenPoint(VisualizerUX.LabelWorldPosition(anchor, scale, 0.15f));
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
        animCubes.Clear();
        VisualizerUX.DestroySpawned(spawned);
        foreach (var (_, label, _) in activeLabels) if (label != null) Destroy(label.gameObject);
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