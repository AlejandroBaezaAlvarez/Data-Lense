using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using DataLense.Tracking;

/// <summary>
/// SurfacePlotVisualizer — superficie 3D con malla wireframe en AR.
/// El usuario elige dos columnas numéricas (X y Z) y una tercera (Y = altura).
/// El resultado es una malla NxN flotando sobre el marcador, con:
///   - Superficie sólida semitransparente con color mapeado a la altura
///   - Wireframe dorado encima (como en la imagen de referencia)
///   - Animación de emergencia ondulante desde el suelo
///   - Etiquetas en pico máximo y valle mínimo
/// Sigue exactamente el mismo patrón de código que JointDistributionVisualizer.
/// </summary>
public class SurfacePlotVisualizer : MonoBehaviour, IDataVisualizer
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [Header("References")]
    public DataProcessor dataProcessor;
    public DataQualityVisualizer dataQualityVisualizer;
    private GameObject qualityToggleCanvas;
    private bool showQuality;
    [HideInInspector] public bool isActiveViz;

    [Header("Configuration")]
    public string columnX;
    public string columnZ;
    public string columnY;
    [Tooltip("Resolución de la malla NxN. 32 = curvas suaves sin matar rendimiento.")]
    [Range(8, 48)] public int resolution = 32;
    public float footprint   = 1.4f;
    [Tooltip("Verticalidad: súbelo para picos más altos (1.4-2.0 muy vertical).")]
    public float heightScale = 1.4f;
    [Tooltip("Pasadas de suavizado sobre las alturas. Quita el aspecto geométrico / dientes de sierra.")]
    [Range(0, 4)] public int smoothIterations = 2;

    [Header("Colors — superficie")]
    // Surface ramp. The scene overrode these with a green -> orange -> red traffic
    // light whose green and orange sat at luminance 0.61 and 0.63: isoluminant, and
    // separated only on the red-green axis. The top half of the surface was one
    // colour for a deuteranope and in greyscale.
    // These three climb in luminance (0.23 -> 0.47 -> 0.70) so height and colour
    // always agree, and the scene has been updated to match.
    public Color colorLow    = new Color(0.16f, 0.23f, 0.38f);  // lum 0.23 — dark slate blue
    public Color colorMid    = new Color(0.35f, 0.50f, 0.52f);  // lum 0.47 — steel teal
    public Color colorHigh   = new Color(0.88f, 0.66f, 0.50f);  // lum 0.70 — light terracotta
    [Range(0f, 1f)] public float surfaceOpacity = 0.95f;
    [Tooltip("Colour of the grid cells no row falls in. Their height is only filled in from the neighbours to keep the mesh continuous, so they are drawn grey and see-through.")]
    public Color colorNoData = new Color(0.55f, 0.55f, 0.55f, 0.30f);

    [Header("Colors — wireframe")]
    public Color colorWire   = new Color(0.78f, 0.75f, 0.68f);  // beige cálido suave
    [Range(0f, 1f)] public float wireOpacity = 1f;
    [Tooltip("Levanta las líneas sobre la superficie para que no parpadeen (z-fighting) y se vean nítidas.")]
    public float wireLift = 0.004f;
    [Tooltip("Mostrar sólo wireframe (sin superficie sólida).")]
    public bool wireframeOnly = false;

    [Header("Animation")]
    public float waveDuration  = 2.4f;  // duración de la animación de ola
    public float waveSpeed     = 3.0f;  // velocidad del frente de ola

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

    // mesh
    private GameObject   surfaceGO;
    private Mesh         surfaceMesh;
    private GameObject   wireGO;
    private Mesh         wireMesh;

    // animación
    private bool         isAnimating;
    private float        animElapsed;
    private float[,]     targetHeights;   // alturas finales [ix, iz]
    private float[,]     currentHeights;  // alturas animadas
    private int          N;

    // labels
    private GameObject    labelCanvas;
    private GameObject    controlsCanvas;
    private Texture2D     legendTexture;
    private RectTransform labelCanvasRect;
    // Shared screen-space declutter: labels that land on top of each other are moved
    // apart instead of hiding one another. See VisualizerUX.LabelDeclutterer.
    private readonly VisualizerUX.LabelDeclutterer declutter = new VisualizerUX.LabelDeclutterer();
    private readonly List<(Transform anchor, RectTransform label)> activeLabels
        = new List<(Transform, RectTransform)>();

    // prompt — 3 campos (X, Z, Y)
    private GameObject     promptCanvas;
    private TMP_Text       promptStatus;
    private readonly List<ColumnField> fields = new List<ColumnField>();
    private int pendingResolution = 20;
    private readonly List<Button> resolutionButtons = new List<Button>();
    private static readonly int[] ResolutionPresets = { 10, 20, 30 };

    private class ColumnField
    {
        public TMP_InputField input;
        public Image          bg;
        public Color          bgBase;
        public RectTransform  suggestions;
        public List<GameObject> suggestionButtons = new List<GameObject>();
        public List<Image>      suggestionImages  = new List<Image>();
        public List<string>     currentSuggestions = new List<string>();
        public int              selectedSuggestion = -1;
        public string           targetField;  // "X", "Z" o "Y"
    }

    private bool reactivatePrompt;
    private ColumnField reactivateField;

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
            Debug.Log("[Tracking] SurfacePlotVisualizer connected to UnifiedTrackable");
        }
    }

    void OnDestroy()
    {
        if (unifiedTrackable != null)
            unifiedTrackable.OnTrackingChanged -= OnTrackingChanged;
        if (labelCanvas != null) Destroy(labelCanvas);
        if (controlsCanvas != null) Destroy(controlsCanvas);
        if (qualityToggleCanvas != null) Destroy(qualityToggleCanvas);
    }

    void Update()
    {
        // Every visualizer lives on the same GameObject, so all of them tick every
        // frame even though Main_Menu only ever activates one. isActiveViz already
        // tracked which one that is and nothing outside OnTrackingChanged read it.
        if (!isActiveViz) return;
        if (isAnimating) UpdateAnimation();

        if (reactivatePrompt)
        {
            reactivatePrompt = false;
            var target = reactivateField?.input != null ? reactivateField.input : null;
            if (target == null)
                foreach (var f in fields) if (f.input != null) { target = f.input; break; }
            if (target != null) { target.ActivateInputField(); target.caretPosition = target.text.Length; }
            reactivateField = null;
        }

        // Tab: si hay sugerencias abiertas acepta la resaltada (o la primera), si no salta de campo.
        // Si no hay ningún foco, entra al primero para escribir.
        bool tab = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        if (tab && promptCanvas != null && fields.Count > 0)
        {
            bool anyFocused = false;
            for (int i = 0; i < fields.Count; i++)
            {
                if (fields[i].input != null && fields[i].input.isFocused)
                {
                    anyFocused = true;
                    var f = fields[i];
                    if (f.suggestions != null && f.suggestions.gameObject.activeSelf && f.currentSuggestions.Count > 0)
                    {
                        int idx = (f.selectedSuggestion >= 0 && f.selectedSuggestion < f.currentSuggestions.Count)
                            ? f.selectedSuggestion : 0;
                        ApplySuggestion(f, f.currentSuggestions[idx]);
                        return;
                    }
                    int next = (i + 1) % fields.Count;
                    if (fields[next].input != null) fields[next].input.ActivateInputField();
                    return;
                }
            }
            if (!anyFocused && fields[0].input != null) fields[0].input.ActivateInputField();
        }

        // navegación con flechas en sugerencias
        bool down = Keyboard.current != null && Keyboard.current[Key.DownArrow].wasPressedThisFrame;
        bool up   = Keyboard.current != null && Keyboard.current[Key.UpArrow].wasPressedThisFrame;
        if (!down && !up) return;

        foreach (var f in fields)
        {
            if (f.input == null || !f.input.isFocused) continue;
            if (f.suggestions == null || !f.suggestions.gameObject.activeSelf) continue;
            if (down) MoveSuggestion(f,  1);
            else      MoveSuggestion(f, -1);
        }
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
            Debug.Log("[Tracking] SurfacePlotVisualizer TRACKED");
            if (renderPending || (!string.IsNullOrEmpty(columnX) && !string.IsNullOrEmpty(columnZ) && !string.IsNullOrEmpty(columnY)))
            {
                renderPending = false;
                Render();
            }
        }
        else
        {
            Debug.Log("[Tracking] SurfacePlotVisualizer LOST");
            Clear();
        }

        foreach (var go in spawned) if (go != null) go.SetActive(isTracked);
        if (surfaceGO != null) surfaceGO.SetActive(isTracked);
        if (wireGO    != null) wireGO.SetActive(isTracked);
        // Only Render decides that there is a floor, the same as in the other
        // twelve. This used to build one here out of the configured footprint every
        // time the marker came into view, so opening the surface plot and leaving
        // the column prompt up drew a grid and a base for a surface that did not
        // exist yet — a floor under nothing. Tracking changes visibility and
        // nothing else; the loss branch above already cleared the floor through
        // Clear(), and a regain redraws it only if Render actually runs.
        if (gridFloorDrawer != null) gridFloorDrawer.enabled = isTracked;
    }

    // ── Entry point ───────────────────────────────────────────────────────────

    public void ShowColumnPrompt()
    {
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnX) || !dataProcessor.NumericData.ContainsKey(columnX)) columnX = "";
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnZ) || !dataProcessor.NumericData.ContainsKey(columnZ)) columnZ = "";
        if (dataProcessor == null || !dataProcessor.HasData || string.IsNullOrEmpty(columnY) || !dataProcessor.NumericData.ContainsKey(columnY)) columnY = "";
        if (promptCanvas != null) Destroy(promptCanvas);
        fields.Clear();
        resolutionButtons.Clear();
        pendingResolution = ClosestResolutionPreset(resolution);
        promptCanvas = BuildPrompt();
        foreach (var f in fields) UpdatePlaceholder(f);
        // Sin auto-foco: como los demás cuadros, cerrado hasta que clicas o das a Tab.
        reactivatePrompt = false; reactivateField = null;
    }

    public void ClosePrompt()
    {
        reactivatePrompt = false; reactivateField = null;
        if (promptCanvas != null) { Destroy(promptCanvas); promptCanvas = null; }
        promptStatus = null; fields.Clear(); resolutionButtons.Clear();
    }

    private void CancelPrompt() { ClosePrompt(); onCancel?.Invoke(); }

    public void SetColumnsAndRender(string cx, string cz, string cy)
    {
        columnX = cx; columnZ = cz; columnY = cy;
        renderPending = true;
        if (unifiedTrackable == null || unifiedTrackable.IsTracked) { renderPending = false; Render(); }
    }

    public bool TryRerenderCurrentSelection()
    {
        if (dataProcessor != null && dataProcessor.HasData
            && !string.IsNullOrEmpty(columnX) && dataProcessor.NumericData.ContainsKey(columnX)
            && !string.IsNullOrEmpty(columnZ) && dataProcessor.NumericData.ContainsKey(columnZ)
            && !string.IsNullOrEmpty(columnY) && dataProcessor.NumericData.ContainsKey(columnY))
        {
            SetColumnsAndRender(columnX, columnZ, columnY);
            return true;
        }
        return false;
    }

    // ── Prompt UI — 3 campos ──────────────────────────────────────────────────

    private GameObject BuildPrompt()
    {
        var canvasGo = new GameObject("SurfacePlotPrompt");
        var cvs = canvasGo.AddComponent<Canvas>();
        cvs.renderMode = RenderMode.ScreenSpaceOverlay; cvs.sortingOrder = 100;
        var sc = canvasGo.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        var bg = CreateRect(canvasGo.transform, "BG"); Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.62f);

        var panel = CreateRect(canvasGo.transform, "Panel");
        AnchorCenter(panel, new Vector2(680, 690), Vector2.zero);
        panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.10f, 0.16f, 0.98f);

        // título
        var titleRt = CreateRect(panel, "Title");
        titleRt.anchorMin = new Vector2(0f, 1f); titleRt.anchorMax = new Vector2(1f, 1f);
        titleRt.pivot = new Vector2(0.5f, 1f); titleRt.sizeDelta = new Vector2(-40, 50);
        titleRt.anchoredPosition = new Vector2(0f, -16f);
        var titleTxt = titleRt.gameObject.AddComponent<TextMeshProUGUI>();
        titleTxt.text = "Surface plot 3D:"; titleTxt.fontSize = 26;
        titleTxt.alignment = TextAlignmentOptions.Center; titleTxt.color = Color.white;
        AssignDefaultFont(titleTxt);

        // subtítulo
        var subRt = CreateRect(panel, "Sub");
        subRt.anchorMin = new Vector2(0f, 1f); subRt.anchorMax = new Vector2(1f, 1f);
        subRt.pivot = new Vector2(0.5f, 1f); subRt.sizeDelta = new Vector2(-60, 30);
        subRt.anchoredPosition = new Vector2(0f, -70f);
        var subTxt = subRt.gameObject.AddComponent<TextMeshProUGUI>();
        subTxt.text = "X axis · Z axis · Y height — all three must be numeric columns.";
        subTxt.fontSize = 15; subTxt.alignment = TextAlignmentOptions.Center;
        subTxt.color = new Color(0.75f, 0.75f, 0.80f, 1f);
        AssignDefaultFont(subTxt);

        // los tres campos, con aire entre etiqueta / input / sugerencias
        string[] labels  = { "X axis column:", "Z axis column:", "Y height column:" };
        string[] targets = { "X", "Z", "Y" };
        string[] current = { columnX ?? "", columnZ ?? "", columnY ?? "" };
        float[]  posY    = { 160f, 50f, -60f };

        for (int fi = 0; fi < 3; fi++)
        {
            var field = BuildInputField(panel, labels[fi], current[fi], posY[fi]);
            field.targetField = targets[fi];
            fields.Add(field);
        }

        // selector de resolución de malla
        var resLabelRt = CreateRect(panel, "ResLabel");
        resLabelRt.anchorMin = new Vector2(0.5f, 0.5f); resLabelRt.anchorMax = new Vector2(0.5f, 0.5f);
        resLabelRt.pivot = new Vector2(0.5f, 0.5f); resLabelRt.sizeDelta = new Vector2(560, 24);
        resLabelRt.anchoredPosition = new Vector2(0f, -116f);
        var resLabelTxt = resLabelRt.gameObject.AddComponent<TextMeshProUGUI>();
        resLabelTxt.text = "Mesh resolution:"; resLabelTxt.fontSize = 18;
        resLabelTxt.color = new Color(0.85f, 0.85f, 0.90f, 1f);
        resLabelTxt.alignment = TextAlignmentOptions.Left; AssignDefaultFont(resLabelTxt);

        string[] resCaps = { "Low (10×10)", "Medium (20×20)", "High (30×30)" };
        for (int ri = 0; ri < ResolutionPresets.Length; ri++)
        {
            var resBtn = CreateButton(panel, "Res" + ri, resCaps[ri], 16);
            AnchorCenter(resBtn.GetComponent<RectTransform>(), new Vector2(175, 44), new Vector2(-185f + ri * 185f, -155f));
            int resVal = ResolutionPresets[ri];
            resBtn.onClick.AddListener(() => SelectResolution(resVal));
            resolutionButtons.Add(resBtn);
        }
        UpdateResolutionHighlight();

        // status
        var statusRt = CreateRect(panel, "Status");
        statusRt.anchorMin = new Vector2(0f, 0f); statusRt.anchorMax = new Vector2(1f, 0f);
        statusRt.pivot = new Vector2(0.5f, 0f); statusRt.sizeDelta = new Vector2(-40, 30);
        statusRt.anchoredPosition = new Vector2(0f, 118f);
        promptStatus = statusRt.gameObject.AddComponent<TextMeshProUGUI>();
        promptStatus.text = ""; promptStatus.fontSize = 16;
        promptStatus.alignment = TextAlignmentOptions.Center;
        promptStatus.color = new Color(1f, 0.35f, 0.35f);
        AssignDefaultFont(promptStatus);

        // botones
        var renderBtn = CreateButton(panel, "Render", "Build surface", 20);
        AnchorCenter(renderBtn.GetComponent<RectTransform>(), new Vector2(220, 56), new Vector2(-120f, -277f));
        renderBtn.onClick.AddListener(OnConfirm);

        var cancelBtn = CreateButton(panel, "Cancel", "Cancel", 20);
        AnchorCenter(cancelBtn.GetComponent<RectTransform>(), new Vector2(200, 56), new Vector2(120f, -277f));
        cancelBtn.onClick.AddListener(CancelPrompt);

        return canvasGo;
    }

    private ColumnField BuildInputField(RectTransform panel, string labelText, string value, float offsetY)
    {
        // label — 4px por encima del input, sin tocarlo
        var lRt = CreateRect(panel, "L" + labelText);
        lRt.anchorMin = new Vector2(0.5f, 0.5f); lRt.anchorMax = new Vector2(0.5f, 0.5f);
        lRt.pivot = new Vector2(0.5f, 0.5f); lRt.sizeDelta = new Vector2(560, 24);
        lRt.anchoredPosition = new Vector2(0f, offsetY + 44f);
        var lTxt = lRt.gameObject.AddComponent<TextMeshProUGUI>();
        lTxt.text = labelText; lTxt.fontSize = 18; lTxt.color = new Color(0.85f, 0.85f, 0.90f, 1f);
        lTxt.alignment = TextAlignmentOptions.Left; AssignDefaultFont(lTxt);

        // input
        var inputGo = new GameObject("Input_" + labelText, typeof(RectTransform));
        inputGo.transform.SetParent(panel, false);
        var inputRt = inputGo.GetComponent<RectTransform>();
        AnchorCenter(inputRt, new Vector2(560, 56), new Vector2(0f, offsetY));
        var inputBg = inputGo.AddComponent<Image>(); inputBg.color = new Color(1f, 1f, 1f, 0.14f);

        var ta = new GameObject("TA", typeof(RectTransform)); ta.transform.SetParent(inputRt, false);
        var taRt = ta.GetComponent<RectTransform>();
        taRt.anchorMin = Vector2.zero; taRt.anchorMax = Vector2.one;
        taRt.sizeDelta = new Vector2(-16, -10); taRt.anchoredPosition = Vector2.zero;
        ta.AddComponent<RectMask2D>();

        var ph  = CreateText(taRt, "PH", "Enter column name...", 22, TextAlignmentOptions.Left,
            new Color(0.70f, 0.70f, 0.70f, 0.70f));
        var txt = CreateText(taRt, "T", value, 22, TextAlignmentOptions.Left, Color.white);

        var input = inputGo.AddComponent<TMP_InputField>();
        input.textComponent = txt; input.placeholder = ph; input.textViewport = taRt; input.text = value;
        input.customCaretColor = true; input.caretColor = colorHigh; input.caretWidth = 3; input.caretBlinkRate = 0.85f;

        // suggestions container — 4px por debajo del input, por encima del resto
        var suggRt = CreateRect(panel, "Sugg_" + labelText);
        suggRt.anchorMin = new Vector2(0.5f, 0.5f); suggRt.anchorMax = new Vector2(0.5f, 0.5f);
        suggRt.pivot = new Vector2(0.5f, 1f); suggRt.sizeDelta = new Vector2(560, 0);
        suggRt.anchoredPosition = new Vector2(0f, offsetY - 32f); suggRt.gameObject.SetActive(false);

        var cf = new ColumnField { input = input, bg = inputBg, bgBase = inputBg.color, suggestions = suggRt };

        input.onSubmit.AddListener(_ => OnFieldSubmit(cf));
        input.onValueChanged.AddListener(v => RefreshSuggestions(cf, v));
        input.onSelect.AddListener(_ => { inputBg.color = FocusedFieldColor; CloseOtherSuggestions(cf); });
        input.onDeselect.AddListener(_ => inputBg.color = cf.bgBase);

        return cf;
    }

    // ── Autocomplete ──────────────────────────────────────────────────────────

    private void UpdatePlaceholder(ColumnField cf)
    {
        if (cf.input?.placeholder == null || dataProcessor == null || !dataProcessor.HasData) return;
        // Como los demás cuadros: gris con varios ejemplos "col1, col2, col3".
        var cols = dataProcessor.NumericData != null
            ? dataProcessor.NumericData.Keys.Where(k => !string.IsNullOrEmpty(k)).Take(3).ToList()
            : dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
        (cf.input.placeholder as TextMeshProUGUI).text =
            cols.Count > 0 ? string.Join(", ", cols) : "Enter column name...";
    }

    private void CloseOtherSuggestions(ColumnField except)
    {
        foreach (var f in fields)
            if (f != except) ClearSuggestions(f);
    }

    private void RefreshSuggestions(ColumnField cf, string value)
    {
        ClearSuggestions(cf);
        string term = (value ?? "").Trim().ToLowerInvariant();
        // Como los demás: vacío -> cerrado, solo filtra al escribir.
        if (cf.suggestions == null || dataProcessor == null || !dataProcessor.HasData || term.Length == 0)
        { cf.suggestions?.gameObject.SetActive(false); return; }

        // Solo columnas numéricas (X/Z/Y lo exigen en OnConfirm).
        IEnumerable<string> numericCols = dataProcessor.NumericData != null
            ? dataProcessor.NumericData.Keys.Where(k => !string.IsNullOrEmpty(k))
            : dataProcessor.Columns.Where(c => !string.IsNullOrEmpty(c));

        // Filtra (hasta 8) y si salen pocas, rellena con el resto para ofrecer siempre opciones.
        List<string> matches = numericCols.Where(c => c.ToLowerInvariant().Contains(term)).Take(8).ToList();
        if (matches.Count < 8)
        {
            foreach (var c in numericCols)
            {
                if (matches.Count >= 8) break;
                if (!matches.Contains(c)) matches.Add(c);
            }
        }

        if (matches.Count == 0) { cf.suggestions.gameObject.SetActive(false); return; }
        CloseOtherSuggestions(cf);
        cf.suggestions.gameObject.SetActive(true);
        cf.suggestions.SetAsLastSibling();
        cf.suggestions.sizeDelta = new Vector2(560, matches.Count * 40);

        for (int i = 0; i < matches.Count; i++)
        {
            var btn = CreateButton(cf.suggestions, "S", matches[i], 18);
            btn.transition = Selectable.Transition.None;
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f); rt.sizeDelta = new Vector2(0f, 40f);
            rt.anchoredPosition = new Vector2(0f, -i * 40f);
            var img = btn.GetComponent<Image>(); img.color = SuggestionNormalColor;
            string cap = matches[i];
            btn.onClick.AddListener(() => ApplySuggestion(cf, cap));
            var h = btn.gameObject.AddComponent<SuggestionHover>();
            int ci = i; h.index = ci;
            h.onHover = idx => { cf.selectedSuggestion = idx; UpdateHighlight(cf); };
            cf.suggestionButtons.Add(btn.gameObject); cf.suggestionImages.Add(img);
        }
        cf.currentSuggestions.Clear(); cf.currentSuggestions.AddRange(matches);
        cf.selectedSuggestion = -1; UpdateHighlight(cf);
    }

    private void UpdateHighlight(ColumnField cf)
    {
        for (int i = 0; i < cf.suggestionImages.Count; i++)
            if (cf.suggestionImages[i] != null)
                cf.suggestionImages[i].color = i == cf.selectedSuggestion ? SuggestionSelectedColor : SuggestionNormalColor;
    }

    private void MoveSuggestion(ColumnField cf, int delta)
    {
        if (cf.currentSuggestions.Count == 0) return;
        cf.selectedSuggestion = (cf.selectedSuggestion + delta + cf.currentSuggestions.Count) % cf.currentSuggestions.Count;
        UpdateHighlight(cf);
    }

    private void ApplySuggestion(ColumnField cf, string col)
    {
        if (cf.input != null) { cf.input.text = col; cf.input.caretPosition = col.Length; }
        ClearSuggestions(cf);
        reactivateField = cf;
        reactivatePrompt = true;
    }

    private void OnFieldSubmit(ColumnField cf)
    {
        if (cf.currentSuggestions.Count > 0)
        {
            int idx = (cf.selectedSuggestion >= 0 && cf.selectedSuggestion < cf.currentSuggestions.Count)
                ? cf.selectedSuggestion : 0;
            ApplySuggestion(cf, cf.currentSuggestions[idx]); return;
        }
        OnConfirm();
    }

    private void ClearSuggestions(ColumnField cf)
    {
        foreach (var go in cf.suggestionButtons) if (go != null) Destroy(go);
        cf.suggestionButtons.Clear(); cf.suggestionImages.Clear(); cf.currentSuggestions.Clear();
        cf.selectedSuggestion = -1; cf.suggestions?.gameObject.SetActive(false);
    }

    private static int ClosestResolutionPreset(int value)
    {
        int best = ResolutionPresets[0];
        foreach (int p in ResolutionPresets)
            if (Mathf.Abs(p - value) < Mathf.Abs(best - value)) best = p;
        return best;
    }

    private void SelectResolution(int value)
    {
        pendingResolution = value;
        UpdateResolutionHighlight();
    }

    private void UpdateResolutionHighlight()
    {
        for (int i = 0; i < resolutionButtons.Count && i < ResolutionPresets.Length; i++)
        {
            var img = resolutionButtons[i] != null ? resolutionButtons[i].GetComponent<Image>() : null;
            if (img != null)
                img.color = ResolutionPresets[i] == pendingResolution
                    ? new Color(0.25f, 0.42f, 1f, 1f)
                    : SuggestionNormalColor;
        }
    }

    private void OnConfirm()
    {
        if (!dataProcessor.HasData) { ShowError("No data loaded."); return; }

        string cx = fields.Count > 0 ? (fields[0].input?.text ?? "").Trim() : "";
        string cz = fields.Count > 1 ? (fields[1].input?.text ?? "").Trim() : "";
        string cy = fields.Count > 2 ? (fields[2].input?.text ?? "").Trim() : "";

        if (cx.Length == 0 || cz.Length == 0 || cy.Length == 0)
        { ShowError("Enter all three column names."); return; }

        foreach (string col in new[] { cx, cz, cy })
            if (!dataProcessor.NumericData.ContainsKey(col))
            { ShowError($"Column '{col}' does not exist or is not numeric."); return; }

        if (cx == cz || cx == cy || cz == cy)
        { ShowError("The three columns must be different."); return; }

        resolution = pendingResolution;
        ClosePrompt();
        SetColumnsAndRender(cx, cz, cy);
    }

    private void ShowError(string msg)
    {
        if (promptStatus != null) promptStatus.text = msg;
        else Debug.LogError(msg);
    }

    // ── Render ────────────────────────────────────────────────────────────────

    public void Render()
    {
        Clear();

        if (!dataProcessor.HasData) { Debug.LogError("[Surface] No data."); return; }
        foreach (var col in new[] { columnX, columnZ, columnY })
            if (string.IsNullOrEmpty(col) || !dataProcessor.NumericData.ContainsKey(col))
            { Debug.LogError($"[Surface] Column '{col}' missing."); return; }

        double[] rawX = dataProcessor.NumericData[columnX];
        double[] rawZ = dataProcessor.NumericData[columnZ];
        double[] rawY = dataProcessor.NumericData[columnY];
        if (rawX == null || rawX.Length == 0 || rawZ == null || rawY == null)
        { Debug.LogWarning("[Surface] Empty column, aborting render."); return; }

        int nRows = Mathf.Min(rawX.Length, Mathf.Min(rawZ.Length, rawY.Length));
        bool normalized = dataProcessor.normalizeData;

        N = Mathf.Max(4, resolution);

        // ── Rangos robustos ────────────────────────────────────────────────
        double minX = rawX.Take(nRows).Min(), maxX = rawX.Take(nRows).Max();
        double minZ = rawZ.Take(nRows).Min(), maxZ = rawZ.Take(nRows).Max();
        double minY = rawY.Take(nRows).Min(), maxY = rawY.Take(nRows).Max();
        double rX = maxX - minX; if (rX < 1e-9) rX = 1;
        double rZ = maxZ - minZ; if (rZ < 1e-9) rZ = 1;
        double rY = maxY - minY; if (rY < 1e-9) rY = 1;

        // ── Acumular media de Y en cada celda de la cuadrícula NxN ────────
        float[,] sumY   = new float[N, N];
        int[,]   countY = new int[N, N];

        for (int i = 0; i < nRows; i++)
        {
            // These grid points are mesh VERTICES, not bins, so each row goes to the
            // nearest one. With `(int)(t * (N-1))` the truncation shifted every sample
            // half a cell toward the origin, and index N-1 was reachable only by a row
            // holding exactly the maximum: the last row and column of the grid came out
            // empty on almost any file and were filled in by interpolation.
            int ix = Mathf.Clamp(Mathf.RoundToInt((float)((rawX[i] - minX) / rX) * (N - 1)), 0, N - 1);
            int iz = Mathf.Clamp(Mathf.RoundToInt((float)((rawZ[i] - minZ) / rZ) * (N - 1)), 0, N - 1);
            sumY[ix, iz]   += (float)((rawY[i] - minY) / rY);
            countY[ix, iz] += 1;
        }

        targetHeights  = new float[N, N];
        currentHeights = new float[N, N];

        // Value of each cell, in "fraction of the columnY range" units. This is the data,
        // and it stays in these units so the Peak/Valley labels can report a real value
        // of columnY instead of a drawing height.
        // known[] marks the cells whose value comes from data: their own rows, or a
        // neighbour near enough for InterpolateMissing to average. The rest fall back to
        // a flat 0.5, a number no row produced, so they must not set the colour scale nor
        // be reported as the Peak or the Valley of the surface.
        var cellValue = new float[N, N];
        var known     = new bool[N, N];
        for (int ix = 0; ix < N; ix++)
            for (int iz = 0; iz < N; iz++)
            {
                if (countY[ix, iz] > 0)
                {
                    cellValue[ix, iz] = sumY[ix, iz] / countY[ix, iz];
                    known[ix, iz]     = true;
                }
                else
                {
                    cellValue[ix, iz] = InterpolateMissing(sumY, countY, ix, iz, N, out bool found);
                    known[ix, iz]     = found;
                }
            }

        // ── Suavizado (quita picos geométricos, deja curvas) ─────────────
        // Only known cells take part. The 3x3 mean used to include the filler value
        // that empty cells carry, so a measured cell next to an empty region was
        // dragged toward a number no row produced -- and then reported as the Peak or
        // the Valley of columnY, in columnY's own units. Filler cells are still
        // smoothed (they are only there to keep the mesh continuous) but they no
        // longer contaminate the data.
        for (int s = 0; s < smoothIterations; s++)
        {
            var tmp = new float[N, N];
            for (int ix = 0; ix < N; ix++)
                for (int iz = 0; iz < N; iz++)
                {
                    float acc = 0f; int cnt = 0;
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            int nx = ix + dx, nz = iz + dz;
                            if (nx < 0 || nx >= N || nz < 0 || nz >= N) continue;
                            if (!known[nx, nz]) continue;
                            acc += cellValue[nx, nz]; cnt++;
                        }
                    tmp[ix, iz] = cnt > 0 ? acc / cnt : cellValue[ix, iz];
                }
            cellValue = tmp;
        }

        // Rescale to the range the surface actually spans, and do it *after* smoothing.
        // Dividing by the maximum alone is what made the whole plot one flat colour: a
        // cell holds the mean of columnY over the rows falling in it, so on real data
        // those means sit in a narrow band well above zero, never near it. On
        // equipment_anomaly_data the grid only reached t = 0.36..0.75, so the ramp never
        // left its upper third and every cell came out the same terracotta. Smoothing
        // then squeezed the band further, because it used to run after the scaling.
        float cellMin = float.MaxValue, cellMax = float.MinValue;
        for (int ix = 0; ix < N; ix++)
            for (int iz = 0; iz < N; iz++)
            {
                if (!known[ix, iz]) continue;
                cellMin = Mathf.Min(cellMin, cellValue[ix, iz]);
                cellMax = Mathf.Max(cellMax, cellValue[ix, iz]);
            }
        if (cellMin > cellMax) { cellMin = 0f; cellMax = 1f; }   // nothing known at all
        float cellRange = cellMax - cellMin;
        for (int ix = 0; ix < N; ix++)
            for (int iz = 0; iz < N; iz++)
                // A genuinely flat surface is drawn flat and mid-ramp. Stretching a range
                // of nearly nothing to 0..1 would render rounding noise as relief.
                // Clamped because a filler cell can sit outside the known range, and an
                // unclamped height would poke through the top or the bottom of the box.
                targetHeights[ix, iz] = cellRange > 1e-6f
                    ? Mathf.Clamp01((cellValue[ix, iz] - cellMin) / cellRange)
                    : 0.5f;

        // Cells some row actually falls in. The rest only carry a height filled in
        // from their neighbours: they are drawn grey and counted in the header.
        int cellsWithData = 0;
        for (int ix = 0; ix < N; ix++)
            for (int iz = 0; iz < N; iz++)
                if (countY[ix, iz] > 0) cellsWithData++;

        // ── Construir mesh de superficie ───────────────────────────────────
        float spacing = footprint / (N - 1);
        float halfFP  = footprint * 0.5f;

        // vértices: uno por celda
        var verts  = new Vector3[N * N];
        var colors = new Color[N * N];
        var uvs    = new Vector2[N * N];

        for (int ix = 0; ix < N; ix++)
        {
            for (int iz = 0; iz < N; iz++)
            {
                int   vi = ix * N + iz;
                float h  = 0f;  // arranca en 0, la animación sube
                float px = ix * spacing - halfFP;
                float pz = iz * spacing - halfFP;
                verts[vi]  = new Vector3(px, h, pz);
                Color hc;
                if (countY[ix, iz] > 0) { hc = HeightColor(targetHeights[ix, iz]); hc.a = surfaceOpacity; }
                else hc = colorNoData;
                colors[vi] = ToVertexColor(hc);
                uvs[vi]    = new Vector2(ix / (float)(N - 1), iz / (float)(N - 1));
            }
        }

        // triángulos (dos por celda, con la cara hacia +Y para verlos desde arriba)
        var tris = new List<int>();
        for (int ix = 0; ix < N - 1; ix++)
        {
            for (int iz = 0; iz < N - 1; iz++)
            {
                int a = ix * N + iz;
                int b = (ix + 1) * N + iz;
                int c = ix * N + (iz + 1);
                int d = (ix + 1) * N + (iz + 1);
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        }

        surfaceMesh = new Mesh { name = "Surface" };
        surfaceMesh.vertices  = verts;
        surfaceMesh.triangles = tris.ToArray();
        surfaceMesh.colors    = colors;
        surfaceMesh.uv        = uvs;
        surfaceMesh.RecalculateNormals();

        surfaceGO = new GameObject("SurfaceMesh");
        surfaceGO.transform.SetParent(transform, false);
        var mf = surfaceGO.AddComponent<MeshFilter>();
        mf.mesh = surfaceMesh;
        var mr = surfaceGO.AddComponent<MeshRenderer>();

        // shader con vertex colors — relleno siempre visible salvo wireframeOnly
        Shader surfShader = Shader.Find("Particles/Standard Unlit")
                         ?? Shader.Find("Sprites/Default")
                         ?? Shader.Find("Unlit/Color");
        var surfMat = VisualizerUX.CreateMaterial(surfShader);
        surfMat.color = Color.white;
        // Sprites/Default multiplica por _MainTex: sin textura sale transparente -> textura blanca 1x1.
        if (surfMat.HasProperty("_MainTex") && surfMat.mainTexture == null)
        {
            var whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            whiteTex.SetPixel(0, 0, Color.white);
            whiteTex.Apply();
            surfMat.mainTexture = whiteTex;
        }
        if (surfMat.HasProperty("_Cull"))
            surfMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        // Blending is also needed when some cell has no data, even at full opacity:
        // those vertices carry colorNoData's alpha.
        if (surfaceOpacity < 0.999f || cellsWithData < N * N)
        {
            if (surfMat.HasProperty("_Mode"))
            {
                surfMat.SetFloat("_Mode", 3);
                surfMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                surfMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                surfMat.SetInt("_ZWrite", 1);
                surfMat.EnableKeyword("_ALPHABLEND_ON");
            }
            else
            {
                surfMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                surfMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                surfMat.SetInt("_ZWrite", 1);
            }
            surfMat.renderQueue = 3000;
        }
        mr.material = surfMat;
        // Migra instancias viejas con el check activado: siempre relleno + wire.
        wireframeOnly = false;
        mr.enabled = true;

        // ── Wireframe (líneas doradas, ligeramente elevadas para nitidez) ──
        var wireVerts = new List<Vector3>();
        Vector3 liftOff = new Vector3(0f, wireLift, 0f);
        // líneas en dirección X (a lo largo de Z)
        for (int ix = 0; ix < N; ix++)
            for (int iz = 0; iz < N - 1; iz++)
            {
                wireVerts.Add(verts[ix * N + iz] + liftOff);
                wireVerts.Add(verts[ix * N + iz + 1] + liftOff);
            }
        // líneas en dirección Z (a lo largo de X)
        for (int iz = 0; iz < N; iz++)
            for (int ix = 0; ix < N - 1; ix++)
            {
                wireVerts.Add(verts[ix * N + iz] + liftOff);
                wireVerts.Add(verts[(ix + 1) * N + iz] + liftOff);
            }

        wireMesh = new Mesh { name = "Wireframe" };
        var wireVertsArr = wireVerts.ToArray();
        wireMesh.vertices = wireVertsArr;
        int[] wireIdx = new int[wireVertsArr.Length];
        for (int i = 0; i < wireIdx.Length; i++) wireIdx[i] = i;
        wireMesh.SetIndices(wireIdx, MeshTopology.Lines, 0);

        wireGO = new GameObject("WireMesh");
        wireGO.transform.SetParent(transform, false);
        var wmf = wireGO.AddComponent<MeshFilter>();
        wmf.mesh = wireMesh;
        var wmr = wireGO.AddComponent<MeshRenderer>();
        Shader wireShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
        var wireMat = VisualizerUX.CreateMaterial(wireShader);
        Color wc = colorWire; wc.a = wireOpacity; wireMat.color = wc;
        // Nítido: opaco, sin niebla, dibujado encima del relleno.
        if (wireMat.HasProperty("_Fog")) wireMat.SetInt("_Fog", 0);
        wireMat.SetInt("_ZWrite", 0);
        wireMat.renderQueue = 3001;
        wmr.material = wireMat;

        // ── Suelo ──────────────────────────────────────────────────────────
        if (gridFloorDrawer != null) gridFloorDrawer.Redraw(footprint + 0.3f, footprint + 0.3f);

        // ── Etiquetas pico y valle ─────────────────────────────────────────
        int peakIX = 0, peakIZ = 0, valleyIX = 0, valleyIZ = 0;
        float peakH = -1f, valleyH = 2f;
        for (int ix = 0; ix < N; ix++)
            for (int iz = 0; iz < N; iz++)
            {
                // Only cells with rows of their own: an interpolated cell is drawn
                // grey, and a grey cell labelled Peak would contradict the surface.
                if (countY[ix, iz] <= 0) continue;
                if (targetHeights[ix, iz] > peakH)   { peakH   = targetHeights[ix, iz]; peakIX   = ix; peakIZ   = iz; }
                if (targetHeights[ix, iz] < valleyH) { valleyH = targetHeights[ix, iz]; valleyIX = ix; valleyIZ = iz; }
            }

        float peakY   = targetHeights[peakIX,   peakIZ]   * heightScale;
        float valleyY = targetHeights[valleyIX, valleyIZ] * heightScale;

        var peakAnchor = new GameObject("PeakAnchor");
        peakAnchor.transform.SetParent(transform, false);
        peakAnchor.transform.localPosition = new Vector3(
            peakIX * spacing - halfFP, peakY + 0.06f, peakIZ * spacing - halfFP);
        spawned.Add(peakAnchor);
        CreateLabel(peakAnchor.transform,
            $"Peak: {columnY} {VisualizerUX.FormatSmart(minY + cellValue[peakIX, peakIZ] * rY, normalized)}\n" +
            $"at {columnX} {CellRange(minX, maxX, peakIX, normalized)}, {columnZ} {CellRange(minZ, maxZ, peakIZ, normalized)}");

        var valleyAnchor = new GameObject("ValleyAnchor");
        valleyAnchor.transform.SetParent(transform, false);
        valleyAnchor.transform.localPosition = new Vector3(
            valleyIX * spacing - halfFP, valleyY + 0.06f, valleyIZ * spacing - halfFP);
        spawned.Add(valleyAnchor);
        CreateLabel(valleyAnchor.transform,
            $"Valley: {columnY} {VisualizerUX.FormatSmart(minY + cellValue[valleyIX, valleyIZ] * rY, normalized)}\n" +
            $"at {columnX} {CellRange(minX, maxX, valleyIX, normalized)}, {columnZ} {CellRange(minZ, maxZ, valleyIZ, normalized)}");

        // etiqueta global
        var headerAnchor = new GameObject("Header");
        headerAnchor.transform.SetParent(transform, false);
        headerAnchor.transform.localPosition = new Vector3(0f, heightScale + 0.32f, -halfFP - 0.15f);
        spawned.Add(headerAnchor);
        CreateLabel(headerAnchor.transform,
            $"{columnY} surface | X={columnX} · Z={columnZ} | N={nRows} | grid {N}×{N} | {cellsWithData} of {N * N} cells with data");

        // eje X
        var axisX = new GameObject("AxisX"); axisX.transform.SetParent(transform, false);
        axisX.transform.localPosition = new Vector3(halfFP + 0.12f, 0.04f, 0f); spawned.Add(axisX);
        CreateLabel(axisX.transform, $"{columnX}\n{VisualizerUX.FormatSmart(minX, normalized)}→{VisualizerUX.FormatSmart(maxX, normalized)}");

        // eje Z
        var axisZ = new GameObject("AxisZ"); axisZ.transform.SetParent(transform, false);
        axisZ.transform.localPosition = new Vector3(0f, 0.04f, halfFP + 0.12f); spawned.Add(axisZ);
        CreateLabel(axisZ.transform, $"{columnZ}\n{VisualizerUX.FormatSmart(minZ, normalized)}→{VisualizerUX.FormatSmart(maxZ, normalized)}");

        // eje Y
        var axisY = new GameObject("AxisY"); axisY.transform.SetParent(transform, false);
        axisY.transform.localPosition = new Vector3(-halfFP - 0.12f, heightScale * 0.5f, -halfFP); spawned.Add(axisY);
        // The height axis spans the range of the cell means, far narrower than the raw
        // column: labelling a surface that only covers 62->74 as "10->150" makes every
        // bump look like a fraction of what it is.
        CreateLabel(axisY.transform, $"{columnY} (cell mean)\n{VisualizerUX.FormatSmart(minY + cellMin * rY, normalized)}→{VisualizerUX.FormatSmart(minY + cellMax * rY, normalized)}");

        // ── Arrancar animación ─────────────────────────────────────────────
        isAnimating = true;
        animElapsed = 0f;
        BuildControlsPanel();
        BuildColorLegend(VisualizerUX.FormatSmart(minY + cellMin * rY, normalized),
                         VisualizerUX.FormatSmart(minY + cellMax * rY, normalized),
                         cellsWithData < N * N);
        CreateQualityToggle();

        Debug.Log($"[Surface] Render: {N}x{N} grid | {columnX}×{columnZ}→{columnY} | {nRows} rows");
    }

    // ── Interpolación bilineal para celdas vacías ─────────────────────────────

    private static float InterpolateMissing(float[,] sum, int[,] cnt, int ix, int iz, int N, out bool found)
    {
        float total = 0f; int hits = 0;
        for (int dx = -2; dx <= 2; dx++)
            for (int dz = -2; dz <= 2; dz++)
            {
                int nx = ix + dx, nz = iz + dz;
                if (nx < 0 || nx >= N || nz < 0 || nz >= N) continue;
                if (cnt[nx, nz] <= 0) continue;
                total += sum[nx, nz] / cnt[nx, nz];
                hits++;
            }
        found = hits > 0;
        return found ? total / hits : 0.5f;
    }

    // X or Z span of grid vertex i. Rows go to the NEAREST vertex (see the binning
    // in Render), so vertex i holds the values within half a step of it, clamped
    // to the column's own range at both ends.
    private string CellRange(double min, double max, int i, bool normalized)
    {
        double step = (max - min) / (N - 1);
        double lo = System.Math.Max(min, min + (i - 0.5) * step);
        double hi = System.Math.Min(max, min + (i + 0.5) * step);
        return VisualizerUX.FormatSmart(lo, normalized) + "–" + VisualizerUX.FormatSmart(hi, normalized);
    }

    // ── Color por altura ──────────────────────────────────────────────────────

    private Color HeightColor(float t)
    {
        t = Mathf.Clamp01(t);
        if (t < 0.5f) return Color.Lerp(colorLow, colorMid, t * 2f);
        return Color.Lerp(colorMid, colorHigh, (t - 0.5f) * 2f);
    }

    // Mesh vertex colours reach the shader untouched, unlike material colours,
    // which Unity converts for the project's Linear colour space. Passed as they
    // were, the sRGB ramp was read as linear and came out far lighter: the
    // terracotta end showed as cream and the whole surface looked one colour.
    private static Color ToVertexColor(Color c) =>
        QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;

    // ── Animación de ola ──────────────────────────────────────────────────────

    private void UpdateAnimation()
    {
        animElapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(animElapsed / Mathf.Max(0.01f, waveDuration));

        float halfFP  = footprint * 0.5f;
        float spacing = footprint / (N - 1);

        // el frente de ola va de -halfFP a +halfFP en X
        float waveFront = Mathf.Lerp(-halfFP - 0.1f, halfFP + 0.1f, progress * waveSpeed * 0.4f);

        var verts    = surfaceMesh.vertices;
        var wireVerts = wireMesh.vertices;
        bool meshDirty = false;

        for (int ix = 0; ix < N; ix++)
        {
            float px = ix * spacing - halfFP;
            // t local: cuánto ha llegado la ola a este punto X
            float localT = Mathf.Clamp01((waveFront - px) / (footprint * 0.35f));
            float eased  = 1f - Mathf.Pow(1f - localT, 3f);

            for (int iz = 0; iz < N; iz++)
            {
                int vi = ix * N + iz;
                float targetH = targetHeights[ix, iz] * heightScale;
                currentHeights[ix, iz] = targetH * eased;
                float pz = iz * spacing - halfFP;
                verts[vi] = new Vector3(px, currentHeights[ix, iz], pz);
                meshDirty = true;
            }
        }

        if (meshDirty)
        {
            surfaceMesh.vertices = verts;
            surfaceMesh.RecalculateNormals();
            surfaceMesh.UploadMeshData(false);

            // actualizar wireframe con las mismas posiciones + lift anti z-fighting
            int wi = 0;
            for (int ix = 0; ix < N; ix++)
                for (int iz = 0; iz < N - 1; iz++)
                {
                    var a = verts[ix * N + iz]; a.y += wireLift;
                    var b = verts[ix * N + iz + 1]; b.y += wireLift;
                    wireVerts[wi++] = a;
                    wireVerts[wi++] = b;
                }
            for (int iz = 0; iz < N; iz++)
                for (int ix = 0; ix < N - 1; ix++)
                {
                    var a = verts[ix * N + iz]; a.y += wireLift;
                    var b = verts[(ix + 1) * N + iz]; b.y += wireLift;
                    wireVerts[wi++] = a;
                    wireVerts[wi++] = b;
                }
            wireMesh.vertices = wireVerts;
            wireMesh.UploadMeshData(false);
        }

        if (progress >= 1f / (waveSpeed * 0.4f)) isAnimating = false;
    }

    // ── Labels ────────────────────────────────────────────────────────────────

    private void CreateLabel(Transform anchor, string text)
    {
        EnsureLabelCanvas();
        var rt = new GameObject("SurfLabel", typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(labelCanvasRect, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);

        var bg = CreateRect(rt, "BG"); Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0.78f); bgImg.raycastTarget = false;

        var txtRt = CreateRect(rt, "T");
        txtRt.anchorMin = new Vector2(0.04f, 0.08f); txtRt.anchorMax = new Vector2(0.96f, 0.92f);
        txtRt.sizeDelta = Vector2.zero; txtRt.anchoredPosition = Vector2.zero;

        var txt = txtRt.gameObject.AddComponent<TextMeshProUGUI>();
        txt.text = text; txt.fontSize = VisualizerUX.LabelFontSize;
        txt.alignment = TextAlignmentOptions.Center; txt.color = Color.white;
        txt.raycastTarget = false; AssignDefaultFont(txt);

        VisualizerUX.FitLabelBox(txt, rt, 120f);
        activeLabels.Add((anchor, rt));
    }

    private void EnsureLabelCanvas()
    {
        if (labelCanvas != null) return;
        labelCanvas = new GameObject("SurfaceLabelCanvas");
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
            Vector3 sp = cam.WorldToScreenPoint(VisualizerUX.LabelWorldPosition(anchor, scale, 0.06f));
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

    // ── Controls (Wireframe / Superficie) ───────────────────────────────────

    private void BuildControlsPanel()
    {
        DestroyControlsPanel();
        controlsCanvas = new GameObject("SurfaceControlsCanvas");
        var c = controlsCanvas.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay; c.sortingOrder = 60;
        var s = controlsCanvas.AddComponent<CanvasScaler>();
        s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        s.referenceResolution = new Vector2(1920, 1080); s.matchWidthOrHeight = 0.5f;
        controlsCanvas.AddComponent<GraphicRaycaster>();

        var rowGO = new GameObject("ViewRow");
        rowGO.transform.SetParent(controlsCanvas.transform, false);
        var rowRT = rowGO.AddComponent<RectTransform>();
        rowRT.anchorMin = new Vector2(0f, 0f); rowRT.anchorMax = new Vector2(0f, 0f);
        rowRT.pivot = new Vector2(0f, 0f);
        rowRT.anchoredPosition = new Vector2(20f, 72f);
        rowRT.sizeDelta = new Vector2(360f, 56f);
        var rowImg = rowGO.AddComponent<Image>();
        rowImg.color = new Color(0.10f, 0.10f, 0.16f, 0.92f);
        rowImg.raycastTarget = true;

        var btn = CreateButton(rowGO.transform, "ViewToggle", "Wireframe / Surface", 18);
        var btnRT = btn.GetComponent<RectTransform>();
        btnRT.anchorMin = Vector2.zero; btnRT.anchorMax = Vector2.one;
        btnRT.sizeDelta = Vector2.zero; btnRT.anchoredPosition = Vector2.zero;
        btn.onClick.AddListener(ToggleWireframeSurface);
    }

    // Colour key: the height ramp with its minimum and maximum (the cell-mean range
    // the colours are stretched over), plus the grey swatch when some cells are
    // empty. Lives on the controls canvas, so it hides and goes with it.
    private void BuildColorLegend(string minText, string maxText, bool showNoData)
    {
        if (controlsCanvas == null) return;

        var panel = CreateRect(controlsCanvas.transform, "ColorLegend");
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.zero;
        panel.sizeDelta = new Vector2(360f, showNoData ? 116f : 88f);
        panel.anchoredPosition = new Vector2(20f, 140f);
        var bg = panel.gameObject.AddComponent<Image>();
        bg.color = new Color(0.10f, 0.10f, 0.16f, 0.92f);
        bg.raycastTarget = false;

        var title = CreateText(panel, "Title", columnY + " (cell mean)", 16, TextAlignmentOptions.Left, Color.white);
        title.rectTransform.anchorMin = new Vector2(0f, 1f); title.rectTransform.anchorMax = new Vector2(1f, 1f);
        title.rectTransform.pivot = new Vector2(0.5f, 1f);
        title.rectTransform.sizeDelta = new Vector2(-24f, 24f);
        title.rectTransform.anchoredPosition = new Vector2(0f, -6f);

        // A texture's pixels are sRGB, so the ramp is written as-is (no ToVertexColor).
        const int W = 64;
        if (legendTexture != null) Destroy(legendTexture);
        legendTexture = new Texture2D(W, 1, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        for (int i = 0; i < W; i++) legendTexture.SetPixel(i, 0, HeightColor(i / (float)(W - 1)));
        legendTexture.Apply();

        var bar = CreateRect(panel, "Ramp");
        bar.anchorMin = new Vector2(0f, 1f); bar.anchorMax = new Vector2(1f, 1f);
        bar.pivot = new Vector2(0.5f, 1f);
        bar.sizeDelta = new Vector2(-24f, 18f);
        bar.anchoredPosition = new Vector2(0f, -34f);
        var raw = bar.gameObject.AddComponent<RawImage>();
        raw.texture = legendTexture; raw.raycastTarget = false;

        var minTxt = CreateText(panel, "Min", minText, 15, TextAlignmentOptions.Left, new Color(0.85f, 0.85f, 0.90f));
        var maxTxt = CreateText(panel, "Max", maxText, 15, TextAlignmentOptions.Right, new Color(0.85f, 0.85f, 0.90f));
        foreach (var t in new[] { minTxt, maxTxt })
        {
            t.raycastTarget = false;
            t.rectTransform.anchorMin = new Vector2(0f, 1f); t.rectTransform.anchorMax = new Vector2(1f, 1f);
            t.rectTransform.pivot = new Vector2(0.5f, 1f);
            t.rectTransform.sizeDelta = new Vector2(-24f, 22f);
            t.rectTransform.anchoredPosition = new Vector2(0f, -56f);
        }

        if (!showNoData) return;
        var swatch = CreateRect(panel, "NoDataSwatch");
        swatch.anchorMin = swatch.anchorMax = new Vector2(0f, 1f);
        swatch.pivot = new Vector2(0f, 1f);
        swatch.sizeDelta = new Vector2(18f, 18f);
        swatch.anchoredPosition = new Vector2(12f, -86f);
        var sw = swatch.gameObject.AddComponent<Image>();
        sw.color = colorNoData; sw.raycastTarget = false;

        var noTxt = CreateText(panel, "NoData", "no data (filled in from neighbours)", 15, TextAlignmentOptions.Left, new Color(0.85f, 0.85f, 0.90f));
        noTxt.raycastTarget = false;
        noTxt.rectTransform.anchorMin = new Vector2(0f, 1f); noTxt.rectTransform.anchorMax = new Vector2(1f, 1f);
        noTxt.rectTransform.pivot = new Vector2(0.5f, 1f);
        noTxt.rectTransform.sizeDelta = new Vector2(-48f, 22f);
        noTxt.rectTransform.anchoredPosition = new Vector2(18f, -84f);
    }

    private void DestroyControlsPanel()
    {
        if (controlsCanvas != null) { Destroy(controlsCanvas); controlsCanvas = null; }
        if (legendTexture != null) { Destroy(legendTexture); legendTexture = null; }
    }

    private void ToggleWireframeSurface()
    {
        wireframeOnly = !wireframeOnly;
        if (surfaceGO != null)
        {
            var mr = surfaceGO.GetComponent<MeshRenderer>();
            if (mr != null) mr.enabled = !wireframeOnly;
        }
    }

    // ── Quality toggle (mismo patrón que el resto de visualizadores) ────────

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
            if (surfaceGO == null) TryRerenderCurrentSelection();
        }
    }

    private void SetMainVisibility(bool visible)
    {
        foreach (var go in spawned) if (go != null) go.SetActive(visible);
        if (surfaceGO != null) surfaceGO.SetActive(visible);
        if (wireGO != null) wireGO.SetActive(visible);
        if (labelCanvas != null) labelCanvas.SetActive(visible);
        if (controlsCanvas != null) controlsCanvas.SetActive(visible);
        if (gridFloorDrawer != null) gridFloorDrawer.enabled = visible;
    }

    // ── Clear ─────────────────────────────────────────────────────────────────

    public void ResetSelection() { columnX = ""; columnZ = ""; columnY = ""; renderPending = false; }
    public void Clear()
    {
        isAnimating = false; animElapsed = 0f;
        DestroyControlsPanel();
        if (showQuality)
        {
            showQuality = false;
            if (dataQualityVisualizer != null) dataQualityVisualizer.Clear();
        }
        DestroyQualityToggle();

        // Both carry a material built in BuildSurface/BuildWireframe, so they go
        // through the helper that reclaims it.
        VisualizerUX.DestroyWithMaterials(surfaceGO); surfaceGO = null;
        VisualizerUX.DestroyWithMaterials(wireGO);    wireGO    = null;
        surfaceMesh = null; wireMesh = null;
        targetHeights = null; currentHeights = null;

        VisualizerUX.DestroySpawned(spawned);

        foreach (var (_, label) in activeLabels) if (label != null) Destroy(label.gameObject);
        activeLabels.Clear();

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
