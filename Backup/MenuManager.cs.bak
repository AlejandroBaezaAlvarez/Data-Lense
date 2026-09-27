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

    private GameObject loadingIndicator;
    private bool isProcessing;
    public static bool AnyPromptOpen = false;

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
    private GameObject impColumnPopup;
    private RectTransform imputationColumnPopupContent;
    private RectTransform impColumnMethodPopupContent;
    private TextMeshProUGUI imputationColumnMethodLabel;
    private GameObject impColumnMethodPopup;
    private GameObject impColMethodBtnGO;
    private TextMeshProUGUI imbalanceSectionLabel;
    private TextMeshProUGUI imputationSectionLabel;
    private GameObject preprocessCanvas;

    void Start()
    {
        NeutralizeVuforiaInStandalone();
        ApplyInitialStates();
        PlaceLoadedFileTextOnTop();
        BuildPreprocessPanel();
        if (preprocessCanvas != null)
        {
            preprocessCanvas.SetActive(false);
            StartCoroutine(ShowPreprocessPanelAfterDelay(3.0f));
        }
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
        if (preprocessCanvas != null && (vuforiaStuff == null || !vuforiaStuff.activeInHierarchy))
        {
            preprocessCanvas.SetActive(true);
        }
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

    void Awake()
    {
        if (decisionTreeVisualizer == null) decisionTreeVisualizer = FindAnyObjectByType<DecisionTreeVisualizer>();
        if (sankeyVisualizer == null) sankeyVisualizer = FindAnyObjectByType<SankeyVisualizer>();
        if (outlierVisualizer != null) outlierVisualizer.onCancel = ReturnToFileMenu;
        if (correlationVisualizer != null) correlationVisualizer.onCancel = ReturnToFileMenu;
        if (trendVisualizer != null) trendVisualizer.onCancel = ReturnToFileMenu;
        if (distributionVisualizer != null) distributionVisualizer.onCancel = ReturnToFileMenu;
        if (jointDistributionVisualizer != null) jointDistributionVisualizer.onCancel = ReturnToFileMenu;
        if (kMeansClusteringVisualizer != null) kMeansClusteringVisualizer.onCancel = ReturnToFileMenu;
        if (kpiVisualizer != null) kpiVisualizer.onCancel = ReturnToFileMenu;
        if (dataQualityVisualizer != null) dataQualityVisualizer.onCancel = ReturnToFileMenu;
        if (predictiveVisualizer != null) predictiveVisualizer.onCancel = ReturnToFileMenu;
        if (correlationNetworkVisualizer != null) correlationNetworkVisualizer.onCancel = ReturnToFileMenu;
        if (surfacePlotVisualizer != null) surfacePlotVisualizer.onCancel = ReturnToFileMenu;
        if (decisionTreeVisualizer != null) decisionTreeVisualizer.onCancel = ReturnToFileMenu;
        if (sankeyVisualizer != null) sankeyVisualizer.onCancel = ReturnToFileMenu;
    }

    void Update()
    {
        if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;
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

    public void EnterAR()
    {
        HideImbalanceAndImputation();
        if (preprocessCanvas != null) preprocessCanvas.SetActive(false);
        StartCoroutine(ActivateARWithAuth());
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
            ReturnToFileMenu();
            yield break;
        }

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

    private void ClearAllVisualizers()
    {
        AnyPromptOpen = false;
        if (outlierVisualizer != null)
        {
            outlierVisualizer.isActiveViz = false;
            outlierVisualizer.ClosePrompt();
            outlierVisualizer.Clear();
            outlierVisualizer.ResetSelection();
        }
        if (distributionVisualizer != null)
        {
            distributionVisualizer.isActiveViz = false;
            distributionVisualizer.ClosePrompt();
            distributionVisualizer.Clear();
            distributionVisualizer.ResetSelection();
        }
        if (jointDistributionVisualizer != null)
        {
            jointDistributionVisualizer.isActiveViz = false;
            jointDistributionVisualizer.ClosePrompt();
            jointDistributionVisualizer.Clear();
            jointDistributionVisualizer.ResetSelection();
        }
        if (kMeansClusteringVisualizer != null)
        {
            kMeansClusteringVisualizer.isActiveViz = false;
            kMeansClusteringVisualizer.ClosePrompt();
            kMeansClusteringVisualizer.Clear();
            kMeansClusteringVisualizer.ResetSelection();
        }
        if (correlationVisualizer != null)
        {
            correlationVisualizer.isActiveViz = false;
            correlationVisualizer.ClosePrompt();
            correlationVisualizer.Clear();
            correlationVisualizer.ResetSelection();
        }
        if (trendVisualizer != null)
        {
            trendVisualizer.isActiveViz = false;
            trendVisualizer.ClosePrompt();
            trendVisualizer.Clear();
            trendVisualizer.ResetSelection();
        }
        if (kpiVisualizer != null)
        {
            kpiVisualizer.isActiveViz = false;
            kpiVisualizer.ClosePrompt();
            kpiVisualizer.Clear();
            kpiVisualizer.ResetSelection();
        }
        if (dataQualityVisualizer != null)
        {
            dataQualityVisualizer.Clear();
        }
        if (predictiveVisualizer != null)
        {
            predictiveVisualizer.isActiveViz = false;
            predictiveVisualizer.ClosePrompt();
            predictiveVisualizer.Clear();
            predictiveVisualizer.ResetSelection();
        }
        if (correlationNetworkVisualizer != null)
        {
            correlationNetworkVisualizer.isActiveViz = false;
            correlationNetworkVisualizer.ClosePrompt();
            correlationNetworkVisualizer.Clear();
            correlationNetworkVisualizer.ResetSelection();
        }
        if (surfacePlotVisualizer != null)
        {
            surfacePlotVisualizer.isActiveViz = false;
            surfacePlotVisualizer.ClosePrompt();
            surfacePlotVisualizer.Clear();
            surfacePlotVisualizer.ResetSelection();
        }
        if (decisionTreeVisualizer != null)
        {
            decisionTreeVisualizer.isActiveViz = false;
            decisionTreeVisualizer.ClosePrompt();
            decisionTreeVisualizer.Clear();
            decisionTreeVisualizer.ResetSelection();
        }
        if (sankeyVisualizer != null)
        {
            sankeyVisualizer.isActiveViz = false;
            sankeyVisualizer.ClosePrompt();
            sankeyVisualizer.Clear();
            sankeyVisualizer.ResetSelection();
        }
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
        ClearAllVisualizers();
        foreach (var o in FindObjectsByType<VisualizacionOrbit>(FindObjectsSortMode.None)) o.ResetZoom();
        if (mainMenu != null) mainMenu.SetActive(false);
        if (fileMenu != null) fileMenu.SetActive(true);
        if (standardCamera != null) standardCamera.SetActive(true);
        if (canvas != null) canvas.SetActive(true);
        if (vuforiaStuff != null) vuforiaStuff.SetActive(false);
    }

    void OnDestroy()
    {
        if (decisionTreeVisualizer != null) { decisionTreeVisualizer.isActiveViz = false; decisionTreeVisualizer.ClosePrompt(); decisionTreeVisualizer.Clear(); }
        if (sankeyVisualizer != null) { sankeyVisualizer.isActiveViz = false; sankeyVisualizer.ClosePrompt(); sankeyVisualizer.Clear(); }
    }

    private void ReturnToMainMenu()
    {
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
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;

        // Main panel
        var panelGO = new GameObject("PreprocessOptions");
        panelGO.transform.SetParent(canvasGO.transform, false);

        var panelRT = panelGO.AddComponent<RectTransform>();
        panelRT.anchorMin = new Vector2(1f, 1f);
        panelRT.anchorMax = new Vector2(1f, 1f);
        panelRT.pivot = new Vector2(1f, 1f);
        panelRT.anchoredPosition = new Vector2(0f, 0f);
        panelRT.sizeDelta = new Vector2(400f, 1090f);
        panelGO.transform.localScale = new Vector2(0.75f, 0.75f);

        var panelImg = panelGO.AddComponent<Image>();
        panelImg.color = new Color(0.12f, 0.12f, 0.17f, 0.96f);
        panelImg.raycastTarget = true;

        // Main title
        AddText(panelGO.transform, "DATA PREPROCESSING", 28,
            TextAlignmentOptions.Center, new Vector2(0.5f, 1f),
            new Vector2(0f, -28f), new Vector2(360f, 40f));

        // ============================================================
        // 1. TRANSFORMATIONS
        // ============================================================
        AddSectionLabel(panelGO.transform, "TRANSFORMATIONS", -105f);

        normToggle = AddToggle(
            panelGO.transform,
            "Normalize (z-score, unitless)",
            dataProcessor.normalizeData,
            -140f,
            v => { dataProcessor.normalizeData = v; dataProcessor.Reprocess(); });

        oneHotToggle = AddToggle(
            panelGO.transform,
            "One-Hot (one column per value)",
            dataProcessor.oneHotEncoding,
            -182f,
            v => { dataProcessor.oneHotEncoding = v; dataProcessor.Reprocess(); });

        // ============================================================
        // 2. RANDOM FOREST (IMPUTATION)
        // ============================================================
        AddSectionLabel(panelGO.transform, "RANDOM FOREST (IMPUTATION)", -235f);

        dataProcessor.rfNumTrees = Mathf.Clamp(dataProcessor.rfNumTrees, 5, 100);
        TextMeshProUGUI treesVal = null;
        rfNumTreesSlider = AddSlider(panelGO.transform, "RF Trees", 5, 100, dataProcessor.rfNumTrees, -275f,
            out treesVal, v =>
            {
                dataProcessor.rfNumTrees = Mathf.RoundToInt(v);
                treesVal.text = dataProcessor.rfNumTrees.ToString();
            });

        dataProcessor.rfMaxDepth = Mathf.Clamp(dataProcessor.rfMaxDepth, 2, 15);
        TextMeshProUGUI depthVal = null;
        rfMaxDepthSlider = AddSlider(panelGO.transform, "RF Depth", 2, 15, dataProcessor.rfMaxDepth, -320f,
            out depthVal, v =>
            {
                dataProcessor.rfMaxDepth = Mathf.RoundToInt(v);
                depthVal.text = dataProcessor.rfMaxDepth.ToString();
            });

        dataProcessor.rfMinLeaf = Mathf.Clamp(dataProcessor.rfMinLeaf, 1, 20);
        TextMeshProUGUI leafVal = null;
        rfMinLeafSlider = AddSlider(panelGO.transform, "RF Min Leaf", 1, 20, dataProcessor.rfMinLeaf, -365f,
            out leafVal, v =>
            {
                dataProcessor.rfMinLeaf = Mathf.RoundToInt(v);
                leafVal.text = dataProcessor.rfMinLeaf.ToString();
            });

        // ============================================================
        // 3. VARIABLE OBJETIVO
        // ============================================================
        AddSectionLabel(panelGO.transform, "TARGET VARIABLE", -445f);

        AddDropdownButton(
            panelGO.transform,
            -485f,
            "Target column: load file",
            out Button targetBtn,
            out targetColumnLabel);

        targetBtn.onClick.AddListener(ToggleTargetPopup);
        targetDropdownBtn = targetBtn;

        targetPopup = BuildPopup(
            panelGO.transform,
            -555f,
            out targetPopupContent);

        // ============================================================
        // 4. CLASS IMBALANCE
        // ============================================================
        imbalanceSectionLabel = AddSectionLabel(panelGO.transform, "CLASS IMBALANCE", -565f);

        string[] methodNames =
        {
            "None",
            "Undersampling",
            "Oversampling",
            "SMOTE",
            "Class weights"
        };

        AddDropdownButton(
            panelGO.transform,
            -605f,
            "Imbalance: " + methodNames[(int)dataProcessor.imbalanceMethod],
            out Button methodBtn,
            out methodLabel);

        methodDropdownGO = methodBtn.gameObject;
        methodBtn.onClick.AddListener(ToggleMethodPopup);

        methodPopup = BuildPopup(
            panelGO.transform,
            -675f,
            out methodPopupContent);

        for (int i = 0; i < methodNames.Length; i++)
        {
            int idx = i;
            AddPopupOption(methodPopupContent, idx, methodNames[idx], () =>
            {
                dataProcessor.imbalanceMethod = (ImbalanceHandling)idx;
                methodLabel.text = "Imbalance: " + methodNames[idx];
                ToggleMethodPopup();
                dataProcessor.Reprocess();
            });
        }
        methodPopupContent.sizeDelta = new Vector2(0f, methodNames.Length * 40f);
        AdjustPopupHeight(methodPopup, methodPopupContent, 40f);

        // ============================================================
        // 5. IMPUTATION
        // ============================================================
        imputationSectionLabel = AddSectionLabel(panelGO.transform, "MISSING VALUE IMPUTATION", -685f);

        // "Imputation type" popup
        AddDropdownButton(
            panelGO.transform,
            -735f,
            "Imputation type: " + GetImputationModeName(),
            out Button imputationModeBtn,
            out imputationModeLabel);

        imputationModeDropdownGO = imputationModeBtn.gameObject;
        imputationModeBtn.onClick.AddListener(ToggleImputationModePopup);

        imputationModePopup = BuildPopup(
            panelGO.transform,
            -805f,
            out imputationModePopupContent);

        string[] imputationModes = { "Simple", "Predictive" };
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
        imputationModePopupContent.sizeDelta = new Vector2(0f, imputationModes.Length * 40f);
        AdjustPopupHeight(imputationModePopup, imputationModePopupContent, 40f);

        // "Method" popup
        AddDropdownButton(
            panelGO.transform,
            -815f,
            "Method: " + GetImputationMethodName(),
            out Button imputationMethodBtn,
            out imputationMethodLabel);

        imputationMethodDropdownGO = imputationMethodBtn.gameObject;
        imputationMethodBtn.onClick.AddListener(ToggleImputationMethodPopup);

        imputationMethodPopup = BuildPopup(
            panelGO.transform,
            -885f,
            out imputationMethodPopupContent);

        RefreshImputationMethodOptions(); // this method already adjusts height internally

// ============================================================
        // 6. PER-COLUMN IMPUTATION
        // ============================================================
        var impColumnSectionLabel = AddSectionLabel(panelGO.transform, "PER-COLUMN IMPUTATION", -890f);

        AddDropdownButton(
            panelGO.transform,
            -930f,
            "Column: " + (dataProcessor.Columns.Count > 0 ? dataProcessor.Columns[0] : "—"),
            out Button impColumnBtn,
            out imputationColumnLabel);

        imputationColumnDropdownGO = impColumnBtn.gameObject;
        impColumnBtn.onClick.AddListener(ToggleImputationColumnPopup);

        impColumnPopup = BuildPopup(
            panelGO.transform,
            -1000f,
            out imputationColumnPopupContent);

        if (dataProcessor.Columns.Count > 0)
        {
            for (int i = 0; i < dataProcessor.Columns.Count; i++)
            {
                int idx = i;
                string col = dataProcessor.Columns[i];
                AddPopupOption(imputationColumnPopupContent, idx, col, () =>
                {
                    imputationColumnLabel.text = "Column: " + col;
                    imputationColumnMethodLabel.text = "Method: " + GetCurrentColumnMethodName(col);
                    ToggleImputationColumnPopup();
                });
            }
        }
        imputationColumnPopupContent.sizeDelta = new Vector2(0f, Mathf.Max(dataProcessor.Columns.Count * 40f, 40f));
        AdjustPopupHeight(impColumnPopup, imputationColumnPopupContent, 40f);

        AddDropdownButton(
            panelGO.transform,
            -1010f,
            "Method: " + GetCurrentColumnMethodName(
                imputationColumnLabel.text.Replace("Column: ", "").Trim()),
            out Button impColMethodBtn,
            out imputationColumnMethodLabel);

        impColMethodBtn.onClick.AddListener(ToggleImputationColumnMethodPopup);
        impColMethodBtnGO = impColMethodBtn.gameObject;

        impColumnMethodPopup = BuildPopup(
            panelGO.transform,
            -1080f,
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

    private static TextMeshProUGUI AddSectionLabel(Transform parent, string text, float y)
    {
        return AddText(
            parent,
            text,
            22,
            TextAlignmentOptions.Left,
            new Vector2(0.5f, 1f),
            new Vector2(0f, y),
            new Vector2(360f, 32f));
    }

    private static Toggle AddToggle(Transform parent, string label, bool initial, float y, UnityAction<bool> onChanged)
    {
        var row = new GameObject("Row");
        row.transform.SetParent(parent, false);
        var rrt = row.AddComponent<RectTransform>();
        rrt.anchorMin = new Vector2(0.5f, 1f);
        rrt.anchorMax = new Vector2(0.5f, 1f);
        rrt.pivot = new Vector2(0.5f, 1f);
        rrt.anchoredPosition = new Vector2(0f, y);
        rrt.sizeDelta = new Vector2(360f, 50f);

        var tgGO = new GameObject("Toggle");
        tgGO.transform.SetParent(row.transform, false);
        var tgRT = tgGO.AddComponent<RectTransform>();
        tgRT.anchorMin = new Vector2(0f, 0.5f);
        tgRT.anchorMax = new Vector2(0f, 0.5f);
        tgRT.pivot = new Vector2(0f, 0.5f);
        tgRT.anchoredPosition = new Vector2(16f, 0f);
        tgRT.sizeDelta = new Vector2(32f, 32f);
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

        AddText(row.transform, label, 20, TextAlignmentOptions.Left,
            new Vector2(0f, 0.5f), new Vector2(56f, 0f), new Vector2(280f, 40f));

        return toggle;
    }

    private static Slider AddSlider(Transform parent, string label, int min, int max, int initial, float y,
        out TextMeshProUGUI valueLabel, UnityAction<float> onChanged)
    {
        var row = new GameObject("Row");
        row.transform.SetParent(parent, false);
        var rrt = row.AddComponent<RectTransform>();
        rrt.anchorMin = new Vector2(0.5f, 1f);
        rrt.anchorMax = new Vector2(0.5f, 1f);
        rrt.pivot = new Vector2(0.5f, 1f);
        rrt.anchoredPosition = new Vector2(0f, y);
        rrt.sizeDelta = new Vector2(360f, 44f);

        AddText(row.transform, label, 18, TextAlignmentOptions.Left,
            new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(140f, 36f));

        var sliderGO = new GameObject("Slider");
        sliderGO.transform.SetParent(row.transform, false);
        var sRT = sliderGO.AddComponent<RectTransform>();
        sRT.anchorMin = new Vector2(0f, 0.5f);
        sRT.anchorMax = new Vector2(0f, 0.5f);
        sRT.pivot = new Vector2(0f, 0.5f);
        sRT.anchoredPosition = new Vector2(162f, 0f);
        sRT.sizeDelta = new Vector2(130f, 24f);

        // Pista extra fina: fondo oscuro de 3px centrado (el Slider no la toca).
        var bgGO = new GameObject("Background");
        bgGO.transform.SetParent(sliderGO.transform, false);
        var bgRT = bgGO.AddComponent<RectTransform>();
        bgRT.anchorMin = new Vector2(0f, 0.5f);
        bgRT.anchorMax = new Vector2(1f, 0.5f);
        bgRT.sizeDelta = new Vector2(0f, 3f);
        bgRT.anchoredPosition = Vector2.zero;
        var bg = bgGO.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.05f, 0.08f, 1f);

        // Relleno fino con imagen "Filled": el Slider usa fillAmount y no deforma la pista.
        var fillGO = new GameObject("Fill");
        fillGO.transform.SetParent(sliderGO.transform, false);
        var fillRT = fillGO.AddComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0f, 0.5f);
        fillRT.anchorMax = new Vector2(1f, 0.5f);
        fillRT.sizeDelta = new Vector2(0f, 3f);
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
        hRT.sizeDelta = new Vector2(11f, 11f);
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

        valueLabel = AddText(row.transform, slider.value.ToString("0"), 20, TextAlignmentOptions.Center,
            new Vector2(0f, 0.5f), new Vector2(300f, 0f), new Vector2(44f, 40f));
        valueLabel.color = new Color(0.6f, 0.8f, 1f);

        return slider;
    }

    private void UpdatePreprocessLockState()
    {
        bool locked = dataProcessor != null && dataProcessor.HasData;
        if (normToggle != null) normToggle.interactable = !locked;
        if (oneHotToggle != null) oneHotToggle.interactable = !locked;
        if (rfNumTreesSlider != null) rfNumTreesSlider.interactable = !locked;
        if (rfMaxDepthSlider != null) rfMaxDepthSlider.interactable = !locked;
        if (rfMinLeafSlider != null) rfMinLeafSlider.interactable = !locked;
    }

    private static void AddDropdownButton(Transform parent, float y, string initialText, out Button btn, out TextMeshProUGUI label)
    {
        var row = new GameObject("DropRow");
        row.transform.SetParent(parent, false);
        var rrt = row.AddComponent<RectTransform>();
        rrt.anchorMin = new Vector2(0.5f, 1f);
        rrt.anchorMax = new Vector2(0.5f, 1f);
        rrt.pivot = new Vector2(0.5f, 1f);
        rrt.anchoredPosition = new Vector2(0f, y);
        rrt.sizeDelta = new Vector2(360f, 60f);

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
        txt.fontSize = 24;
        txt.color = Color.white;
        txt.alignment = TextAlignmentOptions.Center;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        label = txt;
    }

    private static GameObject BuildPopup(Transform parent, float topY, out RectTransform content)
    {
        var popup = new GameObject("Popup");
        popup.transform.SetParent(parent, false);
        var ppRT = popup.AddComponent<RectTransform>();
        ppRT.anchorMin = new Vector2(0.5f, 1f);
        ppRT.anchorMax = new Vector2(0.5f, 1f);
        ppRT.pivot = new Vector2(0.5f, 1f);
        ppRT.anchoredPosition = new Vector2(0f, topY);
        ppRT.sizeDelta = new Vector2(360f, 160f); // initial height, will be adjusted afterwards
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
        rt.anchoredPosition = new Vector2(0f, -index * 40f);
        rt.sizeDelta = new Vector2(0f, 40f);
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
        txt.fontSize = 22;
        txt.color = Color.white;
        txt.alignment = TextAlignmentOptions.Center;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        btn.onClick.AddListener(onSelect);
    }

    // Adjust popup height del popup al número de opciones, con tope para no desbordar
    private static void AdjustPopupHeight(GameObject popup, RectTransform content, float optionHeight)
    {
        if (popup == null || content == null) return;
        int childCount = content.childCount;
        float totalHeight = Mathf.Min(childCount * optionHeight, 200f);
        RectTransform popupRT = popup.GetComponent<RectTransform>();
        if (popupRT != null)
        {
            popupRT.sizeDelta = new Vector2(popupRT.sizeDelta.x, totalHeight);
        }
    }

    private static RectTransform CreateRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    private static void AnchorCenter(RectTransform rt, Vector2 size, Vector2 position)
    {
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = position;
    }

    private static void AssignDefaultFont(TMP_Text txt)
    {
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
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
        if (isProcessing) return;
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

    private void ApplyImputationMode(int mode)
    {
        dataProcessor.defaultImputationMethod =
            mode == 0 ? ImputationMethod.SoloMedia : ImputationMethod.SoloRandomForest;

        RefreshImputationMethodOptions();
        EnforceColumnOverridesConsistency();
        RefreshImputationColumnMethodOptions();

        if (imputationMethodLabel != null)
            imputationMethodLabel.text = "Method: " + GetImputationMethodName();
        if (imputationColumnMethodLabel != null && imputationColumnLabel != null)
        {
            string cur = imputationColumnLabel.text.Replace("Column: ", "").Trim();
            imputationColumnMethodLabel.text = "Method: " + GetCurrentColumnMethodName(cur);
        }

        dataProcessor.Reprocess();
    }

    private void RefreshImputationMethodOptions()
    {
        if (imputationMethodPopupContent == null) return;

        for (int c = imputationMethodPopupContent.childCount - 1; c >= 0; c--)
            DestroyImmediate(imputationMethodPopupContent.GetChild(c).gameObject);

        bool predictive = dataProcessor.defaultImputationMethod == ImputationMethod.SoloRandomForest;

        if (!predictive)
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
                    dataProcessor.Reprocess();
                });
            }

            imputationMethodPopupContent.sizeDelta = new Vector2(0f, simpleMethods.Length * 40f);
            AdjustPopupHeight(imputationMethodPopup, imputationMethodPopupContent, 40f);
        }
        else
        {
            AddPopupOption(imputationMethodPopupContent, 0, "Random Forest", () =>
            {
                dataProcessor.defaultImputationMethod = ImputationMethod.SoloRandomForest;
                imputationMethodLabel.text = "Method: Random Forest";
                imputationModeLabel.text = "Imputation type: Predictive";
                ToggleImputationMethodPopup();
                dataProcessor.Reprocess();
            });

            imputationMethodPopupContent.sizeDelta = new Vector2(0f, 40f);
            AdjustPopupHeight(imputationMethodPopup, imputationMethodPopupContent, 40f);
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
        dataProcessor.Reprocess();
    }

    private void RefreshTargetOptions()
    {
        if (targetPopupContent == null || dataProcessor == null || isProcessing) return;
        for (int c = targetPopupContent.childCount - 1; c >= 0; c--)
            DestroyImmediate(targetPopupContent.GetChild(c).gameObject);

        int index = 0;
        AddPopupOption(targetPopupContent, index++, "— none —", () => SelectTargetColumn(""));
        foreach (string c in dataProcessor.Columns)
            AddPopupOption(targetPopupContent, index++, c, () => SelectTargetColumn(c));

        targetPopupContent.sizeDelta = new Vector2(0f, index * 40f);
        AdjustPopupHeight(targetPopup, targetPopupContent, 40f);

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
        for (int c = imputationColumnPopupContent.childCount - 1; c >= 0; c--)
            DestroyImmediate(imputationColumnPopupContent.GetChild(c).gameObject);

        if (dataProcessor.Columns.Count > 0)
        {
            for (int i = 0; i < dataProcessor.Columns.Count; i++)
            {
                int idx = i;
                string col = dataProcessor.Columns[i];
                AddPopupOption(imputationColumnPopupContent, idx, col, () =>
                {
                    imputationColumnLabel.text = "Column: " + col;
                    imputationColumnMethodLabel.text = "Method: " + GetCurrentColumnMethodName(col);
                    ToggleImputationColumnPopup();
                });
            }
        }

        imputationColumnPopupContent.sizeDelta = new Vector2(0f, Mathf.Max(dataProcessor.Columns.Count * 40f, 40f));
        AdjustPopupHeight(impColumnPopup, imputationColumnPopupContent, 40f);

        if (imputationColumnLabel != null)
        {
            string cur = imputationColumnLabel.text.Replace("Column: ", "").Trim();
            if (string.IsNullOrEmpty(cur) || cur == "—" || !dataProcessor.Columns.Contains(cur))
                cur = dataProcessor.Columns.Count > 0 ? dataProcessor.Columns[0] : "—";
            imputationColumnLabel.text = "Column: " + cur;
            if (imputationColumnMethodLabel != null)
                imputationColumnMethodLabel.text = "Method: " + GetCurrentColumnMethodName(cur);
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
        for (int c = impColumnMethodPopupContent.childCount - 1; c >= 0; c--)
            DestroyImmediate(impColumnMethodPopupContent.GetChild(c).gameObject);

        var allowed = GetAllowedColumnMethods();
        string[] names = allowed.names;
        ImputationMethod[] methods = allowed.methods;
        for (int i = 0; i < names.Length; i++)
        {
            int idx = i;
            AddPopupOption(impColumnMethodPopupContent, idx, names[idx], () =>
            {
                string col = imputationColumnLabel.text.Replace("Column: ", "").Trim();
                if (methods[idx] == ImputationMethod.HeuristicaAutomatica)
                    dataProcessor.ClearImputationOverride(col);
                else
                    dataProcessor.SetImputationMethod(col, methods[idx]);
                imputationColumnMethodLabel.text = "Method: " + names[idx];
                ToggleImputationColumnMethodPopup();
                dataProcessor.Reprocess();
            });
        }
        impColumnMethodPopupContent.sizeDelta = new Vector2(0f, names.Length * 40f);
        AdjustPopupHeight(impColumnMethodPopup, impColumnMethodPopupContent, 40f);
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
        txt.text = "Procesando datos...";
        txt.fontSize = 34;
        txt.alignment = TextAlignmentOptions.Center;
        txt.color = Color.white;
        if (TMP_Settings.defaultFontAsset != null) txt.font = TMP_Settings.defaultFontAsset;
        go.SetActive(false);
        return go;
    }
}