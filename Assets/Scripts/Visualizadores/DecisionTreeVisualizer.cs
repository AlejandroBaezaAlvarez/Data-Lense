using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

/// <summary>
/// DecisionTreeVisualizer — árbol de decisión 3D en AR.
/// Entrena un árbol de decisión binario con GINI sobre los datos del DataProcessor.
/// Cada nodo interno es una esfera con la condición de split.
/// Cada hoja es un cubo con la clase predicha y la confianza.
/// Las ramas son tubos cuyo grosor es proporcional al número de muestras.
/// Todo el UI está en inglés.
/// Sigue exactamente el mismo patrón de código que KPIVisualizer.
/// </summary>
public class DecisionTreeVisualizer : MonoBehaviour, IDataVisualizer
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;

    [Header("Configuration — Tree")]
    [Tooltip("Target column (categorical or numeric). The tree predicts this.")]
    public string targetColumn = "";
    [Tooltip("Feature columns used to split. Leave empty to use all numeric columns.")]
    public string[] featureColumns;
    // Capped at MaxTreeDepth: leaves double with every level, and past five the
    // row of leaves is wider than anyone can read on one screen.
    [Range(MinTreeDepth, MaxTreeDepth)] public int maxDepth = 3;
    public const int MinTreeDepth = 1;
    public const int MaxTreeDepth = 5;
    [Range(2, 50)] public int minSamples = 10;

    [Tooltip("Maximum distinct values a target column may have. A tree classifies, " +
             "so a continuous column is rejected instead of producing one class per row.")]
    [Range(2, 50)] public int maxTargetClasses = 20;

    [Header("Layout")]
    public float horizontalSpread = 1.0f;
    public float verticalStep     = 0.45f;
    public float nodeRadius       = 0.07f;
    public float leafSize         = 0.11f;

    [Header("Branches (lines)")]
    [Tooltip("Thinnest branch line. Raise both values to make lines more visible.")]
    public float branchWidthMin = 0.007f;
    [Tooltip("Thickest branch line.")]
    public float branchWidthMax = 0.035f;

    [Header("Colors")]
    public Color[] classColors = {
        new Color(0.18f, 0.80f, 0.44f),   // class 0 — green
        new Color(0.90f, 0.30f, 0.20f),   // class 1 — red
        new Color(0.22f, 0.54f, 0.86f),   // class 2 — blue
        new Color(0.95f, 0.62f, 0.07f),   // class 3 — orange
        new Color(0.60f, 0.18f, 0.80f),   // class 4 — purple
    };
    public Color colorBranch = new Color(0.55f, 0.65f, 0.80f, 0.75f);
    public Color colorSplit  = new Color(0.78f, 0.85f, 0.95f);

    [Header("Animation")]
    public float growDuration = 2.5f;
    public float nodeDelay    = 0.12f;

    // ── Callback ──────────────────────────────────────────────────────────────
    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }
    [HideInInspector] public bool isActiveViz;

    // ── Private state ─────────────────────────────────────────────────────────

    private readonly List<GameObject> spawned = new List<GameObject>();
    private GridFloorDrawer           gridFloorDrawer;
    private UnifiedTrackable          unifiedTrackable;
    private bool                      renderPending;
    private GameObject                qualityToggleCanvas;

    // animation
    private bool              isAnimating;
    private float             animElapsed;
    private List<NodeVisual>  nodeVisuals = new List<NodeVisual>();

    // labels
    private GameObject    labelCanvas;
    private RectTransform labelCanvasRect;
    // One entry per label. below = hangs under its node (leaves, which have empty
    // space beneath them) instead of floating over it; priority decides who keeps
    // its spot when two boxes land on top of each other.
    private class LabelEntry
    {
        public Transform      anchor;
        public RectTransform  rect;
        public float          revealTime;
        public bool           below;
        public bool           sizedAnchor;  // anchor is a real node with volume
        public int            priority;
        public int            order;     // creation order: stable tiebreaker
        public int            bandRow;   // leaf column, or -1 to go through the overlap pass
        public RectTransform  leader;    // line back up to the cube, band labels only
        public Vector2        anchorPoint; // where the node itself landed this frame
    }

    private const int   ChromePriority = int.MaxValue;   // header
    private const int   SplitPriority  = 1000000;        // split nodes, minus depth
    private const float LabelGap       = 4f;             // canvas units between boxes
    private const float LabelMaxLift   = 150f;           // past this a label hides instead

    // The leaf label band. A depth-5 tree ends in up to 32 leaves squeezed into the
    // same width a depth-3 one gives to 8, so their boxes cannot share one line.
    // They are dealt onto a few rows instead — every one still directly under its
    // own cube, and tied to it by a leader line so two rows down still reads as
    // belonging to something.
    private const int   MaxBandRows      = 4;
    private const float BandRowSlack     = 1.2f;   // hysteresis, see UpdateLeafBand
    private const int   CompactLeafCount = 16;     // above this, leaf labels go to one line
    private const float LeaderWidth      = 2f;

    private readonly List<LabelEntry>    activeLabels  = new List<LabelEntry>();
    private readonly List<LabelEntry>    visibleLabels = new List<LabelEntry>();
    private readonly List<LabelEntry>    bandLabels    = new List<LabelEntry>();
    private readonly List<Rect>          placedLabelRects = new List<Rect>();
    private readonly List<RectTransform> labelOrder    = new List<RectTransform>();
    private int leafCount    = 1;   // leaves in the tree currently on screen
    private int leafBandRows = 1;   // rows their labels are being dealt onto

    // prompt
    private GameObject     promptCanvas;
    private TMP_InputField promptTargetInput;
    private TMP_InputField promptFeaturesInput;
    // Depth is picked from one button per level instead of a text box: with five
    // valid values, a field that accepts 0, 7 or 9 only exists to be rejected later.
    private int promptDepth = 3;
    private readonly List<Image> depthButtons = new List<Image>();
    private TMP_Text       promptStatus;
    private Image          promptTargetBg, promptFeaturesBg;
    private Color          promptTargetBgBase, promptFeaturesBgBase;
    private RectTransform  suggestionsContainer;
    private RectTransform  targetSuggRt;
    private RectTransform  featuresSuggRt;
    private TMP_InputField activeSuggestionField;
    private TMP_InputField reactivateFieldInput;
    private TMP_InputField caretEndField;
    private readonly List<GameObject> suggestionButtons  = new List<GameObject>();
    private readonly List<Image>      suggestionImages   = new List<Image>();
    private readonly List<string>     currentSuggestions = new List<string>();
    private int  selectedSuggestion = -1;
    private bool reactivatePrompt;

    // loading overlay (animated while the tree builds)
    private GameObject       loadingCanvas;
    private readonly List<Image> loadingDots = new List<Image>();
    private RectTransform    loadingBarFill;
    private TMP_Text         loadingStatus;
    private TMP_Text         loadingPct;
    private Coroutine        spawnRoutine;
    private static Sprite    circleSprite;

    private static readonly Color SuggestionNormal   = new Color(0.16f, 0.16f, 0.20f, 1f);
    private static readonly Color SuggestionSelected = new Color(0.50f, 0.50f, 0.50f, 1f);
    private static readonly Color FocusedField       = new Color(0.15f, 0.60f, 1.00f, 0.35f);
    private static readonly Color DepthOn            = new Color(0.25f, 0.42f, 1.00f, 1f);
    private static readonly Color DepthOff           = new Color(0.16f, 0.16f, 0.20f, 1f);

    // ── Decision Tree data structures ─────────────────────────────────────────

    private class TreeNode
    {
        public bool   isLeaf;
        public string splitFeature;
        // Index of splitFeature inside featureColumns, cached so classifying a
        // sample does not have to look the name up again per node.
        public int    splitFeatureIndex = -1;
        public double splitThreshold;
        public string predictedClass;
        public float  confidence;
        public int    sampleCount;
        public int    depth;
        // Weighted vote of the node's samples per class, kept so a split merged
        // into a leaf (MergeSameClassLeaves) gets its exact confidence.
        public Dictionary<string, double> classMass;
        public TreeNode left, right;
        public Vector3 position;
        public int     nodeIndex;
        // Left-to-right order among the leaves, -1 on a split. The leaf label band
        // deals its rows from this, so a label's row depends on the tree and not on
        // where the boxes happen to land on screen this frame.
        public int     leafIndex = -1;
    }

    private class NodeVisual
    {
        public GameObject go;
        public float      delay;
        public Vector3    targetPos;
        public Vector3    startPos;
        // Fixed at spawn. The animation used to rederive it every frame, per node,
        // with a GetComponentInChildren plus a mesh-name string compare -- a hierarchy
        // search and a string match per node per frame, on an AR device, for a value
        // that never changes after the node is built.
        public float      size;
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
            Debug.Log("[Tracking] DecisionTreeVisualizer connected to UnifiedTrackable");
        }
    }

    void OnDestroy()
    {
        if (unifiedTrackable != null)
            unifiedTrackable.OnTrackingChanged -= OnTrackingChanged;
        if (labelCanvas != null) Destroy(labelCanvas);
    }

    void Update()
    {
        // Every visualizer lives on the same GameObject, so all of them tick every
        // frame even though Main_Menu only ever activates one. isActiveViz already
        // tracked which one that is and nothing outside OnTrackingChanged read it.
        if (!isActiveViz) return;
        if (loadingCanvas != null) UpdateLoadingAnimation();
        if (isAnimating) UpdateAnimation();

        if (reactivatePrompt)
        {
            reactivatePrompt = false;
            var target = reactivateFieldInput != null ? reactivateFieldInput : promptTargetInput;
            if (target != null) { target.ActivateInputField(); caretEndField = target; }
            reactivateFieldInput = null;
        }
        else if (caretEndField != null)
        {
            // ActivateInputField only takes effect in the field's LateUpdate, so the
            // caret is moved one frame later; otherwise the next keystroke (the comma
            // before a second feature) replaced the whole text.
            if (caretEndField.isFocused) caretEndField.MoveTextEnd(false);
            caretEndField = null;
        }

        // Tab: if suggestions are open accept the highlighted one (or the first),
        // otherwise jump between fields. With nothing focused, enter the first one.
        bool tab = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        if (tab && promptCanvas != null)
        {
            TMP_InputField focused = null;
            if (promptTargetInput != null && promptTargetInput.isFocused) focused = promptTargetInput;
            else if (promptFeaturesInput != null && promptFeaturesInput.isFocused) focused = promptFeaturesInput;
            if (focused != null)
            {
                if (suggestionsContainer != null && suggestionsContainer.gameObject.activeSelf && currentSuggestions.Count > 0)
                {
                    activeSuggestionField = focused;
                    int idx = (selectedSuggestion >= 0 && selectedSuggestion < currentSuggestions.Count)
                        ? selectedSuggestion : 0;
                    ApplySuggestion(currentSuggestions[idx]);
                    return;
                }
                TMP_InputField next = (focused == promptTargetInput) ? promptFeaturesInput : promptTargetInput;
                if (next != null) next.ActivateInputField();
                return;
            }
            if (promptTargetInput != null) promptTargetInput.ActivateInputField();
        }

        bool down = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
        bool up   = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;
        if (!down && !up) return;
        if (suggestionsContainer == null || !suggestionsContainer.gameObject.activeSelf) return;
        if (!((promptTargetInput != null && promptTargetInput.isFocused) ||
              (promptFeaturesInput != null && promptFeaturesInput.isFocused))) return;
        if (down) MoveSuggestion(1);
        else if (up) MoveSuggestion(-1);
    }

    // Same reason as Update(): all the visualizers share one GameObject, so an
    // inactive one would keep repositioning labels it no longer owns.
    void LateUpdate() { if (isActiveViz) UpdateLabelPositions(); }

    // ── Tracking ──────────────────────────────────────────────────────────────

    private void OnTrackingChanged(bool isTracked)
    {
        if (!isActiveViz) return;
        if (isTracked)
        {
            Debug.Log("[Tracking] DecisionTreeVisualizer TRACKED");
            bool canRerender = dataProcessor != null && dataProcessor.HasData
                && !string.IsNullOrEmpty(targetColumn) && dataProcessor.Columns.Contains(targetColumn)
                && featureColumns != null && featureColumns.Length > 0;
            if (renderPending || canRerender)
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] DecisionTreeVisualizer LOST");
            Clear();
        }

        foreach (var go in spawned) if (go != null) go.SetActive(isTracked);
        if (qualityToggleCanvas != null) qualityToggleCanvas.SetActive(isTracked);
        if (gridFloorDrawer != null) gridFloorDrawer.enabled = isTracked;
    }

    // ── Entry point ───────────────────────────────────────────────────────────

    public void ShowColumnPrompt()
    {
        isActiveViz = true;
        if (promptCanvas != null) Destroy(promptCanvas);
        promptCanvas = BuildPrompt();
        UpdatePlaceholders();
    }

    private void UpdatePlaceholders()
    {
        if (dataProcessor == null || !dataProcessor.HasData) return;
        // Like the other prompts: gray with several examples "col1, col2, col3".
        var cols = dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
        if (promptTargetInput?.placeholder is TextMeshProUGUI tph && cols.Count > 0)
            tph.text = string.Join(", ", cols);
        var nums = dataProcessor.NumericData != null
            ? dataProcessor.NumericData.Keys.Where(k => !string.IsNullOrEmpty(k)).Take(3).ToList()
            : cols;
        if (promptFeaturesInput?.placeholder is TextMeshProUGUI fph && nums.Count > 0)
            fph.text = string.Join(", ", nums);
    }

    public void ClosePrompt()
    {
        if (promptCanvas != null) { Destroy(promptCanvas); promptCanvas = null; }
        promptTargetInput = null; promptFeaturesInput = null; promptStatus = null;
        depthButtons.Clear();
        targetSuggRt = null; featuresSuggRt = null;
        reactivatePrompt = false; reactivateFieldInput = null; caretEndField = null;        ClearSuggestions(); suggestionsContainer = null; activeSuggestionField = null;
    }

    private void CancelPrompt() { isActiveViz = false; ClosePrompt(); onCancel?.Invoke(); }

    public void SetColumnsAndRender(string target, string[] features)
    {
        targetColumn   = target;
        featureColumns = features;
        renderPending  = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked)
        {
            renderPending = false;
            Render();
        }
    }

    // ── Prompt UI ─────────────────────────────────────────────────────────────

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("DecisionTreePrompt");
        var cvs = canvasGo.AddComponent<Canvas>();
        cvs.renderMode = RenderMode.ScreenSpaceOverlay; cvs.sortingOrder = 100;
        var sc = canvasGo.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        var bg = CreateRect(canvasGo.transform, "BG"); Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.62f);

        var panel = CreateRect(canvasGo.transform, "Panel");
        AnchorCenter(panel, new Vector2(680, 500), Vector2.zero);
        panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.10f, 0.16f, 0.98f);

        // title
        var titleRt = CreateRect(panel, "Title");
        titleRt.anchorMin = new Vector2(0f, 1f); titleRt.anchorMax = Vector2.one;
        titleRt.pivot = new Vector2(0.5f, 1f); titleRt.sizeDelta = new Vector2(-40, 50);
        titleRt.anchoredPosition = new Vector2(0f, -16f);
        var titleTxt = titleRt.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Decision tree 3D:"; titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center; titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        // subtitle
        var subRt = CreateRect(panel, "Sub");
        subRt.anchorMin = new Vector2(0f, 1f); subRt.anchorMax = Vector2.one;
        subRt.pivot = new Vector2(0.5f, 1f); subRt.sizeDelta = new Vector2(-60, 30);
        subRt.anchoredPosition = new Vector2(0f, -70f);
        var subTxt = subRt.gameObject.AddComponent<TextMeshProUGUI>();
        subTxt.text = "Spheres = internal nodes · Cubes = leaf predictions · Branch thickness = share of samples";
        subTxt.fontSize = 14; subTxt.alignment = TextAlignmentOptions.Center;
        subTxt.color = new Color(0.75f, 0.75f, 0.80f, 1f); AssignDefaultFont(subTxt);

        // target label — 4px above its input, like the reference prompt
        var tLbl = CreateRect(panel, "TLbl");
        tLbl.anchorMin = new Vector2(0.5f, 0.5f); tLbl.anchorMax = new Vector2(0.5f, 0.5f);
        tLbl.pivot = new Vector2(0.5f, 0.5f); tLbl.sizeDelta = new Vector2(560, 24);
        tLbl.anchoredPosition = new Vector2(0f, 135f);
        var tLblTxt = tLbl.gameObject.AddComponent<TextMeshProUGUI>();
        tLblTxt.text = "Target column (what to predict):"; tLblTxt.fontSize = 18;
        tLblTxt.color = new Color(0.85f, 0.85f, 0.90f, 1f); tLblTxt.alignment = TextAlignmentOptions.Left;
        AssignDefaultFont(tLblTxt);

        // target input
        promptTargetInput = BuildInputField(panel, "TargetInput", targetColumn ?? "", 91f, out promptTargetBg);
        promptTargetBgBase = promptTargetBg.color;
        promptTargetInput.onValueChanged.AddListener(v => { activeSuggestionField = promptTargetInput; RefreshSuggestions(v, targetSuggRt, promptTargetInput, false); });
        promptTargetInput.onSubmit.AddListener(_ => OnFieldSubmit(promptTargetInput));
        promptTargetInput.onSelect.AddListener(_ => { promptTargetBg.color = FocusedField; activeSuggestionField = promptTargetInput; CloseOtherSuggestions(targetSuggRt); });
        promptTargetInput.onDeselect.AddListener(_ => promptTargetBg.color = promptTargetBgBase);

        // target suggestions — 4px below its input, drawn above the rest
        targetSuggRt = CreateRect(panel, "TargetSuggestions");
        targetSuggRt.anchorMin = new Vector2(0.5f, 0.5f); targetSuggRt.anchorMax = new Vector2(0.5f, 0.5f);
        targetSuggRt.pivot = new Vector2(0.5f, 1f); targetSuggRt.sizeDelta = new Vector2(560, 0);
        targetSuggRt.anchoredPosition = new Vector2(0f, 59f); targetSuggRt.gameObject.SetActive(false);

        // features label — 4px above its input, like the reference prompt
        var fLbl = CreateRect(panel, "FLbl");
        fLbl.anchorMin = new Vector2(0.5f, 0.5f); fLbl.anchorMax = new Vector2(0.5f, 0.5f);
        fLbl.pivot = new Vector2(0.5f, 0.5f); fLbl.sizeDelta = new Vector2(560, 24);
        fLbl.anchoredPosition = new Vector2(0f, 31f);
        var fLblTxt = fLbl.gameObject.AddComponent<TextMeshProUGUI>();
        fLblTxt.text = "Feature columns (comma-separated, leave empty for all numeric):";
        fLblTxt.fontSize = 18; fLblTxt.color = new Color(0.85f, 0.85f, 0.90f, 1f);
        fLblTxt.alignment = TextAlignmentOptions.Left; AssignDefaultFont(fLblTxt);

        // features input
        string featText = featureColumns != null ? string.Join(", ", featureColumns) : "";
        promptFeaturesInput = BuildInputField(panel, "FeaturesInput", featText, -13f, out promptFeaturesBg);
        promptFeaturesBgBase = promptFeaturesBg.color;
        promptFeaturesInput.onValueChanged.AddListener(v => { activeSuggestionField = promptFeaturesInput; RefreshSuggestions(ExtractLastTerm(v), featuresSuggRt, promptFeaturesInput, true); });
        promptFeaturesInput.onSubmit.AddListener(_ => OnFieldSubmit(promptFeaturesInput));
        promptFeaturesInput.onSelect.AddListener(_ => { promptFeaturesBg.color = FocusedField; activeSuggestionField = promptFeaturesInput; CloseOtherSuggestions(featuresSuggRt); });
        promptFeaturesInput.onDeselect.AddListener(_ => promptFeaturesBg.color = promptFeaturesBgBase);

        // features suggestions — 4px below its input, drawn above the rest
        featuresSuggRt = CreateRect(panel, "FeaturesSuggestions");
        featuresSuggRt.anchorMin = new Vector2(0.5f, 0.5f); featuresSuggRt.anchorMax = new Vector2(0.5f, 0.5f);
        featuresSuggRt.pivot = new Vector2(0.5f, 1f); featuresSuggRt.sizeDelta = new Vector2(560, 0);
        featuresSuggRt.anchoredPosition = new Vector2(0f, -45f); featuresSuggRt.gameObject.SetActive(false);
        suggestionsContainer = null;

        // depth label + a narrow numeric box on the same row, so the extra control
        // costs one line instead of two. Depth is the knob worth exposing: the
        // header prints train and validation accuracy, so stepping it up and down
        // shows overfitting happening instead of describing it.
        var dLbl = CreateRect(panel, "DLbl");
        dLbl.anchorMin = new Vector2(0.5f, 0.5f); dLbl.anchorMax = new Vector2(0.5f, 0.5f);
        dLbl.pivot = new Vector2(0.5f, 0.5f); dLbl.sizeDelta = new Vector2(240, 24);
        dLbl.anchoredPosition = new Vector2(-160f, -82f);
        var dLblTxt = dLbl.gameObject.AddComponent<TextMeshProUGUI>();
        dLblTxt.text = "Max depth:";
        dLblTxt.fontSize = 18; dLblTxt.color = new Color(0.85f, 0.85f, 0.90f, 1f);
        dLblTxt.alignment = TextAlignmentOptions.Left; AssignDefaultFont(dLblTxt);

        // One button per level, right edge aligned with the inputs above.
        promptDepth = Mathf.Clamp(maxDepth, MinTreeDepth, MaxTreeDepth);
        depthButtons.Clear();
        const float dW = 48f, dPitch = 54f;
        float dFirst = 280f - (MaxTreeDepth - MinTreeDepth) * dPitch - dW * 0.5f;
        for (int d = MinTreeDepth; d <= MaxTreeDepth; d++)
        {
            var btn = CreateButton(panel, "Depth" + d, d.ToString(), 20);
            AnchorCenter(btn.GetComponent<RectTransform>(), new Vector2(dW, 44f),
                         new Vector2(dFirst + (d - MinTreeDepth) * dPitch, -82f));
            int value = d;
            btn.onClick.AddListener(() => { promptDepth = value; UpdateDepthButtons(); });
            depthButtons.Add(btn.GetComponent<Image>());
        }
        UpdateDepthButtons();

        // status
        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0f); statusRt.anchorMax = new Vector2(1f, 0f);
        statusRt.pivot = new Vector2(0.5f, 0f); statusRt.sizeDelta = new Vector2(-40, 30);
        statusRt.anchoredPosition = new Vector2(0f, 115f);
        promptStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        promptStatus.text = ""; promptStatus.fontSize = 16;
        promptStatus.alignment = TextAlignmentOptions.Center;
        promptStatus.color = new Color(1f, 0.35f, 0.35f); AssignDefaultFont(promptStatus);

        // buttons
        var buildBtn = CreateButton(panel, "Build", "Build tree", 20);
        AnchorCenter(buildBtn.GetComponent<RectTransform>(), new Vector2(220, 56), new Vector2(-120f, -200f));
        buildBtn.onClick.AddListener(OnConfirm);

        var cancelBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(120f, -200f));
        cancelBtn.onClick.AddListener(CancelPrompt);

        // No auto-focus: like the other prompts, closed until click or Tab.
        reactivatePrompt = false; reactivateFieldInput = null;
        return canvasGo;
    }

    private void UpdateDepthButtons()
    {
        for (int i = 0; i < depthButtons.Count; i++)
            if (depthButtons[i] != null)
                depthButtons[i].color = (i + MinTreeDepth) == promptDepth ? DepthOn : DepthOff;
    }

    private TMP_InputField BuildInputField(RectTransform panel, string name, string value, float offsetY, out Image bg)
    {
        var inputGo = new GameObject(name, typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(560, 56), new Vector2(0f, offsetY));
        var inputBg = inputGo.AddComponent<Image>(); inputBg.color = new Color(1f, 1f, 1f, 0.14f);
        bg = inputBg;

        var ta = new GameObject("TA", typeof(RectTransform)); ta.transform.SetParent(inputRt, false);
        var taRt = ta.GetComponent<RectTransform>();
        taRt.anchorMin = Vector2.zero; taRt.anchorMax = Vector2.one;
        taRt.sizeDelta = new Vector2(-16, -10); taRt.anchoredPosition = Vector2.zero;
        ta.AddComponent<RectMask2D>();

        var ph  = CreateText(taRt, "PH", "column name...", 22, TextAlignmentOptions.Left,
            new Color(0.70f, 0.70f, 0.70f, 0.70f));
        var txt = CreateText(taRt, "T", value, 22, TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = txt; input.placeholder = ph; input.textViewport = taRt; input.text = value;
        input.customCaretColor = true; input.caretColor = new Color(0.55f, 0.75f, 1f);
        input.caretWidth = 3; input.caretBlinkRate = 0.85f;
        // Refocusing after a suggestion must not select everything, or typing the
        // next comma-separated feature wipes the ones already chosen.
        input.onFocusSelectAll = false;
        return input;
    }

    // ── Autocomplete ──────────────────────────────────────────────────────────

    private static string ExtractLastTerm(string s)
    {
        var parts = s.Split(',');
        return parts.Length > 0 ? parts[parts.Length - 1].Trim() : "";
    }

    private void CloseOtherSuggestions(RectTransform except)
    {
        if (targetSuggRt != null && targetSuggRt != except) targetSuggRt.gameObject.SetActive(false);
        if (featuresSuggRt != null && featuresSuggRt != except) featuresSuggRt.gameObject.SetActive(false);
    }

    private void RefreshSuggestions(string term, RectTransform container, TMP_InputField owner, bool numericOnly)
    {
        ClearSuggestions();
        activeSuggestionField = owner;
        if (string.IsNullOrWhiteSpace(term) || dataProcessor == null || !dataProcessor.HasData || container == null)
        { return; }

        term = term.ToLowerInvariant();
        // Like the other prompts: empty -> closed, only filters while typing.
        // Target accepts any column; features only numeric (OnConfirm requires it).
        IEnumerable<string> pool = numericOnly && dataProcessor.NumericData != null
            ? dataProcessor.NumericData.Keys.Where(k => !string.IsNullOrEmpty(k))
            : dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c));

        // Filter (up to 8) and if few come out, fill with the rest to always offer options.
        List<string> matches = pool.Where(c => c.ToLowerInvariant().Contains(term)).Take(8).ToList();
        if (matches.Count < 8)
        {
            foreach (var c in pool)
            {
                if (matches.Count >= 8) break;
                if (!matches.Contains(c)) matches.Add(c);
            }
        }

        if (matches.Count == 0) { return; }
        CloseOtherSuggestions(container);
        suggestionsContainer = container;
        container.gameObject.SetActive(true);
        container.SetAsLastSibling();
        container.sizeDelta = new Vector2(560, matches.Count * 40);

        for (int i = 0; i < matches.Count; i++)
        {
            var btn = CreateButton(suggestionsContainer, "S", matches[i], 18);
            btn.transition = Selectable.Transition.None;
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f); rt.sizeDelta = new Vector2(0f, 40f);
            rt.anchoredPosition = new Vector2(0f, -i * 40f);
            var img = btn.GetComponent<Image>(); img.color = SuggestionNormal;
            string cap = matches[i];
            btn.onClick.AddListener(() => ApplySuggestion(cap));
            var h = btn.gameObject.AddComponent<SuggestionHover>();
            int ci = i; h.index = ci;
            h.onHover = idx => { selectedSuggestion = idx; UpdateHighlight(); };
            suggestionButtons.Add(btn.gameObject); suggestionImages.Add(img);
        }
        currentSuggestions.Clear(); currentSuggestions.AddRange(matches);
        selectedSuggestion = -1; UpdateHighlight();
    }

    private void UpdateHighlight()
    {
        for (int i = 0; i < suggestionImages.Count; i++)
            if (suggestionImages[i] != null)
                suggestionImages[i].color = i == selectedSuggestion ? SuggestionSelected : SuggestionNormal;
    }

    private void MoveSuggestion(int delta)
    {
        if (currentSuggestions.Count == 0) return;
        selectedSuggestion = (selectedSuggestion + delta + currentSuggestions.Count) % currentSuggestions.Count;
        UpdateHighlight();
    }

    private void ApplySuggestion(string col)
    {
        if (activeSuggestionField == promptTargetInput)
        {
            promptTargetInput.text = col;
        }
        else if (activeSuggestionField == promptFeaturesInput)
        {
            // The chosen column replaces the term being typed and the separator is
            // added right away, ready for the next one; OnConfirm drops a trailing
            // comma, so leaving it there costs nothing.
            var parts = promptFeaturesInput.text.Split(',').Select(s => s.Trim()).ToList();
            if (parts.Count > 0) parts[parts.Count - 1] = col;
            else parts.Add(col);
            promptFeaturesInput.text = string.Join(", ", parts) + ", ";
        }
        ClearSuggestions(); reactivatePrompt = true; reactivateFieldInput = activeSuggestionField;
    }

    private void ClearSuggestions()
    {
        foreach (var go in suggestionButtons) if (go != null) Destroy(go);
        suggestionButtons.Clear(); suggestionImages.Clear(); currentSuggestions.Clear();
        selectedSuggestion = -1;
        if (targetSuggRt != null) targetSuggRt.gameObject.SetActive(false);
        if (featuresSuggRt != null) featuresSuggRt.gameObject.SetActive(false);
        suggestionsContainer = null;
    }

    private void OnFieldSubmit(TMP_InputField field)
    {
        // Like the reference prompt: Enter with suggestions open accepts the
        // highlighted one (or the first), otherwise it confirms.
        if (activeSuggestionField == field && suggestionsContainer != null &&
            suggestionsContainer.gameObject.activeSelf && currentSuggestions.Count > 0)
        {
            int idx = (selectedSuggestion >= 0 && selectedSuggestion < currentSuggestions.Count)
                ? selectedSuggestion : 0;
            ApplySuggestion(currentSuggestions[idx]);
            return;
        }
        OnConfirm();
    }

    private void OnConfirm()
    {
        if (promptStatus != null) promptStatus.text = "";
        if (!dataProcessor.HasData) { ShowError("No data loaded."); return; }

        string target = (promptTargetInput?.text ?? "").Trim();
        if (target.Length == 0) { ShowError("Enter a target column name."); return; }
        if (!dataProcessor.Columns.Contains(target)) { ShowError($"Column '{target}' not found."); return; }

        // A decision tree classifies: it needs a target with a small, fixed set of
        // values. Without this check a continuous column was accepted and every
        // distinct value became its own class, so BestSplit allocated an int[] the
        // size of the dataset per node and ran O(n^2 * features) — a guaranteed
        // freeze on any real file, for a tree that would have meant nothing anyway.
        int distinctTargets = CountDistinctTargetValues(target, maxTargetClasses + 1);
        if (distinctTargets > maxTargetClasses)
        {
            ShowError($"'{target}' has more than {maxTargetClasses} distinct values, so it " +
                      "cannot be a class. Pick a categorical column (or one with few levels).");
            return;
        }
        if (distinctTargets < 2)
        {
            ShowError($"'{target}' has a single value: there is nothing to classify.");
            return;
        }

        string featRaw = (promptFeaturesInput?.text ?? "").Trim();
        string[] features;
        if (featRaw.Length == 0)
        {
            features = dataProcessor.Columns
                .Where(c => c != target && dataProcessor.NumericData.ContainsKey(c))
                .ToArray();
        }
        else
        {
            // A repeated column adds nothing to the tree and inflates the feature
            // count, so duplicates are removed and the user is told before training.
            features = VisualizerUX.ParseColumnList(featRaw, out List<string> repeated).ToArray();
            if (repeated.Count > 0)
            {
                if (promptFeaturesInput != null) promptFeaturesInput.text = string.Join(", ", features);
                ShowError(VisualizerUX.RepeatedColumnsNotice(repeated) + ". Press Build tree again to train.");
                return;
            }

            foreach (string f in features)
                if (!dataProcessor.NumericData.ContainsKey(f))
                { ShowError($"Feature '{f}' not found or not numeric."); return; }
        }

        if (features.Length == 0) { ShowError("No numeric feature columns found."); return; }

        maxDepth = Mathf.Clamp(promptDepth, MinTreeDepth, MaxTreeDepth);

        ClosePrompt();
        SetColumnsAndRender(target, features);
    }

    private void ShowError(string msg)
    {
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
    }

    /// <summary>
    /// Distinct values of a candidate target, stopping as soon as
    /// <paramref name="stopAt"/> is reached so a continuous column costs nothing
    /// to reject.
    /// </summary>
    private int CountDistinctTargetValues(string target, int stopAt)
    {
        if (dataProcessor?.Rows == null) return 0;
        var seen = new HashSet<string>();
        for (int i = 0; i < dataProcessor.Rows.Count; i++)
        {
            seen.Add(TargetLabel(target, i));
            if (seen.Count >= stopAt) break;
        }
        return seen.Count;
    }

    /// <summary>
    /// Class label of a row: the original category name when the column was
    /// encoded, so leaves read "Turbine" instead of "2". A numeric target that the
    /// pipeline normalized (any column but its own TARGET VARIABLE) reads its
    /// original value, so classes are 0 / 1 and not -0.536549 / 1.861434.
    /// </summary>
    private string TargetLabel(string column, int rowIndex)
    {
        string label = dataProcessor.GetCategoryLabel(column, rowIndex);
        if (string.IsNullOrEmpty(label)) return "?";
        if (!dataProcessor.CategoricalText.ContainsKey(column) && !dataProcessor.IsTargetColumn(column)
            && dataProcessor.IsDisplayNormalized(column)
            && dataProcessor.RawNumericData.TryGetValue(column, out double[] raw) && rowIndex < raw.Length)
            return raw[rowIndex].ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        return label;
    }

    // ── Decision Tree Training (C# — no external libraries) ───────────────────

    private class Sample
    {
        public double[] features;
        public string   label;
        // Class weight of this sample's label. 1 unless the pipeline's imbalance
        // method is ClassWeights, in which case the minority class weighs more and
        // impurity, splits and leaf votes are all computed on weighted counts.
        public double   weight = 1.0;
    }

    private double GiniImpurity(List<Sample> samples)
    {
        if (samples.Count == 0) return 0;
        var mass = samples.GroupBy(s => s.label).ToDictionary(g => g.Key, g => g.Sum(s => s.weight));
        double total = mass.Values.Sum();
        if (total <= 0) return 0;
        double gini = 1.0;
        foreach (var kv in mass)
        {
            double p = kv.Value / total;
            gini -= p * p;
        }
        return gini;
    }

    /// <summary>
    /// Weights for the training labels when the pipeline was set to ClassWeights,
    /// or null to train unweighted. Only applies when this tree predicts the same
    /// column the pipeline balanced: weights computed for another column's classes
    /// mean nothing here.
    /// </summary>
    private Dictionary<string, double> ResolveClassWeights(List<Sample> trainSamples)
    {
        if (dataProcessor.imbalanceMethod != ImbalanceHandling.ClassWeights) return null;
        if (!string.Equals(dataProcessor.targetColumn?.Trim(), targetColumn?.Trim(),
                System.StringComparison.OrdinalIgnoreCase)) return null;

        var labels = trainSamples.Select(s => s.label).Distinct().ToList();
        if (labels.Count < 2) return null;

        var weights = new Dictionary<string, double>();
        foreach (string label in labels)
        {
            if (!dataProcessor.ClassWeights.TryGetValue(label.Trim(), out float w)) { weights = null; break; }
            weights[label] = w;
        }
        if (weights != null) return weights;

        // The pipeline keys its weights by the raw cell text; a label that reads
        // differently here (a numeric target reformatted by normalization, say)
        // misses the lookup. Same formula, same training rows, so recomputing
        // gives the weights the report shows.
        int total = trainSamples.Count;
        weights = trainSamples.GroupBy(s => s.label)
            .ToDictionary(g => g.Key, g => (double)total / (labels.Count * g.Count()));
        return weights;
    }

    private (string feature, double threshold, double gain) BestSplit(
        List<Sample> samples, string[] features)
    {
        double bestGain = -1; string bestFeat = ""; double bestThr = 0;
        int n = samples.Count;
        if (n < 2) return (bestFeat, bestThr, bestGain);

        // label -> compact index for O(1) counting
        var labelIndex = new Dictionary<string, int>();
        foreach (var s in samples)
            if (!labelIndex.ContainsKey(s.label)) labelIndex[s.label] = labelIndex.Count;
        int numClasses = labelIndex.Count;
        double parentGini = GiniImpurity(samples);

        int[] sampleLabel = new int[n];
        for (int i = 0; i < n; i++) sampleLabel[i] = labelIndex[samples[i].label];

        // Weighted class mass rather than raw counts, so class weights reach the
        // split criterion. With every weight at 1 this is the plain count.
        double[] totalCounts = new double[numClasses];
        double totalMass = 0;
        for (int i = 0; i < n; i++) { totalCounts[sampleLabel[i]] += samples[i].weight; totalMass += samples[i].weight; }
        if (totalMass <= 0) return (bestFeat, bestThr, bestGain);

        foreach (string feat in features)
        {
            int fi = System.Array.IndexOf(featureColumns, feat);
            if (fi < 0) continue;

            // sort once, then sweep thresholds with running class counts: O(n log n + n*C)
            int[] order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            System.Array.Sort(order, (a, b) => samples[a].features[fi].CompareTo(samples[b].features[fi]));

            double[] leftCounts = new double[numClasses];
            double[] rightCounts = (double[])totalCounts.Clone();
            double leftN = 0;

            for (int i = 0; i < n - 1; i++)
            {
                int li = sampleLabel[order[i]];
                double w = samples[order[i]].weight;
                leftCounts[li] += w; rightCounts[li] -= w; leftN += w;
                double rightN = totalMass - leftN;
                if (leftN <= 0 || rightN <= 0) continue;

                double v1 = samples[order[i]].features[fi];
                double v2 = samples[order[i + 1]].features[fi];
                if (v1 == v2) continue; // same split point as neighbor
                double thr = (v1 + v2) * 0.5;

                double gLeft = 1.0, gRight = 1.0;
                for (int c = 0; c < numClasses; c++)
                {
                    double pl = leftCounts[c] / leftN;
                    gLeft -= pl * pl;
                    double pr = rightCounts[c] / rightN;
                    gRight -= pr * pr;
                }
                double gain = parentGini
                    - (leftN / totalMass) * gLeft
                    - (rightN / totalMass) * gRight;
                if (gain > bestGain)
                {
                    bestGain = gain; bestFeat = feat; bestThr = thr;
                }
            }
        }
        return (bestFeat, bestThr, bestGain);
    }

    /// <summary>Fraction of samples the tree classifies correctly.</summary>
    private static float Accuracy(TreeNode root, List<Sample> samples)
    {
        if (root == null || samples == null || samples.Count == 0) return 0f;
        int hits = 0;
        foreach (Sample s in samples)
            if (Classify(root, s.features) == s.label) hits++;
        return hits / (float)samples.Count;
    }

    /// <summary>
    /// Per-class recall and balanced accuracy on validation, counted row by row
    /// and unweighted (class weights only ever touch training). Classes with no
    /// validation rows are left out of the average and reported in
    /// <c>excluded</c>. Also logs every recall and the confusion matrix.
    /// </summary>
    private static (float balancedAcc, Dictionary<string, float> recall, List<string> excluded)
        ValidationRecall(TreeNode root, List<Sample> validation, List<string> classLabels)
    {
        var predictedLabels = new List<string>(classLabels);
        var confusion = new Dictionary<string, Dictionary<string, int>>();
        foreach (string c in classLabels) confusion[c] = new Dictionary<string, int>();
        foreach (Sample s in validation)
        {
            string pred = Classify(root, s.features);
            if (!confusion.TryGetValue(s.label, out var row)) confusion[s.label] = row = new Dictionary<string, int>();
            row[pred] = (row.TryGetValue(pred, out int n) ? n : 0) + 1;
            if (!predictedLabels.Contains(pred)) predictedLabels.Add(pred);
        }

        var recall = new Dictionary<string, float>();
        var excluded = new List<string>();
        foreach (var kv in confusion)
        {
            int total = kv.Value.Values.Sum();
            if (total == 0) { excluded.Add(kv.Key); continue; }
            recall[kv.Key] = (kv.Value.TryGetValue(kv.Key, out int hits) ? hits : 0) / (float)total;
        }
        float balancedAcc = recall.Count > 0 ? recall.Values.Average() : 0f;

        if (excluded.Count > 0)
            Debug.LogWarning($"[Tree] No validation rows for class(es) {string.Join(", ", excluded.Select(c => $"'{c}'"))}; " +
                             "excluded from recall and balanced accuracy.");
        Debug.Log($"[Tree] Validation recall (unweighted): " +
                  string.Join(", ", recall.Select(kv => $"'{kv.Key}'={kv.Value:P1}")) +
                  $" | balanced accuracy {balancedAcc:P1}");
        var sb = new System.Text.StringBuilder("[Tree] Validation confusion matrix (rows = actual, columns = predicted):\n");
        sb.Append("actual \\ predicted\t").AppendLine(string.Join("\t", predictedLabels));
        foreach (var kv in confusion)
        {
            if (kv.Value.Count == 0) continue;
            sb.Append(kv.Key).Append('\t')
              .AppendLine(string.Join("\t", predictedLabels.Select(p => kv.Value.TryGetValue(p, out int n) ? n : 0)));
        }
        Debug.Log(sb.ToString());

        return (balancedAcc, recall, excluded);
    }

    private static string Classify(TreeNode node, double[] features)
    {
        while (node != null && !node.isLeaf)
        {
            int fi = node.splitFeatureIndex;
            if (fi < 0 || fi >= features.Length) break;
            node = features[fi] <= node.splitThreshold ? node.left : node.right;
        }
        return node != null ? node.predictedClass : "?";
    }

    private TreeNode BuildTree(List<Sample> samples, int depth)
    {
        if (samples == null || samples.Count == 0)
        {
            return new TreeNode
            {
                isLeaf = true, predictedClass = "?",
                confidence = 0f, sampleCount = 0, depth = depth
            };
        }
        // Weighted vote: under class weights a leaf with 30 majority rows and 10
        // minority rows can predict the minority, which is the point of weighting.
        // Confidence is that class's share of the leaf's weight; n stays the raw count.
        var mass = samples.GroupBy(s => s.label)
            .Select(g => (label: g.Key, w: g.Sum(s => s.weight))).ToList();
        var top = mass.OrderByDescending(m => m.w).First();
        string majority = top.label;
        double totalMass = mass.Sum(m => m.w);
        float conf = totalMass > 0 ? (float)(top.w / totalMass) : 0f;
        var massByClass = mass.ToDictionary(m => m.label, m => m.w);

        if (depth >= maxDepth || samples.Count < minSamples ||
            samples.All(s => s.label == majority))
        {
            return new TreeNode
            {
                isLeaf = true, predictedClass = majority,
                confidence = conf, sampleCount = samples.Count, depth = depth,
                classMass = massByClass
            };
        }

        var (feat, thr, gain) = BestSplit(samples, featureColumns);
        if (gain <= 0 || string.IsNullOrEmpty(feat))
        {
            return new TreeNode
            {
                isLeaf = true, predictedClass = majority,
                confidence = conf, sampleCount = samples.Count, depth = depth,
                classMass = massByClass
            };
        }

        int fi = System.Array.IndexOf(featureColumns, feat);
        var leftSamples  = samples.Where(s => s.features[fi] <= thr).ToList();
        var rightSamples = samples.Where(s => s.features[fi] >  thr).ToList();

        if (leftSamples.Count == 0 || rightSamples.Count == 0)
        {
            return new TreeNode
            {
                isLeaf = true, predictedClass = majority,
                confidence = conf, sampleCount = samples.Count, depth = depth,
                classMass = massByClass
            };
        }

        return new TreeNode
        {
            isLeaf = false, splitFeature = feat, splitFeatureIndex = fi, splitThreshold = thr,
            sampleCount = samples.Count, depth = depth, classMass = massByClass,
            left  = BuildTree(leftSamples,  depth + 1),
            right = BuildTree(rightSamples, depth + 1)
        };
    }

    /// <summary>
    /// Collapses, bottom-up, every split whose two children are leaves predicting
    /// the same class ("vibration ≤ 4.31" with 1 on both sides): the split changes
    /// no decision, it only lowered impurity. Children are merged first, so a
    /// parent left with two equal leaves collapses in turn. Every sample reaches a
    /// leaf of the same class as before, so predictions -- and with them accuracy,
    /// balanced accuracy and recall in the header -- are exactly unchanged.
    /// Returns how many splits were merged.
    /// </summary>
    private static int MergeSameClassLeaves(TreeNode node)
    {
        if (node == null || node.isLeaf) return 0;
        int merged = MergeSameClassLeaves(node.left) + MergeSameClassLeaves(node.right);

        if (node.left == null || node.right == null || !node.left.isLeaf || !node.right.isLeaf
            || node.left.predictedClass != node.right.predictedClass)
            return merged;

        string cls = node.left.predictedClass;
        double total = node.classMass != null ? node.classMass.Values.Sum() : 0.0;
        node.confidence = total > 0 && node.classMass.TryGetValue(cls, out double w)
            ? (float)(w / total)
            // No stored mass: the children's confidences weighted by their row counts.
            : (node.left.confidence * node.left.sampleCount + node.right.confidence * node.right.sampleCount)
              / Mathf.Max(1, node.left.sampleCount + node.right.sampleCount);
        node.isLeaf = true;
        node.predictedClass = cls;
        node.splitFeature = null;
        node.splitFeatureIndex = -1;
        node.left = node.right = null;
        return merged + 1;
    }

    // ── Layout ────────────────────────────────────────────────────────────────

    private int nodeCounter;
    private float posMinX, posMaxX;
    private int leafCursor;
    private float nodeSizeScale = 1f;

    // Vertical band every tree is squeezed into, whatever its depth.
    private const float TreeBandHeight = 1.35f;

    private static int DeepestLevel(TreeNode n)
    {
        if (n == null) return 0;
        if (n.isLeaf) return n.depth;
        return Mathf.Max(DeepestLevel(n.left), DeepestLevel(n.right));
    }

    private static int CountLeaves(TreeNode n)
    {
        if (n == null) return 0;
        return n.isLeaf ? 1 : CountLeaves(n.left) + CountLeaves(n.right);
    }

    /// <summary>
    /// Leaves go on a uniform row in left-to-right order and every split sits
    /// centred over its two children, which is the widest separation a given
    /// footprint allows. The previous layout halved the spread at each level: an
    /// unbalanced tree piled its deep nodes into a sliver while half the floor
    /// stayed empty, and nothing kept the row of leaves evenly spaced.
    /// Returns the x it assigned, so the parent can centre itself on it.
    /// </summary>
    private float AssignPositions(TreeNode node, float top, float stepY, float gap, float centreOffset)
    {
        if (node == null) return 0f;
        node.nodeIndex = nodeCounter++;

        float x;
        if (node.isLeaf)
        {
            node.leafIndex = leafCursor;
            x = leafCursor++ * gap - centreOffset;
        }
        else
        {
            float lx = AssignPositions(node.left,  top, stepY, gap, centreOffset);
            float rx = AssignPositions(node.right, top, stepY, gap, centreOffset);
            x = (lx + rx) * 0.5f;
        }

        node.position = new Vector3(x, top - node.depth * stepY, 0f);
        if (x < posMinX) posMinX = x;
        if (x > posMaxX) posMaxX = x;
        return x;
    }

    // ── Render ────────────────────────────────────────────────────────────────

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData || string.IsNullOrEmpty(targetColumn))
        { Debug.LogError("[Tree] No data or target column missing."); return; }

        int nRows = dataProcessor.Rows?.Count ?? 0;
        if (nRows == 0 || featureColumns == null || featureColumns.Length == 0) return;

        ShowLoading();
        if (spawnRoutine != null) StopCoroutine(spawnRoutine);
        spawnRoutine = StartCoroutine(RenderAsync());
    }

    private System.Collections.IEnumerator RenderAsync()
    {
        if (loadingStatus != null) loadingStatus.text = "Training tree…";
        yield return null; // let the loading overlay paint before the heavy work

        if (dataProcessor == null || !dataProcessor.HasData)
        { HideLoading(); spawnRoutine = null; yield break; }

        // build samples
        int nRows = dataProcessor.Rows?.Count ?? 0;
        var classes = new List<string>();
        for (int i = 0; i < nRows; i++) classes.Add(TargetLabel(targetColumn, i));
        var classLabels = classes.Distinct().OrderBy(c => c).ToList();

        // Train on the training split only and keep validation aside, so the
        // reported accuracy means something. The pipeline builds this leak-free
        // split with some care and nothing used to consume it: the tree trained on
        // every row and reported no accuracy at all.
        var trainRows = new HashSet<int>(dataProcessor.TrainIindexs);
        bool hasSplit = trainRows.Count > 0 && dataProcessor.ValidationIindexs.Count > 0;

        var samples = new List<Sample>();
        var validationSamples = new List<Sample>();
        for (int i = 0; i < nRows; i++)
        {
            var feat = new double[featureColumns.Length];
            bool valid = true;
            for (int fi = 0; fi < featureColumns.Length; fi++)
            {
                if (!dataProcessor.NumericData.ContainsKey(featureColumns[fi])) { valid = false; break; }
                // Original units: a tree does not need normalization, and this way
                // the split thresholds read in the column's real units.
                var arr = dataProcessor.GetDisplayValues(featureColumns[fi]);
                feat[fi] = i < arr.Length ? arr[i] : 0.0;
            }
            if (!valid) continue;
            var sample = new Sample { features = feat, label = classes[i] };
            if (hasSplit && !trainRows.Contains(i)) validationSamples.Add(sample);
            else samples.Add(sample);
        }

        if (samples.Count == 0)
        {
            HideLoading(); spawnRoutine = null;
            Debug.LogWarning("[Tree] No valid samples to build the tree.");
            yield break;
        }
        if (samples.Count < minSamples * 2)
        { Debug.LogWarning("[Tree] Not enough samples to build a meaningful tree."); }

        // Undersampling/Oversampling/SMOTE live outside Rows: the pipeline hands the
        // rebalanced training set over separately, and only the tree trains on it.
        // realTrainSamples keeps the file's own training rows for the header N,
        // the train accuracy and picking the minority class.
        List<Sample> realTrainSamples = samples;
        string balancedText = "";
        var balanced = hasSplit ? dataProcessor.GetBalancedTrainingSamples(featureColumns, targetColumn, originalUnits: true) : null;
        if (balanced != null && balanced.Count > 0)
        {
            samples = balanced.Select(b => new Sample
            {
                features = b.features,
                label = string.IsNullOrEmpty(b.label) ? "?" : b.label
            }).ToList();
            balancedText = $" | {dataProcessor.imbalanceMethod} train {samples.Count} (+{dataProcessor.SyntheticTrainCount} synthetic)";
            Debug.Log($"[Tree] Training on the rebalanced set ({dataProcessor.imbalanceMethod}): {samples.Count} samples " +
                      $"({dataProcessor.SyntheticTrainCount} synthetic) instead of {realTrainSamples.Count} real training rows.");
        }

        // Class weights only touch training: validation accuracy is scored per
        // row, unweighted, so it stays comparable with the other methods.
        var classWeights = ResolveClassWeights(samples);
        if (classWeights != null)
        {
            foreach (Sample s in samples) s.weight = classWeights[s.label];
            Debug.Log("[Tree] Class weights: " + string.Join(", ",
                classWeights.Select(kv => $"'{kv.Key}'={kv.Value:0.000}")));
        }
        else if (dataProcessor.imbalanceMethod == ImbalanceHandling.ClassWeights &&
                 !string.Equals(dataProcessor.targetColumn?.Trim(), targetColumn?.Trim(),
                     System.StringComparison.OrdinalIgnoreCase))
        {
            Debug.LogWarning($"[Tree] Class weights were computed for '{dataProcessor.targetColumn}' " +
                             $"but the tree predicts '{targetColumn}'; training unweighted.");
        }

        // train tree
        nodeCounter = 0;
        leafCursor = 0;
        posMinX = float.MaxValue; posMaxX = float.MinValue;
        TreeNode root = BuildTree(samples, 0);
        int mergedSplits = MergeSameClassLeaves(root);
        if (mergedSplits > 0) Debug.Log($"[Tree] Merged {mergedSplits} split(s) whose two leaves predicted the same class.");

        // The tree grows downward from the root, so the root has to sit as high as
        // the tree is deep. Measuring the depth it actually reached (instead of the
        // maxDepth setting) keeps a shallow tree from floating far above the marker
        // with an empty gap under it, and leaves room below the leaves for their
        // labels.
        // Depth changes how dense the tree is, not how big: a depth-5 tree that
        // grew to twice the height and width of a depth-3 one filled the whole view
        // before you could even look at it. The levels are squeezed into a fixed
        // band and the nodes shrink to match, so every tree lands at roughly the
        // size of the other visualizers and you zoom in from there.
        int deepest = DeepestLevel(root);
        float stepY = deepest > 0 ? Mathf.Min(verticalStep, TreeBandHeight / deepest) : verticalStep;
        float treeHeight = deepest * stepY + 0.3f;

        leafCount = CountLeaves(root);
        leafBandRows = 1;
        float maxWidth = horizontalSpread * 2.2f;
        float leafGap = leafCount > 1
            ? Mathf.Min(horizontalSpread * 0.28f, maxWidth / (leafCount - 1))
            : 0f;
        // Spheres and cubes shrink with the spacing so they never touch, however
        // many leaves the row has to hold.
        nodeSizeScale = leafCount > 1
            ? Mathf.Clamp(leafGap / (leafSize * 1.6f), 0.35f, 1f)
            : 1f;
        AssignPositions(root, treeHeight, stepY, leafGap, (leafCount - 1) * leafGap * 0.5f);

        int totalNodes = nodeCounter;
        // grid adapts to the actual tree width like the other visualizers
        // (wide base + fixed shallow depth), instead of a fixed long strip
        float actualWidth = (posMaxX >= posMinX) ? (posMaxX - posMinX) : 0f;
        actualWidth = Mathf.Max(0.4f, actualWidth);
        if (gridFloorDrawer != null) gridFloorDrawer.Redraw(actualWidth + 0.6f, 0.9f);

        // flatten to spawn in batches without freezing the app
        var buildOrder = new List<(TreeNode node, TreeNode parent)>();
        var stack = new Stack<(TreeNode, TreeNode)>();
        stack.Push((root, null));
        while (stack.Count > 0)
        {
            var (nn, pp) = stack.Pop();
            if (nn == null) continue;
            buildOrder.Add((nn, pp));
            if (!nn.isLeaf) { stack.Push((nn.right, nn)); stack.Push((nn.left, nn)); }
        }

        float startTime = Time.time;
        int done = 0;
        foreach (var (node, parent) in buildOrder)
        {
            SpawnNode(node, parent, classLabels, startTime);
            done++;
            if (loadingStatus != null) loadingStatus.text = $"Planting nodes… {done}/{totalNodes}";
            if (loadingPct != null) loadingPct.text = $"{Mathf.RoundToInt(100f * done / Mathf.Max(1, totalNodes))}%";
            if (loadingBarFill != null) loadingBarFill.sizeDelta = new Vector2(380f * done / Mathf.Max(1, totalNodes), 16f);
            if (done % 6 == 0) yield return null;
        }

        // header label, now including how the tree scores on data it never saw
        string accuracyText = "";
        if (validationSamples.Count > 0)
        {
            // Scored on the file's own training rows, not on synthetic copies.
            float trainAcc = Accuracy(root, realTrainSamples);
            float valAcc = Accuracy(root, validationSamples);
            accuracyText = $" | accuracy train {trainAcc:P1} / validation {valAcc:P1} (n={validationSamples.Count})";

            // Accuracy hides a model that ignores the small class, so also report
            // balanced accuracy and, for binary targets, the minority class recall.
            var (balAcc, recall, _) = ValidationRecall(root, validationSamples, classLabels);
            if (recall.Count > 0)
            {
                accuracyText += $" | bal. acc {balAcc:P1}";
                if (classLabels.Count == 2)
                {
                    // Minority = the class with fewer training rows (the imbalance
                    // the tree was trained on); ties break on validation rows.
                    string minority = classLabels
                        .OrderBy(c => realTrainSamples.Count(s => s.label == c))
                        .ThenBy(c => validationSamples.Count(s => s.label == c))
                        .First();
                    if (recall.TryGetValue(minority, out float minRecall))
                        accuracyText += $" | recall {minority} {minRecall:P1}";
                }
            }
        }

        var hAnchor = new GameObject("TreeHeader"); hAnchor.transform.SetParent(transform, false);
        hAnchor.transform.localPosition = new Vector3(0f, treeHeight + 0.25f, -actualWidth * 0.5f - 0.2f);
        spawned.Add(hAnchor);
        CreateLabel(hAnchor.transform,
            $"Decision tree | target: {targetColumn} | {featureColumns.Length} features | depth {deepest} | N={realTrainSamples.Count}{balancedText}{(classWeights != null ? " | class weights" : "")}{accuracyText}",
            startTime + 0.5f, false, ChromePriority);

        HideLoading();
        isAnimating = true; animElapsed = 0f;
        Debug.Log($"[Tree] Render: {totalNodes} nodes | target={targetColumn} | features={string.Join(',', featureColumns)}{accuracyText}");
        spawnRoutine = null;
    }

    private void SpawnNode(TreeNode node, TreeNode parent, List<string> classLabels,
        float startTime)
    {
        if (node == null) return;

        float delay = startTime + node.nodeIndex * nodeDelay;
        Color nodeColor = GetClassColor(node.isLeaf ? node.predictedClass : "", classLabels);
        if (!node.isLeaf) nodeColor = colorSplit;

        // spawn 3D object
        GameObject go;
        if (node.isLeaf)
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<BoxCollider>());
            go.transform.localScale = Vector3.zero;
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<SphereCollider>());
            go.transform.localScale = Vector3.zero;
        }

        go.transform.SetParent(transform, false);
        go.transform.localPosition = node.position + Vector3.down * 2f; // start below

        var mat = VisualizerUX.CreateMaterial(go.GetComponent<Renderer>().sharedMaterial);
        mat.color = nodeColor;
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", nodeColor * 0.3f);
        }
        go.GetComponent<Renderer>().material = mat;
        spawned.Add(go);

        var nv = new NodeVisual
        {
            go        = go,
            delay     = delay,
            targetPos = node.position,
            startPos  = node.position + Vector3.down * 2f,
            size      = nodeSizeScale * (node.isLeaf ? leafSize : nodeRadius * 2f)
        };
        nodeVisuals.Add(nv);

        // label (hidden until its node finishes growing to avoid a text flash)
        // Past CompactLeafCount leaves there is no room for a two-line box under
        // every cube, and the confidence line is the first thing that can go: the
        // predicted class is what a leaf is for, the percentage is a detail. One
        // line at a smaller size needs roughly a third of the area, which is the
        // difference between the band wanting four rows and wanting two.
        bool compact = node.isLeaf && leafCount > CompactLeafCount;
        string labelText = node.isLeaf
            ? (compact
                ? $"{node.predictedClass} · n={node.sampleCount}"
                : $"{node.predictedClass}\n{Mathf.RoundToInt(node.confidence * 100f)}% · n={node.sampleCount}")
            : SplitLabel(node);
        // Leaves hang their label under the node, in the band laid out by
        // UpdateLeafBand; splits keep theirs above and go through the overlap pass,
        // shallowest first, so the splits near the root — the ones that describe the
        // tree rather than its corners — are the ones that keep their natural spot.
        // Among leaves the fullest outrank the near-empty ones, which is what
        // decides who survives if the band runs out of room.
        CreateLabel(go.transform, labelText, delay + 0.5f, node.isLeaf,
                    node.isLeaf ? node.sampleCount : SplitPriority - node.depth,
                    node.leafIndex, compact);

        // branch (tube) to parent
        if (parent != null)
        {
            // Thickness = share of the parent's samples that flows down this branch.
            // It used to divide by the number of nodes spawned so far, which on any
            // real file is a number in the hundreds and clamped every branch to the
            // maximum width, erasing the only cue for where the data actually goes.
            float flow = parent.sampleCount > 0
                ? Mathf.Clamp01((float)node.sampleCount / parent.sampleCount)
                : 1f;
            float branchW = Mathf.Lerp(branchWidthMin, branchWidthMax, flow) * nodeSizeScale;

            var pts = new Vector3[]
            {
                parent.position,
                (parent.position + node.position) * 0.5f + Vector3.forward * 0.1f,
                node.position
            };
            var curve = new BezierCurve3(pts[0], pts[1], pts[2]);
            int segments = 24;
            var linePoints = new List<Vector3>();
            for (int s = 0; s <= segments; s++) linePoints.Add(curve.Point(s / (float)segments));

            var lineGo = new GameObject("Branch");
            lineGo.transform.SetParent(transform, false);
            var lr = lineGo.AddComponent<LineRenderer>();
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            lr.material = VisualizerUX.CreateMaterial(sh);
            lr.material.color = new Color(colorBranch.r, colorBranch.g, colorBranch.b, 0f);
            lr.useWorldSpace = false;
            lr.numCapVertices = 8;
            lr.numCornerVertices = 8;
            lr.startWidth = branchW; lr.endWidth = branchW;
            lr.positionCount = linePoints.Count;
            for (int k = 0; k < linePoints.Count; k++) lr.SetPosition(k, linePoints[k]);
            branchRenderers.Add((lr, colorBranch.a, delay));
            spawned.Add(lineGo);
        }
    }

    // LineRenderer extension helpers stored as fields
    // (Unity LineRenderer doesn't support extension fields — use a wrapper list)
    private readonly List<(LineRenderer lr, float targetAlpha, float delay)> branchRenderers
        = new List<(LineRenderer, float, float)>();

    private Color GetClassColor(string cls, List<string> labels)
    {
        if (string.IsNullOrEmpty(cls)) return colorSplit;
        int idx = labels.IndexOf(cls);
        if (idx < 0 || classColors == null || classColors.Length == 0) return colorSplit;
        return classColors[idx % classColors.Length];
    }

    // simple quadratic Bezier
    private struct BezierCurve3
    {
        Vector3 p0, p1, p2;
        public BezierCurve3(Vector3 a, Vector3 b, Vector3 c) { p0=a; p1=b; p2=c; }
        public Vector3 Point(float t)
        {
            float u = 1-t;
            return u*u*p0 + 2*u*t*p1 + t*t*p2;
        }
    }

    // ── Loading overlay ───────────────────────────────────────────────────────

    private static Sprite GetCircleSprite()
    {
        if (circleSprite != null) return circleSprite;
        int s = 64;
        var tex = new Texture2D(s, s, TextureFormat.ARGB32, false);
        tex.filterMode = FilterMode.Bilinear;
        Vector2 c = new Vector2(s * 0.5f, s * 0.5f);
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), c) / (s * 0.5f);
                float a = 1f - Mathf.SmoothStep(0.80f, 1f, d);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        circleSprite = Sprite.Create(tex, new Rect(0f, 0f, s, s), new Vector2(0.5f, 0.5f));
        return circleSprite;
    }

    private void ShowLoading()
    {
        HideLoading();
        loadingDots.Clear();

        loadingCanvas = new GameObject("TreeLoading");
        var cvs = loadingCanvas.AddComponent<Canvas>();
        cvs.renderMode = RenderMode.ScreenSpaceOverlay; cvs.sortingOrder = 200;
        var sc = loadingCanvas.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
        loadingCanvas.AddComponent<GraphicRaycaster>();

        var bg = CreateRect(loadingCanvas.transform, "BG"); Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);

        var panel = CreateRect(loadingCanvas.transform, "Panel");
        AnchorCenter(panel, new Vector2(480, 340), Vector2.zero);
        panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.10f, 0.16f, 0.98f);

        var titleRt = CreateRect(panel, "Title");
        AnchorCenter(titleRt, new Vector2(440, 40), new Vector2(0f, 120f));
        var titleTxt = titleRt.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Growing your decision tree…"; titleTxt.fontSize = 24;
        titleTxt.alignment = TextAlignmentOptions.Center; titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        // 12-dot ring spinner
        var ring = CreateRect(panel, "Ring");
        AnchorCenter(ring, new Vector2(120, 120), new Vector2(0f, 25f));
        Sprite dot = GetCircleSprite();
        for (int i = 0; i < 12; i++)
        {
            var dGo = new GameObject("Dot" + i, typeof(RectTransform));
            dGo.transform.SetParent(ring, false);
            var dRt = dGo.GetComponent<RectTransform>();
            float ang = i * Mathf.PI * 2f / 12f;
            dRt.anchorMin = dRt.anchorMax = dRt.pivot = new Vector2(0.5f, 0.5f);
            dRt.sizeDelta = new Vector2(16, 16);
            dRt.anchoredPosition = new Vector2(Mathf.Cos(ang) * 44f, Mathf.Sin(ang) * 44f);
            var img = dGo.AddComponent<Image>();
            img.sprite = dot; img.color = new Color(0.35f, 0.65f, 1f, 0.2f);
            img.raycastTarget = false;
            loadingDots.Add(img);
        }

        var barBg = CreateRect(panel, "BarBG");
        AnchorCenter(barBg, new Vector2(380, 16), new Vector2(0f, -75f));
        barBg.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.14f);

        var fillGo = new GameObject("BarFill", typeof(RectTransform));
        fillGo.transform.SetParent(barBg, false);
        loadingBarFill = fillGo.GetComponent<RectTransform>();
        loadingBarFill.anchorMin = new Vector2(0f, 0.5f); loadingBarFill.anchorMax = new Vector2(0f, 0.5f);
        loadingBarFill.pivot = new Vector2(0f, 0.5f);
        loadingBarFill.sizeDelta = new Vector2(0f, 16f); loadingBarFill.anchoredPosition = Vector2.zero;
        var fillImg = fillGo.AddComponent<Image>(); fillImg.color = new Color(0.35f, 0.65f, 1f, 1f);
        fillImg.raycastTarget = false;

        var statusRt = CreateRect(panel, "Status");
        AnchorCenter(statusRt, new Vector2(440, 30), new Vector2(0f, -110f));
        loadingStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        loadingStatus.text = "Training tree…"; loadingStatus.fontSize = 16;
        loadingStatus.alignment = TextAlignmentOptions.Center;
        loadingStatus.color = new Color(0.75f, 0.75f, 0.80f, 1f);
        AssignDefaultFont(loadingStatus);

        var pctRt = CreateRect(panel, "Pct");
        AnchorCenter(pctRt, new Vector2(440, 30), new Vector2(0f, -138f));
        loadingPct = pctRt.gameObject.AddComponent<TextMeshProUGUI>();
        loadingPct.text = ""; loadingPct.fontSize = 16;
        loadingPct.alignment = TextAlignmentOptions.Center; loadingPct.color = Color.white;
        AssignDefaultFont(loadingPct);
    }

    private void HideLoading()
    {
        loadingDots.Clear();
        loadingBarFill = null; loadingStatus = null; loadingPct = null;
        if (loadingCanvas != null) { Destroy(loadingCanvas); loadingCanvas = null; }
    }

    private void UpdateLoadingAnimation()
    {
        float t = Time.time * 1.4f;
        for (int i = 0; i < loadingDots.Count; i++)
        {
            var img = loadingDots[i];
            if (img == null) continue;
            float p = Mathf.Repeat(t - i / 12f, 1f);
            img.color = new Color(0.35f, 0.65f, 1f, 0.15f + 0.85f * p * p);
        }
    }

    // ── Animation ─────────────────────────────────────────────────────────────

    private void UpdateAnimation()
    {
        animElapsed += Time.deltaTime;
        bool allDone = true;

        foreach (var nv in nodeVisuals)
        {
            float lt = Mathf.Clamp01((Time.time - nv.delay) / 0.45f);
            float e  = 1f - Mathf.Pow(1f - lt, 3f);
            if (nv.go == null) continue;
            float size = nv.size;
            nv.go.transform.localScale = Vector3.one * size * e;
            nv.go.transform.localPosition = Vector3.Lerp(nv.startPos, nv.targetPos, e);
            if (e < 1f) allDone = false;
        }

        // fade each branch with its own delay so it appears together with its node
        // (fading all at once caused a visible pop)
        foreach (var (lr, targetAlpha, delay) in branchRenderers)
        {
            if (lr == null) continue;
            float lt = Mathf.Clamp01((Time.time - delay - 0.2f) / 0.6f);
            Color c = lr.material.color; c.a = lt * targetAlpha; lr.material.color = c;
            if (lt < 1f) allDone = false;
        }

        if (allDone) isAnimating = false;

        // quality toggle
        if (qualityToggleCanvas == null)
            CreateQualityToggle();
    }

    // ── Labels ────────────────────────────────────────────────────────────────

    /// <param name="bandRow">
    /// The leaf's left-to-right index, or -1 for a label that goes through the
    /// overlap pass instead of the leaf band.
    /// </param>
    /// <param name="compact">One line at a smaller size, for a crowded leaf row.</param>
    private void CreateLabel(Transform anchor, string text, float revealTime, bool below, int priority,
        int bandRow = -1, bool compact = false)
    {
        EnsureLabelCanvas();
        var rt = new GameObject("TreeLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.gameObject.SetActive(false); // revealed by UpdateLabelPositions once grown

        var bg = CreateRect(rt, "BG"); Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.80f); bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "T");
        txtRt.anchorMin = new Vector2(0.04f, 0.08f); txtRt.anchorMax = new Vector2(0.96f, 0.92f);
        txtRt.sizeDelta = Vector2.zero; txtRt.anchoredPosition = Vector2.zero;

        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text; txt.fontSize = compact ? 10f : 11f;
        txt.alignment = TextAlignmentOptions.Center; txt.color = Color.white;
        txt.raycastTarget = false; AssignDefaultFont(txt);

        // A band label sits under its cube rather than on it, and once it is a row
        // or two down nothing says which cube it came from. The leader is pinned to
        // the top edge of the box and grown upwards to reach the node.
        RectTransform leader = null;
        if (bandRow >= 0)
        {
            leader = CreateRect(rt, "Leader");
            leader.anchorMin = leader.anchorMax = new Vector2(0.5f, 1f);
            leader.pivot = new Vector2(0.5f, 0f);
            leader.anchoredPosition = Vector2.zero;
            leader.sizeDelta = new Vector2(LeaderWidth, 0f);
            var leaderImg = leader.gameObject.AddComponent<Image>();
            leaderImg.color = new Color(1f, 1f, 1f, 0.35f);
            leaderImg.raycastTarget = false;
            leader.gameObject.SetActive(false);
        }

        // size the background from the real rendered text extents
        rt.gameObject.SetActive(true);
        txt.ForceMeshUpdate();
        VisualizerUX.FitLabelBox(txt, rt, compact ? 54f : 84f, compact ? 260f : 360f, 14f, compact ? 8f : 12f);
        if (Time.time < revealTime) rt.gameObject.SetActive(false);
        activeLabels.Add(new LabelEntry
        {
            anchor = anchor, rect = rt, revealTime = revealTime,
            below = below, priority = priority, order = activeLabels.Count,
            bandRow = bandRow, leader = leader,
            // Node labels clear the sphere or cube they name by half its height.
            // The header hangs off an empty anchor, which has no geometry but does
            // inherit the visualizer's scale, so charging it half of that lifted it
            // way above where it was placed.
            sizedAnchor = anchor != null && anchor.GetComponent<Renderer>() != null
        });
    }

    private void EnsureLabelCanvas()
    {
        if (labelCanvas != null) return;
        labelCanvas = new GameObject("TreeLabelCanvas");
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

        // The visualizer is scaled up by a large factor, so a fixed 0.12 world-unit
        // offset (what this used before) came out microscopic and every label sat
        // dead centre on its own node, hiding the very sphere or cube it names.
        float visScale = Mathf.Max(0.0001f, transform.lossyScale.y);
        float margin = 0.09f * visScale;

        visibleLabels.Clear();
        bandLabels.Clear();
        float bandMinX = float.MaxValue, bandMaxX = float.MinValue, widestBandBox = 1f;

        foreach (var entry in activeLabels)
        {
            if (entry.anchor == null || entry.rect == null) continue;
            if (Time.time < entry.revealTime)
            {
                if (entry.rect.gameObject.activeSelf) entry.rect.gameObject.SetActive(false);
                continue;
            }

            float half = entry.sizedAnchor ? entry.anchor.lossyScale.y * 0.5f : 0f;
            Vector3 dir = entry.below ? Vector3.down : Vector3.up;
            Vector3 sp = cam.WorldToScreenPoint(entry.anchor.position + dir * (half + margin));
            if (sp.z <= 0f)
            {
                if (entry.rect.gameObject.activeSelf) entry.rect.gameObject.SetActive(false);
                continue;
            }

            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                labelCanvasRect, sp, null, out Vector2 lp);
            entry.anchorPoint = lp;
            entry.rect.anchoredPosition = lp;
            visibleLabels.Add(entry);

            if (entry.bandRow >= 0)
            {
                bandLabels.Add(entry);
                bandMinX = Mathf.Min(bandMinX, lp.x);
                bandMaxX = Mathf.Max(bandMaxX, lp.x);
                widestBandBox = Mathf.Max(widestBandBox, entry.rect.sizeDelta.x + LabelGap * 2f);
            }
        }

        UpdateLeafBand(bandMinX, bandMaxX, widestBandBox);
        ResolveLabelOverlaps();
    }

    /// <summary>
    /// Lays the leaf labels out as a band under the leaf row: as few rows as their
    /// boxes need at the current zoom, each label directly under its own cube and
    /// joined to it by a leader line.
    /// <para>
    /// The row a label goes on comes from the leaf's own left-to-right index, not
    /// from where the boxes land this frame, and that is the entire point. The
    /// overlap pass this replaces searched for a free slot per box per frame, and
    /// with a depth-5 tree's 32 boxes the answer flipped on a sub-pixel change in
    /// the marker pose: the labels near the bottom jumped a whole row at a time
    /// while the target moved, which is what made them impossible to read. A row
    /// index that depends only on the tree cannot do that, however the marker moves.
    /// </para>
    /// </summary>
    private void UpdateLeafBand(float minX, float maxX, float widestBox)
    {
        if (bandLabels.Count == 0) { leafBandRows = 1; return; }

        // Labels on the same row sit one row-count apart along the leaf row, so the
        // band fits exactly when that spacing clears the widest box: the number of
        // rows wanted is that ratio, rounded up.
        float step = bandLabels.Count > 1
            ? (maxX - minX) / (bandLabels.Count - 1)
            : widestBox;
        float rowsWanted = widestBox / Mathf.Max(1f, step);

        // Hysteresis, and it has to be applied to the ratio rather than to the row
        // count: whole numbers one apart leave no deadband at all, and the band
        // would flip between two and three rows on the zoom where it just barely
        // fits — every label jumping a row each time. A row is taken the moment it
        // is wanted, and given back only once one fewer still has room to spare.
        if (rowsWanted > leafBandRows)
            leafBandRows = Mathf.Clamp(Mathf.CeilToInt(rowsWanted), 1, MaxBandRows);
        else if (leafBandRows > 1 && rowsWanted * BandRowSlack <= leafBandRows - 1)
            leafBandRows = Mathf.Clamp(Mathf.CeilToInt(rowsWanted * BandRowSlack), 1, MaxBandRows);

        // If even the full band cannot hold every leaf, the ones carrying the fewest
        // samples are the ones to drop: a leaf with n=1 is a corner of the data, and
        // covering its neighbour to show it is a bad trade. Zooming in widens the
        // band and brings them back.
        float span = Mathf.Max(1f, maxX - minX) + widestBox;
        int capacity = Mathf.Max(1, Mathf.FloorToInt(leafBandRows * span / widestBox));
        if (bandLabels.Count > capacity)
        {
            bandLabels.Sort((a, b) => a.priority != b.priority
                ? b.priority.CompareTo(a.priority)
                : a.bandRow.CompareTo(b.bandRow));
            for (int i = capacity; i < bandLabels.Count; i++)
            {
                if (bandLabels[i].rect.gameObject.activeSelf) bandLabels[i].rect.gameObject.SetActive(false);
            }
            bandLabels.RemoveRange(capacity, bandLabels.Count - capacity);
        }
        // Back into leaf order, so consecutive survivors land on consecutive rows.
        bandLabels.Sort((a, b) => a.bandRow.CompareTo(b.bandRow));

        for (int i = 0; i < bandLabels.Count; i++)
        {
            LabelEntry entry = bandLabels[i];
            Vector2 size = entry.rect.sizeDelta;
            float pitch = size.y + LabelGap * 2f;
            float lift = (i % leafBandRows) * pitch;

            entry.rect.anchoredPosition = new Vector2(
                entry.anchorPoint.x, entry.anchorPoint.y - size.y * 0.5f - lift);

            if (entry.leader != null)
            {
                bool showLeader = lift > 1f;
                if (entry.leader.gameObject.activeSelf != showLeader)
                    entry.leader.gameObject.SetActive(showLeader);
                if (showLeader) entry.leader.sizeDelta = new Vector2(LeaderWidth, lift);
            }
            if (!entry.rect.gameObject.activeSelf) entry.rect.gameObject.SetActive(true);
        }
    }

    // A full tree packs its levels close together, so the header and the split
    // labels still land on top of each other and only the last one drawn could be
    // read. Place them by priority (header, then splits from the root down) and push
    // each one up, away from the tree, until it clears whatever is already placed. A
    // label that would need an absurd move is hidden rather than left covering
    // another one, which is how the deep splits — the ones that describe a corner of
    // the data rather than the tree — drop out on a crowded tree.
    //
    // The leaf labels are not in this pass: UpdateLeafBand has already placed them,
    // and their boxes go in as fixed obstacles so the splits are pushed clear of the
    // band instead of into it.
    private void ResolveLabelOverlaps()
    {
        visibleLabels.Sort((a, b) =>
        {
            if (a.priority != b.priority) return b.priority.CompareTo(a.priority);
            return a.order.CompareTo(b.order);
        });

        placedLabelRects.Clear();
        for (int i = 0; i < bandLabels.Count; i++)
            placedLabelRects.Add(LabelBox(bandLabels[i].rect.anchoredPosition, bandLabels[i].rect.sizeDelta));

        for (int i = 0; i < visibleLabels.Count; i++)
        {
            var entry = visibleLabels[i];
            if (entry.bandRow >= 0) continue;   // already placed as part of the band
            Vector2 size = entry.rect.sizeDelta;
            Vector2 pos = entry.rect.anchoredPosition;
            float sign = entry.below ? -1f : 1f;
            float moved = 0f;

            // One pass per placed box is enough: each pass clears at least the
            // blocker furthest along the push direction, and never adds a new one.
            for (int pass = 0; pass <= placedLabelRects.Count; pass++)
            {
                Rect box = LabelBox(pos, size);
                float shift = 0f;
                for (int k = 0; k < placedLabelRects.Count; k++)
                {
                    Rect other = placedLabelRects[k];
                    if (!box.Overlaps(other)) continue;
                    shift = Mathf.Max(shift, sign > 0f ? other.yMax - box.yMin
                                                       : box.yMax - other.yMin);
                }
                if (shift <= 0f) break;
                pos.y += sign * shift;
                moved += shift;
            }

            bool fits = moved <= LabelMaxLift;
            if (fits)
            {
                entry.rect.anchoredPosition = pos;
                placedLabelRects.Add(LabelBox(pos, size));
            }
            if (entry.rect.gameObject.activeSelf != fits) entry.rect.gameObject.SetActive(fits);
        }

        ApplyLabelDrawOrder();
    }

    private static Rect LabelBox(Vector2 centre, Vector2 size)
    {
        return new Rect(centre.x - size.x * 0.5f - LabelGap, centre.y - size.y * 0.5f - LabelGap,
                        size.x + LabelGap * 2f, size.y + LabelGap * 2f);
    }

    // Highest priority draws last (on top). Reordering dirties the canvas, so only
    // touch the hierarchy when the order actually changed.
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

    // ── Quality toggle ────────────────────────────────────────────────────────

    private void CreateQualityToggle()
    {
        if (qualityToggleCanvas != null) Destroy(qualityToggleCanvas);
        qualityToggleCanvas = VisualizerUI.CreateQualityToggle("QualityToggle", false, on =>
        {
            if (on)
            {
                foreach (var go in spawned) if (go != null) go.SetActive(false);
                if (labelCanvas != null) labelCanvas.SetActive(false);
                if (dataQualityVisualizer != null) dataQualityVisualizer.ShowQualityReport();
            }
            else
            {
                if (dataQualityVisualizer != null) dataQualityVisualizer.Clear();
                foreach (var go in spawned) if (go != null) go.SetActive(true);
                if (labelCanvas != null) labelCanvas.SetActive(true);
            }
        });
    }

    // ── Split labels ──────────────────────────────────────────────────────────

    // Categories of each label-encoded feature with the value the tree sees for
    // them, sorted by that value. Filled on first use per render.
    private readonly Dictionary<string, List<(double value, string label)>> categoryValueCache
        = new Dictionary<string, List<(double, string)>>();
    private const int MaxCategoriesShown = 4;

    /// <summary>
    /// Text of a split node. A numeric feature reads "rpm ≤ 2100". A label-encoded
    /// categorical one used to read the same way on its codes -- after
    /// normalization something like "operator ≤ -0.94", which names no category --
    /// so it lists the categories that go down each branch instead. Display only:
    /// the tree is still trained and evaluated on the codes, with the same threshold.
    /// </summary>
    private string SplitLabel(TreeNode node)
    {
        List<(double value, string label)> cats = CategoryValues(node.splitFeature);
        if (cats == null)
            return $"{node.splitFeature}\n≤ {node.splitThreshold:0.##}";

        // Same test Classify applies: value ≤ threshold goes to the left child.
        var left  = cats.Where(c => c.value <= node.splitThreshold).Select(c => c.label).ToList();
        var right = cats.Where(c => c.value >  node.splitThreshold).Select(c => c.label).ToList();
        return $"{node.splitFeature} ∈ {CategorySet(left)}\nelse ∈ {CategorySet(right)}";
    }

    private static string CategorySet(List<string> names)
    {
        if (names.Count <= MaxCategoriesShown) return "{" + string.Join(", ", names) + "}";
        return "{" + string.Join(", ", names.Take(MaxCategoriesShown - 1)) +
               $", +{names.Count - (MaxCategoriesShown - 1)} more}}";
    }

    /// <summary>
    /// Category name -> value the tree trained on, for a label-encoded column; null
    /// for any other column. DataProcessor.CategoryLabels maps code -> name, but the
    /// codes are standardized along with every other numeric column, so the
    /// threshold is not in code units. CategoricalText keeps the same encoding row
    /// by row, and pairing it with the values the tree saw (GetDisplayValues, as in
    /// training) maps each category to its value in whatever units the split used.
    /// </summary>
    private List<(double value, string label)> CategoryValues(string feature)
    {
        if (string.IsNullOrEmpty(feature) || !dataProcessor.CategoryLabels.ContainsKey(feature)) return null;
        if (categoryValueCache.TryGetValue(feature, out var cached)) return cached;

        double[] vals = dataProcessor.GetDisplayValues(feature);
        if (vals == null || !dataProcessor.CategoricalText.TryGetValue(feature, out string[] text)) return null;

        var byLabel = new Dictionary<string, double>();
        int n = Mathf.Min(vals.Length, text.Length);
        for (int i = 0; i < n; i++)
        {
            string label = text[i];
            if (string.IsNullOrEmpty(label) || byLabel.ContainsKey(label)) continue;
            byLabel[label] = vals[i];
        }
        if (byLabel.Count == 0) return null;

        var list = byLabel.Select(kv => (kv.Value, kv.Key)).OrderBy(c => c.Item1).ToList();
        categoryValueCache[feature] = list;
        return list;
    }

    // ── Clear ─────────────────────────────────────────────────────────────────

    public void ResetSelection() { targetColumn = ""; featureColumns = new string[0]; renderPending = false; }
    public void Clear()
    {
        isAnimating = false; animElapsed = 0f; nodeSizeScale = 1f;
        leafCount = 1; leafBandRows = 1;
        categoryValueCache.Clear();
        if (spawnRoutine != null) { StopCoroutine(spawnRoutine); spawnRoutine = null; }
        HideLoading();
        nodeVisuals.Clear(); branchRenderers.Clear();

        VisualizerUX.DestroySpawned(spawned);

        foreach (var entry in activeLabels) if (entry.rect != null) Destroy(entry.rect.gameObject);
        activeLabels.Clear();
        visibleLabels.Clear();
        bandLabels.Clear();
        placedLabelRects.Clear();
        labelOrder.Clear();

        if (dataQualityVisualizer != null) dataQualityVisualizer.Clear();
        if (labelCanvas != null) { Destroy(labelCanvas); labelCanvas = null; }
        if (qualityToggleCanvas != null) { Destroy(qualityToggleCanvas); qualityToggleCanvas = null; }
        if (gridFloorDrawer != null) gridFloorDrawer.ClearGrid();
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
