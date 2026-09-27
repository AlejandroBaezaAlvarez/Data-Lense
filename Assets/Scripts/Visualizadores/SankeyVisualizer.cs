using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

/// <summary>
/// SankeyVisualizer — diagrama Sankey / Data Flow 3D en AR.
/// El usuario elige dos columnas categóricas (source y target) y una
/// columna numérica opcional de peso. El resultado es un grafo de flujo
/// 3D con tubos curvados cuyo grosor es proporcional al volumen que
/// conecta cada par de categorías, y partículas animadas moviéndose
/// por el interior de los tubos.
/// All UI text is in English.
/// Follows exactly the same code pattern as CorrelationNetworkVisualizer.
/// </summary>
public class SankeyVisualizer : MonoBehaviour, IDataVisualizer
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [Header("References")]
    public DataProcessor       dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;

    [Header("Configuration")]
    public string sourceColumn  = "";
    public string targetColumn  = "";
    public string weightColumn  = "";   // optional — leave empty for count

    [Header("Layout")]
    public float layerSeparation = 1.6f;   // X distance between source and target layers
    public float nodeSpacing     = 0.55f;  // Y distance between nodes in the same layer
    [Tooltip("Largest side the finished diagram may occupy. The layout is built at its " +
             "natural size and then scaled down to fit this, so a diagram with many nodes " +
             "no longer opens two or three times the size of every other visualizer.")]
    public float footprint       = 1.6f;

    [Header("Nodes")]
    [Tooltip("Height of the node carrying the most flow. Every other node is drawn " +
             "proportionally to its own total, so two nodes can be compared by eye.")]
    public float maxNodeHeight = 0.35f;
    [Tooltip("Floor so a node with almost no flow is still visible. Keep it small: " +
             "the larger it is, the more it flatters the smallest nodes.")]
    public float minNodeHeight = 0.02f;

    [Header("Tubes")]
    // Thickness is measured in the same units as the node heights: the tubes leaving
    // a node are stacked along its height and together fill it, which is what makes
    // a Sankey readable. The old independent maxTubeRadius (0.2 in the scene) drew
    // the biggest flow at a 0.4 diameter against 0.14-wide nodes. It is gone on
    // purpose, so that serialized value can no longer come back.
    [Tooltip("Diameter cap for the thickest tube, as a fraction of the node width. " +
             "Below 1 the tubes always stay inside the node bars they connect.")]
    [Range(0.2f, 1f)] public float maxTubeWidthOfNode = 0.8f;
    [Tooltip("Visibility floor for the thinnest flows. Keep it small: the larger it " +
             "is, the more it flatters the smallest flows.")]
    [Range(0.002f, 0.05f)] public float minTubeRadius = 0.006f;
    public int   tubeSegments = 16;
    public float tubeOpacity  = 0.9f;

    [Header("Particles")]
    [Range(1, 12)] public int particlesPerFlow = 4;
    public float particleSpeed = 0.004f;
    public float particleSize  = 0.035f;

    [Header("Colors — source nodes")]
    public Color[] sourceColors = {
        new Color(0.22f, 0.54f, 0.86f),
        new Color(0.18f, 0.80f, 0.44f),
        new Color(0.95f, 0.62f, 0.07f),
        new Color(0.60f, 0.18f, 0.80f),
        new Color(0.90f, 0.30f, 0.20f),
        new Color(0.10f, 0.75f, 0.80f),
    };

    [Header("Colors — target nodes")]
    public Color[] targetColors = {
        new Color(0.18f, 0.80f, 0.44f),
        new Color(0.90f, 0.30f, 0.20f),
        new Color(0.95f, 0.62f, 0.07f),
        new Color(0.22f, 0.54f, 0.86f),
        new Color(0.60f, 0.18f, 0.80f),
    };

    [Header("Animation")]
    public float nodeFadeDuration  = 0.9f;
    public float nodeRiseDelay     = 0.10f;
    public float tubeFadeDuration  = 0.7f;

    // ── Callback ──────────────────────────────────────────────────────────────
    public System.Action onCancel;

    // IDataVisualizer. Explicit implementation: Main_Menu drives every visualizer
    // through the interface instead of naming each one, and the public surface the
    // Inspector and the existing call sites see is unchanged.
    bool IDataVisualizer.IsActiveViz { get => isActiveViz; set => isActiveViz = value; }
    System.Action IDataVisualizer.OnCancel { get => onCancel; set => onCancel = value; }
    [HideInInspector] public bool isActiveViz;

    // ── Private state ─────────────────────────────────────────────────────────

    private readonly List<GameObject>  spawned     = new List<GameObject>();
    private readonly List<ParticleData> particles  = new List<ParticleData>();
    private GridFloorDrawer            gridFloorDrawer;
    private UnifiedTrackable           unifiedTrackable;
    private bool                       renderPending;
    private GameObject                 qualityToggleCanvas;
    private bool                       showQuality;

    // animation
    private bool  isAnimating;
    private float animElapsed;
    private float lastGridW;
    private float lastGridD;
    // Everything the diagram spawns hangs off this, so the whole layout is fitted to
    // footprint with one scale instead of threading a factor through every position.
    private Transform contentRoot;
    // Largest node total in the current diagram; every node is sized against it.
    private double maxNodeTotal;
    // Side of the square node bars (X and Z); tube thickness is capped against it.
    private const float NodeWidth = 0.14f;

    // node data
    private class NodeData
    {
        public string     label;
        public Vector3    position;
        public float      totalFlow;
        public Color      color;
        public GameObject go;
        public float      animDelay;
        public bool       isSource;
        public float      height;
    }

    private class FlowData
    {
        public NodeData   src, tgt;
        public double     weight;
        public Color      color;
        public GameObject tubeGo;
        public Mesh       tubeMesh;
        public int[]      tubeTris;   // full index list, revealed ring by ring
        public float      animDelay;
        public QuadBezier curve;
    }

    private class ParticleData
    {
        public GameObject go;
        public FlowData   flow;
        public float      t;
        public float      speed;
        public float      animDelay;
    }

    private struct QuadBezier
    {
        Vector3 p0, p1, p2;
        public QuadBezier(Vector3 a, Vector3 mid, Vector3 b) { p0=a; p1=mid; p2=b; }
        public Vector3 Point(float t)
        {
            float u=1-t; return u*u*p0+2*u*t*p1+t*t*p2;
        }
    }

    private readonly List<NodeData> srcNodes = new List<NodeData>();
    private readonly List<NodeData> tgtNodes = new List<NodeData>();
    private readonly List<FlowData> flows    = new List<FlowData>();

    // labels
    private GameObject    labelCanvas;
    private RectTransform labelCanvasRect;
    private readonly List<(Transform anchor, RectTransform label)> activeLabels
        = new List<(Transform, RectTransform)>();
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();

    // prompt
    private GameObject     promptCanvas;
    private TMP_InputField promptSourceInput;
    private TMP_InputField promptTargetInput;
    private TMP_InputField promptWeightInput;
    private TMP_Text       promptStatus;
    private Image          promptSrcBg, promptTgtBg, promptWgtBg;
    private Color          promptSrcBgBase, promptTgtBgBase, promptWgtBgBase;
    private RectTransform  suggestionsContainer;
    private RectTransform  srcSuggRt;
    private RectTransform  tgtSuggRt;
    private RectTransform  wgtSuggRt;
    private TMP_InputField activeSuggestionField;
    private TMP_InputField reactivateFieldInput;
    private readonly List<GameObject> suggestionButtons  = new List<GameObject>();
    private readonly List<Image>      suggestionImages   = new List<Image>();
    private readonly List<string>     currentSuggestions = new List<string>();
    private int  selectedSuggestion = -1;
    private bool reactivatePrompt;

    private static readonly Color SuggestionNormal   = new Color(0.16f, 0.16f, 0.20f, 1f);
    private static readonly Color SuggestionSelected = new Color(0.50f, 0.50f, 0.50f, 1f);
    private static readonly Color FocusedField       = new Color(0.15f, 0.60f, 1.00f, 0.35f);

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
            Debug.Log("[Tracking] SankeyVisualizer connected to UnifiedTrackable");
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
        if (isAnimating) UpdateAnimation();
        UpdateParticles();

        if (reactivatePrompt)
        {
            reactivatePrompt = false;
            var target = reactivateFieldInput != null ? reactivateFieldInput : promptSourceInput;
            if (target != null) { target.ActivateInputField(); target.caretPosition = target.text.Length; }
            reactivateFieldInput = null;
        }

        // Tab: if suggestions are open accept the highlighted one (or the first),
        // otherwise jump between fields. With nothing focused, enter the first one.
        bool tab = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        if (tab && promptCanvas != null)
        {
            TMP_InputField focused = null;
            if (promptSourceInput != null && promptSourceInput.isFocused) focused = promptSourceInput;
            else if (promptTargetInput != null && promptTargetInput.isFocused) focused = promptTargetInput;
            else if (promptWeightInput != null && promptWeightInput.isFocused) focused = promptWeightInput;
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
                TMP_InputField next = (focused == promptSourceInput) ? promptTargetInput
                    : (focused == promptTargetInput) ? promptWeightInput : promptSourceInput;
                if (next != null) next.ActivateInputField();
                return;
            }
            if (promptSourceInput != null) promptSourceInput.ActivateInputField();
        }

        bool down = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
        bool up   = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;
        if (!down && !up) return;
        if (suggestionsContainer == null || !suggestionsContainer.gameObject.activeSelf) return;
        if (!((promptSourceInput != null && promptSourceInput.isFocused) ||
              (promptTargetInput != null && promptTargetInput.isFocused) ||
              (promptWeightInput != null && promptWeightInput.isFocused))) return;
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
            Debug.Log("[Tracking] SankeyVisualizer TRACKED");
            bool canRerender = dataProcessor != null && dataProcessor.HasData
                && !string.IsNullOrEmpty(sourceColumn) && dataProcessor.Columns.Contains(sourceColumn)
                && !string.IsNullOrEmpty(targetColumn) && dataProcessor.Columns.Contains(targetColumn);
            if (renderPending || canRerender)
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] SankeyVisualizer LOST");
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
        if (promptSourceInput?.placeholder is TextMeshProUGUI sph && cols.Count > 0)
            sph.text = string.Join(", ", cols);
        if (promptTargetInput?.placeholder is TextMeshProUGUI tph && cols.Count > 0)
            tph.text = string.Join(", ", cols);
        var nums = dataProcessor.NumericData != null
            ? dataProcessor.NumericData.Keys.Where(k => !string.IsNullOrEmpty(k)).Take(3).ToList()
            : cols;
        if (promptWeightInput?.placeholder is TextMeshProUGUI wph && nums.Count > 0)
            wph.text = string.Join(", ", nums);
    }

    public void ClosePrompt()
    {
        if (promptCanvas != null) { Destroy(promptCanvas); promptCanvas = null; }
        promptSourceInput = null; promptTargetInput = null; promptWeightInput = null;
        promptStatus = null; ClearSuggestions();
        srcSuggRt = null; tgtSuggRt = null; wgtSuggRt = null;
        reactivatePrompt = false; reactivateFieldInput = null;
        suggestionsContainer = null; activeSuggestionField = null;
    }

    private void CancelPrompt() { isActiveViz = false; ClosePrompt(); onCancel?.Invoke(); }

    public void SetColumnsAndRender(string src, string tgt, string wgt)
    {
        sourceColumn = src; targetColumn = tgt; weightColumn = wgt;
        renderPending = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked)
        { renderPending = false; Render(); }
    }

    // ── Prompt UI ─────────────────────────────────────────────────────────────

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("SankeyPrompt");
        var cvs = canvasGo.AddComponent<Canvas>();
        cvs.renderMode = RenderMode.ScreenSpaceOverlay; cvs.sortingOrder = 100;
        var sc = canvasGo.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        var bg = CreateRect(canvasGo.transform, "BG"); Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.62f);

        var panel = CreateRect(canvasGo.transform, "Panel");
        AnchorCenter(panel, new Vector2(680, 560), Vector2.zero);
        panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.10f, 0.16f, 0.98f);

        // title
        var titleRt = CreateRect(panel, "Title");
        titleRt.anchorMin = new Vector2(0f, 1f); titleRt.anchorMax = Vector2.one;
        titleRt.pivot = new Vector2(0.5f, 1f); titleRt.sizeDelta = new Vector2(-40, 50);
        titleRt.anchoredPosition = new Vector2(0f, -16f);
        var titleTxt = titleRt.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Sankey / Data flow 3D:"; titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center; titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        // subtitle
        var subRt = CreateRect(panel, "Sub");
        subRt.anchorMin = new Vector2(0f, 1f); subRt.anchorMax = Vector2.one;
        subRt.pivot = new Vector2(0.5f, 1f); subRt.sizeDelta = new Vector2(-60, 30);
        subRt.anchoredPosition = new Vector2(0f, -70f);
        var subTxt = subRt.gameObject.AddComponent<TextMeshProUGUI>();
        subTxt.text = "Tube thickness = flow volume · Animated particles show flow direction";
        subTxt.fontSize = 14; subTxt.alignment = TextAlignmentOptions.Center;
        subTxt.color = new Color(0.75f, 0.75f, 0.80f, 1f); AssignDefaultFont(subTxt);

        // source field
        promptSourceInput = BuildField(panel, "Source column (categorical):", sourceColumn ?? "", 120f, out promptSrcBg);
        promptSrcBgBase = promptSrcBg.color;
        promptSourceInput.onValueChanged.AddListener(v => { activeSuggestionField = promptSourceInput; RefreshSuggestions(v, srcSuggRt, promptSourceInput, false); });
        promptSourceInput.onSubmit.AddListener(_ => OnFieldSubmit(promptSourceInput));
        promptSourceInput.onSelect.AddListener(_ => { promptSrcBg.color = FocusedField; activeSuggestionField = promptSourceInput; CloseOtherSuggestions(srcSuggRt); });
        promptSourceInput.onDeselect.AddListener(_ => promptSrcBg.color = promptSrcBgBase);

        // source suggestions — below its input, drawn above the rest
        srcSuggRt = CreateRect(panel, "SourceSuggestions");
        srcSuggRt.anchorMin = new Vector2(0.5f, 0.5f); srcSuggRt.anchorMax = new Vector2(0.5f, 0.5f);
        srcSuggRt.pivot = new Vector2(0.5f, 1f); srcSuggRt.sizeDelta = new Vector2(560, 0);
        srcSuggRt.anchoredPosition = new Vector2(0f, 88f); srcSuggRt.gameObject.SetActive(false);

        // target field
        promptTargetInput = BuildField(panel, "Target column (categorical):", targetColumn ?? "", 16f, out promptTgtBg);
        promptTgtBgBase = promptTgtBg.color;
        promptTargetInput.onValueChanged.AddListener(v => { activeSuggestionField = promptTargetInput; RefreshSuggestions(v, tgtSuggRt, promptTargetInput, false); });
        promptTargetInput.onSubmit.AddListener(_ => OnFieldSubmit(promptTargetInput));
        promptTargetInput.onSelect.AddListener(_ => { promptTgtBg.color = FocusedField; activeSuggestionField = promptTargetInput; CloseOtherSuggestions(tgtSuggRt); });
        promptTargetInput.onDeselect.AddListener(_ => promptTgtBg.color = promptTgtBgBase);

        // target suggestions — below its input, drawn above the rest
        tgtSuggRt = CreateRect(panel, "TargetSuggestions");
        tgtSuggRt.anchorMin = new Vector2(0.5f, 0.5f); tgtSuggRt.anchorMax = new Vector2(0.5f, 0.5f);
        tgtSuggRt.pivot = new Vector2(0.5f, 1f); tgtSuggRt.sizeDelta = new Vector2(560, 0);
        tgtSuggRt.anchoredPosition = new Vector2(0f, -16f); tgtSuggRt.gameObject.SetActive(false);

        // weight field
        promptWeightInput = BuildField(panel, "Weight column (numeric, optional — leave empty for row count):", weightColumn ?? "", -88f, out promptWgtBg);
        promptWgtBgBase = promptWgtBg.color;
        promptWeightInput.onValueChanged.AddListener(v => { activeSuggestionField = promptWeightInput; RefreshSuggestions(v, wgtSuggRt, promptWeightInput, true); });
        promptWeightInput.onSubmit.AddListener(_ => OnFieldSubmit(promptWeightInput));
        promptWeightInput.onSelect.AddListener(_ => { promptWgtBg.color = FocusedField; activeSuggestionField = promptWeightInput; CloseOtherSuggestions(wgtSuggRt); });
        promptWeightInput.onDeselect.AddListener(_ => promptWgtBg.color = promptWgtBgBase);

        // weight suggestions — below its input, drawn above the rest
        wgtSuggRt = CreateRect(panel, "WeightSuggestions");
        wgtSuggRt.anchorMin = new Vector2(0.5f, 0.5f); wgtSuggRt.anchorMax = new Vector2(0.5f, 0.5f);
        wgtSuggRt.pivot = new Vector2(0.5f, 1f); wgtSuggRt.sizeDelta = new Vector2(560, 0);
        wgtSuggRt.anchoredPosition = new Vector2(0f, -120f); wgtSuggRt.gameObject.SetActive(false);
        suggestionsContainer = null;

        // status
        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0f); statusRt.anchorMax = new Vector2(1f, 0f);
        statusRt.pivot = new Vector2(0.5f, 0f); statusRt.sizeDelta = new Vector2(-40, 30);
        statusRt.anchoredPosition = new Vector2(0f, 119f);
        promptStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        promptStatus.text = ""; promptStatus.fontSize = 16;
        promptStatus.alignment = TextAlignmentOptions.Center;
        promptStatus.color = new Color(1f, 0.35f, 0.35f); AssignDefaultFont(promptStatus);

        // buttons
        var buildBtn = CreateButton(panel, "Build", "Build flow", 20);
        AnchorCenter(buildBtn.GetComponent<RectTransform>(), new Vector2(220, 56), new Vector2(-120f, -204f));
        buildBtn.onClick.AddListener(OnConfirm);

        var cancelBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(120f, -204f));
        cancelBtn.onClick.AddListener(CancelPrompt);

        // No auto-focus: like the other prompts, closed until click or Tab.
        reactivatePrompt = false; reactivateFieldInput = null;
        return canvasGo;
    }

    private TMP_InputField BuildField(RectTransform panel, string labelText,
        string value, float offsetY, out Image bg)
    {
        // label — 4px above its input, like the reference prompt
        var lRt = CreateRect(panel, "L" + labelText.Substring(0, 6));
        lRt.anchorMin = new Vector2(0.5f, 0.5f); lRt.anchorMax = new Vector2(0.5f, 0.5f);
        lRt.pivot = new Vector2(0.5f, 0.5f); lRt.sizeDelta = new Vector2(560, 24);
        lRt.anchoredPosition = new Vector2(0f, offsetY + 44f);
        var lTxt = lRt.gameObject.AddComponent<TextMeshProUGUI>();
        lTxt.text = labelText; lTxt.fontSize = 18;
        lTxt.color = new Color(0.85f, 0.85f, 0.90f, 1f); lTxt.alignment = TextAlignmentOptions.Left;
        AssignDefaultFont(lTxt);

        // input
        var inputGo = new GameObject("Input", typeof(RectTransform));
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
        return input;
    }

    // ── Autocomplete ──────────────────────────────────────────────────────────

    private void CloseOtherSuggestions(RectTransform except)
    {
        if (srcSuggRt != null && srcSuggRt != except) srcSuggRt.gameObject.SetActive(false);
        if (tgtSuggRt != null && tgtSuggRt != except) tgtSuggRt.gameObject.SetActive(false);
        if (wgtSuggRt != null && wgtSuggRt != except) wgtSuggRt.gameObject.SetActive(false);
    }

    private void RefreshSuggestions(string term, RectTransform container, TMP_InputField owner, bool numericOnly)
    {
        ClearSuggestions();
        activeSuggestionField = owner;
        term = (term ?? "").Trim().ToLowerInvariant();
        // Like the other prompts: empty -> closed, only filters while typing.
        // Source/target accept any column; weight only numeric (OnConfirm requires it).
        if (term.Length == 0 || dataProcessor == null || !dataProcessor.HasData || container == null)
        { return; }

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
        if (activeSuggestionField != null) { activeSuggestionField.text = col; activeSuggestionField.caretPosition = col.Length; }
        ClearSuggestions(); reactivatePrompt = true; reactivateFieldInput = activeSuggestionField;
    }

    private void ClearSuggestions()
    {
        foreach (var go in suggestionButtons) if (go != null) Destroy(go);
        suggestionButtons.Clear(); suggestionImages.Clear(); currentSuggestions.Clear();
        selectedSuggestion = -1;
        if (srcSuggRt != null) srcSuggRt.gameObject.SetActive(false);
        if (tgtSuggRt != null) tgtSuggRt.gameObject.SetActive(false);
        if (wgtSuggRt != null) wgtSuggRt.gameObject.SetActive(false);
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

        string src = (promptSourceInput?.text ?? "").Trim();
        string tgt = (promptTargetInput?.text ?? "").Trim();
        string wgt = (promptWeightInput?.text ?? "").Trim();

        if (src.Length == 0) { ShowError("Enter a source column."); return; }
        if (tgt.Length == 0) { ShowError("Enter a target column."); return; }
        if (!dataProcessor.Columns.Contains(src)) { ShowError($"Column '{src}' not found."); return; }
        if (!dataProcessor.Columns.Contains(tgt)) { ShowError($"Column '{tgt}' not found."); return; }
        if (src == tgt) { ShowError("Source and target must be different columns."); return; }
        if (wgt.Length > 0 && !dataProcessor.NumericData.ContainsKey(wgt))
        { ShowError($"Weight column '{wgt}' not found or not numeric."); return; }

        ClosePrompt();
        SetColumnsAndRender(src, tgt, wgt);
    }

    private void ShowError(string msg)
    {
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
    }

    // ── Build flow data from DataProcessor ────────────────────────────────────

    private Dictionary<(string, string), double> BuildFlowMatrix()
    {
        var matrix = new Dictionary<(string, string), double>();
        int n = dataProcessor.Rows?.Count ?? 0;

        // Original units, not the Z-scored working copy: a flow weight has to be a
        // magnitude, and Math.Abs() over standardized values turns every flow into
        // "distance from the mean".
        double[] weights = null;
        if (!string.IsNullOrEmpty(weightColumn))
            weights = dataProcessor.GetDisplayValues(weightColumn);

        for (int i = 0; i < n; i++)
        {
            // Category NAMES, not the integer codes left behind by label encoding.
            // Reading the row cell directly gave nodes called "0", "1", "2" as soon
            // as categorical encoding was on, which is the default.
            string s = dataProcessor.GetCategoryLabel(sourceColumn, i);
            string t = dataProcessor.GetCategoryLabel(targetColumn, i);
            if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(t)) continue;

            double w = (weights != null && i < weights.Length) ? System.Math.Abs(weights[i]) : 1.0;

            var key = (s, t);
            matrix[key] = matrix.TryGetValue(key, out double v) ? v + w : w;
        }

        return matrix;
    }

    // ── Render ────────────────────────────────────────────────────────────────

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData || string.IsNullOrEmpty(sourceColumn) || string.IsNullOrEmpty(targetColumn))
        { Debug.LogError("[Sankey] Source/target columns not set."); return; }

        var matrix = BuildFlowMatrix();
        if (matrix.Count == 0) { Debug.LogWarning("[Sankey] No flow data found."); return; }

        var srcLabels = matrix.Keys.Select(k => k.Item1).Distinct().OrderBy(s => s).ToList();
        var tgtLabels = matrix.Keys.Select(k => k.Item2).Distinct().OrderBy(s => s).ToList();

        // limit to top 8 per layer to avoid visual clutter
        int maxPerLayer = 8;
        int srcAll = srcLabels.Count, tgtAll = tgtLabels.Count;
        double totalWeight = matrix.Values.Sum();
        if (srcLabels.Count > maxPerLayer)
        {
            var topSrc = matrix.GroupBy(kv => kv.Key.Item1)
                .OrderByDescending(g => g.Sum(kv => kv.Value))
                .Take(maxPerLayer).Select(g => g.Key).ToHashSet();
            srcLabels = srcLabels.Where(s => topSrc.Contains(s)).ToList();
        }
        if (tgtLabels.Count > maxPerLayer)
        {
            var topTgt = matrix.GroupBy(kv => kv.Key.Item2)
                .OrderByDescending(g => g.Sum(kv => kv.Value))
                .Take(maxPerLayer).Select(g => g.Key).ToHashSet();
            tgtLabels = tgtLabels.Where(t => topTgt.Contains(t)).ToList();
        }

        // Dropping the smaller categories is the right call, a diagram with forty
        // nodes per layer is unreadable, but it was done silently: a column with
        // thirty categories looked exactly like a column with eight. Say what was
        // left out and how much of the weight is actually on screen.
        var keptSrc = new HashSet<string>(srcLabels);
        var keptTgt = new HashSet<string>(tgtLabels);
        double shownWeight = matrix.Where(kv => keptSrc.Contains(kv.Key.Item1) && keptTgt.Contains(kv.Key.Item2))
                                   .Sum(kv => kv.Value);
        int dropped = (srcAll - srcLabels.Count) + (tgtAll - tgtLabels.Count);
        truncationNote = dropped > 0 && totalWeight > 0
            ? $" | top {maxPerLayer} per side: {dropped} categories hidden, {shownWeight / totalWeight:P0} of the weight shown"
            : "";

        double maxFlow = matrix.Values.Max();
        float startTime = Time.time;

        // ── Spawn source nodes (horizontal rows: layers split along Z,
        // nodes spread along X) ──────────────────────────────────────────
        srcNodes.Clear(); tgtNodes.Clear(); flows.Clear();
        float srcTotalW = (srcLabels.Count - 1) * nodeSpacing;
        float tgtTotalW = (tgtLabels.Count - 1) * nodeSpacing;
        float maxTotalW = Mathf.Max(srcTotalW, tgtTotalW);

        // The layout was pure fixed size: 8 nodes at nodeSpacing spanned almost 4 m,
        // two to three times any other visualizer, which is why it opened looking
        // enormous. footprint was declared and never read. Scaling the shared root
        // fits any diagram without touching a single local position, and a small one
        // (natural span already under footprint) is left exactly as it was.
        float naturalSpan = Mathf.Max(maxTotalW, layerSeparation);
        float layoutScale = naturalSpan > 0.001f ? Mathf.Min(1f, footprint / naturalSpan) : 1f;
        var rootGo = new GameObject("SankeyRoot");
        rootGo.transform.SetParent(transform, false);
        rootGo.transform.localScale = Vector3.one * layoutScale;
        contentRoot = rootGo.transform;
        spawned.Add(rootGo);
        // single row height: node base stays above the grid floor
        float rowY = 0.35f;

        // Node totals first, so every node can be sized against the largest one.
        // Height used to be `0.08 + total/1000 * 0.12`, clamped: an absolute function
        // of the raw total with a hard-coded 1000. Totals in the hundreds made every
        // node come out at the 0.08 floor, totals in the tens of thousands made every
        // node saturate at the 0.35 ceiling, and only a file whose totals happened to
        // land in 0..2250 showed any variation at all. In a Sankey the node is the sum
        // of its flows, so it has to be measured against the other nodes.
        var srcTotals = srcLabels.Select(s => matrix.Where(kv => kv.Key.Item1 == s).Sum(kv => kv.Value)).ToList();
        var tgtTotals = tgtLabels.Select(t => matrix.Where(kv => kv.Key.Item2 == t).Sum(kv => kv.Value)).ToList();
        maxNodeTotal = 0;
        foreach (double v in srcTotals) maxNodeTotal = System.Math.Max(maxNodeTotal, v);
        foreach (double v in tgtTotals) maxNodeTotal = System.Math.Max(maxNodeTotal, v);

        for (int i = 0; i < srcLabels.Count; i++)
        {
            Color col = sourceColors[i % sourceColors.Length];
            var nd = SpawnNode(srcLabels[i], srcTotals[i],
                new Vector3(i * nodeSpacing - srcTotalW * 0.5f, rowY, -layerSeparation * 0.5f),
                col, true, startTime + i * nodeRiseDelay);
            srcNodes.Add(nd);
        }

        for (int i = 0; i < tgtLabels.Count; i++)
        {
            Color col = targetColors[i % targetColors.Length];
            var nd = SpawnNode(tgtLabels[i], tgtTotals[i],
                new Vector3(i * nodeSpacing - tgtTotalW * 0.5f, rowY, layerSeparation * 0.5f),
                col, false, startTime + (srcLabels.Count + i) * nodeRiseDelay);
            tgtNodes.Add(nd);
        }

        // ── Spawn tubes ────────────────────────────────────────────────────
        var visible = new List<(string s, string t, double w, NodeData src, NodeData tgt)>();
        foreach (var kv in matrix)
        {
            var srcNd = srcNodes.FirstOrDefault(n => n.label == kv.Key.Item1);
            var tgtNd = tgtNodes.FirstOrDefault(n => n.label == kv.Key.Item2);
            if (srcNd != null && tgtNd != null) visible.Add((kv.Key.Item1, kv.Key.Item2, kv.Value, srcNd, tgtNd));
        }
        double maxFlowShown = visible.Count > 0 ? visible.Max(v => v.w) : maxFlow;

        // One scale for every tube: diameter = weight * unit. Taking the node-height
        // scale means the tubes leaving a node add up to at most its height, so they
        // stack inside the bar; the second bound keeps the thickest tube narrower than
        // the bar itself when a single flow dominates.
        float unit = Mathf.Min(
            maxNodeTotal > 0 ? maxNodeHeight / (float)maxNodeTotal : 0f,
            maxFlowShown > 0 ? maxTubeWidthOfNode * NodeWidth / (float)maxFlowShown : 0f);
        var diameters = visible.Select(v => Mathf.Max(minTubeRadius * 2f, (float)v.w * unit)).ToList();

        // Tube ends are stacked along each node's height, centred on it, instead of all
        // entering at the node centre where they merged into one blob. Outgoing tubes
        // are ordered by where they land and incoming ones by where they come from, so
        // neighbouring tubes run side by side instead of crossing at the node.
        var srcEndY = new float[visible.Count];
        var tgtEndY = new float[visible.Count];
        foreach (var grp in Enumerable.Range(0, visible.Count).GroupBy(i => visible[i].src))
            StackEnds(grp.OrderBy(i => tgtNodes.IndexOf(visible[i].tgt)).ToList(), diameters, grp.Key.position.y, srcEndY);
        foreach (var grp in Enumerable.Range(0, visible.Count).GroupBy(i => visible[i].tgt))
            StackEnds(grp.OrderBy(i => srcNodes.IndexOf(visible[i].src)).ToList(), diameters, grp.Key.position.y, tgtEndY);

        int flowIdx = 0;
        for (int vi = 0; vi < visible.Count; vi++)
        {
            string s = visible[vi].s, t = visible[vi].t;
            var srcNd = visible[vi].src;
            var tgtNd = visible[vi].tgt;
            double w = visible[vi].w;
            float tubeR = diameters[vi] * 0.5f;

            Color flowColor = Color.Lerp(srcNd.color, tgtNd.color, 0.4f);
            // arc lifts up (+Y) while flowing from source row to target row along Z;
            // the apex keeps the tube's offset in the stack so stacked tubes stay parallel.
            Vector3 p0 = new Vector3(srcNd.position.x, srcEndY[vi], srcNd.position.z);
            Vector3 p2 = new Vector3(tgtNd.position.x, tgtEndY[vi], tgtNd.position.z);
            var mid = new Vector3(srcNd.position.x * 0.4f + tgtNd.position.x * 0.6f,
                rowY + 0.35f + ((p0.y - rowY) + (p2.y - rowY)) * 0.5f, 0f);
            var curve = new QuadBezier(p0, mid, p2);

            // Solid mesh tube in contentRoot's local space. The LineRenderer it replaces
            // kept its width in world units while contentRoot is scaled down to fit, and
            // used a semi-transparent sprite shader, so the flows were barely visible and
            // their relative thickness could not be read.
            var tubeGo = new GameObject("Flow_" + s + "_" + t);
            tubeGo.transform.SetParent(contentRoot, false);
            int[] tubeTris;
            Mesh tubeMesh = BuildTubeMesh(curve, tubeR, Mathf.Max(8, tubeSegments), 14, out tubeTris);
            tubeMesh.SetTriangles(new int[0], 0);
            tubeGo.AddComponent<MeshFilter>().sharedMesh = tubeMesh;
            var tubeMat = VisualizerUX.CreateMaterial(srcNd.go.GetComponent<Renderer>().sharedMaterial);
            tubeMat.color = flowColor;
            if (tubeMat.HasProperty("_EmissionColor"))
            { tubeMat.EnableKeyword("_EMISSION"); tubeMat.SetColor("_EmissionColor", flowColor * 0.3f); }
            tubeGo.AddComponent<MeshRenderer>().material = tubeMat;

            spawned.Add(tubeGo);

            float flowDelay = startTime + (srcLabels.Count + tgtLabels.Count) * nodeRiseDelay + flowIdx * 0.05f;
            var fd = new FlowData
            {
                src = srcNd, tgt = tgtNd, weight = w,
                color = flowColor, tubeGo = tubeGo, tubeMesh = tubeMesh, tubeTris = tubeTris,
                animDelay = flowDelay, curve = curve
            };
            flows.Add(fd);

            // spawn particles
            for (int p = 0; p < particlesPerFlow; p++)
            {
                var sph = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(sph.GetComponent<SphereCollider>());
                sph.transform.SetParent(contentRoot, false);
                // Just wider than the tube so it shows on a solid tube without dwarfing it.
                sph.transform.localScale = Vector3.one * Mathf.Max(particleSize, tubeR * 2.3f);
                var mat = VisualizerUX.CreateMaterial(sph.GetComponent<Renderer>().sharedMaterial);
                Color pc = flowColor; pc.a = 0f; mat.color = pc;
                if (mat.HasProperty("_EmissionColor"))
                { mat.EnableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", flowColor * 0.8f); }
                sph.GetComponent<Renderer>().material = mat;
                spawned.Add(sph);
                particles.Add(new ParticleData
                {
                    go = sph, flow = fd,
                    t = (float)p / particlesPerFlow,
                    speed = particleSpeed * (0.85f + Random.value * 0.3f),
                    animDelay = flowDelay + 0.3f
                });
            }

            flowIdx++;
        }

        // ── Header labels ──────────────────────────────────────────────────
        var srcHeader = new GameObject("SrcHeader"); srcHeader.transform.SetParent(contentRoot, false);
        srcHeader.transform.localPosition = new Vector3(0f, rowY + 0.75f, -layerSeparation * 0.5f);
        spawned.Add(srcHeader);
        CreateLabel(srcHeader.transform, sourceColumn + " (source)");

        var tgtHeader = new GameObject("TgtHeader"); tgtHeader.transform.SetParent(contentRoot, false);
        tgtHeader.transform.localPosition = new Vector3(0f, rowY + 0.75f, layerSeparation * 0.5f);
        spawned.Add(tgtHeader);
        CreateLabel(tgtHeader.transform, targetColumn + " (target)");

        var globalHeader = new GameObject("GlobalHeader"); globalHeader.transform.SetParent(contentRoot, false);
        globalHeader.transform.localPosition = new Vector3(0f, rowY + 1.1f, 0f);
        spawned.Add(globalHeader);
        string wLabel = string.IsNullOrEmpty(weightColumn) ? "row count" : weightColumn;
        CreateLabel(globalHeader.transform,
            $"Sankey | {sourceColumn} → {targetColumn} | weight: {wLabel} | {flows.Count} flows{truncationNote}");

        // grid always fits the actual diagram size: row width x layer depth
        lastGridW = maxTotalW * layoutScale + 0.6f; lastGridD = layerSeparation * layoutScale + 0.6f;
        if (gridFloorDrawer != null)
            gridFloorDrawer.Redraw(lastGridW, lastGridD);

        isAnimating = true; animElapsed = 0f;
        CreateQualityToggle();

        Debug.Log($"[Sankey] Render: {srcNodes.Count} source nodes, {tgtNodes.Count} target nodes, {flows.Count} flows, {particles.Count} particles");
    }

    private NodeData SpawnNode(string label, double total, Vector3 pos, Color col, bool isSource, float delay)
    {
        // Proportional to the flow this node carries, measured against the busiest
        // node, with a small floor so a near-empty node is still visible. Computed
        // once and kept on the NodeData: the animation used to recompute the same
        // formula every frame, and the copy here was dead because the spawn sets the
        // scale to zero and lets the animation drive it.
        float frac = maxNodeTotal > 0 ? (float)(total / maxNodeTotal) : 1f;
        float h = Mathf.Max(minNodeHeight, maxNodeHeight * Mathf.Clamp01(frac));
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(go.GetComponent<BoxCollider>());
        go.transform.SetParent(contentRoot, false);
        go.transform.localPosition = pos + Vector3.down * 1.5f;
        go.transform.localScale = new Vector3(NodeWidth, 0f, NodeWidth);

        var mat = VisualizerUX.CreateMaterial(go.GetComponent<Renderer>().sharedMaterial);
        mat.color = col;
        if (mat.HasProperty("_EmissionColor"))
        { mat.EnableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", col * 0.25f); }
        go.GetComponent<Renderer>().material = mat;
        spawned.Add(go);

        var nd = new NodeData
        {
            label = label, position = pos, totalFlow = (float)total,
            color = col, go = go, animDelay = delay, isSource = isSource, height = h
        };

        CreateLabel(go.transform, label + "\n" + VisualizerUX.FormatSmart(total, false));
        return nd;
    }

    // ── Animation ─────────────────────────────────────────────────────────────

    private void UpdateAnimation()
    {
        animElapsed += Time.deltaTime;
        bool allDone = true;

        // nodes rise
        foreach (var nd in srcNodes.Concat(tgtNodes))
        {
            if (nd.go == null) continue;
            float lt = Mathf.Clamp01((Time.time - nd.animDelay) / nodeFadeDuration);
            float e  = 1f - Mathf.Pow(1f - lt, 3f);
            float h  = nd.height;
            nd.go.transform.localScale    = new Vector3(NodeWidth, h * e, NodeWidth);
            nd.go.transform.localPosition = Vector3.Lerp(nd.position + Vector3.down * 1.5f, nd.position, e);
            if (e < 1f) allDone = false;
        }

        // tubes grow from source to target
        foreach (var fd in flows)
        {
            if (fd.tubeMesh == null || fd.tubeTris == null) continue;
            float lt = Mathf.Clamp01((Time.time - fd.animDelay) / tubeFadeDuration);
            float e  = lt * lt;
            int quadsPerSpan = fd.tubeTris.Length / 6;
            int shown = Mathf.RoundToInt(quadsPerSpan * e) * 6;
            if (fd.tubeMesh.GetIndexCount(0) != shown)
            {
                var sub = new int[shown];
                System.Array.Copy(fd.tubeTris, sub, shown);
                fd.tubeMesh.SetTriangles(sub, 0);
            }
            if (e < 1f) allDone = false;
        }

        if (allDone) isAnimating = false;
    }

    /// <summary>
    /// Writes into <paramref name="endY"/> the height at which each flow in
    /// <paramref name="ordered"/> meets its node: stacked top to bottom, touching,
    /// and centred on <paramref name="centerY"/>.
    /// </summary>
    private static void StackEnds(List<int> ordered, List<float> diameters, float centerY, float[] endY)
    {
        float total = 0f;
        foreach (int i in ordered) total += diameters[i];
        float y = centerY + total * 0.5f;
        foreach (int i in ordered)
        {
            endY[i] = y - diameters[i] * 0.5f;
            y -= diameters[i];
        }
    }

    /// <summary>
    /// Closed tube of constant radius along the curve. Triangles are ordered ring
    /// by ring from the source end, so a prefix of them draws a partial tube.
    /// </summary>
    private static Mesh BuildTubeMesh(QuadBezier curve, float radius, int rings, int sides, out int[] tris)
    {
        var verts = new Vector3[rings * (sides + 1)];
        var norms = new Vector3[verts.Length];
        for (int r = 0; r < rings; r++)
        {
            float u = r / (float)(rings - 1);
            Vector3 c = curve.Point(u);
            Vector3 tan = (curve.Point(Mathf.Min(1f, u + 0.01f)) - curve.Point(Mathf.Max(0f, u - 0.01f))).normalized;
            Vector3 refAxis = Mathf.Abs(Vector3.Dot(tan, Vector3.up)) > 0.99f ? Vector3.right : Vector3.up;
            Vector3 n = Vector3.Cross(tan, refAxis).normalized;
            Vector3 b = Vector3.Cross(tan, n);
            for (int k = 0; k <= sides; k++)
            {
                float a = k / (float)sides * Mathf.PI * 2f;
                Vector3 dir = n * Mathf.Cos(a) + b * Mathf.Sin(a);
                verts[r * (sides + 1) + k] = c + dir * radius;
                norms[r * (sides + 1) + k] = dir;
            }
        }
        tris = new int[(rings - 1) * sides * 6];
        int ti = 0;
        for (int r = 0; r < rings - 1; r++)
            for (int k = 0; k < sides; k++)
            {
                int i0 = r * (sides + 1) + k, i1 = i0 + 1;
                int j0 = i0 + sides + 1,      j1 = j0 + 1;
                tris[ti++] = i0; tris[ti++] = i1; tris[ti++] = j0;
                tris[ti++] = i1; tris[ti++] = j1; tris[ti++] = j0;
            }
        var mesh = new Mesh { name = "SankeyTube" };
        mesh.vertices = verts;
        mesh.normals  = norms;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }

    private void UpdateParticles()
    {
        foreach (var pd in particles)
        {
            if (pd.go == null) continue;
            float lt = Mathf.Clamp01((Time.time - pd.animDelay) / 0.4f);
            var mat = pd.go.GetComponent<Renderer>()?.material;
            if (mat == null) continue;

            if (lt > 0f)
            {
                Color c = mat.color; c.a = lt * 0.92f; mat.color = c;
                pd.t = (pd.t + pd.speed) % 1f;
                pd.go.transform.localPosition = pd.flow.curve.Point(pd.t);
            }
        }
    }

    // ── Quality toggle ────────────────────────────────────────────────────────

    private void CreateQualityToggle()
    {
        if (qualityToggleCanvas != null) Destroy(qualityToggleCanvas);
        qualityToggleCanvas = VisualizerUI.CreateQualityToggle("SankeyQualityToggle", showQuality, on =>
        {
            showQuality = on;
            foreach (var go in spawned) if (go != null) go.SetActive(!on);
            if (labelCanvas != null) labelCanvas.SetActive(!on);
            if (dataQualityVisualizer != null)
            {
                if (on) dataQualityVisualizer.ShowQualityReport();
                else
                {
                    dataQualityVisualizer.Clear();
                    // quality view redrew the shared grid: restore ours
                    if (gridFloorDrawer != null) gridFloorDrawer.Redraw(lastGridW, lastGridD);
                }
            }
        });
    }

    // ── Labels ────────────────────────────────────────────────────────────────

    // Filled in by Render when the top-N cut actually dropped something.
    private string truncationNote = "";

    private void CreateLabel(Transform anchor, string text)
    {
        EnsureLabelCanvas();
        var rt = new GameObject("SankeyLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "BG"); Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.80f);

        var txtRt = CreateRect(rt, "T");
        txtRt.anchorMin = new Vector2(0.04f, 0.08f); txtRt.anchorMax = new Vector2(0.96f, 0.92f);
        txtRt.sizeDelta = Vector2.zero; txtRt.anchoredPosition = Vector2.zero;
        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text; txt.fontSize = VisualizerUX.LabelFontSize;
        txt.alignment = TextAlignmentOptions.Center; txt.color = Color.white;
        txt.raycastTarget = false; AssignDefaultFont(txt);

        VisualizerUX.FitLabelBox(txt, rt, 110f);
        activeLabels.Add((anchor, rt));
    }

    private void EnsureLabelCanvas()
    {
        if (labelCanvas != null) return;
        labelCanvas = new GameObject("SankeyLabelCanvas");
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
            Vector3 sp = cam.WorldToScreenPoint(VisualizerUX.LabelWorldPosition(anchor, scale));
            bool on = sp.z > 0f && !showQuality;
            if (on)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    labelCanvasRect, sp, null, out Vector2 lp);
                label.anchoredPosition = lp;
                declutter.Add(label, 0);
            }
            else if (label.gameObject.activeSelf) label.gameObject.SetActive(false);
        }
        declutter.Resolve();
    }

    // ── Clear ─────────────────────────────────────────────────────────────────

    public void ResetSelection() { sourceColumn = ""; targetColumn = ""; weightColumn = ""; renderPending = false; }
    public void Clear()
    {
        isAnimating = false; animElapsed = 0f;
        showQuality = false;
        foreach (var fd in flows) if (fd.tubeMesh != null) Destroy(fd.tubeMesh);
        srcNodes.Clear(); tgtNodes.Clear(); flows.Clear(); particles.Clear();

        VisualizerUX.DestroySpawned(spawned);
        contentRoot = null;

        foreach (var (_, label) in activeLabels) if (label != null) Destroy(label.gameObject);
        activeLabels.Clear();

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
