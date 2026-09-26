using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

/// <summary>
/// CorrelationNetworkVisualizer — grafo de red de correlaciones en AR.
/// Cada columna numérica es una esfera flotante en el espacio 3D.
/// Las correlaciones significativas aparecen como cilindros que las conectan:
///   - Azul = correlación positiva
///   - Rojo  = correlación negativa
///   - Grosor y opacidad = fuerza de la correlación
/// Un algoritmo de física force-directed atrae columnas correlacionadas
/// y repele las independientes, formando clusters naturales en el espacio.
/// Sigue exactamente el mismo patrón de código que CorrelationVisualizer.
/// </summary>
public class CorrelationNetworkVisualizer : MonoBehaviour, IDataVisualizer
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;
    private GameObject thresholdPanelCanvas;
    private TMP_Text thresholdValueText;
    private TMP_Text edgeCountText;
    private readonly List<Button> thresholdPresetButtons = new List<Button>();
    private static readonly float[] ThresholdPresets = { 0.15f, 0.30f, 0.50f, 0.70f };

    [Header("Configuration")]
    public string[] columns;
    [Tooltip("Solo se dibujan aristas con |r| mayor que este umbral.")]
    [Range(0f, 1f)] public float correlationThreshold = 0.30f;
    [Tooltip("Radio de las esferas nodo.")]
    public float nodeRadius = 0.11f;
    [Tooltip("Radio del espacio donde se distribuyen los nodos inicialmente.")]
    public float layoutRadius = 0.55f;
    [Tooltip("Número de pasos de física para asentar el grafo antes de mostrarlo.")]
    public int physicsWarmupSteps = 120;

    [Header("Physics")]
    public float repelForce   = 0.018f;
    public float attractForce = 0.006f;
    public float centerForce  = 0.002f;
    public float damping      = 0.85f;
    public float heightSpring = 0.005f;

    [Header("Colors")]
    // Same pair as CorrelationVisualizer, for the same reason: this is the same fact
    // -- the sign of r -- so it has to read the same way in both views. The green and
    // orange that used to be here were a green/orange pair, which is the one a
    // deuteranope cannot separate, and it disagreed with the matrix view besides.
    public Color colorPositive = new Color(0.83f, 0.37f, 0f);  // Okabe-Ito vermillion
    public Color colorNegative = new Color(0f, 0.45f, 0.70f);  // Okabe-Ito blue

    [Header("Animation")]
    public float nodeRiseDuration = 1.2f;
    public float nodeRiseDelay    = 0.08f;
    public float edgeFadeDuration = 0.8f;

    // ── Callback ──────────────────────────────────────────────────────────────
    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }

    // ── Private state ─────────────────────────────────────────────────────────

    private readonly List<GameObject> spawned = new List<GameObject>();
    private GridFloorDrawer           gridFloorDrawer;
    private UnifiedTrackable          unifiedTrackable;
    private bool                      renderPending;

    // nodos y aristas
    private readonly List<NodeData>    nodes = new List<NodeData>();
    private readonly List<EdgeData>    edges = new List<EdgeData>();
    private readonly List<float>       nodeRestY = new List<float>();

    // animación
    private bool  isAnimating;
    private float animElapsed;
    private float animTotalDuration;

    // labels
    private GameObject    labelCanvas;
    private RectTransform labelCanvasRect;
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();
    private readonly List<(Transform anchor, RectTransform label)> activeLabels
        = new List<(Transform, RectTransform)>();

    // prompt
    private GameObject     promptCanvas;
    private TMP_InputField promptInput;
    private TMP_Text       promptStatus;
    private Image          promptInputBg;
    private Color          promptInputBgBaseColor;
    private RectTransform  suggestionsContainer;
    private readonly List<GameObject> suggestionButtons  = new List<GameObject>();
    private readonly List<Image>      suggestionImages   = new List<Image>();
    private readonly List<string>     currentSuggestions = new List<string>();
    private int  selectedSuggestion = -1;
    private bool reactivatePrompt;
    private bool collapseSelectionPending;
    private bool pendingComma;
    private string commaBase   = "";
    private bool suppressChange;

    private static readonly Color SuggestionNormalColor   = new Color(0.16f, 0.16f, 0.20f, 1f);
    private static readonly Color SuggestionSelectedColor = new Color(0.50f, 0.50f, 0.50f, 1f);
    private static readonly Color FocusedFieldColor       = new Color(0.15f, 0.60f, 1.00f, 0.35f);

    // ── Data classes ──────────────────────────────────────────────────────────

    private class NodeData
    {
        public string      colName;
        public GameObject  go;
        public Vector3     position;
        public Vector3     velocity;
        public Color       color;
        public float       animDelay;
    }

    private class EdgeData
    {
        public int         i, j;
        public float       r;        // Pearson correlation
        public GameObject  go;       // cylinder
        public GameObject  pulseGo;  // glowing dot that travels A->B
        public float       animDelay;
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
            Debug.Log("[Tracking] CorrelationNetworkVisualizer connected to UnifiedTrackable");
        }
    }

    void OnDestroy()
    {
        if (unifiedTrackable != null)
            unifiedTrackable.OnTrackingChanged -= OnTrackingChanged;
        if (labelCanvas != null) Destroy(labelCanvas);
        if (thresholdPanelCanvas != null) Destroy(thresholdPanelCanvas);
    }

    void Update()
    {
        // Every visualizer lives on the same GameObject, so all of them tick every
        // frame even though Main_Menu only ever activates one. isActiveViz already
        // tracked which one that is and nothing outside OnTrackingChanged read it.
        if (!isActiveViz) return;
        if (isAnimating) UpdateAnimation();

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

        bool tab = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        if (tab && promptCanvas != null && promptInput != null)
        {
            if (!promptInput.isFocused)
            {
                if (EventSystem.current != null)
                    EventSystem.current.SetSelectedGameObject(promptInput.gameObject);
                promptInput.ActivateInputField(); promptInput.Select();
            }
            return;
        }

        if (promptInput == null || !promptInput.isFocused) return;
        if (suggestionsContainer == null || !suggestionsContainer.gameObject.activeSelf) return;

        bool down = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
        bool up   = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;
        if (down) MoveSuggestionSelection(1);
        else if (up) MoveSuggestionSelection(-1);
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
            Debug.Log("[Tracking] CorrelationNetworkVisualizer TRACKED");
            if (renderPending || (columns != null && columns.Length > 0))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] CorrelationNetworkVisualizer LOST");
            Clear();
        }
    }

    // ── Entry point ───────────────────────────────────────────────────────────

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
        if (promptCanvas != null) { Destroy(promptCanvas); promptCanvas = null; }
        promptInput = null; promptStatus = null;
        ClearSuggestions(); suggestionsContainer = null;
    }

    private void CancelPrompt() { ClosePrompt(); onCancel?.Invoke(); }

    public void SetColumnsAndRender(string[] cols)
    {
        columns = cols;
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

    // ── Prompt UI ─────────────────────────────────────────────────────────────

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("NetworkColumnPrompt");
        var cvs = canvasGo.AddComponent<Canvas>();
        cvs.renderMode = RenderMode.ScreenSpaceOverlay; cvs.sortingOrder = 100;
        var sc = canvasGo.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        var bg = CreateRect(canvasGo.transform, "BG"); Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.60f);

        var panel = CreateRect(canvasGo.transform, "Panel");
        AnchorCenter(panel, new Vector2(660, 330), Vector2.zero);
        panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.10f, 0.16f, 0.98f);

        // title
        var titleRt = CreateRect(panel, "Title");
        titleRt.anchorMin = new Vector2(0f, 1f); titleRt.anchorMax = new Vector2(1f, 1f);
        titleRt.pivot = new Vector2(0.5f, 1f); titleRt.sizeDelta = new Vector2(-40, 50);
        titleRt.anchoredPosition = new Vector2(0f, -18f);
        var titleTxt = titleRt.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Correlation network:"; titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center; titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        // subtitle
        var subRt = CreateRect(panel, "Sub");
        subRt.anchorMin = new Vector2(0f, 1f); subRt.anchorMax = new Vector2(1f, 1f);
        subRt.pivot = new Vector2(0.5f, 1f); subRt.sizeDelta = new Vector2(-60, 52);
        subRt.anchoredPosition = new Vector2(0f, -76f);
        var subTxt = subRt.gameObject.AddComponent<TextMeshProUGUI>();
        subTxt.text = "Enter column names separated by commas.\nSpheres = columns · Red lines = positive · Blue lines = negative · Thickness = strength.";
        subTxt.fontSize = 14; subTxt.alignment = TextAlignmentOptions.Center;
        subTxt.color = new Color(0.75f, 0.75f, 0.80f, 1f);
        AssignDefaultFont(subTxt);

        // input
        var inputGo = new GameObject("Input", typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(540, 64), new Vector2(0f, 4f));
        var inputBg = inputGo.AddComponent<Image>(); inputBg.color = new Color(1f, 1f, 1f, 0.16f);

        var ta = new GameObject("TA", typeof(RectTransform)); ta.transform.SetParent(inputRt, false);
        var taRt = ta.GetComponent<RectTransform>();
        taRt.anchorMin = Vector2.zero; taRt.anchorMax = Vector2.one;
        taRt.sizeDelta = new Vector2(-16, -8); taRt.anchoredPosition = Vector2.zero;
        ta.AddComponent<RectMask2D>();

        var placeholder = CreateText(taRt, "PH", "temperatura, presion, rpm...", 24,
            TextAlignmentOptions.Left, new Color(0.75f, 0.75f, 0.75f, 0.70f));
        var textTxt = CreateText(taRt, "T",
            columns != null ? string.Join(", ", columns) : "", 24,
            TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = textTxt; input.placeholder = placeholder;
        input.textViewport = taRt;
        input.text = columns != null ? string.Join(", ", columns) : "";
        input.onSubmit.AddListener(_ => OnPromptSubmit());
        input.onValueChanged.AddListener(OnPromptTextChanged);
        input.customCaretColor = true; input.caretColor = colorPositive;
        input.caretWidth = 3; input.caretBlinkRate = 0.85f;
        promptInput = input; promptInputBg = inputBg; promptInputBgBaseColor = inputBg.color;
        input.onSelect.AddListener(_ => OnPromptFocus(true));
        input.onDeselect.AddListener(_ => OnPromptFocus(false));

        // status
        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0f); statusRt.anchorMax = new Vector2(1f, 0f);
        statusRt.pivot = new Vector2(0.5f, 0f); statusRt.sizeDelta = new Vector2(-40, 40);
        statusRt.anchoredPosition = new Vector2(0f, 64f);
        promptStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        promptStatus.text = ""; promptStatus.fontSize = 16;
        promptStatus.alignment = TextAlignmentOptions.Center;
        promptStatus.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(promptStatus);

        // buttons
        var analyzeBtn = CreateButton(panel, "Analyze", "Build network", 20);
        AnchorCenter(analyzeBtn.GetComponent<RectTransform>(), new Vector2(220, 56), new Vector2(-120f, -116f));
        analyzeBtn.onClick.AddListener(OnConfirm);

        var cancelBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(120f, -116f));
        cancelBtn.onClick.AddListener(CancelPrompt);

        // suggestions
        var suggRt = CreateRect(panel, "Suggestions");
        suggRt.anchorMin = new Vector2(0.5f, 0.5f); suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f); suggRt.sizeDelta = new Vector2(540, 0);
        suggRt.anchoredPosition = new Vector2(0f, -36f); suggRt.gameObject.SetActive(false);
        suggestionsContainer = suggRt;

        return canvasGo;
    }

    // ── Autocomplete (idéntico a CorrelationVisualizer — comma-separated) ─────

    private void OnPromptTextChanged(string value)
    {
        string current = SuggestionUtils.OnInputChanged(promptInput, ref pendingComma, ref commaBase, ref suppressChange, value, RefreshSuggestions);
        string raw  = current ?? "";
        int    caret = promptInput.caretPosition;
        string term  = ExtractCurrentTerm(raw, caret).Trim().ToLowerInvariant();
        RefreshSuggestions(term);
    }

    private void RefreshSuggestions(string term)
    {
        ClearSuggestions();
        if (suggestionsContainer == null || dataProcessor == null || !dataProcessor.HasData || term.Length == 0)
        { suggestionsContainer?.gameObject.SetActive(false); return; }

        var matches = dataProcessor.Columns
            .Where(c => !string.IsNullOrEmpty(c) && c.ToLowerInvariant().Contains(term))
            .Take(5).ToList();

        if (matches.Count == 0) { suggestionsContainer.gameObject.SetActive(false); return; }
        suggestionsContainer.gameObject.SetActive(true);
        suggestionsContainer.sizeDelta = new Vector2(540, matches.Count * 40);

        for (int i = 0; i < matches.Count; i++)
        {
            var btn = CreateButton(suggestionsContainer, "S", matches[i], 18);
            btn.transition = Selectable.Transition.None;
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f); rt.sizeDelta = new Vector2(0f, 40f);
            rt.anchoredPosition = new Vector2(0f, -i * 40f);
            var img = btn.GetComponent<Image>(); img.color = SuggestionNormalColor;
            string cap = matches[i];
            btn.onClick.AddListener(() => ApplySuggestion(cap));
            var h = btn.gameObject.AddComponent<SuggestionHover>();
            int ci = i; h.index = ci;
            h.onHover = idx => { selectedSuggestion = idx; UpdateSuggestionHighlight(); };
            suggestionButtons.Add(btn.gameObject); suggestionImages.Add(img);
        }
        currentSuggestions.Clear(); currentSuggestions.AddRange(matches);
        selectedSuggestion = -1; UpdateSuggestionHighlight();
    }

    private void UpdatePlaceholderFromColumns()
    {
        if (promptInput?.placeholder == null || dataProcessor == null || !dataProcessor.HasData) return;
        var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(4).ToList();
        if (cols.Count > 0) (promptInput.placeholder as TextMeshProUGUI).text = string.Join(", ", cols);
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
        if (promptInput == null) return;
        string raw   = promptInput.text ?? "";
        int    caret = promptInput.caretPosition;
        int    start = FindSegmentStart(raw, caret);
        int    end   = FindSegmentEnd(raw, caret);
        string newText = raw.Substring(0, start) + col + raw.Substring(end);
        commaBase = newText; pendingComma = true;
        suppressChange = true;
        promptInput.text = newText;
        promptInput.caretPosition = start + col.Length;
        suppressChange = false;
        reactivatePrompt = true;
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

    private static int FindSegmentStart(string s, int caret)
    {
        int i = Mathf.Min(caret, s.Length) - 1;
        while (i >= 0 && s[i] != ',') i--;
        return i + 1;
    }

    private static int FindSegmentEnd(string s, int caret)
    {
        int i = Mathf.Min(caret, s.Length);
        while (i < s.Length && s[i] != ',') i++;
        return i;
    }

    private static int FindSegmentIndex(string s, int caret)
    {
        int count = 0;
        for (int i = 0; i < Mathf.Min(caret, s.Length); i++)
            if (s[i] == ',') count++;
        return count;
    }

    private static string ExtractCurrentTerm(string s, int caret)
    {
        int start = FindSegmentStart(s, caret);
        int end   = FindSegmentEnd(s, caret);
        return s.Substring(start, end - start);
    }

    private void OnConfirm()
    {
        string raw = promptInput != null ? promptInput.text : "";
        if (!dataProcessor.HasData) { ShowPromptError("No data loaded."); return; }

        var nombres = (raw ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (nombres.Count < 2) { ShowPromptError("Enter at least 2 columns separated by commas."); return; }

        foreach (string n in nombres)
        {
            if (!dataProcessor.NumericData.ContainsKey(n))
            { ShowPromptError($"Column '{n}' does not exist or is not numeric."); return; }
            // A constant column has no correlation with anything: Pearson reports 0
            // for it, which reads as "unrelated" rather than "undefined".
            if (VisualizerUX.IsConstant(dataProcessor.NumericData[n]))
            { ShowPromptError($"Column '{n}' has a single value: correlation is undefined for a constant column."); return; }
        }

        string repetida = VisualizerUX.FirstDuplicate(nombres);
        if (repetida != null)
        { ShowPromptError($"Column '{repetida}' is repeated: it would link to itself at 1.0."); return; }

        ClosePrompt();
        SetColumnsAndRender(nombres.ToArray());
    }

    private void ShowPromptError(string msg)
    {
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
    }

    // ── Pearson correlation ───────────────────────────────────────────────────

    // ── Force-directed layout ─────────────────────────────────────────────────

    private void RunPhysics(int steps, double[,] corrMatrix)
    {
        int n = nodes.Count;
        for (int step = 0; step < steps; step++)
        {
            for (int i = 0; i < n; i++)
            {
                Vector3 force = Vector3.zero;

                // repulsion de todos los demás
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    Vector3 d    = nodes[i].position - nodes[j].position;
                    float   dist = Mathf.Max(d.magnitude, 0.25f);
                    force += d.normalized * (repelForce / (dist * dist));
                }

                // atracción por correlación fuerte
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    float absR = Mathf.Abs((float)corrMatrix[i, j]);
                    if (absR < correlationThreshold) continue;
                    Vector3 d = nodes[j].position - nodes[i].position;
                    force += d * (attractForce * absR * absR);
                }

                // pull al centro solo en XZ para no aplanar la altura
                force.x += -nodes[i].position.x * centerForce;
                force.z += -nodes[i].position.z * centerForce;

                force.y += (nodeRestY[i] - nodes[i].position.y) * heightSpring;

                nodes[i].velocity += force;
                nodes[i].velocity *= damping;
                nodes[i].position += nodes[i].velocity;
                // clamp XZ e Y por separado para preservar el volumen vertical
                Vector3 p = nodes[i].position;
                Vector2 xz = new Vector2(p.x, p.z);
                float maxR = layoutRadius * 1.4f;
                if (xz.magnitude > maxR) xz = xz.normalized * maxR;
                float minY = nodeRadius + 0.03f;
                float maxY = minY + layoutRadius * 2.2f + 0.3f;
                p.x = xz.x; p.z = xz.y;
                p.y = Mathf.Clamp(p.y, minY, maxY);
                nodes[i].position = p;
            }
        }
    }

    // ── Render ────────────────────────────────────────────────────────────────

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData || columns == null || columns.Length < 2)
        {
            Debug.LogError("[Network] At least 2 numeric columns required.");
            return;
        }

        foreach (var col in columns)
            if (!dataProcessor.NumericData.ContainsKey(col))
            { Debug.LogError($"[Network] Column '{col}' not found."); return; }

        int n = columns.Length;

        // ── Calcular matriz de correlación ────────────────────────────────
        double[,] corr = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                corr[i, j] = i == j ? 1.0
                    : VisualizerUX.PearsonCorrelation(
                        dataProcessor.NumericData[columns[i]],
                        dataProcessor.NumericData[columns[j]]);

        // ── Height = how strongly a column relates to all the others ───────
        // This axis used to be `layoutRadius * 0.6 * (i/(n-1) - 0.5)` plus a random
        // offset of up to ±0.3·layoutRadius: the column's position in the input array,
        // buried under noise of the same amplitude as the signal. RunPhysics then held
        // every node at that height on a spring, deliberately, to keep the diagram
        // looking three-dimensional -- so the most salient channel in an AR view
        // carried nothing at all, and the same file drew differently on every render.
        //
        // Mean |r| against the rest is the natural quantity for this layout: a column
        // that moves with everything sits high, an independent one sits low. It is
        // already on a 0..1 scale, so heights are comparable between datasets too.
        nodes.Clear(); edges.Clear(); nodeRestY.Clear();
        var strength = new float[n];
        for (int i = 0; i < n; i++)
        {
            double acc = 0;
            for (int j = 0; j < n; j++)
                if (i != j) acc += System.Math.Abs(corr[i, j]);
            strength[i] = n > 1 ? (float)(acc / (n - 1)) : 0f;
            nodeRestY.Add(nodeRadius + 0.05f + Mathf.Clamp01(strength[i]) * layoutRadius * 1.2f);
        }
        for (int i = 0; i < n; i++)
        {
            // Evenly spaced on the ring, no jitter: the same data has to draw the same
            // picture twice.
            float angle = (i / (float)n) * Mathf.PI * 2f;
            nodes.Add(new NodeData
            {
                colName  = columns[i],
                position = new Vector3(Mathf.Cos(angle) * layoutRadius, nodeRestY[i], Mathf.Sin(angle) * layoutRadius),
                velocity = Vector3.zero,
                color    = VisualizerUX.ClusterColor(i),
                animDelay= i * nodeRiseDelay,
            });
        }

        // ── Force-directed layout (precalentamiento) ───────────────────────
        RunPhysics(physicsWarmupSteps, corr);

        // The old "guarantee a minimum vertical gap" pass is gone with the decorative
        // axis it served: pushing nodes apart in Y now rewrites the value it encodes.

        // ── Spawn nodos (esferas) ──────────────────────────────────────────
        float startTime = Time.time;
        for (int i = 0; i < n; i++)
        {
            var nd = nodes[i];
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.transform.SetParent(transform);
            go.transform.localPosition = nd.position;
            go.transform.localScale    = Vector3.zero;
            Destroy(go.GetComponent<SphereCollider>());

            var mat = VisualizerUX.CreateMaterial(go.GetComponent<Renderer>().sharedMaterial);
            mat.color = nd.color;
            // emissive si URP
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", nd.color * 0.35f);
            }
            go.GetComponent<Renderer>().material = mat;

            nd.go        = go;
            nd.animDelay = startTime + i * nodeRiseDelay;
            spawned.Add(go);

            // etiqueta del nodo
            CreateLabel(go.transform, nd.colName);
        }

        // ── Spawn aristas (cilindros) ──────────────────────────────────────
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                float r = (float)corr[i, j];
                if (Mathf.Abs(r) < correlationThreshold) continue;

                var edge = new EdgeData { i = i, j = j, r = r, animDelay = startTime + nodeRiseDuration + (i + j) * 0.04f };

                // cilindro entre los dos nodos
                var cyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                cyl.transform.SetParent(transform);
                Destroy(cyl.GetComponent<CapsuleCollider>());

                Color edgeColor = r > 0 ? colorPositive : colorNegative;

                Shader lineShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                var mat = VisualizerUX.CreateMaterial(lineShader);
                mat.color = new Color(edgeColor.r, edgeColor.g, edgeColor.b, 0f);
                cyl.GetComponent<Renderer>().material = mat;

                PositionEdgeCylinder(cyl, nodes[i].position, nodes[i].position, Mathf.Abs(r), 0f);
                cyl.SetActive(false);

                // pulso viajero: esferita brillante que recorre la arista
                var pulse = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                pulse.transform.SetParent(transform);
                Destroy(pulse.GetComponent<SphereCollider>());
                pulse.transform.localScale = Vector3.zero;
                var pulseMat = VisualizerUX.CreateMaterial(lineShader);
                pulseMat.color = new Color(edgeColor.r, edgeColor.g, edgeColor.b, 0f);
                if (pulseMat.HasProperty("_EmissionColor"))
                {
                    pulseMat.EnableKeyword("_EMISSION");
                    pulseMat.SetColor("_EmissionColor", edgeColor * 2f);
                }
                pulse.GetComponent<Renderer>().material = pulseMat;
                pulse.SetActive(false);

                edge.go = cyl;
                edge.pulseGo = pulse;
                edges.Add(edge);
                spawned.Add(cyl);
                spawned.Add(pulse);
            }
        }

        // ── Suelo ──────────────────────────────────────────────────────────
        if (gridFloorDrawer != null) gridFloorDrawer.Redraw(layoutRadius * 3f, layoutRadius * 3f);

        // etiqueta global
        // Say what each channel is: height is the only one a viewer would otherwise
        // have to guess at, and it used to mean nothing.
        CreateLabel(transform, $"Correlation network | {n} nodes | {edges.Count} edges | |r|>{correlationThreshold:0.0}"
            + " | node height = mean |r| with every other column | tube thickness = |r| | colour = sign");

        // ── Arrancar animación ─────────────────────────────────────────────
        animTotalDuration = nodeRiseDuration + n * nodeRiseDelay + edgeFadeDuration + edges.Count * 0.04f;
        animElapsed  = 0f;
        isAnimating  = true;
        CreateQualityToggle();
        BuildThresholdPanel();

        Debug.Log($"[Network] Render: {n} nodes, {edges.Count} edges, |r|>{correlationThreshold}");
    }

    // ── Cylinder helper ───────────────────────────────────────────────────────

    private void PositionEdgeCylinder(GameObject cyl, Vector3 a, Vector3 b, float absR, float trim)
    {
        Vector3 dir = (b - a).normalized;
        Vector3 a2 = a + dir * trim;
        Vector3 b2 = b - dir * trim;
        Vector3 mid = (a2 + b2) * 0.5f;
        float   len = Mathf.Max(Vector3.Distance(a2, b2), 0.02f);
        float   w   = 0.0025f + absR * 0.008f;

        cyl.transform.localPosition = mid;
        cyl.transform.localScale    = new Vector3(w, len * 0.5f, w);
        cyl.transform.up            = transform.TransformDirection(dir);
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        t = Mathf.Clamp01(t);
        return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
    }

    // ── Animation ─────────────────────────────────────────────────────────────

    private void UpdateAnimation()
    {
        animElapsed += Time.deltaTime;

        // nodos: escala desde 0 con delay escalonado
        foreach (var nd in nodes)
        {
            if (nd.go == null) continue;
            float local = Mathf.Clamp01((Time.time - nd.animDelay) / nodeRiseDuration);
            float eased = 1f - Mathf.Pow(1f - local, 3f);
            float size  = nodeRadius * eased;
            nd.go.transform.localScale = Vector3.one * size * 2f;
        }

        // aristas: draw-in elastico + pulso viajero + latido final
        foreach (var ed in edges)
        {
            if (ed.go == null) continue;
            float local = Mathf.Clamp01((Time.time - ed.animDelay) / edgeFadeDuration);
            if (local <= 0f) continue;

            Vector3 aP = nodes[ed.i].position;
            Vector3 bP = nodes[ed.j].position;
            float absR = Mathf.Abs(ed.r);
            float targetA = 0.4f + absR * 0.6f;

            // 1. crecimiento A->B con overshoot elastico
            float growT = Mathf.Clamp01(local / 0.65f);
            float easedGrow = EaseOutBack(growT);
            Vector3 head = Vector3.Lerp(aP, bP, Mathf.Clamp(easedGrow, 0.001f, 1.12f));

            ed.go.SetActive(true);
            PositionEdgeCylinder(ed.go, aP, head, absR, 0f);

            // engorde extra mientras crece + latido al asentar
            float fatWhileGrowing = 1f + (1f - growT) * 0.9f;
            float beat = 0f;
            if (local > 0.65f)
            {
                float k = (local - 0.65f) / 0.35f;
                beat = Mathf.Sin(k * Mathf.PI) * 0.55f * (0.5f + absR);
            }
            float widthMul = fatWhileGrowing + beat;
            var s = ed.go.transform.localScale;
            ed.go.transform.localScale = new Vector3(s.x * widthMul, s.y, s.z * widthMul);

            var mat = ed.go.GetComponent<Renderer>().material;
            Color c = mat.color;
            c.a = targetA * Mathf.Clamp01(growT * 1.2f) + beat * 0.25f;
            mat.color = c;

            // 2. pulso viajero A->B
            if (ed.pulseGo != null)
            {
                if (local >= 1f)
                {
                    ed.pulseGo.SetActive(false);
                }
                else
                {
                    ed.pulseGo.SetActive(true);
                    ed.pulseGo.transform.localPosition = Vector3.Lerp(aP, bP, 1f - Mathf.Pow(1f - local, 3f));
                    float pulseScale = (0.02f + absR * 0.03f) * (Mathf.Sin(local * Mathf.PI) * 0.7f + 0.5f);
                    ed.pulseGo.transform.localScale = Vector3.one * Mathf.Max(pulseScale, 0.001f);
                    var pm = ed.pulseGo.GetComponent<Renderer>().material;
                    Color pc = pm.color;
                    pc.a = Mathf.Sin(local * Mathf.PI);
                    pm.color = pc;
                }
            }

            // 3. fijar estado final
            if (local >= 1f)
                PositionEdgeCylinder(ed.go, aP, bP, absR, 0f);
        }

        float allDone = nodeRiseDuration + nodes.Count * nodeRiseDelay + edgeFadeDuration + edges.Count * 0.04f;
        if (animElapsed >= allDone) isAnimating = false;
    }

    // ── Labels ────────────────────────────────────────────────────────────────

    private void CreateLabel(Transform anchor, string text)
    {
        EnsureLabelCanvas();
        var rt = new GameObject("NetLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "BG"); Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.75f); bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "T");
        txtRt.anchorMin = new Vector2(0.04f, 0.10f); txtRt.anchorMax = new Vector2(0.96f, 0.90f);
        txtRt.sizeDelta = Vector2.zero; txtRt.anchoredPosition = Vector2.zero;

        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text; txt.fontSize = VisualizerUX.LabelFontSize;
        txt.alignment = TextAlignmentOptions.Center; txt.color = Color.white;
        txt.raycastTarget = false; AssignDefaultFont(txt);

        VisualizerUX.FitLabelBox(txt, rt, 100f);
        activeLabels.Add((anchor, rt));
    }

    private void EnsureLabelCanvas()
    {
        if (labelCanvas != null) return;
        labelCanvas = new GameObject("NetworkLabelCanvas");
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
            Vector3 sp = cam.WorldToScreenPoint(
                VisualizerUX.LabelWorldPosition(anchor, scale, nodeRadius * 2.5f));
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

    // ── Clear ─────────────────────────────────────────────────────────────────

    public void ResetSelection() { columns = new string[0]; renderPending = false; }
    public void Clear()
    {
        isAnimating = false; animElapsed = 0f;
        renderPending = false;
        if (showQuality)
        {
            showQuality = false;
            if (dataQualityVisualizer != null) dataQualityVisualizer.Clear();
        }
        if (gridFloorDrawer != null) gridFloorDrawer.ClearGrid();
        DestroyQualityToggle();
        DestroyThresholdPanel();
        nodes.Clear(); edges.Clear(); nodeRestY.Clear();
        VisualizerUX.DestroySpawned(spawned);
        foreach (var (_, label) in activeLabels) if (label != null) Destroy(label.gameObject);
        activeLabels.Clear();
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
        if (thresholdPanelCanvas != null) thresholdPanelCanvas.SetActive(visible);
        if (gridFloorDrawer != null) gridFloorDrawer.enabled = visible;
    }

    // ── Threshold control panel ───────────────────────────────────────────────

    private void BuildThresholdPanel()
    {
        DestroyThresholdPanel();
        thresholdPanelCanvas = new GameObject("ThresholdPanel");
        var canvas = thresholdPanelCanvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;
        var scaler = thresholdPanelCanvas.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        thresholdPanelCanvas.AddComponent<GraphicRaycaster>();

        var panelGO = new GameObject("Panel");
        panelGO.transform.SetParent(thresholdPanelCanvas.transform, false);
        var panelRT = panelGO.AddComponent<RectTransform>();
        panelRT.anchorMin = new Vector2(0.5f, 0f);
        panelRT.anchorMax = new Vector2(0.5f, 0f);
        panelRT.pivot = new Vector2(0.5f, 0f);
        panelRT.anchoredPosition = new Vector2(0f, 20f);
        panelRT.sizeDelta = new Vector2(620f, 184f);
        var panelImg = panelGO.AddComponent<Image>();
        panelImg.color = new Color(0.10f, 0.10f, 0.16f, 0.92f);

        thresholdValueText = CreatePanelText(panelGO.transform, "|r| > " + correlationThreshold.ToString("0.00"),
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -10f), new Vector2(0f, -46f),
            24, FontStyles.Bold, Color.white);

        string[] captions = { "−", "0.15", "0.30", "0.50", "0.70", "+" };
        float[] values = { float.NaN, 0.15f, 0.30f, 0.50f, 0.70f, float.NaN };
        float btnW = 88f, gap = 8f;
        float totalW = captions.Length * btnW + (captions.Length - 1) * gap;
        float startX = -totalW * 0.5f + btnW * 0.5f;
        thresholdPresetButtons.Clear();
        for (int i = 0; i < captions.Length; i++)
        {
            var btn = CreateButton(panelGO.transform, "ThrBtn" + i, captions[i], 20);
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(btnW, 52f);
            rt.anchoredPosition = new Vector2(startX + i * (btnW + gap), 6f);
            var img = btn.GetComponent<Image>();
            int idx = i;
            if (idx == 0) btn.onClick.AddListener(() => AdjustThreshold(-0.05f));
            else if (idx == captions.Length - 1) btn.onClick.AddListener(() => AdjustThreshold(0.05f));
            else
            {
                float v = values[idx];
                btn.onClick.AddListener(() => SetThreshold(v));
                img.color = Mathf.Abs(correlationThreshold - v) < 0.001f
                    ? new Color(0.25f, 0.42f, 1f, 1f)
                    : SuggestionNormalColor;
                thresholdPresetButtons.Add(btn);
            }
        }

        edgeCountText = CreatePanelText(panelGO.transform, edges.Count + " connections visible",
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 8f), new Vector2(0f, 36f),
            15, FontStyles.Normal, new Color(0.75f, 0.75f, 0.80f, 1f));
    }

    private void DestroyThresholdPanel()
    {
        thresholdPresetButtons.Clear();
        thresholdValueText = null;
        edgeCountText = null;
        if (thresholdPanelCanvas != null) { Destroy(thresholdPanelCanvas); thresholdPanelCanvas = null; }
    }

    private void SetThreshold(float value)
    {
        correlationThreshold = Mathf.Clamp(value, 0.05f, 0.95f);
        Render();
    }

    private void AdjustThreshold(float delta)
    {
        correlationThreshold = Mathf.Clamp(Mathf.Round((correlationThreshold + delta) * 100f) / 100f, 0.05f, 0.95f);
        Render();
    }

    private static TMP_Text CreatePanelText(Transform parent, string value,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax,
        float fontSize, FontStyles style, Color color)
    {
        var go = new GameObject("PText");
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = value;
        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.Center;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
        rt.offsetMin = offsetMin; rt.offsetMax = offsetMax;
        return tmp;
    }

    // ── Static UI helpers ─────────────────────────────────────────────────────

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
