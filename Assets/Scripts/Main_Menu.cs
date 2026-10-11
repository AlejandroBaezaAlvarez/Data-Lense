using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class Main_Menu : MonoBehaviour
{
    public GameObject vuforiaStuff;
    public GameObject standardCamera;
    public GameObject mainMenu;
    public GameObject fileMenu;
    public GameObject canvas;
    public DataProcessor dataProcessor;
    public TMP_Text loadedFileText;
    // Hidden until the preprocess panel shows up, so both appear together.
    // Left empty, it is found as the button wired to OnFileSelected.
    public GameObject selectFileButton;
    // How long the intro animation lasts; the button waits this long to show up.
    public float introAnimationSeconds = 2.0f;

    private GameObject loadingIndicator;
    private bool isProcessing;
    private Coroutine arActivationRoutine;

    // Deferred reprocess request, see RequestReprocessDebounced.
    private const float ReprocessDebounceSeconds = 0.45f;
    private float pendingReprocessAt = -1f;

    [Header("Visualizadores")]
    public OutlierVisualizer outlierVisualizer;
    public DistributionVisualizer distributionVisualizer;
    public JointDistributionVisualizer jointDistributionVisualizer;
    public KMeansClusteringVisualizer kMeansClusteringVisualizer;
    public CorrelationVisualizer correlationVisualizer;
    public TrendVisualizer trendVisualizer;
    public KPIVisualizer kpiVisualizer;
    public DataQualityVisualizer dataQualityVisualizer;
    public PredictiveVisualizer predictiveVisualizer;
    public CorrelationNetworkVisualizer correlationNetworkVisualizer;
    public SurfacePlotVisualizer surfacePlotVisualizer;
    public DecisionTreeVisualizer decisionTreeVisualizer;
    public SankeyVisualizer sankeyVisualizer;

    private Toggle normToggle;
    private Toggle oneHotToggle;
    private Slider rfNumTreesSlider;
    private Slider rfMaxDepthSlider;
    private Slider rfMinLeafSlider;
    private Toggle isolationForestToggle;
    private Slider ifContaminationSlider;
    private Slider ifTreesSlider;
    private TextMeshProUGUI targetColumnLabel;
    private GameObject targetPopup;
    private RectTransform targetPopupContent;
    private TextMeshProUGUI methodLabel;
    private GameObject methodPopup;
    private RectTransform methodPopupContent;
    private Button targetDropdownBtn;

    private TextMeshProUGUI imputationModeLabel;
    private GameObject imputationModePopup;
    private RectTransform imputationModePopupContent;
    private TextMeshProUGUI imputationMethodLabel;
    private GameObject imputationMethodPopup;
    private RectTransform imputationMethodPopupContent;

    private GameObject methodDropdownGO;
    private GameObject imputationModeDropdownGO;
    private GameObject imputationMethodDropdownGO;
    private GameObject imputationColumnDropdownGO;
    private TextMeshProUGUI imputationColumnLabel;

    // The column the per-column imputation controls act on. This used to be
    // recovered with imputationColumnLabel.text.Replace("Column: ", ""), i.e. the
    // UI string was the state: a column actually named "Column: x" came back
    // mangled, and the placeholder dash was passed to SetImputationMethod as if it
    // were a real column name.
    private string selectedImputationColumn = "";
    private GameObject impColumnPopup;
    private RectTransform imputationColumnPopupContent;
    private RectTransform impColumnMethodPopupContent;
    private TextMeshProUGUI imputationColumnMethodLabel;
    private GameObject impColumnMethodPopup;
    private GameObject impColMethodBtnGO;
    private TextMeshProUGUI imbalanceSectionLabel;
    private TextMeshProUGUI imputationSectionLabel;
    private GameObject preprocessCanvas;
    // "Processing summary" button of the file menu. Built in code, like the
    // preprocess panel, and shown only while the file menu is up with data loaded.
    private GameObject summaryButtonCanvas;

    // Preprocess panel layout, in the panel's own local units. The panel used to
    // be one 400-wide column of 22 rows scaled to 0.67, which put its labels at
    // about 12 effective pixels -- unreadable. Two columns halve the vertical
    // demand, so the whole thing fits on screen at scale 1 and every font is
    // roughly twice the size it was. Change these and the panel follows.
    // The panel is a strip pinned to the top-right, sized in the same units it
    // is drawn in (localScale 1), so what these say is what shows up on screen.
    // At this width every label fits on one line, which is what lets all 21 rows
    // land inside 1080px with nothing to scroll: ContentHeight equals
    // PanelHeight, and the ScrollRect underneath is left in place only as a
    // safety net for a font that renders taller than measured.
    private const float PanelWidth = 374f;
    private const float PanelHeight = 1060f;
    private const float ContentHeight = 1060f;
    private const float RowWidth = 354f;
    private const float ColX = 0f;
    private const float PopupOptionHeight = 44f;
    private const float PopupMaxHeight = 300f;
    private const float CanvasRefHeight = 1080f;

    // Set when ShowImbalanceAndImputation was asked for while a file was still
    // processing; replayed by UpdatePreprocessLockState once it finishes.
    private bool preprocessPanelPending;

    void Start()
    {
        NeutralizeVuforiaInStandalone();
        ApplyInitialStates();
        PlaceLoadedFileTextOnTop();
        BuildPreprocessPanel();
        BuildSummaryButton();
        if (selectFileButton == null) selectFileButton = FindSelectFileButton();
        // The button waits for the intro animation to finish whether or not the
        // preprocess panel was built; it used to be hidden only when it was.
        if (preprocessCanvas != null) preprocessCanvas.SetActive(false);
        if (selectFileButton != null) selectFileButton.SetActive(false);
        StartCoroutine(ShowPreprocessPanelAfterDelay(introAnimationSeconds));
        if (dataProcessor != null)
        {
            dataProcessor.OnDataProcessed -= RefreshTargetOptions;
            dataProcessor.OnDataProcessed += RefreshTargetOptions;
            dataProcessor.OnDataProcessed -= RefreshImputationColumnOptions;
            dataProcessor.OnDataProcessed += RefreshImputationColumnOptions;
        }
    }

    private IEnumerator ShowPreprocessPanelAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        if (selectFileButton != null) selectFileButton.SetActive(true);
        if (preprocessCanvas != null && (vuforiaStuff == null || !vuforiaStuff.activeInHierarchy))
        {
            preprocessCanvas.SetActive(true);
        }
    }

    private GameObject FindSelectFileButton()
    {
        foreach (Button b in FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                if (b.onClick.GetPersistentMethodName(i) == nameof(OnFileSelected)) return b.gameObject;
        return null;
    }

    /// <summary>
    /// En builds Windows Standalone, Vuforia no dispone de VuforiaEngine.dll y su
    /// inicialización falla. El componente DefaultInitializationErrorHandler de la
    /// ARCamera dibuja entonces una pantalla negra a pantalla completa (OnGUI) que
    /// tapa el fondo de webcam de ArUco. Aquí desactivamos los componentes de Vuforia
    /// (VuforiaBehaviour y DefaultInitializationErrorHandler) para que la ARCamera se
    /// comporte como una cámara normal que renderiza el quad de ArUco y los
    /// visualizadores. En el Editor NO se toca nada: Vuforia sigue plenamente operativo.
    /// </summary>
    private void NeutralizeVuforiaInStandalone()
    {
#if UNITY_STANDALONE && !UNITY_EDITOR
        if (vuforiaStuff == null) return;

        var behaviours = vuforiaStuff.GetComponentsInChildren<MonoBehaviour>(true);
        foreach (var b in behaviours)
        {
            if (b == null) continue;
            string typeName = b.GetType().Name;
            if (typeName == "VuforiaBehaviour" || typeName == "DefaultInitializationErrorHandler")
            {
                b.enabled = false;
                Debug.Log("[AR] Vuforia component disabled in Standalone build: " + typeName);
            }
        }
#endif
    }

    // Every visualizer in the scene, found through IDataVisualizer. The serialized
    // fields above stay as the entry points the UI buttons call; this array is what
    // the lifecycle runs over, so a new visualizer no longer has to be remembered
    // in two hand-written thirteen-line chains (Awake and ClearAllVisualizers).
    private IDataVisualizer[] visualizers = new IDataVisualizer[0];

    private void CollectVisualizers()
    {
        var found = new List<IDataVisualizer>();
        foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (mb is IDataVisualizer viz) found.Add(viz);
        visualizers = found.ToArray();
        Debug.Log("[Main_Menu] Visualizers found: " + visualizers.Length);
    }

    void Awake()
    {
        if (decisionTreeVisualizer == null) decisionTreeVisualizer = FindAnyObjectByType<DecisionTreeVisualizer>();
        if (sankeyVisualizer == null) sankeyVisualizer = FindAnyObjectByType<SankeyVisualizer>();

        CollectVisualizers();
        foreach (IDataVisualizer viz in visualizers) viz.OnCancel = ReturnToFileMenu;
    }

    void Update()
    {
        TickPendingReprocess();
        UpdateSummaryButtonVisibility();

        if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;
        // Esc closes the summary first instead of leaving the menu underneath it.
        if (ProcessingSummaryPanel.IsOpen) { ProcessingSummaryPanel.Hide(); return; }
        if (isProcessing) return;

        if (vuforiaStuff != null && vuforiaStuff.activeInHierarchy)
        {
            ReturnToFileMenu();
        }
        else if (fileMenu != null && fileMenu.activeInHierarchy)
        {
            ReturnToMainMenu();
        }
    }

    public void OnFileSelected()
    {
        Debug.Log("[Main_Menu] Button pressed, opening file picker...");
        if (loadedFileText != null)
            loadedFileText.text = "OPENING FILE PICKER...";

#if UNITY_ANDROID && !UNITY_EDITOR
        // En Android no hay dialogo nativo de Windows: usar el selector interno.
        // El resultado llega por callback; LoadFileAtPath ya carga el archivo
        // y hace el cambio de menus (mainMenu -> fileMenu) al tener exito.
        ShowInternalPicker();
        return;
#else
        if (!PickAndProcessFile())
        {
            return;
        }

        mainMenu.SetActive(false);
        fileMenu.SetActive(true);
#endif
    }

    void ShowInternalPicker()
    {
        Transform p = canvas != null ? canvas.transform : (mainMenu != null ? mainMenu.transform : transform);
        if (loadedFileText != null) loadedFileText.text = "CHOOSE FILE IN THE PANEL";
        InternalFilePicker.Show(p, (picked) => LoadFileAtPath(picked), () =>
        {
            if (loadedFileText != null) loadedFileText.text = "SELECTION CANCELED";
        });
    }

    bool LoadFileAtPath(string path)
    {
        if (!File.Exists(path))
        {
            Debug.LogError("File does not exist: " + path);
            if (loadedFileText != null) loadedFileText.text = "ERROR: does not exist: " + path;
            return false;
        }
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".csv" && ext != ".json")
        {
            Debug.LogError("Unsupported extension: " + ext);
            if (loadedFileText != null) loadedFileText.text = "ERROR: unsupported extension: " + ext;
            return false;
        }
        string content;
        try { content = File.ReadAllText(path); }
        catch (Exception e)
        {
            Debug.LogError("ReadAllText failed: " + e.Message);
            if (loadedFileText != null) loadedFileText.text = "ERROR reading file: " + e.Message;
            return false;
        }
        if (dataProcessor == null)
        {
            Debug.LogError("DataProcessor not assigned. Drag it to the 'Data Processor' field in the Inspector.");
            if (loadedFileText != null) loadedFileText.text = "ERROR: DataProcessor not assigned";
            return false;
        }
        if (isProcessing) return false;
        ProcessDataAsync(content, ext, path, Path.GetFileName(path), true);
        return true;
    }

    private string FileSummaryText(string fileName)
    {
        return "File \"" + fileName + "\" loaded successfully";
    }

    // ---------------------- PROCESSING SUMMARY ----------------------

    // Top-left corner: the preprocess panel owns the right edge and the
    // visualizer buttons the centre, so this is the one free spot on the file menu.
    private void BuildSummaryButton()
    {
        summaryButtonCanvas = new GameObject("ProcessingSummaryButtonCanvas");
        var cv = summaryButtonCanvas.AddComponent<Canvas>();
        cv.renderMode = RenderMode.ScreenSpaceOverlay;
        cv.sortingOrder = 240;
        var scaler = summaryButtonCanvas.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, CanvasRefHeight);
        scaler.matchWidthOrHeight = 0.5f;
        summaryButtonCanvas.AddComponent<GraphicRaycaster>();

        Button btn = VisualizerUI.CreateButton(summaryButtonCanvas.transform, "ProcessingSummary", "Processing summary", 20);
        var rt = btn.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(280f, 56f);
        rt.anchoredPosition = new Vector2(20f, -20f);
        btn.onClick.AddListener(() => ProcessingSummaryPanel.Toggle(dataProcessor));
        summaryButtonCanvas.SetActive(false);
    }

    private void UpdateSummaryButtonVisibility()
    {
        if (summaryButtonCanvas == null) return;
        bool show = !isProcessing && dataProcessor != null && dataProcessor.HasData
                    && fileMenu != null && fileMenu.activeInHierarchy
                    && (vuforiaStuff == null || !vuforiaStuff.activeInHierarchy);
        if (summaryButtonCanvas.activeSelf != show) summaryButtonCanvas.SetActive(show);
    }

    public void EnterAR()
    {
        ProcessingSummaryPanel.Hide();
        HideImbalanceAndImputation();
        if (preprocessCanvas != null) preprocessCanvas.SetActive(false);
        // One coroutine at a time. Every Show* button calls this, so repeated or
        // impatient clicks used to stack coroutines that then fought each other
        // over activating and deactivating the cameras.
        if (arActivationRoutine != null) StopCoroutine(arActivationRoutine);
        arActivationRoutine = StartCoroutine(ActivateARWithAuth());
    }

    IEnumerator ActivateARWithAuth()
    {
        if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
        {
            Debug.Log("[AR] Requesting camera permission...");
            if (loadedFileText != null)
                loadedFileText.text = "REQUESTING CAMERA PERMISSION...";
            yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
        }

        if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
        {
            Debug.LogError("[AR] Camera permission denied.");
            if (loadedFileText != null)
                loadedFileText.text = "CAMERA PERMISSION DENIED";
            yield return new WaitForSeconds(1.5f);
            arActivationRoutine = null;
            ReturnToFileMenu();
            yield break;
        }

        arActivationRoutine = null;
        Debug.Log("[AR] Permission granted. Activating AR...");
        if (standardCamera != null) standardCamera.SetActive(false);
        if (canvas != null) canvas.SetActive(false);
        if (vuforiaStuff != null) vuforiaStuff.SetActive(true);

        StartCoroutine(LogWebcamStatus());
    }

    IEnumerator LogWebcamStatus()
    {
        var devices = WebCamTexture.devices;
        Debug.Log("[AR] Webcams detectadas: " + devices.Length);
        for (int i = 0; i < devices.Length; i++)
            Debug.Log("[AR] webcam[" + i + "]: '" + devices[i].name + "' frontal=" + devices[i].isFrontFacing);
        if (devices.Length == 0)
            Debug.LogError("[AR] No webcam. Check Privacy > Camera > desktop apps.");
        Debug.Log("[AR] webcam auth: " + Application.HasUserAuthorization(UserAuthorization.WebCam));
        yield break;
    }

    /// <summary>
    /// Tears every visualizer down before another one is shown. They all live on
    /// the same GameObject and therefore share one transform, so anything a
    /// visualizer leaves behind ends up in front of the next one.
    /// <para>
    /// This used to be thirteen hand-written four-line blocks, and DataQuality was
    /// special-cased into only getting Clear(). Iterating IDataVisualizer means the
    /// list cannot drift out of sync with the visualizers that actually exist.
    /// </para>
    /// </summary>
    private void ClearAllVisualizers()
    {
        if (visualizers.Length == 0) CollectVisualizers();
        foreach (IDataVisualizer viz in visualizers)
        {
            // `is MonoBehaviour mb && mb == null` catches Unity's destroyed-object
            // sentinel, which a plain null check would miss.
            if (viz == null || (viz is MonoBehaviour mb && mb == null)) continue;
            viz.IsActiveViz = false;
            viz.ClosePrompt();
            viz.Clear();
            viz.ResetSelection();
        }

        // The shared state lives on components the visualizers borrow rather than
        // own, so it is reset here, once, instead of thirteen times in thirteen
        // Clear() methods that each have to remember. The zoom in particular was
        // only ever reset on the way back to the file menu, so going straight from
        // one visualizer to another carried the previous one's scale across; and a
        // floor left behind by a visualizer whose teardown raced with its own render
        // coroutine stayed under the next one. Doing it here does not depend on
        // which visualizer was showing, or on it having torn itself down cleanly.
        // Null-checked because OnDestroy calls this during scene teardown, where a
        // find can hand back objects Unity is already tearing down.
        foreach (var orbit in FindObjectsByType<VisualizacionOrbit>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (orbit != null) orbit.ResetZoom();
        foreach (var floor in FindObjectsByType<GridFloorDrawer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (floor != null) floor.ClearGrid();
    }

    public void ShowDistribution()
    {
        ClearAllVisualizers();
        EnterAR();
        if (distributionVisualizer != null)
        {
            distributionVisualizer.isActiveViz = true;
            distributionVisualizer.onCancel = ReturnToFileMenu;
            distributionVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowJointDistribution()
    {
        ClearAllVisualizers();
        EnterAR();
        if (jointDistributionVisualizer != null)
        {
            jointDistributionVisualizer.isActiveViz = true;
            jointDistributionVisualizer.onCancel = ReturnToFileMenu;
            jointDistributionVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowKMeansClustering()
    {
        ClearAllVisualizers();
        EnterAR();
        if (kMeansClusteringVisualizer != null)
        {
            kMeansClusteringVisualizer.isActiveViz = true;
            kMeansClusteringVisualizer.onCancel = ReturnToFileMenu;
            kMeansClusteringVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowCorrelations()
    {
        ClearAllVisualizers();
        EnterAR();
        if (correlationVisualizer != null)
        {
            correlationVisualizer.isActiveViz = true;
            correlationVisualizer.onCancel = ReturnToFileMenu;
            correlationVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowTrend()
    {
        ClearAllVisualizers();
        EnterAR();
        if (trendVisualizer != null)
        {
            trendVisualizer.isActiveViz = true;
            trendVisualizer.onCancel = ReturnToFileMenu;
            trendVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowKPIs()
    {
        ClearAllVisualizers();
        EnterAR();
        if (kpiVisualizer != null)
        {
            kpiVisualizer.isActiveViz = true;
            kpiVisualizer.onCancel = ReturnToFileMenu;
            kpiVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowOutliers()
    {
        ClearAllVisualizers();
        EnterAR();
        if (outlierVisualizer != null)
        {
            outlierVisualizer.isActiveViz = true;
            outlierVisualizer.onCancel = ReturnToFileMenu;
            outlierVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowDataQuality()
    {
        ClearAllVisualizers();
        EnterAR();
        if (dataQualityVisualizer != null)
        {
            dataQualityVisualizer.isActiveViz = true;
            dataQualityVisualizer.onCancel = ReturnToFileMenu;
            dataQualityVisualizer.ShowQualityReport();
        }
    }

    public void ShowPrediction()
    {
        ClearAllVisualizers();
        EnterAR();
        if (predictiveVisualizer != null)
        {
            predictiveVisualizer.isActiveViz = true;
            predictiveVisualizer.onCancel = ReturnToFileMenu;
            predictiveVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowCorrelationNetwork()
    {
        ClearAllVisualizers();
        EnterAR();
        if (correlationNetworkVisualizer != null)
        {
            correlationNetworkVisualizer.isActiveViz = true;
            correlationNetworkVisualizer.onCancel = ReturnToFileMenu;
            correlationNetworkVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowSurfacePlot()
    {
        ClearAllVisualizers();
        EnterAR();
        if (surfacePlotVisualizer != null)
        {
            surfacePlotVisualizer.isActiveViz = true;
            surfacePlotVisualizer.onCancel = ReturnToFileMenu;
            surfacePlotVisualizer.ShowColumnPrompt();
        }
    }

    public void ShowDecisionTree()
    {
        ClearAllVisualizers();
        EnterAR();
        if (decisionTreeVisualizer == null)
        {
            Debug.LogError("[Main_Menu] ShowDecisionTree: decisionTreeVisualizer NOT assigned in Inspector.");
            return;
        }
        decisionTreeVisualizer.isActiveViz = true;
        decisionTreeVisualizer.onCancel = ReturnToFileMenu;
        decisionTreeVisualizer.ShowColumnPrompt();
        Debug.Log("[Main_Menu] ShowDecisionTree: prompt opened.");
    }

    public void ShowSankey()
    {
        ClearAllVisualizers();
        EnterAR();
        if (sankeyVisualizer == null)
        {
            Debug.LogError("[Main_Menu] ShowSankey: sankeyVisualizer NOT assigned in Inspector.");
            return;
        }
        sankeyVisualizer.isActiveViz = true;
        sankeyVisualizer.onCancel = ReturnToFileMenu;
        sankeyVisualizer.ShowColumnPrompt();
        Debug.Log("[Main_Menu] ShowSankey: prompt opened.");
    }

    public void ReturnToFileMenu()
    {
        ShowImbalanceAndImputation();
        if (preprocessCanvas != null) preprocessCanvas.SetActive(true);
        ClearAllVisualizers();   // resets the zoom and the floor for us now
        if (mainMenu != null) mainMenu.SetActive(false);
        if (fileMenu != null) fileMenu.SetActive(true);
        if (standardCamera != null) standardCamera.SetActive(true);
        if (canvas != null) canvas.SetActive(true);
        if (vuforiaStuff != null) vuforiaStuff.SetActive(false);
    }

    void OnDestroy()
    {
        // Start() subscribed these and nothing ever detached them. A DataProcessor
        // that outlives this menu (it is a separate component, and ProcessData can
        // still be in flight on the thread pool) would then invoke handlers on a
        // destroyed MonoBehaviour and throw MissingReferenceException.
        if (dataProcessor != null)
        {
            dataProcessor.OnDataProcessed -= RefreshTargetOptions;
            dataProcessor.OnDataProcessed -= RefreshImputationColumnOptions;
        }
        ClearAllVisualizers();
    }

    private void ReturnToMainMenu()
    {
        ProcessingSummaryPanel.Hide();
        if (dataProcessor != null)
        {
            dataProcessor.Clear();
        }
        if (loadedFileText != null)
        {
            loadedFileText.text = "";
        }
        if (mainMenu != null)
        {
            mainMenu.SetActive(true);
        }
        if (fileMenu != null)
        {
            fileMenu.SetActive(false);
        }
        Debug.Log("[Main_Menu] Data cleared. Returning to main menu.");
    }

    void ApplyInitialStates()
    {
        if (canvas != null)
        {
            canvas.SetActive(true);
        }
        if (mainMenu != null)
        {
            mainMenu.SetActive(true);
        }
        if (fileMenu != null)
        {
            fileMenu.SetActive(false);
        }
        if (standardCamera != null)
        {
            standardCamera.SetActive(true);
        }
        if (vuforiaStuff != null)
        {
            vuforiaStuff.SetActive(false);
        }
    }

    private void PlaceLoadedFileTextOnTop()
    {
        if (loadedFileText == null) return;
        RectTransform rt = loadedFileText.GetComponent<RectTransform>();
        if (rt == null) return;
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(0f, 320f);
        rt.sizeDelta = new Vector2(1917f, 120f);
    }

    // ---------------------- PREPROCESSING PANEL ----------------------
    private void BuildPreprocessPanel()
    {
        if (dataProcessor == null) return;

        // Canvas with scaler
        var canvasGO = new GameObject("PreprocessCanvas");
        preprocessCanvas = canvasGO;
        var cv = canvasGO.AddComponent<Canvas>();
        cv.renderMode = RenderMode.ScreenSpaceOverlay;
        cv.sortingOrder = 250;
        canvasGO.AddComponent<GraphicRaycaster>();

        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, CanvasRefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;

        // Main panel
        var panelGO = new GameObject("PreprocessOptions");
        panelGO.transform.SetParent(canvasGO.transform, false);

        var panelRT = panelGO.AddComponent<RectTransform>();
        panelRT.anchorMin = new Vector2(1f, 1f);
        panelRT.anchorMax = new Vector2(1f, 1f);
        panelRT.pivot = new Vector2(1f, 1f);
        panelRT.anchoredPosition = new Vector2(0f, 0f);
        panelRT.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        // Vector3, not Vector2: assigning a Vector2 to localScale relies on the
        // implicit conversion, which sets z = 0 and leaves the panel with a
        // degenerate scale matrix.
        panelGO.transform.localScale = new Vector3(1f, 1f, 1f);

        var panelImg = panelGO.AddComponent<Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.96f);
        // Has to stay a raycast target or the ScrollRect never sees the wheel.
        panelImg.raycastTarget = true;

        // The panel itself is only the window. Everything below is built into a
        // taller Content rect that slides behind it.
        panelGO.AddComponent<RectMask2D>();
        var panelScroll = panelGO.AddComponent<ScrollRect>();
        panelScroll.horizontal = false;
        panelScroll.vertical = true;
        panelScroll.movementType = ScrollRect.MovementType.Clamped;
        panelScroll.scrollSensitivity = 34f;
        panelScroll.viewport = panelRT;

        var contentGO = new GameObject("Content");
        contentGO.transform.SetParent(panelGO.transform, false);
        var contentRT = contentGO.AddComponent<RectTransform>();
        contentRT.anchorMin = new Vector2(0.5f, 1f);
        contentRT.anchorMax = new Vector2(0.5f, 1f);
        contentRT.pivot = new Vector2(0.5f, 1f);
        contentRT.anchoredPosition = Vector2.zero;
        contentRT.sizeDelta = new Vector2(PanelWidth, ContentHeight);
        panelScroll.content = contentRT;

        // Main title
        AddText(contentGO.transform, "DATA PREPROCESSING", 27,
            TextAlignmentOptions.Center, new Vector2(0.5f, 1f),
            new Vector2(0f, -24f), new Vector2(RowWidth, 38f));

        // ============================================================
        // TRANSFORMATIONS
        // ============================================================
        AddSectionLabel(contentGO.transform, "TRANSFORMATIONS", ColX, -70f);

        normToggle = AddToggle(
            contentGO.transform,
            "Normalize (z-score)",
            dataProcessor.normalizeData,
            ColX, -106f,
            v => { dataProcessor.normalizeData = v; RequestReprocess(); });

        oneHotToggle = AddToggle(
            contentGO.transform,
            "One-Hot encoding",
            dataProcessor.oneHotEncoding,
            ColX, -156f,
            v => { dataProcessor.oneHotEncoding = v; RequestReprocess(); });

        // ============================================================
        // RANDOM FOREST SLIDERS -> drawn under MISSING VALUE IMPUTATION
        // ============================================================
        AddSubLabel(contentGO.transform, "Random Forest parameters", ColX, -534f);

        dataProcessor.rfNumTrees = Mathf.Clamp(dataProcessor.rfNumTrees, 5, 100);
        TextMeshProUGUI treesVal = null;
        rfNumTreesSlider = AddSlider(contentGO.transform, "RF Trees", 5, 100, dataProcessor.rfNumTrees, ColX, -566f,
            out treesVal, v =>
            {
                dataProcessor.rfNumTrees = Mathf.RoundToInt(v);
                treesVal.text = dataProcessor.rfNumTrees.ToString();
                RequestReprocessDebounced();
            });

        dataProcessor.rfMaxDepth = Mathf.Clamp(dataProcessor.rfMaxDepth, 2, 15);
        TextMeshProUGUI depthVal = null;
        rfMaxDepthSlider = AddSlider(contentGO.transform, "RF Depth", 2, 15, dataProcessor.rfMaxDepth, ColX, -616f,
            out depthVal, v =>
            {
                dataProcessor.rfMaxDepth = Mathf.RoundToInt(v);
                depthVal.text = dataProcessor.rfMaxDepth.ToString();
                RequestReprocessDebounced();
            });

        dataProcessor.rfMinLeaf = Mathf.Clamp(dataProcessor.rfMinLeaf, 1, 20);
        TextMeshProUGUI leafVal = null;
        rfMinLeafSlider = AddSlider(contentGO.transform, "RF Min Leaf", 1, 20, dataProcessor.rfMinLeaf, ColX, -666f,
            out leafVal, v =>
            {
                dataProcessor.rfMinLeaf = Mathf.RoundToInt(v);
                leafVal.text = dataProcessor.rfMinLeaf.ToString();
                RequestReprocessDebounced();
            });

        // ============================================================
        // ANOMALY DETECTION (ISOLATION FOREST)
        // ============================================================
        AddSectionLabel(contentGO.transform, "ANOMALY DETECTION", ColX, -864f);

        isolationForestToggle = AddToggle(
            contentGO.transform,
            "Multivariate anomalies",
            dataProcessor.useIsolationForest,
            ColX, -900f,
            v => { dataProcessor.useIsolationForest = v; RequestReprocess(); });

        dataProcessor.isolationForestContaminationPct =
            Mathf.Clamp(dataProcessor.isolationForestContaminationPct, 1, 20);
        TextMeshProUGUI ifContVal = null;
        ifContaminationSlider = AddSlider(contentGO.transform, "IF Contam. %", 1, 20,
            dataProcessor.isolationForestContaminationPct, ColX, -950f,
            out ifContVal, v =>
            {
                dataProcessor.isolationForestContaminationPct = Mathf.RoundToInt(v);
                ifContVal.text = dataProcessor.isolationForestContaminationPct.ToString();
                RequestReprocessDebounced();
            });

        dataProcessor.isolationForestTrees =
            Mathf.Clamp(dataProcessor.isolationForestTrees, 50, 300);
        TextMeshProUGUI ifTreesVal = null;
        ifTreesSlider = AddSlider(contentGO.transform, "IF Trees", 50, 300,
            dataProcessor.isolationForestTrees, ColX, -1000f,
            out ifTreesVal, v =>
            {
                dataProcessor.isolationForestTrees = Mathf.RoundToInt(v);
                ifTreesVal.text = dataProcessor.isolationForestTrees.ToString();
                RequestReprocessDebounced();
            });

        // ============================================================
        // TARGET VARIABLE
        // ============================================================
        AddSectionLabel(contentGO.transform, "TARGET VARIABLE", ColX, -210f);

        AddDropdownButton(
            contentGO.transform,
            ColX, -246f,
            "Target column: load file",
            out Button targetBtn,
            out targetColumnLabel);

        targetBtn.onClick.AddListener(ToggleTargetPopup);
        targetDropdownBtn = targetBtn;

        targetPopup = BuildPopup(
            contentGO.transform,
            ColX, -298f,
            out targetPopupContent);

        // ============================================================
        // CLASS IMBALANCE
        // ============================================================
        imbalanceSectionLabel = AddSectionLabel(contentGO.transform, "CLASS IMBALANCE", ColX, -302f);

        string[] methodNames =
        {
            "None",
            "Undersampling",
            "Oversampling",
            "SMOTE",
            "Class weights"
        };

        AddDropdownButton(
            contentGO.transform,
            ColX, -338f,
            "Imbalance: " + methodNames[(int)dataProcessor.imbalanceMethod],
            out Button methodBtn,
            out methodLabel);

        methodDropdownGO = methodBtn.gameObject;
        methodBtn.onClick.AddListener(ToggleMethodPopup);

        methodPopup = BuildPopup(
            contentGO.transform,
            ColX, -390f,
            out methodPopupContent);

        for (int i = 0; i < methodNames.Length; i++)
        {
            int idx = i;
            AddPopupOption(methodPopupContent, idx, methodNames[idx], () =>
            {
                dataProcessor.imbalanceMethod = (ImbalanceHandling)idx;
                methodLabel.text = "Imbalance: " + methodNames[idx];
                ToggleMethodPopup();
                RequestReprocess();
            });
        }
        methodPopupContent.sizeDelta = new Vector2(0f, methodNames.Length * PopupOptionHeight);
        AdjustPopupHeight(methodPopup, methodPopupContent, PopupOptionHeight);

        // ============================================================
        // MISSING VALUE IMPUTATION
        // ============================================================
        imputationSectionLabel = AddSectionLabel(contentGO.transform, "MISSING VALUE IMPUTATION", ColX, -394f);

        // "Imputation type" popup
        AddDropdownButton(
            contentGO.transform,
            ColX, -430f,
            "Imputation type: " + GetImputationModeName(),
            out Button imputationModeBtn,
            out imputationModeLabel);

        imputationModeDropdownGO = imputationModeBtn.gameObject;
        imputationModeBtn.onClick.AddListener(ToggleImputationModePopup);

        imputationModePopup = BuildPopup(
            contentGO.transform,
            ColX, -482f,
            out imputationModePopupContent);

        // "Automatic" is the pipeline's default (mean or median per column
        // depending on skew and outliers, then refined with Random Forest) and it
        // was missing from this list, so the first time the user touched the
        // dropdown the best behaviour became unreachable for the rest of the
        // session -- including through the per-column "Automatic", which only
        // resets a column back to whatever the default now is.
        string[] imputationModes = { "Automatic", "Simple", "Predictive" };
        for (int i = 0; i < imputationModes.Length; i++)
        {
            int idx = i;
            AddPopupOption(imputationModePopupContent, idx, imputationModes[idx], () =>
            {
                ApplyImputationMode(idx);
                imputationModeLabel.text = "Imputation type: " + imputationModes[idx];
                ToggleImputationModePopup();
            });
        }
        imputationModePopupContent.sizeDelta = new Vector2(0f, imputationModes.Length * PopupOptionHeight);
        AdjustPopupHeight(imputationModePopup, imputationModePopupContent, PopupOptionHeight);

        // "Method" popup
        AddDropdownButton(
            contentGO.transform,
            ColX, -482f,
            "Method: " + GetImputationMethodName(),
            out Button imputationMethodBtn,
            out imputationMethodLabel);

        imputationMethodDropdownGO = imputationMethodBtn.gameObject;
        imputationMethodBtn.onClick.AddListener(ToggleImputationMethodPopup);

        imputationMethodPopup = BuildPopup(
            contentGO.transform,
            ColX, -534f,
            out imputationMethodPopupContent);

        RefreshImputationMethodOptions(); // this method already adjusts height internally

// ============================================================
        // PER-COLUMN IMPUTATION
        // ============================================================
        var impColumnSectionLabel = AddSectionLabel(contentGO.transform, "PER-COLUMN IMPUTATION", ColX, -720f);

        AddDropdownButton(
            contentGO.transform,
            ColX, -756f,
            "Column: " + (dataProcessor.Columns.Count > 0 ? dataProcessor.Columns[0] : "—"),
            out Button impColumnBtn,
            out imputationColumnLabel);

        selectedImputationColumn = dataProcessor.Columns.Count > 0 ? dataProcessor.Columns[0] : "";

        imputationColumnDropdownGO = impColumnBtn.gameObject;
        impColumnBtn.onClick.AddListener(ToggleImputationColumnPopup);

        impColumnPopup = BuildPopup(
            contentGO.transform,
            ColX, -808f,
            out imputationColumnPopupContent);

        if (dataProcessor.Columns.Count > 0)
        {
            for (int i = 0; i < dataProcessor.Columns.Count; i++)
            {
                int idx = i;
                string col = dataProcessor.Columns[i];
                AddPopupOption(imputationColumnPopupContent, idx, col, () =>
                {
                    SelectImputationColumn(col);
                    ToggleImputationColumnPopup();
                });
            }
        }
        imputationColumnPopupContent.sizeDelta = new Vector2(0f, Mathf.Max(dataProcessor.Columns.Count * PopupOptionHeight, PopupOptionHeight));
        AdjustPopupHeight(impColumnPopup, imputationColumnPopupContent, PopupOptionHeight);

        AddDropdownButton(
            contentGO.transform,
            ColX, -808f,
            "Method: " + GetCurrentColumnMethodName(selectedImputationColumn),
            out Button impColMethodBtn,
            out imputationColumnMethodLabel);

        impColMethodBtn.onClick.AddListener(ToggleImputationColumnMethodPopup);
        impColMethodBtnGO = impColMethodBtn.gameObject;

        impColumnMethodPopup = BuildPopup(
            contentGO.transform,
            ColX, -860f,
            out impColumnMethodPopupContent);
        RefreshImputationColumnMethodOptions();

        // ============================================================
        // ESTADO INICIAL
        // ============================================================
        if (targetDropdownBtn != null && dataProcessor.Columns.Count == 0)
        {
            targetDropdownBtn.interactable = false;
            targetColumnLabel.text = "Target column: load file";
        }
        UpdatePreprocessLockState();
    }

    // ---------------------- UI HELPER METHODS ----------------------

    private static TextMeshProUGUI AddText(Transform parent, string text, float fontSize, TextAlignmentOptions align,
        Vector2 pivot, Vector2 anchoredPos, Vector2 size)
    {
        var go = new GameObject("Txt");
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = pivot; rt.anchorMax = pivot; rt.pivot = pivot;
        rt.anchoredPosition = anchoredPos; rt.sizeDelta = size;
        var txt = go.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = fontSize;
        txt.alignment = align;
        txt.color = Color.white;
        txt.textWrappingMode = TextWrappingModes.Normal;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        return txt;
    }

    private static TextMeshProUGUI AddSectionLabel(Transform parent, string text, float x, float y)
    {
        return AddText(
            parent,
            text,
            22,
            TextAlignmentOptions.Left,
            new Vector2(0.5f, 1f),
            new Vector2(x, y),
            new Vector2(RowWidth, 32f));
    }

    /// <summary>
    /// Secondary heading for controls that belong to the section above rather
    /// than starting one of their own -- the Random Forest sliders are the knobs
    /// of the "Predictive" imputation method, not a topic of their own.
    /// </summary>
    private static TextMeshProUGUI AddSubLabel(Transform parent, string text, float x, float y)
    {
        var t = AddText(parent, text, 19, TextAlignmentOptions.Left,
            new Vector2(0.5f, 1f), new Vector2(x, y), new Vector2(RowWidth, 28f));
        t.color = new Color(0.62f, 0.74f, 0.92f);
        return t;
    }

    private static Toggle AddToggle(Transform parent, string label, bool initial, float x, float y, UnityAction<bool> onChanged)
    {
        var row = new GameObject("Row");
        row.transform.SetParent(parent, false);
        var rrt = row.AddComponent<RectTransform>();
        rrt.anchorMin = new Vector2(0.5f, 1f);
        rrt.anchorMax = new Vector2(0.5f, 1f);
        rrt.pivot = new Vector2(0.5f, 1f);
        rrt.anchoredPosition = new Vector2(x, y);
        rrt.sizeDelta = new Vector2(RowWidth, 46f);

        var tgGO = new GameObject("Toggle");
        tgGO.transform.SetParent(row.transform, false);
        var tgRT = tgGO.AddComponent<RectTransform>();
        tgRT.anchorMin = new Vector2(0f, 0.5f);
        tgRT.anchorMax = new Vector2(0f, 0.5f);
        tgRT.pivot = new Vector2(0f, 0.5f);
        tgRT.anchoredPosition = new Vector2(8f, 0f);
        tgRT.sizeDelta = new Vector2(30f, 30f);
        var bg = tgGO.AddComponent<Image>();
        bg.color = new Color(0.9f, 0.9f, 0.9f, 1f);
        var toggle = tgGO.AddComponent<Toggle>();
        toggle.targetGraphic = bg;
        var chkGO = new GameObject("Checkmark");
        chkGO.transform.SetParent(tgGO.transform, false);
        var chkRT = chkGO.AddComponent<RectTransform>();
        chkRT.anchorMin = Vector2.zero;
        chkRT.anchorMax = Vector2.one;
        chkRT.sizeDelta = Vector2.zero;
        chkRT.anchoredPosition = Vector2.zero;
        var chk = chkGO.AddComponent<Image>();
        chk.color = Color.green;
        toggle.graphic = chk;
        toggle.isOn = initial;
        toggle.onValueChanged.AddListener(onChanged);

        AddText(row.transform, label, 21, TextAlignmentOptions.Left,
            new Vector2(0f, 0.5f), new Vector2(46f, 0f), new Vector2(300f, 40f));

        return toggle;
    }

    private static Slider AddSlider(Transform parent, string label, int min, int max, int initial,
        float x, float y, out TextMeshProUGUI valueLabel, UnityAction<float> onChanged)
    {
        var row = new GameObject("Row");
        row.transform.SetParent(parent, false);
        var rrt = row.AddComponent<RectTransform>();
        rrt.anchorMin = new Vector2(0.5f, 1f);
        rrt.anchorMax = new Vector2(0.5f, 1f);
        rrt.pivot = new Vector2(0.5f, 1f);
        rrt.anchoredPosition = new Vector2(x, y);
        rrt.sizeDelta = new Vector2(RowWidth, 46f);

        AddText(row.transform, label, 19, TextAlignmentOptions.Left,
            new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(150f, 40f));

        var sliderGO = new GameObject("Slider");
        sliderGO.transform.SetParent(row.transform, false);
        var sRT = sliderGO.AddComponent<RectTransform>();
        sRT.anchorMin = new Vector2(0f, 0.5f);
        sRT.anchorMax = new Vector2(0f, 0.5f);
        sRT.pivot = new Vector2(0f, 0.5f);
        sRT.anchoredPosition = new Vector2(164f, 0f);
        sRT.sizeDelta = new Vector2(118f, 24f);

        // Pista extra fina: fondo oscuro de 3px centrado (el Slider no la toca).
        var bgGO = new GameObject("Background");
        bgGO.transform.SetParent(sliderGO.transform, false);
        var bgRT = bgGO.AddComponent<RectTransform>();
        bgRT.anchorMin = new Vector2(0f, 0.5f);
        bgRT.anchorMax = new Vector2(1f, 0.5f);
        bgRT.sizeDelta = new Vector2(0f, 4f);
        bgRT.anchoredPosition = Vector2.zero;
        var bg = bgGO.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.05f, 0.08f, 1f);

        // Relleno fino con imagen "Filled": el Slider usa fillAmount y no deforma la pista.
        var fillGO = new GameObject("Fill");
        fillGO.transform.SetParent(sliderGO.transform, false);
        var fillRT = fillGO.AddComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0f, 0.5f);
        fillRT.anchorMax = new Vector2(1f, 0.5f);
        fillRT.sizeDelta = new Vector2(0f, 4f);
        fillRT.anchoredPosition = Vector2.zero;
        var fill = fillGO.AddComponent<Image>();
        fill.color = new Color(0.2f, 0.5f, 0.8f, 1f);
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Horizontal;
        fill.fillOrigin = (int)Image.OriginHorizontal.Left;

        // Pomo mínimo.
        var handleGO = new GameObject("Handle");
        handleGO.transform.SetParent(sliderGO.transform, false);
        var hRT = handleGO.AddComponent<RectTransform>();
        hRT.sizeDelta = new Vector2(16f, 16f);
        var handle = handleGO.AddComponent<Image>();
        handle.color = Color.white;

        var slider = sliderGO.AddComponent<Slider>();
        slider.fillRect = fillRT;
        slider.handleRect = hRT;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = true;
        slider.value = Mathf.Clamp(initial, min, max);
        slider.onValueChanged.AddListener(onChanged);

        valueLabel = AddText(row.transform, slider.value.ToString("0"), 21, TextAlignmentOptions.Center,
            new Vector2(0f, 0.5f), new Vector2(290f, 0f), new Vector2(40f, 40f));
        valueLabel.color = new Color(0.6f, 0.8f, 1f);

        return slider;
    }

    /// <summary>
    /// The preprocessing controls are only locked while a file is actually being
    /// processed. They used to be locked on `HasData`, i.e. from the moment the
    /// first file finished loading, and nothing ever re-enabled them (not even
    /// ReturnToMainMenu, which clears the data): Normalize, One-Hot and the three
    /// Random Forest sliders were interactive only before a file existed — when
    /// Reprocess() is a no-op — and permanently dead afterwards, when they would
    /// actually have done something.
    /// </summary>
    /// <summary>
    /// Removes every option from a popup. Uses Destroy, not DestroyImmediate:
    /// several of the Refresh* methods are reached from a popup option's own
    /// onClick, so DestroyImmediate tore down the button whose callback was still
    /// on the stack. Children are detached first so childCount is already correct
    /// for AdjustPopupHeight, which runs before Destroy takes effect.
    /// </summary>
    private static void ClearPopupOptions(RectTransform content)
    {
        if (content == null) return;
        for (int c = content.childCount - 1; c >= 0; c--)
        {
            Transform child = content.GetChild(c);
            child.SetParent(null, false);
            Destroy(child.gameObject);
        }
    }

    private void UpdatePreprocessLockState()
    {
        bool locked = isProcessing;
        if (!locked && preprocessPanelPending) ShowImbalanceAndImputation();
        if (normToggle != null) normToggle.interactable = !locked;
        if (oneHotToggle != null) oneHotToggle.interactable = !locked;
        if (rfNumTreesSlider != null) rfNumTreesSlider.interactable = !locked;
        if (rfMaxDepthSlider != null) rfMaxDepthSlider.interactable = !locked;
        if (rfMinLeafSlider != null) rfMinLeafSlider.interactable = !locked;
        if (isolationForestToggle != null) isolationForestToggle.interactable = !locked;
        if (ifContaminationSlider != null) ifContaminationSlider.interactable = !locked;
        if (ifTreesSlider != null) ifTreesSlider.interactable = !locked;
        if (targetDropdownBtn != null)
            targetDropdownBtn.interactable = !locked && dataProcessor != null && dataProcessor.Columns.Count > 0;
    }

    /// <summary>
    /// Single entry point for every "the user changed a preprocessing option"
    /// path. Reprocessing while ProcessDataAsync is running on the thread pool
    /// means two threads mutating Rows/Columns at once, so it is refused; and
    /// reprocessing before any file is loaded is pointless.
    /// </summary>
    private void RequestReprocess()
    {
        if (dataProcessor == null) return;
        if (isProcessing)
        {
            Debug.Log("[Main_Menu] Reprocess ignored: a file is still being processed.");
            return;
        }
        if (!dataProcessor.HasData) return; // settings apply to the next load
        ReprocessAsync();
    }

    /// <summary>
    /// Same as RequestReprocess but debounced, for controls that fire
    /// continuously. A Slider raises onValueChanged on every frame of a drag, so
    /// reprocessing directly would kick off a full pipeline run per frame; instead
    /// the request is deferred until the value has been still for a moment.
    /// </summary>
    private void RequestReprocessDebounced()
    {
        if (dataProcessor == null || !dataProcessor.HasData) return;
        pendingReprocessAt = Time.unscaledTime + ReprocessDebounceSeconds;
    }

    private void TickPendingReprocess()
    {
        if (pendingReprocessAt < 0f) return;
        if (Time.unscaledTime < pendingReprocessAt) return;
        pendingReprocessAt = -1f;
        RequestReprocess();
    }

    /// <summary>
    /// Runs the pipeline off the main thread, like the initial load, so a heavy
    /// reprocess (Random Forest imputation on a big file) does not freeze the UI
    /// with no feedback.
    /// </summary>
    private async void ReprocessAsync()
    {
        isProcessing = true;
        SetLoading(true);
        UpdatePreprocessLockState();
        dataProcessor.OnDataProcessed -= RefreshTargetOptions;
        dataProcessor.OnDataProcessed -= RefreshImputationColumnOptions;
        try
        {
            await Task.Run(() => dataProcessor.Reprocess());
        }
        catch (Exception e)
        {
            Debug.LogError("Reprocess failed: " + e.Message);
            if (loadedFileText != null) loadedFileText.text = "ERROR reprocessing: " + e.Message;
        }
        finally
        {
            dataProcessor.OnDataProcessed += RefreshTargetOptions;
            dataProcessor.OnDataProcessed += RefreshImputationColumnOptions;
            isProcessing = false;
            SetLoading(false);
        }
        RefreshTargetOptions();
        RefreshImputationColumnOptions();
        UpdatePreprocessLockState();
    }

    private static void AddDropdownButton(Transform parent, float x, float y, string initialText, out Button btn, out TextMeshProUGUI label)
    {
        var row = new GameObject("DropRow");
        row.transform.SetParent(parent, false);
        var rrt = row.AddComponent<RectTransform>();
        rrt.anchorMin = new Vector2(0.5f, 1f);
        rrt.anchorMax = new Vector2(0.5f, 1f);
        rrt.pivot = new Vector2(0.5f, 1f);
        rrt.anchoredPosition = new Vector2(x, y);
        rrt.sizeDelta = new Vector2(RowWidth, 48f);

        var btnGO = new GameObject("DropBtn");
        btnGO.transform.SetParent(row.transform, false);
        var bRT = btnGO.AddComponent<RectTransform>();
        bRT.anchorMin = Vector2.zero;
        bRT.anchorMax = Vector2.one;
        bRT.sizeDelta = Vector2.zero;
        bRT.anchoredPosition = Vector2.zero;
        var img = btnGO.AddComponent<Image>();
        img.color = new Color(0.2f, 0.5f, 0.8f, 1f);
        btn = btnGO.AddComponent<Button>();
        btn.targetGraphic = img;

        var txtGO = new GameObject("Label");
        txtGO.transform.SetParent(btnGO.transform, false);
        var txtRT = txtGO.AddComponent<RectTransform>();
        txtRT.anchorMin = Vector2.zero;
        txtRT.anchorMax = Vector2.one;
        txtRT.sizeDelta = Vector2.zero;
        var txt = txtGO.AddComponent<TextMeshProUGUI>();
        txt.text = initialText;
        txt.fontSize = 21;
        txt.color = Color.white;
        txt.alignment = TextAlignmentOptions.Center;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        label = txt;
    }

    private static GameObject BuildPopup(Transform parent, float x, float topY, out RectTransform content)
    {
        var popup = new GameObject("Popup");
        popup.transform.SetParent(parent, false);
        var ppRT = popup.AddComponent<RectTransform>();
        ppRT.anchorMin = new Vector2(0.5f, 1f);
        ppRT.anchorMax = new Vector2(0.5f, 1f);
        ppRT.pivot = new Vector2(0.5f, 1f);
        ppRT.anchoredPosition = new Vector2(x, topY);
        ppRT.sizeDelta = new Vector2(RowWidth, 160f); // initial height, will be adjusted afterwards
        var ppImg = popup.AddComponent<Image>();
        ppImg.color = new Color(0.1f, 0.1f, 0.15f, 0.98f);
        popup.AddComponent<Mask>();
        var scroll = popup.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.vertical = true;
        var cGO = new GameObject("Content");
        cGO.transform.SetParent(popup.transform, false);
        var cRT = cGO.AddComponent<RectTransform>();
        cRT.anchorMin = new Vector2(0f, 1f);
        cRT.anchorMax = new Vector2(1f, 1f);
        cRT.pivot = new Vector2(0.5f, 1f);
        cRT.sizeDelta = Vector2.zero;
        scroll.content = cRT;
        content = cRT;
        popup.SetActive(false);
        return popup;
    }

    private static void AddPopupOption(RectTransform content, int index, string text, UnityAction onSelect)
    {
        var go = new GameObject("Opt");
        go.transform.SetParent(content, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -index * PopupOptionHeight);
        rt.sizeDelta = new Vector2(0f, PopupOptionHeight);
        var img = go.AddComponent<Image>();
        img.color = new Color(0.25f, 0.25f, 0.32f, 1f);
        var btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        var txtGO = new GameObject("Lbl");
        txtGO.transform.SetParent(go.transform, false);
        var tRT = txtGO.AddComponent<RectTransform>();
        tRT.anchorMin = Vector2.zero;
        tRT.anchorMax = Vector2.one;
        tRT.sizeDelta = Vector2.zero;
        var txt = txtGO.AddComponent<TextMeshProUGUI>();
        txt.text = text;
        txt.fontSize = 20;
        txt.color = Color.white;
        txt.alignment = TextAlignmentOptions.Center;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        btn.onClick.AddListener(onSelect);
    }

    // Adjust popup height del popup al número de opciones, con tope para no desbordar
    private static void AdjustPopupHeight(GameObject popup, RectTransform content, float optionHeight)
    {
        if (popup == null || content == null) return;
        RectTransform popupRT = popup.GetComponent<RectTransform>();
        if (popupRT == null) return;

        // A plain cap is enough now that the panel scrolls: a popup that opens
        // past the bottom of the viewport is reached by scrolling to it, and the
        // popup has a ScrollRect of its own for the options beyond the cap.
        float totalHeight = Mathf.Min(content.childCount * optionHeight, PopupMaxHeight);
        popupRT.sizeDelta = new Vector2(popupRT.sizeDelta.x, totalHeight);
    }

    // ---------------------- POPUPS Y CONTROL DE ESTADO ----------------------

    private void ClosePopups()
    {
        if (targetPopup != null) targetPopup.SetActive(false);
        if (methodPopup != null) methodPopup.SetActive(false);
        if (imputationModePopup != null) imputationModePopup.SetActive(false);
        if (imputationMethodPopup != null) imputationMethodPopup.SetActive(false);
        if (impColumnPopup != null) impColumnPopup.SetActive(false);
        if (impColumnMethodPopup != null) impColumnMethodPopup.SetActive(false);
    }

    private void HideImbalanceAndImputation()
    {
        if (methodPopup != null) methodPopup.SetActive(false);
        if (imputationModePopup != null) imputationModePopup.SetActive(false);
        if (imputationMethodPopup != null) imputationMethodPopup.SetActive(false);
        if (impColumnPopup != null) impColumnPopup.SetActive(false);
        if (impColumnMethodPopup != null) impColumnMethodPopup.SetActive(false);
        if (methodDropdownGO != null) methodDropdownGO.SetActive(false);
        if (imputationModeDropdownGO != null) imputationModeDropdownGO.SetActive(false);
        if (imputationMethodDropdownGO != null) imputationMethodDropdownGO.SetActive(false);
        if (imputationColumnDropdownGO != null) imputationColumnDropdownGO.SetActive(false);
        if (impColMethodBtnGO != null) impColMethodBtnGO.SetActive(false);
        if (imbalanceSectionLabel != null) imbalanceSectionLabel.gameObject.SetActive(false);
        if (imputationSectionLabel != null) imputationSectionLabel.gameObject.SetActive(false);
    }

    private void ShowImbalanceAndImputation()
    {
        // Bailing out while a file is processing used to hide this section
        // permanently: nothing re-ran the method once processing finished, so a
        // ReturnToFileMenu that landed mid-reprocess lost the controls for good.
        // The request is remembered instead, and replayed when processing ends.
        if (isProcessing) { preprocessPanelPending = true; return; }
        preprocessPanelPending = false;
        if (imbalanceSectionLabel != null) imbalanceSectionLabel.gameObject.SetActive(true);
        if (imputationSectionLabel != null) imputationSectionLabel.gameObject.SetActive(true);
        if (methodDropdownGO != null) methodDropdownGO.SetActive(true);
        if (imputationModeDropdownGO != null) imputationModeDropdownGO.SetActive(true);
        if (imputationMethodDropdownGO != null) imputationMethodDropdownGO.SetActive(true);
        if (imputationColumnDropdownGO != null) imputationColumnDropdownGO.SetActive(true);
        if (impColMethodBtnGO != null) impColMethodBtnGO.SetActive(true);
    }

    private string GetImputationModeName()
    {
        switch (dataProcessor.defaultImputationMethod)
        {
            case ImputationMethod.SoloRandomForest: return "Predictive";
            case ImputationMethod.HeuristicaAutomatica: return "Automatic";
            default: return "Simple";
        }
    }

    private string GetImputationMethodName()
    {
        switch (dataProcessor.defaultImputationMethod)
        {
            case ImputationMethod.SoloMedia: return "Mean";
            case ImputationMethod.SoloMediana: return "Median";
            case ImputationMethod.SoloRandomForest: return "Random Forest";
            case ImputationMethod.EliminarFilas: return "Delete rows";
            case ImputationMethod.HeuristicaAutomatica: default: return "Automatic";
        }
    }

    private string GetCurrentColumnMethodName(string columnName)
    {
        if (string.IsNullOrEmpty(columnName)) return "Automatic";
        return dataProcessor.GetEffectiveImputationMethod(columnName) switch
        {
            ImputationMethod.SoloMedia => "Mean",
            ImputationMethod.SoloMediana => "Median",
            ImputationMethod.SoloRandomForest => "Random Forest",
            ImputationMethod.EliminarFilas => "Delete rows",
            _ => "Automatic",
        };
    }

    /// <summary>
    /// Single place that changes which column the per-column imputation controls
    /// act on, so the label is a rendering of the state instead of being the state.
    /// </summary>
    private void SelectImputationColumn(string col)
    {
        selectedImputationColumn = col ?? "";
        if (imputationColumnLabel != null)
            imputationColumnLabel.text = "Column: " +
                (selectedImputationColumn.Length > 0 ? selectedImputationColumn : "—");
        if (imputationColumnMethodLabel != null)
            imputationColumnMethodLabel.text = "Method: " + GetCurrentColumnMethodName(selectedImputationColumn);
    }

    private void ToggleImputationColumnPopup()
    {
        bool open = impColumnPopup != null && !impColumnPopup.activeSelf;
        ClosePopups();
        if (open && impColumnPopup != null)
        {
            impColumnPopup.SetActive(true);
            impColumnPopup.transform.SetAsLastSibling();
        }
    }

    private void ToggleImputationColumnMethodPopup()
    {
        bool open = impColumnMethodPopup != null && !impColumnMethodPopup.activeSelf;
        ClosePopups();
        if (open && impColumnMethodPopup != null)
        {
            impColumnMethodPopup.SetActive(true);
            impColumnMethodPopup.transform.SetAsLastSibling();
        }
    }

    private void ToggleImputationModePopup()
    {
        bool open = imputationModePopup != null && !imputationModePopup.activeSelf;
        ClosePopups();
        if (open && imputationModePopup != null)
        {
            imputationModePopup.SetActive(true);
            imputationModePopup.transform.SetAsLastSibling();
        }
    }

    private void ToggleImputationMethodPopup()
    {
        bool open = imputationMethodPopup != null && !imputationMethodPopup.activeSelf;
        ClosePopups();
        if (open && imputationMethodPopup != null)
        {
            imputationMethodPopup.SetActive(true);
            imputationMethodPopup.transform.SetAsLastSibling();
        }
    }

    // Index into the imputationModes array built in BuildPreprocessPanel.
    private void ApplyImputationMode(int mode)
    {
        switch (mode)
        {
            case 0: dataProcessor.defaultImputationMethod = ImputationMethod.HeuristicaAutomatica; break;
            case 2: dataProcessor.defaultImputationMethod = ImputationMethod.SoloRandomForest; break;
            default: dataProcessor.defaultImputationMethod = ImputationMethod.SoloMedia; break;
        }

        RefreshImputationMethodOptions();
        EnforceColumnOverridesConsistency();
        RefreshImputationColumnMethodOptions();

        if (imputationMethodLabel != null)
            imputationMethodLabel.text = "Method: " + GetImputationMethodName();
        if (imputationColumnMethodLabel != null)
            imputationColumnMethodLabel.text = "Method: " + GetCurrentColumnMethodName(selectedImputationColumn);

        RequestReprocess();
    }

    private void RefreshImputationMethodOptions()
    {
        if (imputationMethodPopupContent == null) return;

        ClearPopupOptions(imputationMethodPopupContent);

        bool predictive = dataProcessor.defaultImputationMethod == ImputationMethod.SoloRandomForest;
        bool automatic = dataProcessor.defaultImputationMethod == ImputationMethod.HeuristicaAutomatica;

        if (automatic)
        {
            // Nothing to choose: the heuristic decides per column.
            AddPopupOption(imputationMethodPopupContent, 0, "Automatic", () =>
            {
                dataProcessor.defaultImputationMethod = ImputationMethod.HeuristicaAutomatica;
                imputationMethodLabel.text = "Method: Automatic";
                imputationModeLabel.text = "Imputation type: Automatic";
                ToggleImputationMethodPopup();
                RequestReprocess();
            });
            imputationMethodPopupContent.sizeDelta = new Vector2(0f, PopupOptionHeight);
            AdjustPopupHeight(imputationMethodPopup, imputationMethodPopupContent, PopupOptionHeight);
        }
        else if (!predictive)
        {
            string[] simpleMethods = { "Mean", "Median", "Delete rows" };

            for (int i = 0; i < simpleMethods.Length; i++)
            {
                int idx = i;
                AddPopupOption(imputationMethodPopupContent, idx, simpleMethods[idx], () =>
                {
                    switch (idx)
                    {
                        case 0: dataProcessor.defaultImputationMethod = ImputationMethod.SoloMedia; break;
                        case 1: dataProcessor.defaultImputationMethod = ImputationMethod.SoloMediana; break;
                        case 2: dataProcessor.defaultImputationMethod = ImputationMethod.EliminarFilas; break;
                    }

                    imputationMethodLabel.text = "Method: " + GetImputationMethodName();
                    imputationModeLabel.text = "Imputation type: Simple";
                    ToggleImputationMethodPopup();
                    RequestReprocess();
                });
            }

            imputationMethodPopupContent.sizeDelta = new Vector2(0f, simpleMethods.Length * PopupOptionHeight);
            AdjustPopupHeight(imputationMethodPopup, imputationMethodPopupContent, PopupOptionHeight);
        }
        else
        {
            AddPopupOption(imputationMethodPopupContent, 0, "Random Forest", () =>
            {
                dataProcessor.defaultImputationMethod = ImputationMethod.SoloRandomForest;
                imputationMethodLabel.text = "Method: Random Forest";
                imputationModeLabel.text = "Imputation type: Predictive";
                ToggleImputationMethodPopup();
                RequestReprocess();
            });

            imputationMethodPopupContent.sizeDelta = new Vector2(0f, PopupOptionHeight);
            AdjustPopupHeight(imputationMethodPopup, imputationMethodPopupContent, PopupOptionHeight);
        }
    }

    private void ToggleTargetPopup()
    {
        if (isProcessing) return;
        if (dataProcessor.Columns.Count == 0) return;
        bool open = targetPopup != null && !targetPopup.activeSelf;
        ClosePopups();
        if (open && targetPopup != null)
        {
            targetPopup.SetActive(true);
            targetPopup.transform.SetAsLastSibling();
        }
    }

    private void ToggleMethodPopup()
    {
        bool open = methodPopup != null && !methodPopup.activeSelf;
        ClosePopups();
        if (open && methodPopup != null)
        {
            methodPopup.SetActive(true);
            methodPopup.transform.SetAsLastSibling();
        }
    }

    private void SelectTargetColumn(string col)
    {
        dataProcessor.targetColumn = col ?? "";
        targetColumnLabel.text = string.IsNullOrEmpty(col) ? "Target column: — none —" : "Target column: " + col;
        ClosePopups();
        RequestReprocess();
    }

    private void RefreshTargetOptions()
    {
        if (targetPopupContent == null || dataProcessor == null || isProcessing) return;
        ClearPopupOptions(targetPopupContent);

        int index = 0;
        AddPopupOption(targetPopupContent, index++, "— none —", () => SelectTargetColumn(""));
        foreach (string c in dataProcessor.Columns)
            AddPopupOption(targetPopupContent, index++, c, () => SelectTargetColumn(c));

        targetPopupContent.sizeDelta = new Vector2(0f, index * PopupOptionHeight);
        AdjustPopupHeight(targetPopup, targetPopupContent, PopupOptionHeight);

        if (targetDropdownBtn != null)
        {
            targetDropdownBtn.interactable = dataProcessor.Columns.Count > 0;
            if (dataProcessor.Columns.Count > 0 && targetColumnLabel != null &&
                targetColumnLabel.text == "Target column: load file")
            {
                targetColumnLabel.text = "Target column: — none —";
            }
        }
    }

    private void RefreshImputationColumnOptions()
    {
        if (imputationColumnPopupContent == null || dataProcessor == null || isProcessing) return;
        ClearPopupOptions(imputationColumnPopupContent);

        if (dataProcessor.Columns.Count > 0)
        {
            for (int i = 0; i < dataProcessor.Columns.Count; i++)
            {
                int idx = i;
                string col = dataProcessor.Columns[i];
                AddPopupOption(imputationColumnPopupContent, idx, col, () =>
                {
                    SelectImputationColumn(col);
                    ToggleImputationColumnPopup();
                });
            }
        }

        imputationColumnPopupContent.sizeDelta = new Vector2(0f, Mathf.Max(dataProcessor.Columns.Count * PopupOptionHeight, PopupOptionHeight));
        AdjustPopupHeight(impColumnPopup, imputationColumnPopupContent, PopupOptionHeight);

        // Keep the selection pointing at a column that still exists after a reload.
        if (string.IsNullOrEmpty(selectedImputationColumn) ||
            !dataProcessor.Columns.Contains(selectedImputationColumn))
        {
            SelectImputationColumn(dataProcessor.Columns.Count > 0 ? dataProcessor.Columns[0] : "");
        }
        else
        {
            SelectImputationColumn(selectedImputationColumn);
        }
        RefreshImputationColumnMethodOptions();
    }

    private void EnforceColumnOverridesConsistency()
    {
        if (dataProcessor == null) return;
        var allowed = new HashSet<ImputationMethod>(GetAllowedColumnMethods().methods);
        var toReset = new List<string>();
        foreach (var ov in dataProcessor.imputationOverrides)
            if (!allowed.Contains(ov.method)) toReset.Add(ov.columnName);
        foreach (string col in toReset)
            dataProcessor.ClearImputationOverride(col);
    }

    private (string[] names, ImputationMethod[] methods) GetAllowedColumnMethods()
    {
        if (dataProcessor == null) return (new[] { "Automatic", "Mean", "Median", "Random Forest", "Delete rows" },
            new[] { ImputationMethod.HeuristicaAutomatica, ImputationMethod.SoloMedia, ImputationMethod.SoloMediana, ImputationMethod.SoloRandomForest, ImputationMethod.EliminarFilas });
        bool isPredictive = dataProcessor.defaultImputationMethod == ImputationMethod.SoloRandomForest;
        bool isSimple = dataProcessor.defaultImputationMethod == ImputationMethod.SoloMedia ||
                        dataProcessor.defaultImputationMethod == ImputationMethod.SoloMediana ||
                        dataProcessor.defaultImputationMethod == ImputationMethod.EliminarFilas;
        if (isPredictive)
            return (new[] { "Automatic", "Random Forest", "Delete rows" },
                    new[] { ImputationMethod.HeuristicaAutomatica, ImputationMethod.SoloRandomForest, ImputationMethod.EliminarFilas });
        if (isSimple)
            return (new[] { "Automatic", "Mean", "Median", "Delete rows" },
                    new[] { ImputationMethod.HeuristicaAutomatica, ImputationMethod.SoloMedia, ImputationMethod.SoloMediana, ImputationMethod.EliminarFilas });
        return (new[] { "Automatic", "Mean", "Median", "Random Forest", "Delete rows" },
                new[] { ImputationMethod.HeuristicaAutomatica, ImputationMethod.SoloMedia, ImputationMethod.SoloMediana, ImputationMethod.SoloRandomForest, ImputationMethod.EliminarFilas });
    }

    private void RefreshImputationColumnMethodOptions()
    {
        if (impColumnMethodPopupContent == null || dataProcessor == null) return;
        ClearPopupOptions(impColumnMethodPopupContent);

        var allowed = GetAllowedColumnMethods();
        string[] names = allowed.names;
        ImputationMethod[] methods = allowed.methods;
        for (int i = 0; i < names.Length; i++)
        {
            int idx = i;
            AddPopupOption(impColumnMethodPopupContent, idx, names[idx], () =>
            {
                string col = selectedImputationColumn;
                if (string.IsNullOrEmpty(col)) { ToggleImputationColumnMethodPopup(); return; }
                if (methods[idx] == ImputationMethod.HeuristicaAutomatica)
                    dataProcessor.ClearImputationOverride(col);
                else
                    dataProcessor.SetImputationMethod(col, methods[idx]);
                imputationColumnMethodLabel.text = "Method: " + names[idx];
                ToggleImputationColumnMethodPopup();
                RequestReprocess();
            });
        }
        impColumnMethodPopupContent.sizeDelta = new Vector2(0f, names.Length * PopupOptionHeight);
        AdjustPopupHeight(impColumnMethodPopup, impColumnMethodPopupContent, PopupOptionHeight);
    }

    bool PickAndProcessFile()
    {
        if (dataProcessor == null)
        {
            Debug.LogError("DataProcessor not assigned. Drag it to the 'Data Processor' field in the Inspector.");
            if (loadedFileText != null) loadedFileText.text = "ERROR: DataProcessor not assigned";
            return false;
        }

        if (!FilePicker.TryPickDataFile(out string path))
        {
            Debug.Log("[Main_Menu] picker canceled.");
            if (loadedFileText != null) loadedFileText.text = "SELECTION CANCELED";
            return false;
        }

        if (!File.Exists(path))
        {
            Debug.LogError("File does not exist: " + path);
            if (loadedFileText != null) loadedFileText.text = "ERROR: does not exist: " + path;
            return false;
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".csv" && ext != ".json")
        {
            Debug.LogError("Unsupported extension: " + ext + " (.csv and .json are supported)");
            if (loadedFileText != null) loadedFileText.text = "ERROR: unsupported extension: " + ext;
            return false;
        }

        string content;
        try { content = File.ReadAllText(path); }
        catch (Exception e)
        {
            Debug.LogError("ReadAllText failed: " + e.Message);
            if (loadedFileText != null) loadedFileText.text = "ERROR reading file: " + e.Message;
            return false;
        }
        if (isProcessing) return false;
        ProcessDataAsync(content, ext, path, Path.GetFileName(path), false);
        return true;
    }

    private async void ProcessDataAsync(string content, string ext, string path, string fileName, bool switchMenus)
    {
        if (dataProcessor == null || isProcessing) return;
        isProcessing = true;
        SetLoading(true);
        // Lock the preprocessing controls while the pipeline runs, exactly as
        // ReprocessAsync does. Without this the first load left Normalize, One-Hot
        // and the Random Forest sliders live, and moving one of them scheduled a
        // reprocess against a DataProcessor another thread was still writing to.
        UpdatePreprocessLockState();
        // ProcessData fires OnDataProcessed, whose subscribers touch Unity objects,
        // so detach them while on the background thread and run them here on the main thread.
        dataProcessor.OnDataProcessed -= RefreshTargetOptions;
        dataProcessor.OnDataProcessed -= RefreshImputationColumnOptions;
        try
        {
            await Task.Run(() => dataProcessor.ProcessData(content, ext, path));
        }
        catch (Exception e)
        {
            Debug.LogError("ProcessData failed: " + e.Message);
            if (loadedFileText != null) loadedFileText.text = "ERROR processing file: " + e.Message;
            dataProcessor.OnDataProcessed += RefreshTargetOptions;
            dataProcessor.OnDataProcessed += RefreshImputationColumnOptions;
            SetLoading(false);
            isProcessing = false;
            return;
        }
        dataProcessor.OnDataProcessed += RefreshTargetOptions;
        dataProcessor.OnDataProcessed += RefreshImputationColumnOptions;
        isProcessing = false;
        RefreshTargetOptions();
        RefreshImputationColumnOptions();
        UpdatePreprocessLockState();
        if (loadedFileText != null)
            loadedFileText.text = FileSummaryText(fileName);
        if (switchMenus)
        {
            if (mainMenu != null) mainMenu.SetActive(false);
            if (fileMenu != null) fileMenu.SetActive(true);
        }
        SetLoading(false);
    }

    private void SetLoading(bool visible)
    {
        if (loadingIndicator == null) loadingIndicator = BuildLoadingIndicator();
        if (loadingIndicator != null && loadingIndicator.activeSelf != visible)
            loadingIndicator.SetActive(visible);
    }

    private GameObject BuildLoadingIndicator()
    {
        Transform parent = canvas != null ? canvas.transform : (mainMenu != null ? mainMenu.transform : transform);
        var go = new GameObject("LoadingIndicator");
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;
        rt.anchoredPosition = Vector2.zero;
        var img = go.AddComponent<UnityEngine.UI.Image>();
        img.color = new Color(0f, 0f, 0f, 0.7f);
        var txtGO = new GameObject("Text");
        txtGO.transform.SetParent(go.transform, false);
        var txtRT = txtGO.AddComponent<RectTransform>();
        txtRT.anchorMin = new Vector2(0.5f, 0.5f);
        txtRT.anchorMax = new Vector2(0.5f, 0.5f);
        txtRT.pivot = new Vector2(0.5f, 0.5f);
        txtRT.sizeDelta = new Vector2(600f, 80f);
        txtRT.anchoredPosition = Vector2.zero;
        var txt = txtGO.AddComponent<TextMeshProUGUI>();
        txt.text = "Processing data...";
        txt.fontSize = 34;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        go.SetActive(false);
        return go;
    }
}