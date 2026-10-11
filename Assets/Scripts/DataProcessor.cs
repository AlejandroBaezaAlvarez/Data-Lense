using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

public enum ImbalanceHandling
{
    None,
    Undersampling,   // quita datos de la clase mayoritaria
    Oversampling,    // duplica la clase minoritaria
    SMOTE,           // generates synthetic data for the minority class
    ClassWeights     // does not change rows: calculates weights to penalize the small class
}

public enum ImputationMethod
{
    HeuristicaAutomatica, // mean or median according to skew/outliers, refined with Random Forest (default behavior)
    SoloMedia,            // rellena siempre con la media; sin refinado con Random Forest
    SoloMediana,          // rellena siempre con la mediana; sin refinado con Random Forest
    SoloRandomForest,     // fuerza el refinado con Random Forest para esta columna
    EliminarFilas         // deletes rows with null in this column (listwise), ignoring the automatic threshold
}

[System.Serializable]
public class ColumnImputationOverride
{
    public string columnName;
    public ImputationMethod method = ImputationMethod.HeuristicaAutomatica;
}

public class DataProcessor : MonoBehaviour
{
    [Header("Version identification")]
    [Tooltip("Column that identifies each person/logical row.")]
    public string idColumn = "id";

    [Tooltip("Column with the update date/time for each row.")]
    public string updateColumn = "fecha";

    [Header("Random Forest (numeric imputation refinement)")]
    [Range(1, 200)] public int rfNumTrees = 30;
    [Range(1, 20)] public int rfMaxDepth = 6;
    [Range(1, 50)] public int rfMinLeaf = 5;
    [Range(1, 20)] public int rfMaxIterations = 5;

    [Header("Imputation (selectable from the app, like class imbalance)")]
    [Tooltip("Fraction of missing cells per column above which the column is dropped (never drops id/date).")]
    [Range(0.1f, 0.95f)] public float highMissingDropRatio = 0.4f;

    [Tooltip("Default method for any numeric column without a specific override in Imputation Overrides. 'HeuristicaAutomatica' is the default behavior (mean or median depending on skew/outliers, refined with Random Forest).")]
    public ImputationMethod defaultImputationMethod = ImputationMethod.HeuristicaAutomatica;

    [Tooltip("Per-column overrides: if a column appears here, its method is used instead of the default. Fill it from the app UI with SetImputationMethod(...), or manually here for testing.")]
    public List<ColumnImputationOverride> imputationOverrides = new List<ColumnImputationOverride>();

    [Tooltip("Percentage (0-1) of nulls below which, if the column is MCAR, rows with nulls are deleted (listwise deletion) instead of imputing.")]
    [Range(0f, 0.3f)] public float listwiseThreshold = 0.05f;

    [Header("Outliers")]
    [Tooltip("Threshold for |z-score| to consider a value an outlier.")]
    public float outlierZThreshold = 3f;
    [Tooltip("IQR factor: a value is an outlier if outside [Q1 - k*IQR, Q3 + k*IQR].")]
    public float outlierIqrK = 1.5f;

    [Tooltip("Enable Isolation Forest multivariate anomaly detection (runs after IQR and Z-score).")]
    public bool useIsolationForest = false;
    [Range(1, 20)]
    [Tooltip("Contamination as integer percentage 1-20 (e.g. 5 = 5%). Scaled to float internally.")]
    public int isolationForestContaminationPct = 5;
    [Range(50, 300)]
    [Tooltip("Number of isolation trees. Default 100.")]
    public int isolationForestTrees = 100;

    [Header("Optional transformations (run automaticatically when loading the file)")]
    [Tooltip("Standardizes numeric columns (Z-score). OFF by default: the app is a data " +
             "visualizer, and once the values are standardized every number on screen is " +
             "unitless (a sum or a mean of Z-scores is always ~0). The visualizers that " +
             "actually need comparable scales already standardize their own input " +
             "(K-Means, surface plot), so leaving this off costs nothing. Turn it on to " +
             "inspect the standardized data itself; the original units stay available in " +
             "RawNumericData either way.")]
    public bool normalizeData = false;
    [Tooltip("Encodes categorical columns. If disabled they remain as text in CategoricalData.")]
    public bool encodeCategorical = true;
    [Tooltip("If enabled, categorical encoding uses One-Hot (one binary column per category). If disabled it uses Label Encoding.")]
    public bool oneHotEncoding = false;
    [Tooltip("Creates an 80/20 train/validation split and saves imputation parameters (without data leakage).")]
    public bool createTrainValidationSplit = true;

    [Header("Class imbalance (Part 4 of the notes)")]
    [Tooltip("Target column (variable to predict) for handling imbalanced classes. Empty = do not apply.")]
    public string targetColumn = "";
    [Tooltip("How to correct imbalance. Only TRAINING is rebalanced; validation remains intact.")]
    public ImbalanceHandling imbalanceMethod = ImbalanceHandling.None;
    // FIX 5: smoteTargetRatio se usa para TODOS los metodos de rebalanceo,
    // no solo para SMOTE. Nombre conservado para no romper otros scripts.
    // - Undersampling: ratio = fraccion de filas mayoritarias a CONSERVAR relativo a minoria.
    // - Oversampling/SMOTE: fraccion del tamano mayoritario que debe alcanzar la minoria.
    // En ambos casos, 1 = clases perfectamente equilibradas en training.
    [Tooltip("Ratio minoria:mayoria que debe quedar en training tras el rebalanceo (0.1-1). " +
             "1 = clases exactamente iguales. " +
             "Undersampling: se CONSERVAN minoria/ratio filas mayoritarias " +
             "(ratio 0.5 deja el doble de mayoritarias que de minoritarias). " +
             "Oversampling/SMOTE: la minoria crece hasta ratio*mayoria.")]
    [Range(0.1f, 1f)] public float smoteTargetRatio = 1f;

    [Header("Reproducibility")]
    [Tooltip("Fixed seed for the split, Random Forest and rebalancing. Allows reproducing exact results when reloading the same CSV.")]
    public int randomSeed = 42;

    public Dictionary<string, float> ClassWeights { get; private set; } = new Dictionary<string, float>();

    public bool HasData { get; private set; }
    public string LastSourceFile { get; private set; }
    public List<string> Columns { get; private set; } = new List<string>();
    public List<Dictionary<string, object>> Rows { get; private set; } = new List<Dictionary<string, object>>();
    public Dictionary<string, double[]> NumericData { get; private set; } = new Dictionary<string, double[]>();

    // Values in the column's ORIGINAL units, captured before Z-score
    // normalization overwrites them. Visualizers that show a value to the user
    // (KPI totals, flow weights, axis ticks) must read this, because a mean or a
    // sum of Z-scores is always ~0 and tells the user nothing. Always populated,
    // and identical to NumericData when normalizeData is off.
    public Dictionary<string, double[]> RawNumericData { get; private set; } = new Dictionary<string, double[]>();

    // Columns generated by the pipeline itself (the "_faltaba" MNAR indicators).
    // They hold a 0/1 flag, so they are excluded from Z-score normalization:
    // standardizing a flag turns it into something like -0.4 / 2.3 and destroys
    // its meaning.
    public HashSet<string> IndicatorColumns { get; private set; } = new HashSet<string>();

    public int OriginalRowCount { get; private set; }
    public int OriginalColumnCount { get; private set; }
    public int RemovedExactDuplicates { get; private set; }
    public int RemovedVersionDuplicates { get; private set; }
    public int RemovedListwiseRows { get; private set; }
    public int MissingCells { get; private set; }
    public int ImputedNumericCells { get; private set; }
    public int ImputedCategoricalCells { get; private set; }
    public int ImputedWithMeanBase { get; private set; }
    public int ImputedWithMedianBase { get; private set; }
    public int RfRefinedColumns { get; private set; }
    public int DroppedCells { get; private set; }
    public List<string> DroppedColumns { get; private set; } = new List<string>();

    // ── New diagnostic properties ──────────────────────────────────
    public Dictionary<string, ColumnType> ColumnTypes { get; private set; } = new Dictionary<string, ColumnType>();

    // Fraction of missing cells per column measured over the SOURCE data (after
    // duplicate removal, before any cleanup). This is a diagnostic figure for the
    // report and the quality visualizer -- never a decision input, because it can
    // see the validation rows. Every threshold decision reads TrainMissingPercent.
    public Dictionary<string, double> MissingPercent { get; private set; } = new Dictionary<string, double>();

    // Same ratio restricted to the training rows. Dropping a column and suspecting
    // MNAR are model decisions, so they must not be influenced by validation; they
    // used to read MissingPercent, which is computed over every row.
    public Dictionary<string, double> TrainMissingPercent { get; private set; } = new Dictionary<string, double>();
    public Dictionary<string, MissingType> MissingClassification { get; private set; } = new Dictionary<string, MissingType>();
    public Dictionary<string, ImputeMethod> ImputationInfo { get; private set; } = new Dictionary<string, ImputeMethod>();
    public Dictionary<string, List<int>> OutlierInfo { get; private set; } = new Dictionary<string, List<int>>();

    // Numeric columns where the IQR rule is meaningless: binary columns and columns
    // whose IQR is 0 (e.g. mostly zeros), where every non-mode value would be flagged.
    public HashSet<string> OutlierNotApplicable { get; private set; } = new HashSet<string>();

    // Rows flagged by the Isolation Forest: anomalous in the COMBINATION of the
    // numeric columns, not in any single one. Deliberately kept out of
    // OutlierInfo, whose keys are column names and which GenerateReport and
    // DataQualityVisualizer both iterate as such.
    public List<int> IsolationForestOutlierRows { get; private set; } = new List<int>();
    public Dictionary<string, double[]> CategoricalData { get; private set; } = new Dictionary<string, double[]>();

    // Original text of every categorical column, per row. Populated for columns
    // left as text AND for columns that were label/one-hot encoded, so the
    // category names survive the encoding and a visualizer can still label a
    // node "Turbine" instead of "2".
    public Dictionary<string, string[]> CategoricalText { get; private set; } = new Dictionary<string, string[]>();

    // code -> original label, for every label-encoded column.
    public Dictionary<string, Dictionary<int, string>> CategoryLabels { get; private set; }
        = new Dictionary<string, Dictionary<int, string>>();
    public HashSet<string> LikelyIdColumns { get; private set; } = new HashSet<string>();

    // Categorical columns left unencoded because they look like identifiers
    // (LikelyIdColumns other than idColumn itself, which is always skipped).
    public List<string> EncodingSkippedIdColumns { get; private set; } = new List<string>();

    // Rebalanced training set, kept OUT of Rows. Rows / NumericData /
    // RawNumericData describe the file (real train + validation rows only), and
    // every descriptive visualizer reads them; the rows ApplyClassImbalance
    // invents or drops only exist for training the tree, through
    // GetBalancedTrainingSamples. Undersampling keeps a subset of the real train
    // rows (balancedRealTrainRows) and adds nothing; Oversampling/SMOTE keep every
    // real train row and add syntheticTrainRows, which go through the same
    // encoding and normalization as Rows.
    public bool HasBalancedTraining { get; private set; }
    public int BalancedTrainCount => balancedRealTrainRows.Count + syntheticTrainRows.Count;
    public int SyntheticTrainCount => syntheticTrainRows.Count;
    private readonly List<int> balancedRealTrainRows = new List<int>();
    private readonly List<Dictionary<string, object>> syntheticTrainRows = new List<Dictionary<string, object>>();
    // Original category text of the synthetic rows, per encoded column (the
    // counterpart of CategoricalText), so their labels read like the real rows'.
    private readonly Dictionary<string, string[]> syntheticCategoricalText = new Dictionary<string, string[]>();
    // The synthetic rows' numeric values before normalization, per column (the
    // counterpart of RawNumericData), for callers that train in original units.
    private readonly Dictionary<string, double[]> syntheticRawNumeric = new Dictionary<string, double[]>();

    public string DataQualityReport { get; private set; }

    // Split train/validation + imputation parameters (no leakage)
    public List<int> TrainIindexs { get; private set; } = new List<int>();
    public List<int> ValidationIindexs { get; private set; } = new List<int>();
    public Dictionary<string, double> NumericImputeParams { get; private set; } = new Dictionary<string, double>();
    public Dictionary<string, string> CategoricalImputeParams { get; private set; } = new Dictionary<string, string>();

    public event Action OnDataProcessed;

    private int rfSeedCounter;

    // Feature count of the last Isolation Forest run, for the report line.
    private int isolationForestFeatureCount;
    private string lastContent;
    private string lastExtension;

    // Columns that were numeric in the source file, before categorical encoding
    // turned category codes into numbers too.
    private readonly HashSet<string> baseNumericColumns = new HashSet<string>();

    public void ProcessData(string content, string extension, string sourceFile)
    {
        Clear();

        if (string.IsNullOrEmpty(content))
        {
            Debug.LogError("File is empty.");
            return;
        }

        LastSourceFile = sourceFile;
        if (content[0] == '\uFEFF')
        {
            content = content.Substring(1);
        }

        extension = extension?.ToLowerInvariant() ?? "";
        lastContent = content;
        lastExtension = extension;
        List<List<string>> table = extension == ".json" ? JsonToTable(content) : CsvToTable(content);

        if (table == null || table.Count < 2)
        {
            Debug.LogError("Could not read the file or it contains no data rows.");
            return;
        }

        // Header sanitation. Rows are Dictionary<string, object>, so a duplicated
        // header silently collapsed two different columns into one and
        // Columns.Remove() only ever dropped the first of them; a blank header
        // produced a column literally named "".
        Columns = NormalizeHeader(table[0]);
        OriginalColumnCount = Columns.Count;
        OriginalRowCount = table.Count - 1;

        for (int i = 1; i < table.Count; i++)
        {
            var row = new Dictionary<string, object>();
            for (int c = 0; c < Columns.Count; c++)
            {
                row[Columns[c]] = c < table[i].Count ? table[i][c] : "";
            }
            Rows.Add(row);
        }

        RemoveExactDuplicates();
        RemoveOldVersions();
        CountMissingCells();   // AFTER removing duplicates/versions

        DetectColumnTypes();

        // Golden rule (Part 2): split train/validation BEFORE
        // decisions that "have an opinion" on the data (outliers, columns
        // to remove, MCAR/MAR/MNAR classification), so validation does not
        // contaminate those decisions (no data leakage).
        if (createTrainValidationSplit) TrainValidationSplit();

        HashSet<int> trainSet = GetTrainSet();

        // Missing ratios restricted to training, for every decision below. Rows do
        // not change between here and StructuralCleanup (DropBadColumns only
        // removes columns), so one pass covers all the consumers.
        ComputeTrainMissingPercent(trainSet);

        DetectOutliers(trainSet);
        ClassifyMissingData(trainSet);

        DropBadColumns(trainSet);

        // Structural cleanup (removing columns with too many nulls and
        // listwise deletion). May delete rows, so it remaps
        // train/validation iindexs.
        StructuralCleanup();

        ImputeMissingValues();

        ApplyClassImbalance();

        if (encodeCategorical) EncodeCategorical();

        // Snapshot the values in their original units BEFORE normalization
        // overwrites them, so the visualizers can still show real numbers.
        CaptureRawNumericData();

        if (normalizeData) NormalizeData();

        // Refresh the outlier row indices against the FINAL row list. The first
        // pass ran before StructuralCleanup deleted rows, so its indices no longer
        // pointed at the rows they were computed from.
        DetectOutliers(GetTrainSet(), baseNumericColumns);

        BuildDataArrays();

        if (useIsolationForest) RunIsolationForest();

        DataQualityReport = GenerateReport();
        HasData = true;
        Debug.Log(DataQualityReport);
        OnDataProcessed?.Invoke();
    }

    // Re-runs the entire pipeline with current configuration (e.g. after
    // changing normalizeData / oneHotEncoding from the options panel).
    public void Reprocess()
    {
        if (string.IsNullOrEmpty(lastContent)) return;
        ProcessData(lastContent, lastExtension, LastSourceFile);
    }

    public void Clear()
    {
        HasData = false;
        LastSourceFile = null;
        Columns.Clear();
        Rows.Clear();
        NumericData.Clear();
        RawNumericData.Clear();
        IndicatorColumns.Clear();
        CategoryLabels.Clear();
        OriginalRowCount = 0;
        OriginalColumnCount = 0;
        RemovedExactDuplicates = 0;
        RemovedVersionDuplicates = 0;
        RemovedListwiseRows = 0;
        MissingCells = 0;
        ImputedNumericCells = 0;
        ImputedCategoricalCells = 0;
        ImputedWithMeanBase = 0;
        ImputedWithMedianBase = 0;
        RfRefinedColumns = 0;
        DroppedCells = 0;
        DroppedColumns.Clear();
        ColumnTypes.Clear();
        MissingPercent.Clear();
        TrainMissingPercent.Clear();
        ClearBalancedTraining();
        MissingClassification.Clear();
        ImputationInfo.Clear();
        OutlierInfo.Clear();
        OutlierNotApplicable.Clear();
        IsolationForestOutlierRows.Clear();
        isolationForestFeatureCount = 0;
        CategoricalData.Clear();
        CategoricalText.Clear();
        LikelyIdColumns.Clear();
        EncodingSkippedIdColumns.Clear();
        DataQualityReport = null;
        TrainIindexs.Clear();
        ValidationIindexs.Clear();
        NumericImputeParams.Clear();
        CategoricalImputeParams.Clear();
        ClassWeights.Clear();
        baseNumericColumns.Clear();
        rfSeedCounter = 0;
    }

    // ─────────────────────────────────────────────────────────────────────
    // 1. INITIAL ANALYSIS (EDA)
    // ─────────────────────────────────────────────────────────────────────

    // Gives every column a unique, non-empty name: blanks become "Columna N" and
    // repeats get a "_2", "_3", ... suffix. Reports what it changed so a malformed
    // header is visible instead of silently losing data.
    private static List<string> NormalizeHeader(List<string> rawHeader)
    {
        var result = new List<string>(rawHeader.Count);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var renamed = new List<string>();

        for (int i = 0; i < rawHeader.Count; i++)
        {
            string name = (rawHeader[i] ?? "").Trim();
            if (name.Length == 0)
            {
                name = "Columna " + (i + 1);
                renamed.Add("(empty #" + (i + 1) + ") -> " + name);
            }

            if (seen.TryGetValue(name, out int count))
            {
                string original = name;
                do
                {
                    count++;
                    name = original + "_" + count;
                } while (seen.ContainsKey(name));
                seen[original] = count;
                renamed.Add(original + " -> " + name);
            }

            seen[name] = seen.TryGetValue(name, out int c) ? c : 1;
            result.Add(name);
        }

        if (renamed.Count > 0)
            Debug.LogWarning("Header had empty or duplicated names; renamed: " + string.Join(", ", renamed));

        return result;
    }

    private void CountMissingCells()
    {
        MissingPercent.Clear();
        foreach (string col in Columns)
        {
            int missing = 0;
            foreach (Dictionary<string, object> row in Rows)
            {
                if (string.IsNullOrWhiteSpace(GetCell(row, col))) missing++;
            }
            MissingPercent[col] = Rows.Count > 0 ? (double)missing / Rows.Count : 0.0;
            MissingCells += missing;
        }
    }

    // Missing ratio per column over the training rows only. MissingPercent is the
    // same measure over every row and stays as the reporting figure.
    private void ComputeTrainMissingPercent(HashSet<int> trainSet)
    {
        TrainMissingPercent.Clear();
        foreach (string col in Columns)
        {
            int missing = 0, seen = 0;
            foreach (int r in trainSet)
            {
                if (r < 0 || r >= Rows.Count) continue;
                seen++;
                if (string.IsNullOrWhiteSpace(GetCell(Rows[r], col))) missing++;
            }
            TrainMissingPercent[col] = seen > 0 ? (double)missing / seen : 0.0;
        }
    }

    // Training missing ratio for a column, falling back to the all-rows figure when
    // the column appeared after the training pass (the "_faltaba" indicators).
    private double TrainMissingRatio(string col)
    {
        if (TrainMissingPercent.TryGetValue(col, out double t)) return t;
        return MissingPercent.TryGetValue(col, out double m) ? m : 0.0;
    }

    private void DetectColumnTypes()
    {
        ColumnTypes.Clear();
        baseNumericColumns.Clear();
        foreach (string col in Columns)
        {
            int present = 0, numeric = 0, date = 0, integral = 0;
            double minVal = double.MaxValue, maxVal = double.MinValue;
            var distinct = new HashSet<string>();
            foreach (Dictionary<string, object> row in Rows)
            {
                string v = GetCell(row, col).Trim();
                if (v.Length == 0) continue;
                present++;
                distinct.Add(v);
                if (TryParseNumber(v, out double parsed))
                {
                    numeric++;
                    if (parsed == Math.Floor(parsed)) integral++;
                    if (parsed < minVal) minVal = parsed;
                    if (parsed > maxVal) maxVal = parsed;
                }
                else if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) date++;
            }

            if (present == 0)
            {
                ColumnTypes[col] = ColumnType.Unknown;
            }
            else if (numeric == present)
            {
                ColumnTypes[col] = ColumnType.Numeric;
                baseNumericColumns.Add(col);
            }
            else if (date == present)
            {
                ColumnTypes[col] = ColumnType.DateTime;
            }
            else
            {
                double uniqueRatio = present > 0 ? (double)distinct.Count / present : 0.0;
                // Many unique values and not a date → free text / likely ID.
                if (uniqueRatio > 0.9 && present > 10) ColumnTypes[col] = ColumnType.Text;
                else ColumnTypes[col] = ColumnType.Categorical;
            }

            // The name heuristic used to be consulted only when idColumn was left
            // blank, so a column called "ID" or "Codigo" alongside a configured
            // "id" was never recognised as an identifier.
            if (IsIdColumn(col) || IsLikelyIdName(col))
            {
                LikelyIdColumns.Add(col);
            }
            else if (ColumnTypes[col] == ColumnType.Numeric)
            {
                // A measurement is not an identifier just because its values rarely
                // repeat. Judging numeric columns by "almost every value is unique"
                // flagged every continuous variable in the file — in
                // equipment_anomaly_data.csv all four sensor columns have 7672
                // distinct values out of 7672 rows — and DataQualityVisualizer hides
                // likely IDs, so the quality view dropped exactly the columns worth
                // looking at. A numeric identifier is a row counter: whole numbers,
                // never repeated, covering a consecutive range.
                bool wholeNumbers = integral == present;
                bool allDistinct = distinct.Count == present;
                bool consecutive = present > 0 && System.Math.Abs((maxVal - minVal + 1) - present) < 0.5;
                if (present > 20 && wholeNumbers && allDistinct && consecutive) LikelyIdColumns.Add(col);
            }
            else if (ColumnTypes[col] != ColumnType.DateTime)
            {
                // Free text where nearly every row differs: a code, a reference, a
                // name. Dates are excluded because a daily series is unique per row
                // by definition and is still not an identifier.
                double uniqueRatio = present > 0 ? (double)distinct.Count / present : 0.0;
                if (uniqueRatio > 0.9 && present > 20) LikelyIdColumns.Add(col);
            }
        }
    }

    // Whole words that mark a column as an identifier. Compared token by token,
    // never as substrings: "id" appears inside "humidity", "salida", "ciudad",
    // "rapidez" and "Madrid", and the substring test flagged every one of them as
    // an ID column. equipment_anomaly_data.csv in this repo hits exactly that case
    // with its "humidity" column.
    private static readonly string[] IdNameTokens =
        { "id", "ids", "codigo", "código", "cod", "key", "uuid", "guid", "identificador" };

    private static bool IsLikelyIdName(string col)
    {
        if (string.IsNullOrEmpty(col)) return false;
        foreach (string token in SplitNameTokens(col))
            foreach (string idToken in IdNameTokens)
                if (string.Equals(token, idToken, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // Word tokens of a column name: splits on any non-alphanumeric separator and
    // on camelCase boundaries, so "customer_id", "customer id", "customerID" and
    // "Codigo-Cliente" all yield the identifier word on its own.
    private static IEnumerable<string> SplitNameTokens(string name)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (!char.IsLetterOrDigit(c))
            {
                if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                continue;
            }
            // Start a new token at a lower->upper transition ("customerId") and at
            // the last capital of a run followed by a lower case ("IDCode").
            bool camelBoundary = i > 0 && char.IsUpper(c) &&
                (char.IsLower(name[i - 1]) ||
                 (char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1])));
            if (camelBoundary && sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
            sb.Append(c);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    // Column-role tests. These used to be plain `col == idColumn` comparisons,
    // which are case-sensitive: a CSV whose header says "ID" or "Fecha" did not
    // match the configured "id"/"fecha" and was treated as ordinary data.
    internal bool IsIdColumn(string col) =>
        !string.IsNullOrEmpty(idColumn) && string.Equals(col, idColumn, StringComparison.OrdinalIgnoreCase);

    internal bool IsUpdateColumn(string col) =>
        !string.IsNullOrEmpty(updateColumn) && string.Equals(col, updateColumn, StringComparison.OrdinalIgnoreCase);

    // The target was the one role still compared with a case-sensitive `==`, so a
    // user who typed "Faulty" for a column called "faulty" had it silently
    // Z-scored and rebalanced against instead of being treated as the label.
    internal bool IsTargetColumn(string col) =>
        !string.IsNullOrEmpty(targetColumn) && string.Equals(col, targetColumn, StringComparison.OrdinalIgnoreCase);

    // Actual column name matching the configured id/date role, or null.
    private string ResolveColumnName(string configured)
    {
        if (string.IsNullOrEmpty(configured)) return null;
        foreach (string col in Columns)
            if (string.Equals(col, configured, StringComparison.OrdinalIgnoreCase)) return col;
        return null;
    }

    // Stats over every row. Only safe for reporting, never for a decision that
    // must not see the validation rows.
    private ColumnStats ComputeStats(string col)
    {
        var vals = new List<double>();
        foreach (Dictionary<string, object> row in Rows)
        {
            string v = GetCell(row, col).Trim();
            if (v.Length > 0 && TryParseNumber(v, out double d))
                vals.Add(d);
        }
        return ColumnStats.From(vals);
    }

    // Stats restricted to a subset of rows (normally the training set), for the
    // decisions that must stay leak-free.
    private ColumnStats ComputeStats(string col, HashSet<int> subset)
    {
        var vals = new List<double>();
        foreach (int r in subset)
        {
            if (r < 0 || r >= Rows.Count) continue;
            string v = GetCell(Rows[r], col).Trim();
            if (v.Length > 0 && TryParseNumber(v, out double d))
                vals.Add(d);
        }
        return ColumnStats.From(vals);
    }

    // ─────────────────────────────────────────────────────────────────────
    // 4. OUTLIER DETECTION (before imputing, to avoid biasing the mean)
    // ─────────────────────────────────────────────────────────────────────

    // <paramref name="restrictTo"/> limits the scan to a set of column names; pass
    // null to scan every numeric column. Used by the refresh pass so that columns
    // which only became numeric through categorical encoding are not reported as
    // having outliers in their category codes.
    private void DetectOutliers(HashSet<int> trainSet, HashSet<string> restrictTo = null)
    {
        OutlierInfo.Clear();
        OutlierNotApplicable.Clear();
        foreach (string col in Columns)
        {
            if (restrictTo != null && !restrictTo.Contains(col)) continue;
            if (!ColumnTypes.TryGetValue(col, out ColumnType t) || t != ColumnType.Numeric) continue;

            var vals = new List<double>();
            var iindexs = new List<int>();
            // Only training rows: IQR/Z-score bounds must not
            // be influenced by validation (no leakage).
            foreach (int r in trainSet)
            {
                string v = GetCell(Rows[r], col).Trim();
                if (v.Length > 0 && TryParseNumber(v, out double d))
                {
                    vals.Add(d);
                    iindexs.Add(r);
                }
            }
            if (vals.Count < 4) continue;

            ColumnStats s = ColumnStats.From(vals);
            if (!double.IsFinite(s.Std) || s.Std <= 0) continue;

            double q1 = Percentile(vals, 0.25);
            double q3 = Percentile(vals, 0.75);
            double iqr = q3 - q1;
            if (iqr <= 1e-12 || vals.Distinct().Take(3).Count() <= 2)
            {
                OutlierNotApplicable.Add(col);
                continue;
            }
            double low = q1 - outlierIqrK * iqr;
            double high = q3 + outlierIqrK * iqr;

            var outIdx = new List<int>();
            for (int k = 0; k < vals.Count; k++)
            {
                double z = Math.Abs((vals[k] - s.Mean) / s.Std);
                if (vals[k] < low || vals[k] > high || z > outlierZThreshold)
                    outIdx.Add(iindexs[k]);
            }
            if (outIdx.Count > 0) OutlierInfo[col] = outIdx;
        }
    }

    private bool HasOutliers(string col) => OutlierInfo.ContainsKey(col) && OutlierInfo[col].Count > 0;

    // ---------------------------------------------------------------------
    //  ISOLATION FOREST (multivariate anomalies)
    // ---------------------------------------------------------------------

    private sealed class IsoNode
    {
        public int FeatureIdx = -1;   // -1 marks a leaf
        public double SplitValue;
        public int Size;
        public IsoNode Left;
        public IsoNode Right;
    }

    /// <summary>
    /// Average path length of an unsuccessful search in a BST of n nodes: the
    /// normalisation constant of the anomaly score, and the amount added when a
    /// traversal stops at a node still holding more than one row.
    /// The harmonic number is summed exactly below 10 because ln(n-1)+gamma is
    /// badly wrong there -- c(2) is 1.0 and the approximation gives 0.154 -- and
    /// the nodes where this term applies are small by construction.
    /// </summary>
    private static double C(int n)
    {
        if (n <= 1) return 0.0;
        if (n < 10)
        {
            double h = 0;
            for (int i = 1; i < n; i++) h += 1.0 / i;
            return 2.0 * h - 2.0 * (n - 1.0) / n;
        }
        return 2.0 * (Math.Log(n - 1) + 0.5772156649) - 2.0 * (n - 1.0) / n;
    }

    /// <summary>
    /// Isolation Forest over the numeric columns taken together. IQR and Z-score
    /// judge one column at a time, so a row whose individual values are all
    /// unremarkable but whose COMBINATION does not occur in the file is invisible
    /// to them; this fills that gap and touches neither of them.
    ///
    /// Obeys the same rules as the rest of the pipeline: the trees are built only
    /// from training rows (no validation leakage; the rows ApplyClassImbalance
    /// invents never enter Rows), and every seed derives from randomSeed, so
    /// the same file always yields the same anomalies.
    /// </summary>
    private void RunIsolationForest()
    {
        IsolationForestOutlierRows.Clear();
        isolationForestFeatureCount = 0;

        // Columns is a List, so the feature order is stable between runs;
        // iterating NumericData directly would put it at the mercy of Dictionary
        // ordering and the seeded run would stop being reproducible.
        var features = new List<string>();
        foreach (string col in Columns)
        {
            if (!NumericData.ContainsKey(col)) continue;
            if (IndicatorColumns.Contains(col)) continue;
            if (LikelyIdColumns.Contains(col)) continue;
            features.Add(col);
        }
        int nFeatures = features.Count;

        var observedTrainIndices = new List<int>(GetTrainSet());
        observedTrainIndices.Sort();
        int psi = Math.Min(256, observedTrainIndices.Count);
        if (psi <= 1 || nFeatures == 0) return;

        int rowCount = Rows.Count;

        var values = new double[nFeatures][];
        for (int c = 0; c < nFeatures; c++) values[c] = NumericData[features[c]];

        // BuildDataArrays stores a failed parse as 0.0, which is indistinguishable
        // from a real zero -- and in a column centred far from zero that fake zero
        // is itself an extreme value, so it would be reported as an anomaly that
        // is really a parsing failure. One re-parse says which values are real;
        // it mirrors BuildDataArrays exactly so the mask lines up with the 0.0s.
        var validMask = new bool[rowCount * nFeatures];
        for (int r = 0; r < rowCount; r++)
        {
            int rowBase = r * nFeatures;
            for (int c = 0; c < nFeatures; c++)
                validMask[rowBase + c] = TryParseNumber(GetCell(Rows[r], features[c]).Trim(), out _);
        }

        int maxDepth = (int)Math.Ceiling(Math.Log(Math.Max(psi, 2), 2));
        int treeCount = Mathf.Clamp(isolationForestTrees, 50, 300);
        var forest = new IsoNode[treeCount];

        var pool = new List<int>(observedTrainIndices);
        for (int t = 0; t < treeCount; t++)
        {
            // Scattered, not consecutive: System.Random seeded 42, 43, 44... gives
            // correlated sequences, and correlated trees are exactly what destroys
            // an ensemble. Same trick as the Random Forest seeds above.
            var rng = new System.Random(randomSeed + t * 104729);

            // Partial Fisher-Yates: psi indices without replacement.
            for (int i = 0; i < psi; i++)
            {
                int j = i + rng.Next(pool.Count - i);
                int tmp = pool[i]; pool[i] = pool[j]; pool[j] = tmp;
            }
            forest[t] = BuildIsoTree(pool.GetRange(0, psi), 0, maxDepth,
                                     values, validMask, nFeatures, rng);
        }

        // Every row is scored, not just the training ones: validation rows are
        // real rows of the file and deserve to be judged.
        var observedRows = new List<int>(rowCount);
        for (int r = 0; r < rowCount; r++) observedRows.Add(r);
        if (observedRows.Count == 0) return;

        double cPsi = C(psi);
        if (cPsi <= 0.0) return;

        var scores = new double[observedRows.Count];
        for (int i = 0; i < observedRows.Count; i++)
        {
            int r = observedRows[i];
            double sum = 0.0;
            for (int t = 0; t < treeCount; t++)
                sum += IsoPathLength(forest[t], r, values, validMask, nFeatures);
            scores[i] = Math.Pow(2.0, -(sum / treeCount) / cPsi);
        }

        // Forced quantile, like scikit-learn with a fixed contamination: exactly
        // this share of the rows is reported, however clean or dirty the file is.
        int take = (int)Math.Floor(isolationForestContaminationPct / 100.0 * observedRows.Count);
        if (take <= 0) return;
        if (take > observedRows.Count) take = observedRows.Count;

        var order = new int[observedRows.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => scores[b].CompareTo(scores[a]));

        for (int i = 0; i < take; i++) IsolationForestOutlierRows.Add(observedRows[order[i]]);
        // Ascending row order: the visualizer walks this list with a stride and
        // needs it stable.
        IsolationForestOutlierRows.Sort();
        isolationForestFeatureCount = nFeatures;
    }

    private static IsoNode BuildIsoTree(List<int> subset, int depth, int maxDepth,
                                        double[][] values, bool[] validMask, int nFeatures,
                                        System.Random rng)
    {
        var node = new IsoNode { Size = subset.Count };
        if (subset.Count <= 1 || depth >= maxDepth) return node;

        int f = rng.Next(nFeatures);

        double min = double.MaxValue, max = double.MinValue;
        int valid = 0;
        for (int k = 0; k < subset.Count; k++)
        {
            int r = subset[k];
            if (!validMask[r * nFeatures + f]) continue;
            double v = values[f][r];
            if (v < min) min = v;
            if (v > max) max = v;
            valid++;
        }
        // Constant in this node, or nothing valid to split on: stop here.
        if (valid < 2 || !(max > min)) return node;

        double split = min + rng.NextDouble() * (max - min);
        if (!(split > min) || !(split < max)) return node;

        // A row with no valid value for the split feature is dropped here instead
        // of being pushed down one side at random -- the same place IsoPathLength
        // stops when it meets that feature, so building and traversal agree on
        // where such a row ends up.
        var left = new List<int>();
        var right = new List<int>();
        for (int k = 0; k < subset.Count; k++)
        {
            int r = subset[k];
            if (!validMask[r * nFeatures + f]) continue;
            if (values[f][r] < split) left.Add(r); else right.Add(r);
        }
        if (left.Count == 0 || right.Count == 0) return node;

        node.FeatureIdx = f;
        node.SplitValue = split;
        node.Left = BuildIsoTree(left, depth + 1, maxDepth, values, validMask, nFeatures, rng);
        node.Right = BuildIsoTree(right, depth + 1, maxDepth, values, validMask, nFeatures, rng);
        return node;
    }

    private static double IsoPathLength(IsoNode node, int row, double[][] values,
                                        bool[] validMask, int nFeatures)
    {
        double depth = 0.0;
        while (node.FeatureIdx >= 0)
        {
            if (!validMask[row * nFeatures + node.FeatureIdx]) break;
            node = values[node.FeatureIdx][row] < node.SplitValue ? node.Left : node.Right;
            depth += 1.0;
        }
        return depth + C(node.Size);
    }

    // ─────────────────────────────────────────────────────────────────────
    // 2. MCAR / MAR / MNAR CLASSIFICATION
    // ─────────────────────────────────────────────────────────────────────

    private void ClassifyMissingData(HashSet<int> trainSet)
    {
        MissingClassification.Clear();
        var numericCols = Columns.Where(c => ColumnTypes.TryGetValue(c, out ColumnType t) && t == ColumnType.Numeric
                                             && !IsIdColumn(c) && !IsUpdateColumn(c)).ToList();

        // Work only with training: MCAR/MAR/MNAR classification
        // is a model decision and must not be influenced by validation.
        List<int> trainList = trainSet.ToList();
        int n = trainList.Count;

        foreach (string col in Columns)
        {
            double miss = MissingPercent.TryGetValue(col, out double m) ? m : 0.0;
            if (miss <= 0 || IsIdColumn(col) || IsUpdateColumn(col))
            {
                MissingClassification[col] = MissingType.None;
                continue;
            }

            // Build absence vectors (1 = missing) and present value.
            var isMissing = new bool[n];
            for (int i = 0; i < n; i++) isMissing[i] = string.IsNullOrWhiteSpace(GetCell(Rows[trainList[i]], col));

            bool marDetected = false;
            // Skew from TRAINING rows only, computed once. It used to come from
            // ComputeStats(col), which scans every row, so the validation rows
            // leaked into the MCAR/MAR/MNAR decision that this method explicitly
            // promises to keep leak-free; it was also computed twice per column.
            double colSkew = ComputeStats(col, trainSet).Skewness;

            // MAR: missingness correlates with another observable variable.
            foreach (string other in numericCols)
            {
                if (other == col) continue;
                double[] a = new double[n];
                bool[] ap = new bool[n];
                bool ok = true;
                for (int i = 0; i < n; i++)
                {
                    string v = GetCell(Rows[trainList[i]], other).Trim();
                    ap[i] = v.Length > 0 && TryParseNumber(v, out a[i]);
                    if (!ap[i]) ok = false;
                }
                if (!ok) continue;

                // Mean of 'other' when 'col' is missing vs present.
                double sumMiss = 0, cntMiss = 0, sumPres = 0, cntPres = 0;
                for (int i = 0; i < n; i++)
                {
                    if (!ap[i]) continue;
                    if (isMissing[i]) { sumMiss += a[i]; cntMiss++; }
                    else { sumPres += a[i]; cntPres++; }
                }
                if (cntMiss < 2 || cntPres < 2) continue;
                double meanMiss = sumMiss / cntMiss;
                double meanPres = sumPres / cntPres;
                double pooledStd = Math.Max(1e-9, StdOf(a));
                double diff = Math.Abs(meanMiss - meanPres) / pooledStd;
                // FIX 2a: umbral MAR bajado de 0.5 a 0.3 desviaciones tipicas.
                // Con 0.5 solo detectábamos diferencias de media muy marcadas.
                // Cohen (1988) clasifica d=0.2 como efecto pequeño, d=0.5 medio.
                // 0.3 capta efectos "pequeños-medianos" que son suficientes para
                // sospechar que la ausencia NO es aleatoria respecto a otra variable.
                if (diff > 0.3) { marDetected = true; break; }
            }

            // FIX 2b: heurística MNAR más estricta.
            // El profe explica que MNAR es "falta justo porque el valor es incomodo
            // de decir" — eso es en principio indetectable solo con los datos.
            // La heurística anterior (asimetría alta + >10% nulos) generaba muchos
            // falsos positivos: una columna puede ser asimétrica sin ser MNAR.
            // Nueva heurística: exige asimetría FUERTE (>1.5, no solo >1) Y muchos
            // nulos (>20%, no solo >10%) Y que NO hayamos detectado MAR — porque si
            // la ausencia se explica por otra variable observable, es MAR, no MNAR.
            // En el informe se sigue marcando como "sospecha de MNAR", no certeza.
            // The >20% test reads the TRAINING ratio: deciding a column is MNAR is a
            // model decision, and `miss` is measured over every row including validation.
            bool suspectedMNAR = !marDetected && Math.Abs(colSkew) > 1.5 && TrainMissingRatio(col) > 0.20;

            if (marDetected) MissingClassification[col] = MissingType.MAR;
            else if (suspectedMNAR) MissingClassification[col] = MissingType.MNAR;
            else MissingClassification[col] = MissingType.MCAR;
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // 8. COLUMNAS QUE SOBRAN (constantes, duplicadas, alta cardinalidad)
    // ─────────────────────────────────────────────────────────────────────

    private void DropBadColumns(HashSet<int> trainSet)
    {
        // Constant columns (single value) -> removed.
        var toDrop = new List<string>();
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            var distinct = new HashSet<string>();
            bool any = false;
            // Only training: the decision to drop columns must not
            // be based on validation.
            foreach (int r in trainSet)
            {
                string v = GetCell(Rows[r], col).Trim();
                if (v.Length == 0) continue;
                any = true;
                distinct.Add(v);
                if (distinct.Count > 1) break;
            }
            if (any && distinct.Count <= 1) toDrop.Add(col);
        }

        // Duplicate columns (correlation ~1 between numeric).
        var numericCols = Columns.Where(c => ColumnTypes.TryGetValue(c, out ColumnType t) && t == ColumnType.Numeric
                                            && !IsIdColumn(c) && !IsUpdateColumn(c)).ToList();
        var arrays = new Dictionary<string, (double[] v, bool[] p)>();
        foreach (string col in numericCols)
            arrays[col] = ColumnToDoubles(col, trainSet);

        for (int i = 0; i < numericCols.Count; i++)
        {
            for (int j = i + 1; j < numericCols.Count; j++)
            {
                string a = numericCols[i], b = numericCols[j];
                double corr = Correlation(arrays[a].v, arrays[a].p, arrays[b].v, arrays[b].p);
                if (double.IsFinite(corr) && Math.Abs(corr) > 0.99)
                {
                    if (!toDrop.Contains(b)) toDrop.Add(b);
                }
            }
        }

        foreach (string col in toDrop)
        {
            DroppedColumns.Add(col);
            Columns.Remove(col);
            foreach (Dictionary<string, object> row in Rows) row.Remove(col);
            Debug.Log("Column removed as constant/duplicate: " + col);
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // 3 + 5. IMPUTATION
    // ─────────────────────────────────────────────────────────────────────

    // Structural cleanup that deletes rows/columns (does not use imputation
    // statistics). Despite order here, it runs AFTER
    // split (see ProcessData): so it remaps train/validation iindexs
    // if it deletes any row.
    private void StructuralCleanup()
    {
        // 3a. Columns with > highMissingDropRatio nulls -> dropped.
        DropHighMissingColumns();

        // 3b. Listwise deletion: < listwiseThreshold and MCAR -> delete rows with null.
        //     Or: column has forced Delete rows via manual override,
        //     ignoring threshold and automaticatic classification (per enum).
        //     The automatic rule only applies under HeuristicaAutomatica: an explicit
        //     Simple/Predictive choice means "impute", so rows are kept for it.
        var rowsToRemove = new HashSet<int>();
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            double miss = MissingPercent.TryGetValue(col, out double m) ? m : 0.0;
            MissingType mt = MissingClassification.TryGetValue(col, out MissingType t) ? t : MissingType.None;
            ImputationMethod method = GetEffectiveImputationMethod(col);
            bool forcedByOverride = method == ImputationMethod.EliminarFilas;
            // "Are there nulls at all" is an observation (all rows); "is the column
            // below the listwise threshold" is a decision (training rows only).
            bool automaticatic = method == ImputationMethod.HeuristicaAutomatica
                && miss > 0 && TrainMissingRatio(col) <= listwiseThreshold && mt == MissingType.MCAR;
            if (miss > 0 && (automaticatic || forcedByOverride))
            {
                for (int r = 0; r < Rows.Count; r++)
                    if (string.IsNullOrWhiteSpace(GetCell(Rows[r], col))) rowsToRemove.Add(r);
            }
        }
        if (rowsToRemove.Count > 0)
        {
            var kept = new List<Dictionary<string, object>>();
            // Remap train/validation iindexs because we just
            // deleted rows and global positions have changed.
            var newTrain = new List<int>();
            var newVal = new List<int>();
            bool hasSplit = TrainIindexs.Count > 0 || ValidationIindexs.Count > 0;
            var trainSetLookup = hasSplit ? new HashSet<int>(TrainIindexs) : null;
            var valSetLookup = hasSplit ? new HashSet<int>(ValidationIindexs) : null;
            int newIndex = 0;
            for (int r = 0; r < Rows.Count; r++)
            {
                if (rowsToRemove.Contains(r)) continue;
                if (hasSplit)
                {
                    if (trainSetLookup.Contains(r)) newTrain.Add(newIndex);
                    else if (valSetLookup.Contains(r)) newVal.Add(newIndex);
                }
                kept.Add(Rows[r]);
                newIndex++;
            }
            RemovedListwiseRows = Rows.Count - kept.Count;
            Rows = kept;
            if (hasSplit)
            {
                TrainIindexs = newTrain;
                ValidationIindexs = newVal;
            }
        }
    }

    private void ImputeMissingValues()
    {
        // Golden rule from notes (Part 2): imputation parameters
        // are calculated ONLY with training rows to avoid data
        // leakage. Validation is filled with those parameters, never contributes
        // statistics to calculate them.
        HashSet<int> trainSet = GetTrainSet();

        // Capture "faltaba" state BEFORE imputing, for MNAR indicators.
        var mnarMissing = new Dictionary<string, bool[]>();
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            MissingType mt = MissingClassification.TryGetValue(col, out MissingType t) ? t : MissingType.None;
            if (mt != MissingType.MNAR) continue;
            // Gated on the CURRENT state of the rows, not on MissingPercent.
            // MissingPercent is measured on the source data, and StructuralCleanup
            // may since have deleted every row with a null in this column; the stale
            // ratio then added an indicator column that was all zeros.
            bool[] mask = BuildMissingMask(col);
            if (mask == null) continue;
            mnarMissing[col] = mask;
        }

        // 3c. Imputation of what remains.
        var numericCols = new List<string>();
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            if (ColumnTypes.TryGetValue(col, out ColumnType t) && t == ColumnType.Numeric) numericCols.Add(col);
        }

        if (numericCols.Count > 0)
        {
            int rows = Rows.Count;
            int cols = numericCols.Count;
            var matrix = new double[rows, cols];
            var present = new bool[rows, cols];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    string v = GetCell(Rows[r], numericCols[c]).Trim();
                    if (v.Length > 0 && TryParseNumber(v, out double d))
                    {
                        matrix[r, c] = d;
                        present[r, c] = true;
                    }
                    else
                    {
                        matrix[r, c] = double.NaN;
                    }
                }
            }

            double[,] filled = ImputeNumeric(matrix, present, trainSet, out int[] baseMethod, out bool[] rfRefined);

            // The stored imputation parameter must come from the TRAINING rows
            // only — that is the whole point of saving it. It used to be computed
            // over the full filled matrix, validation rows included, which leaked
            // exactly what the rest of this method goes out of its way to avoid.
            NumericImputeParams.Clear();
            for (int c = 0; c < cols; c++)
            {
                var trainVals = new List<double>();
                foreach (int r in trainSet)
                {
                    if (r < 0 || r >= rows) continue;
                    double v = filled[r, c];
                    if (!double.IsNaN(v)) trainVals.Add(v);
                }

                if (trainVals.Count > 0)
                {
                    if (baseMethod[c] == 1)
                    {
                        trainVals.Sort();
                        NumericImputeParams[numericCols[c]] = Median(trainVals);
                    }
                    else
                    {
                        double sum = 0;
                        foreach (double v in trainVals) sum += v;
                        NumericImputeParams[numericCols[c]] = sum / trainVals.Count;
                    }
                }

                if (rfRefined[c]) RfRefinedColumns++;
            }

            var filledPerColumn = new int[cols];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (present[r, c]) continue;
                    double v = filled[r, c];
                    if (double.IsNaN(v)) continue;
                    Rows[r][numericCols[c]] = Fmt(v);
                    filledPerColumn[c]++;
                    ImputedNumericCells++;
                    if (baseMethod[c] == 1) ImputedWithMedianBase++;
                    else ImputedWithMeanBase++;
                }
            }

            // Record WHICH method actually filled each column. The enum already had
            // Mean/Median/RandomForest values and nothing ever assigned them, so the
            // quality report could only ever say "Used" -- information the pipeline
            // computes anyway and used to throw away.
            for (int c = 0; c < cols; c++)
            {
                if (filledPerColumn[c] == 0) continue;
                ImputationInfo[numericCols[c]] = rfRefined[c]
                    ? ImputeMethod.RandomForest
                    : (baseMethod[c] == 1 ? ImputeMethod.Median : ImputeMethod.Mean);
            }
        }

        // FIX 4: Imputación de categóricas distinguiendo tipo de ausencia.
        // Antes: siempre moda, sin importar si era MCAR, MAR o MNAR.
        // Ahora: igual que con numéricas, si es MNAR añadimos columna indicadora
        // ANTES de imputar para no perder la señal de que faltaba.
        // La moda sigue siendo el método de imputación para todas,
        // pero al menos se preserva la información de ausencia en MNAR.
        var numericSet = new HashSet<string>(numericCols);

        // Pre-capturar máscaras de ausencia para categóricas MNAR.
        var catMnarMissing = new Dictionary<string, bool[]>();
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            if (numericSet.Contains(col)) continue;
            MissingType mt = MissingClassification.TryGetValue(col, out MissingType t) ? t : MissingType.None;
            if (mt != MissingType.MNAR) continue;
            bool[] mask = BuildMissingMask(col);
            if (mask == null) continue;
            catMnarMissing[col] = mask;
        }

        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            if (numericSet.Contains(col)) continue;
            // A cell holding only whitespace counts as missing everywhere else in
            // the pipeline (CountMissingCells uses IsNullOrWhiteSpace), so it must
            // count as missing here too. Using Length == 0 instead meant " " was
            // both reported as a null AND kept as if it were a real category,
            // which could even make " " the mode used to fill the column.
            var counts = new Dictionary<string, int>();
            foreach (int r in trainSet)
            {
                string v = GetCell(Rows[r], col).Trim();
                if (v.Length == 0) continue;
                counts[v] = counts.TryGetValue(v, out int cc) ? cc + 1 : 1;
            }
            if (counts.Count == 0) continue;
            string mode = null; int best = 0;
            foreach (KeyValuePair<string, int> kv in counts)
                if (kv.Value > best) { best = kv.Value; mode = kv.Key; }
            CategoricalImputeParams[col] = mode;

            int filledHere = 0;
            foreach (Dictionary<string, object> row in Rows)
            {
                if (string.IsNullOrWhiteSpace(GetCell(row, col)))
                {
                    row[col] = mode;
                    filledHere++;
                    ImputedCategoricalCells++;
                }
            }
            if (filledHere > 0) ImputationInfo[col] = ImputeMethod.Mode;
        }

        // Añadir columnas indicadoras para categóricas MNAR (igual que para numéricas).
        foreach (KeyValuePair<string, bool[]> kv in catMnarMissing)
        {
            string col = kv.Key;
            string indName = col + "_faltaba";
            if (Columns.Contains(indName)) continue;
            Columns.Add(indName);
            ColumnTypes[indName] = ColumnType.Numeric;
            IndicatorColumns.Add(indName);
            bool[] mask = kv.Value;
            for (int r = 0; r < Rows.Count; r++)
                Rows[r][indName] = (mask[r] ? 1 : 0).ToString(CultureInfo.InvariantCulture);
            ImputationInfo[indName] = ImputeMethod.Indicator;
            Debug.Log("MNAR categorical column detected: added indicator '" + indName + "'.");
        }

        // 3d. Suspected MNAR -> indicator column "faltaba" (uses captured mask).
        // The names are collected FIRST and added afterwards: adding to Columns
        // while enumerating it throws InvalidOperationException ("Collection was
        // modified"), which used to abort the whole load for any numeric column
        // classified as MNAR.
        var numericIndicatorsToAdd = new List<string>();
        foreach (string col in Columns)
        {
            // Only the columns whose pre-imputation mask was actually captured
            // above; that is what decides whether an indicator is worth adding.
            if (!mnarMissing.ContainsKey(col)) continue;

            string indName = col + "_faltaba";
            if (Columns.Contains(indName) || numericIndicatorsToAdd.Contains(indName)) continue;
            numericIndicatorsToAdd.Add(indName);
        }

        foreach (string indName in numericIndicatorsToAdd)
        {
            string col = indName.Substring(0, indName.Length - "_faltaba".Length);
            Columns.Add(indName);
            ColumnTypes[indName] = ColumnType.Numeric;
            IndicatorColumns.Add(indName);
            bool[] mask = mnarMissing.TryGetValue(col, out bool[] mm) ? mm : null;
            for (int r = 0; r < Rows.Count; r++)
            {
                int wasMissing = (mask != null && mask[r]) ? 1 : 0;
                Rows[r][indName] = wasMissing.ToString(CultureInfo.InvariantCulture);
            }
            ImputationInfo[indName] = ImputeMethod.Indicator;
            Debug.Log("MNAR column detected: added indicator '" + indName + "'.");
        }
    }

    /// <summary>
    /// Per-row "this cell was missing" flags for <paramref name="col"/> as the rows
    /// stand right now, or null when nothing is missing any more. Used to decide
    /// whether an MNAR indicator column is worth adding, because MissingPercent
    /// describes the source file and rows may have been deleted since.
    /// </summary>
    private bool[] BuildMissingMask(string col)
    {
        bool any = false;
        var mask = new bool[Rows.Count];
        for (int r = 0; r < Rows.Count; r++)
        {
            mask[r] = string.IsNullOrWhiteSpace(GetCell(Rows[r], col));
            if (mask[r]) any = true;
        }
        return any ? mask : null;
    }

    private void DropHighMissingColumns()
    {
        if (Rows.Count == 0 || Columns.Count == 0) return;

        var toDrop = new List<string>();
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            // Strictly greater than the threshold, as the tooltip says ("fraction
            // above which the column is dropped"): with >= a threshold of exactly
            // 0.4 also dropped columns sitting at precisely 40%.
            // Measured on TRAINING only -- throwing a column away is a decision, and
            // it used to be taken on a ratio that included the validation rows.
            if (TrainMissingRatio(col) > highMissingDropRatio)
            {
                // Count the cells instead of re-deriving them from the ratio.
                int missing = 0;
                foreach (Dictionary<string, object> row in Rows)
                    if (string.IsNullOrWhiteSpace(GetCell(row, col))) missing++;
                toDrop.Add(col);
                DroppedCells += missing;
            }
        }

        if (toDrop.Count == 0) return;

        foreach (string col in toDrop)
        {
            DroppedColumns.Add(col);
            Columns.Remove(col);
            foreach (Dictionary<string, object> row in Rows) row.Remove(col);
            ImputationInfo[col] = ImputeMethod.Dropped;
        }
        Debug.LogWarning("Columns removed due to excess missing values (>= " + Mathf.RoundToInt(highMissingDropRatio * 100) + "%): " + string.Join(", ", toDrop));
    }

    private double[,] ImputeNumeric(double[,] matrix, bool[,] present, HashSet<int> trainSet, out int[] baseMethod, out bool[] rfRefined)
    {
        int rows = matrix.GetLength(0);
        int cols = matrix.GetLength(1);
        var filled = (double[,])matrix.Clone();

        baseMethod = new int[cols];
        rfRefined = new bool[cols];

        bool anyMissing = false;
        for (int r = 0; r < rows && !anyMissing; r++)
            for (int c = 0; c < cols; c++)
                if (!present[r, c]) { anyMissing = true; break; }
        if (!anyMissing) return filled;

        var baseFill = new double[cols];
        var runRfForColumn = new bool[cols];
        for (int c = 0; c < cols; c++)
        {
            var vals = new List<double>();
            double sum = 0;
            // Only training rows to calculate mean/median (no leakage).
            foreach (int r in trainSet)
            {
                if (present[r, c]) { vals.Add(filled[r, c]); sum += filled[r, c]; }
            }

            if (vals.Count == 0) { baseFill[c] = double.NaN; continue; }

            double mean = sum / vals.Count;
            vals.Sort();
            double median = Median(vals);
            // FIX 1c: desviación muestral (n-1) para consistencia con el resto del pipeline.
            double std = vals.Count > 1 ? Math.Sqrt(vals.Sum(v => (v - mean) * (v - mean)) / (vals.Count - 1)) : 0;
            double skew = Skewness(vals, mean, std);

            string colName = ColumnsForIndex(c, cols);
            ImputationMethod method = GetEffectiveImputationMethod(colName);

            switch (method)
            {
                case ImputationMethod.SoloMedia:
                    baseFill[c] = mean;
                    baseMethod[c] = 0;
                    runRfForColumn[c] = false;
                    break;
                case ImputationMethod.SoloMediana:
                    baseFill[c] = median;
                    baseMethod[c] = 1;
                    runRfForColumn[c] = false;
                    break;
                case ImputationMethod.SoloRandomForest:
                    // Mean is just a seed; Random Forest overwrites it afterwards.
                    baseFill[c] = mean;
                    baseMethod[c] = 0;
                    runRfForColumn[c] = true;
                    break;
                case ImputationMethod.EliminarFilas:
                    // Rows with null in this column were already removed in
                    // StructuralCleanup(); there should be nothing left to fill,
                    // but as fallback we use mean if something slipped through.
                    baseFill[c] = mean;
                    baseMethod[c] = 0;
                    runRfForColumn[c] = false;
                    break;
                case ImputationMethod.HeuristicaAutomatica:
                default:
                    // Strong skew or outliers present -> median; otherwise mean.
                    bool skewed = std > 1e-12 && (Math.Abs(mean - median) > 0.3 * std || Math.Abs(skew) > 0.8);
                    if (HasOutliers(colName)) skewed = true;
                    baseFill[c] = skewed ? median : mean;
                    baseMethod[c] = skewed ? 1 : 0;
                    runRfForColumn[c] = true;
                    break;
            }
        }

        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                if (!present[r, c] && !double.IsNaN(baseFill[c])) filled[r, c] = baseFill[c];

        if (!runRfForColumn.Any(v => v)) return filled;

        bool[] usable = new bool[cols];
        for (int c = 0; c < cols; c++) usable[c] = !double.IsNaN(baseFill[c]);

        bool[] hasMissing = new bool[cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                if (!present[r, c]) hasMissing[c] = true;

        int iterations = Math.Max(1, rfMaxIterations);
        for (int iter = 0; iter < iterations; iter++)
        {
            for (int j = 0; j < cols; j++)
            {
                if (!hasMissing[j] || !runRfForColumn[j]) continue;
                var featCols = new List<int>();
                for (int c = 0; c < cols; c++)
                    if (c != j && usable[c]) featCols.Add(c);
                if (featCols.Count == 0) continue;

                // Random Forest se entrena SOLO con entrenamiento (sin leakage).
                var trainRows = new List<int>();
                foreach (int r in trainSet)
                    if (present[r, j]) trainRows.Add(r);
                if (trainRows.Count < rfMinLeaf) continue;
                rfRefined[j] = true;

                double[][] X = new double[trainRows.Count][];
                double[] y = new double[trainRows.Count];
                for (int t = 0; t < trainRows.Count; t++)
                {
                    int r = trainRows[t];
                    X[t] = new double[featCols.Count];
                    for (int f = 0; f < featCols.Count; f++)
                        X[t][f] = filled[r, featCols[f]];
                    y[t] = filled[r, j];
                }

                int seed = randomSeed + rfSeedCounter++ * 131 + j * 104729 + iter * 17;
                var rf = new RandomForest(rfNumTrees, rfMaxDepth, rfMinLeaf, seed);
                rf.Fit(X, y);

                var x = new double[featCols.Count];
                for (int r = 0; r < rows; r++)
                {
                    if (present[r, j]) continue;
                    for (int f = 0; f < featCols.Count; f++)
                        x[f] = filled[r, featCols[f]];
                    filled[r, j] = rf.Predict(x);
                }
            }
        }
        return filled;
    }

    // Helper to map column index of the imputation matrix to its name.
    private string ColumnsForIndex(int idx, int cols)
    {
        int c = 0;
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            if (ColumnTypes.TryGetValue(col, out ColumnType t) && t == ColumnType.Numeric)
            {
                if (c == idx) return col;
                c++;
            }
            if (c >= cols) break;
        }
        return null;
    }

    // ─────────────────────────────────────────────────────────────────────
    // 6. NORMALIZACIÓN (Z-score)
    // ─────────────────────────────────────────────────────────────────────

    // Copies every numeric column as it stands right now (already imputed and
    // encoded, not yet normalized) into RawNumericData.
    private void CaptureRawNumericData()
    {
        RawNumericData.Clear();
        syntheticRawNumeric.Clear();
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            if (!ColumnTypes.TryGetValue(col, out ColumnType t) || t != ColumnType.Numeric) continue;

            var arr = new double[Rows.Count];
            for (int r = 0; r < Rows.Count; r++)
            {
                string v = GetCell(Rows[r], col).Trim();
                arr[r] = TryParseNumber(v, out double d) ? d : 0.0;
            }
            RawNumericData[col] = arr;

            if (syntheticTrainRows.Count > 0)
            {
                var synth = new double[syntheticTrainRows.Count];
                for (int s = 0; s < syntheticTrainRows.Count; s++)
                    synth[s] = TryParseNumber(GetCell(syntheticTrainRows[s], col).Trim(), out double d) ? d : 0.0;
                syntheticRawNumeric[col] = synth;
            }
        }
    }

    private void NormalizeData()
    {
        HashSet<int> trainSet = GetTrainSet();
        foreach (string col in Columns)
        {
            // Indicator flags stay 0/1: standardizing them destroys their meaning.
            if (IndicatorColumns.Contains(col)) continue;

            if (ColumnTypes.TryGetValue(col, out ColumnType t) && t == ColumnType.Numeric
                && !IsIdColumn(col) && !IsUpdateColumn(col) && !IsTargetColumn(col))
            {
                double mean, std;
                ComputeMeanStd(col, trainSet, out mean, out std);
                if (std <= 1e-9) continue;
                for (int r = 0; r < Rows.Count; r++)
                {
                    string v = GetCell(Rows[r], col).Trim();
                    if (TryParseNumber(v, out double d))
                        Rows[r][col] = Fmt((d - mean) / std);
                }
                // Same mean/std (real training rows) for the rebalanced copies.
                foreach (Dictionary<string, object> row in syntheticTrainRows)
                {
                    if (TryParseNumber(GetCell(row, col).Trim(), out double d))
                        row[col] = Fmt((d - mean) / std);
                }
            }
        }
        Debug.Log("Data normalized (Z-score) per numeric column.");
    }

    private void ComputeMeanStd(string col, HashSet<int> trainSet, out double mean, out double std)
    {
        double s = 0; int n = 0;
        foreach (int r in trainSet)
        {
            string v = GetCell(Rows[r], col).Trim();
            if (TryParseNumber(v, out double d)) { s += d; n++; }
        }
        mean = n > 0 ? s / n : 0;
        double sq = 0;
        foreach (int r in trainSet)
        {
            string v = GetCell(Rows[r], col).Trim();
            if (TryParseNumber(v, out double d)) sq += (d - mean) * (d - mean);
        }
        // FIX 1: desviación típica MUESTRAL (n-1) en vez de poblacional (n).
        // Con n muestras observadas la varianza insesgada divide entre n-1
        // (corrección de Bessel). La diferencia es mínima con n grande,
        // pero es lo estadísticamente correcto y lo que calcula Orange/sklearn.
        std = n > 1 ? Math.Sqrt(sq / (n - 1)) : 0;
    }

    // ─────────────────────────────────────────────────────────────────────
    // 7. CODIFICACIÓN DE CATEGÓRICAS
    // ─────────────────────────────────────────────────────────────────────

    private void EncodeCategorical()
    {
        var toEncode = new List<string>();
        EncodingSkippedIdColumns.Clear();
        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            if (!ColumnTypes.TryGetValue(col, out ColumnType t) || t != ColumnType.Categorical) continue;
            // A detected identifier (machine_id, codigo...) carries no signal:
            // one-hot would spawn a column per machine and label encoding would
            // invent an order between them. The quality panel and the Isolation
            // Forest already leave these out. The target is kept regardless,
            // since the decision tree needs it encoded.
            if (LikelyIdColumns.Contains(col) && !IsTargetColumn(col))
            {
                EncodingSkippedIdColumns.Add(col);
                continue;
            }
            toEncode.Add(col);
        }

        const int maxOneHotCategories = 12;

        foreach (string col in toEncode)
        {
            // Mapping is learned ONLY with training (no leakage).
            HashSet<int> trainSet = GetTrainSet();
            var mapping = new Dictionary<string, int>();
            int next = 0;
            foreach (int r in trainSet)
            {
                string v = GetCell(Rows[r], col).Trim();
                if (!mapping.ContainsKey(v)) mapping[v] = next++;
            }
            // "unknown" category for values appearing only in validation.
            const string unknownKey = "__DESCONOCIDO__";
            if (!mapping.ContainsKey(unknownKey)) mapping[unknownKey] = next++;

            // Keep the original text of every row BEFORE overwriting it with a
            // code, so the category names are not lost. Without this the whole
            // dataset becomes "0"/"1"/"2" and a Sankey diagram (which exists to
            // show flows between categories) can only label its nodes with
            // integers.
            var originalText = new string[Rows.Count];
            for (int r = 0; r < Rows.Count; r++) originalText[r] = GetCell(Rows[r], col).Trim();
            // The rebalanced training copies get the same mapping.
            var synthText = new string[syntheticTrainRows.Count];
            for (int s = 0; s < synthText.Length; s++) synthText[s] = GetCell(syntheticTrainRows[s], col).Trim();
            if (synthText.Length > 0) syntheticCategoricalText[col] = synthText;

            bool useOneHot = oneHotEncoding && mapping.Count - 1 <= maxOneHotCategories;
            if (oneHotEncoding && !useOneHot)
            {
                Debug.LogWarning("Column '" + col + "' has " + (mapping.Count - 1) + " categories (limit " +
                                 maxOneHotCategories + " for One-Hot): Label Encoding used for this column instead.");
            }

            if (useOneHot)
            {
                // One-Hot: one binary column per category.
                foreach (KeyValuePair<string, int> kv in mapping)
                {
                    if (kv.Key == unknownKey) continue; // does not deserve its own column
                    string newCol = col + "_es_" + Sanitize(kv.Key);
                    Columns.Add(newCol);
                    ColumnTypes[newCol] = ColumnType.Numeric;
                    // A one-hot column is a 0/1 flag, so it is not standardized.
                    IndicatorColumns.Add(newCol);
                    for (int r = 0; r < Rows.Count; r++)
                    {
                        string key = originalText[r];
                        if (!mapping.TryGetValue(key, out int code)) code = mapping[unknownKey];
                        Rows[r][newCol] = (code == kv.Value ? 1 : 0).ToString(CultureInfo.InvariantCulture);
                    }
                    for (int s = 0; s < synthText.Length; s++)
                    {
                        if (!mapping.TryGetValue(synthText[s], out int code)) code = mapping[unknownKey];
                        syntheticTrainRows[s][newCol] = (code == kv.Value ? 1 : 0).ToString(CultureInfo.InvariantCulture);
                    }
                }
                Columns.Remove(col);
                foreach (Dictionary<string, object> row in Rows) row.Remove(col);
                foreach (Dictionary<string, object> row in syntheticTrainRows) row.Remove(col);
                // The source column is gone, but its text is still worth keeping
                // around for labelling.
                CategoricalText[col] = originalText;
            }
            else
            {
                // Label Encoding: one number per category.
                var decode = new Dictionary<int, string>();
                for (int r = 0; r < Rows.Count; r++)
                {
                    string v = originalText[r];
                    if (!mapping.TryGetValue(v, out int code)) code = mapping[unknownKey];
                    Rows[r][col] = code.ToString(CultureInfo.InvariantCulture);
                    if (!decode.ContainsKey(code)) decode[code] = v;
                }
                for (int s = 0; s < synthText.Length; s++)
                {
                    if (!mapping.TryGetValue(synthText[s], out int code)) code = mapping[unknownKey];
                    syntheticTrainRows[s][col] = code.ToString(CultureInfo.InvariantCulture);
                }
                foreach (KeyValuePair<string, int> kv in mapping)
                    if (kv.Key != unknownKey && !decode.ContainsKey(kv.Value)) decode[kv.Value] = kv.Key;

                ColumnTypes[col] = ColumnType.Numeric;
                CategoryLabels[col] = decode;
                CategoricalText[col] = originalText;
            }
        }
        Debug.Log("Categoricals encoded (" + (oneHotEncoding ? "One-Hot" : "Label Encoding") + ").");
    }

    private static string Sanitize(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in s)
            if (char.IsLetterOrDigit(c) || c == '_') sb.Append(c); else sb.Append('_');
        return sb.ToString();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Construcción de arreglos finales para los visualizadores
    // ─────────────────────────────────────────────────────────────────────

    private void BuildDataArrays()
    {
        NumericData.Clear();
        CategoricalData.Clear();
        // CategoricalText is NOT cleared here: EncodeCategorical has already
        // stored the original category names of every encoded column in it, and
        // that is the only surviving copy.

        foreach (string col in Columns)
        {
            if (IsIdColumn(col) || IsUpdateColumn(col)) continue;
            if (ColumnTypes.TryGetValue(col, out ColumnType t) && t == ColumnType.Numeric)
            {
                var arr = new double[Rows.Count];
                for (int r = 0; r < Rows.Count; r++)
                {
                    string v = GetCell(Rows[r], col).Trim();
                    arr[r] = TryParseNumber(v, out double d) ? d : 0.0;
                }
                NumericData[col] = arr;
                // When normalization is off the raw snapshot and the working
                // values are the same thing; guarantee an entry either way so
                // callers never have to special-case it.
                if (!RawNumericData.ContainsKey(col)) RawNumericData[col] = arr;
                ImputationInfo.TryAdd(col, ImputeMethod.Used);
            }
            else if (t == ColumnType.Categorical)
            {
                var nums = new double[Rows.Count];
                var txt = new string[Rows.Count];
                for (int r = 0; r < Rows.Count; r++)
                {
                    txt[r] = GetCell(Rows[r], col).Trim();
                    nums[r] = 0.0;
                }
                CategoricalData[col] = nums;
                CategoricalText[col] = txt;
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // Display helpers for the visualizers
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Values of <paramref name="col"/> in their original units, whatever the
    /// normalization setting. Use this for anything the user reads as a number
    /// (totals, means, axis ticks, tooltips); use NumericData for geometry.
    /// </summary>
    public double[] GetDisplayValues(string col)
    {
        if (string.IsNullOrEmpty(col)) return null;
        if (RawNumericData.TryGetValue(col, out double[] raw)) return raw;
        return NumericData.TryGetValue(col, out double[] norm) ? norm : null;
    }

    /// <summary>
    /// True when the values the user is looking at are standardized, i.e. when
    /// NumericData and RawNumericData differ for this column.
    /// </summary>
    public bool IsDisplayNormalized(string col)
    {
        if (!normalizeData) return false;
        if (string.IsNullOrEmpty(col)) return normalizeData;
        if (IndicatorColumns.Contains(col)) return false;
        return !ReferenceEquals(GetDisplayValues(col), NumericData.TryGetValue(col, out double[] n) ? n : null);
    }

    /// <summary>
    /// Column <see cref="GetChronologicalOrder"/> sorts by: the configured
    /// <see cref="updateColumn"/> when the file has it, otherwise the first column
    /// detected as <see cref="ColumnType.DateTime"/>. Without the fallback a file
    /// whose date column is called "timestamp" instead of "fecha" had no time axis
    /// at all, and the trend/prediction views plotted rows in arbitrary order.
    /// </summary>
    public string GetChronologicalColumn()
    {
        string configured = ResolveColumnName(updateColumn);
        if (configured != null) return configured;
        foreach (string col in Columns)
            if (ColumnTypes.TryGetValue(col, out ColumnType t) && t == ColumnType.DateTime) return col;
        return null;
    }

    /// <summary>
    /// Row indices sorted by the configured date column, or null when there is no
    /// usable one.
    /// <para>
    /// Rows are NOT in file order once the pipeline has run: RemoveOldVersions
    /// keeps the ID-less rows first and then one row per ID group. A
    /// visualizer that plots a series against "time" by walking the array in index
    /// order is therefore plotting an arbitrary permutation, which is what
    /// TrendVisualizer and PredictiveVisualizer used to do.
    /// </para>
    /// </summary>
    public int[] GetChronologicalOrder()
    {
        string dateCol = GetChronologicalColumn();
        if (dateCol == null || Rows.Count == 0) return null;

        var keys = new double[Rows.Count];
        var order = new int[Rows.Count];
        int parsed = 0;
        for (int r = 0; r < Rows.Count; r++)
        {
            order[r] = r;
            string v = GetCell(Rows[r], dateCol).Trim();
            if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
            {
                keys[r] = dt.Ticks;
                parsed++;
            }
            else if (TryParseNumber(v, out double d))
            {
                keys[r] = d;
                parsed++;
            }
            else
            {
                // Unparseable rows sort to the end rather than to the front, which
                // is where NaN would put them.
                keys[r] = double.MaxValue;
            }
        }

        // A column where most values are not dates is not a time axis; say so
        // instead of imposing a meaningless order.
        if (parsed < Rows.Count * 0.8) return null;

        // Ties are the normal case, not the exception: a date column usually holds
        // many rows per day, and a numeric "version" column repeats by design.
        // Array.Sort is an introsort, so it is not stable and it scrambled the
        // relative order of equal keys instead of keeping the one they arrived in --
        // TrendVisualizer and PredictiveVisualizer then averaged their buckets over a
        // different set of rows than the file describes. Sorting the index array with
        // the original index as the tiebreaker keeps equal timestamps in file order.
        Array.Sort(order, (a, b) =>
        {
            int c = keys[a].CompareTo(keys[b]);
            return c != 0 ? c : a.CompareTo(b);
        });
        return order;
    }

    /// <summary>
    /// Days between the earliest and latest value of the chronological column, or
    /// false when that column is not made of real dates (a numeric "version" axis
    /// has no calendar, so a per-day rate would be meaningless) or spans no time.
    /// </summary>
    public bool TryGetChronologicalSpanDays(out double days)
    {
        days = 0;
        string dateCol = GetChronologicalColumn();
        if (dateCol == null || Rows.Count < 2) return false;

        long min = long.MaxValue, max = long.MinValue;
        int parsed = 0;
        foreach (Dictionary<string, object> row in Rows)
        {
            string v = GetCell(row, dateCol).Trim();
            if (!DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt)) continue;
            parsed++;
            if (dt.Ticks < min) min = dt.Ticks;
            if (dt.Ticks > max) max = dt.Ticks;
        }
        // Same 80% bar GetChronologicalOrder uses to call a column a time axis.
        if (parsed < Rows.Count * 0.8 || max <= min) return false;
        days = TimeSpan.FromTicks(max - min).TotalDays;
        return true;
    }

    /// <summary>
    /// Axis labels for the chronological column: one per entry of
    /// <paramref name="positions"/>, each a position in <paramref name="order"/>
    /// (the array from <see cref="GetChronologicalOrder"/>). Dates print as
    /// "yyyy-MM-dd", with "HH:mm" added to all of them when any carries a time of
    /// day, so the ticks of one axis never mix formats. Values that are not dates
    /// (a numeric "version" axis, or the unparseable rows sorted to the end) print
    /// as stored. Null when there is no chronological column or the order does not
    /// cover the current rows.
    /// </summary>
    public string[] GetChronologicalLabels(int[] order, params int[] positions)
    {
        string dateCol = GetChronologicalColumn();
        if (dateCol == null || order == null || order.Length != Rows.Count || positions == null) return null;

        var raw = new string[positions.Length];
        var dates = new DateTime?[positions.Length];
        bool anyTime = false;
        for (int i = 0; i < positions.Length; i++)
        {
            int p = Math.Max(0, Math.Min(order.Length - 1, positions[i]));
            raw[i] = GetCell(Rows[order[p]], dateCol).Trim();
            if (DateTime.TryParse(raw[i], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
            {
                dates[i] = dt;
                if (dt.TimeOfDay != TimeSpan.Zero) anyTime = true;
            }
        }

        string fmt = anyTime ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd";
        var labels = new string[positions.Length];
        for (int i = 0; i < positions.Length; i++)
            labels[i] = dates[i].HasValue ? dates[i].Value.ToString(fmt, CultureInfo.InvariantCulture)
                      : raw[i].Length > 0 ? raw[i] : "(no date)";
        return labels;
    }

    /// <summary>
    /// Reorders a per-row array with an index order from <see cref="GetChronologicalOrder"/>.
    /// Returns the input untouched when the order is null or does not match.
    /// </summary>
    public static double[] ApplyOrder(double[] values, int[] order)
    {
        if (values == null || order == null || order.Length != values.Length) return values;
        var result = new double[values.Length];
        for (int i = 0; i < order.Length; i++) result[i] = values[order[i]];
        return result;
    }

    /// <summary>
    /// Original category name for a row of <paramref name="col"/>, falling back
    /// to the stored cell when the column was never encoded. Lets a visualizer
    /// label a node "Turbine" instead of "2".
    /// </summary>
    public string GetCategoryLabel(string col, int rowIndex)
    {
        if (string.IsNullOrEmpty(col) || rowIndex < 0) return "";

        if (CategoricalText.TryGetValue(col, out string[] txt) && rowIndex < txt.Length)
            return txt[rowIndex] ?? "";

        if (rowIndex < Rows.Count) return GetCell(Rows[rowIndex], col);
        return "";
    }

    /// <summary>
    /// Original category name behind a label-encoded code, or the code itself
    /// when there is no mapping for it.
    /// </summary>
    public string GetCategoryLabelForCode(string col, double code)
    {
        if (!string.IsNullOrEmpty(col) && CategoryLabels.TryGetValue(col, out Dictionary<int, string> decode))
        {
            int key = (int)Math.Round(code);
            if (decode.TryGetValue(key, out string label) && !string.IsNullOrEmpty(label)) return label;
        }
        return Fmt(code);
    }

    // ─────────────────────────────────────────────────────────────────────
    // 4b. CLASS IMBALANCE (Part 4 of the notes)
    //     Solo se rebalancea el ENTRENAMIENTO; la validación se deja intacta
    //     para que la evaluación sea honesta (sin leakage).
    // ─────────────────────────────────────────────────────────────────────

    private void ApplyClassImbalance()
    {
        ClassWeights.Clear();
        ClearBalancedTraining();
        if (string.IsNullOrEmpty(targetColumn) || imbalanceMethod == ImbalanceHandling.None) return;
        if (!createTrainValidationSplit || TrainIindexs.Count == 0) return;
        // Resolved case-insensitively, like the id and date roles: a user who typed
        // "Faulty" for a column called "faulty" silently got no rebalancing at all.
        string targetCol = ResolveColumnName(targetColumn);
        if (targetCol == null)
        {
            Debug.LogWarning("targetColumn '" + targetColumn + "' not found; skipping rebalancing.");
            return;
        }

        // Class distribution ONLY in training.
        var classCounts = new Dictionary<string, int>();
        foreach (int r in TrainIindexs)
        {
            string v = GetCell(Rows[r], targetCol).Trim();
            if (v.Length == 0) continue;
            classCounts[v] = classCounts.TryGetValue(v, out int c) ? c + 1 : 1;
        }
        if (classCounts.Count < 2) return;

        string majority = null, minority = null;
        int maxC = -1, minC = int.MaxValue;
        foreach (KeyValuePair<string, int> kv in classCounts)
        {
            if (kv.Value > maxC) { maxC = kv.Value; majority = kv.Key; }
            if (kv.Value < minC) { minC = kv.Value; minority = kv.Key; }
        }
        if (majority == null || minority == null || minC == 0) return;

        // Class weights (always useful; required if that option is chosen).
        int numClasses = classCounts.Count;
        int totalTrain = 0;
        foreach (int c in classCounts.Values) totalTrain += c;
        foreach (KeyValuePair<string, int> kv in classCounts)
            ClassWeights[kv.Key] = (float)totalTrain / (numClasses * kv.Value);

        // ClassWeights only needs the weights above: training rows stay as they are.
        if (imbalanceMethod == ImbalanceHandling.ClassWeights) return;

        var majorityIdx = TrainIindexs.Where(r => GetCell(Rows[r], targetCol).Trim() == majority).ToList();
        var minorityRows = TrainIindexs.Where(r => GetCell(Rows[r], targetCol).Trim() == minority)
                                       .Select(r => Rows[r]).ToList();

        // Target according to method:
        //  - Oversampling/SMOTE: desired minority row count ("desired" is
        //    target size of minority class -> approaches maxC).
        //  - Undersampling: number of majority rows we KEEP. To
        //    balance, target must approach minC, not maxC (original bug
        //    left all majority rows and removed nothing).
        int desired;
        if (imbalanceMethod == ImbalanceHandling.Undersampling)
            desired = (int)Math.Round(minC / Math.Max(0.1f, smoteTargetRatio));
        else
            desired = (int)Math.Round(maxC * Math.Max(0.1f, smoteTargetRatio));
        desired = Math.Max(1, desired);

        // Built aside and never merged into Rows: the resampled set is training
        // material only. Real rows are referenced by index; invented rows are
        // copies, so encoding/normalization must be applied to them separately.
        var keptReal = new List<int>(TrainIindexs);
        var synthetic = new List<Dictionary<string, object>>();

        if (imbalanceMethod == ImbalanceHandling.Undersampling)
        {
            // Remove majority rows at random until 'desired' remain. Rows with
            // empty target are kept (not counted as majority).
            var rng = new System.Random(randomSeed);
            var keep = new List<int>();
            foreach (int r in TrainIindexs)
            {
                if (GetCell(Rows[r], targetCol).Trim() != majority) keep.Add(r);
            }
            var shuffled = majorityIdx.OrderBy(_ => rng.Next()).ToList();
            keep.AddRange(shuffled.GetRange(0, Math.Min(desired, shuffled.Count)));
            keptReal = keep;
        }
        else if (imbalanceMethod == ImbalanceHandling.Oversampling)
        {
            // Duplicate minorities until reaching 'desired'.
            var rng = new System.Random(randomSeed);
            int need = desired - minC;
            for (int i = 0; i < need; i++)
                synthetic.Add(new Dictionary<string, object>(minorityRows[rng.Next(minorityRows.Count)]));
        }
        else if (imbalanceMethod == ImbalanceHandling.SMOTE)
        {
            // Generate synthetic samples by interpolating between a minority and its
            // nearest neighbor (Euclidean) within the minority class itself.
            // Real SMOTE: neighbor is NOT chosen at random, the closest is chosen.
            int need = desired - minC;
            var rng = new System.Random(randomSeed);
            var numericCols = Columns.Where(c =>
                !IsIdColumn(c) && !IsUpdateColumn(c) && !IsTargetColumn(c) &&
                ColumnTypes.TryGetValue(c, out ColumnType t) && t == ColumnType.Numeric).ToList();

            if (minorityRows.Count >= 2 && numericCols.Count > 0)
            {
                var feats = new double[minorityRows.Count][];
                for (int i = 0; i < minorityRows.Count; i++)
                {
                    var f = new double[numericCols.Count];
                    for (int c = 0; c < numericCols.Count; c++)
                        TryParseNumber(GetCell(minorityRows[i], numericCols[c]), out f[c]);
                    feats[i] = f;
                }

                for (int i = 0; i < need; i++)
                {
                    int aIdx = rng.Next(minorityRows.Count);
                    int bIdx = NearestMinorityIndex(feats, aIdx);
                    if (bIdx == aIdx) bIdx = (aIdx + 1) % minorityRows.Count;

                    var a = minorityRows[aIdx];
                    var b = minorityRows[bIdx];
                    var synth = new Dictionary<string, object>(a);
                    for (int c = 0; c < numericCols.Count; c++)
                    {
                        double da = feats[aIdx][c];
                        double db = feats[bIdx][c];
                        if (double.IsNaN(da) || double.IsNaN(db)) continue;
                        double t = rng.NextDouble();
                        synth[numericCols[c]] = Fmt(da + t * (db - da));
                    }
                    synth[targetCol] = minority;
                    synthetic.Add(synth);
                }
            }
            else
            {
                // Not enough minorities or no numeric columns: copy them.
                for (int i = 0; i < need; i++)
                    synthetic.Add(new Dictionary<string, object>(minorityRows[rng.Next(minorityRows.Count)]));
            }
        }

        // Rows, TrainIindexs and ValidationIindexs are left untouched: the
        // descriptive visualizers keep seeing only the rows of the file.
        balancedRealTrainRows.AddRange(keptReal);
        syntheticTrainRows.AddRange(synthetic);
        HasBalancedTraining = true;

        Debug.Log("Class rebalancing (" + imbalanceMethod + "): balanced train=" + BalancedTrainCount +
                  " (" + keptReal.Count + " real + " + synthetic.Count + " synthetic; majority='" + majority + "' " +
                  maxC + ", minority='" + minority + "' " + minC + " -> desired=" + desired +
                  "). Kept out of Rows; validation intact=" + ValidationIindexs.Count + ".");
    }

    private void ClearBalancedTraining()
    {
        HasBalancedTraining = false;
        balancedRealTrainRows.Clear();
        syntheticTrainRows.Clear();
        syntheticCategoricalText.Clear();
        syntheticRawNumeric.Clear();
    }

    /// <summary>
    /// The rebalanced training set (Undersampling / Oversampling / SMOTE) as
    /// feature vectors in the same encoded/normalized space as NumericData, with
    /// the class label as <see cref="GetCategoryLabel"/> would read it. Returns
    /// null when there is none for <paramref name="target"/> (no resampling
    /// method, ClassWeights, or a tree predicting another column): the caller
    /// then trains on the real training rows. Samples missing a feature column
    /// are skipped. With <paramref name="originalUnits"/> the features come in
    /// the RawNumericData space instead, i.e. before normalization.
    /// </summary>
    public List<(double[] features, string label)> GetBalancedTrainingSamples(string[] featureColumns, string target,
        bool originalUnits = false)
    {
        if (!HasBalancedTraining || featureColumns == null || !IsTargetColumn(target?.Trim())) return null;
        if (featureColumns.Any(f => !NumericData.ContainsKey(f))) return null;

        var result = new List<(double[] features, string label)>(BalancedTrainCount);
        foreach (int r in balancedRealTrainRows)
        {
            var feat = new double[featureColumns.Length];
            for (int fi = 0; fi < featureColumns.Length; fi++)
            {
                double[] arr = originalUnits ? GetDisplayValues(featureColumns[fi]) : NumericData[featureColumns[fi]];
                feat[fi] = r < arr.Length ? arr[r] : 0.0;
            }
            result.Add((feat, GetCategoryLabel(target, r)));
        }
        for (int s = 0; s < syntheticTrainRows.Count; s++)
        {
            Dictionary<string, object> row = syntheticTrainRows[s];
            var feat = new double[featureColumns.Length];
            // Same parse as BuildDataArrays, so a synthetic value and a real one
            // land on the same scale.
            for (int fi = 0; fi < featureColumns.Length; fi++)
            {
                if (originalUnits && syntheticRawNumeric.TryGetValue(featureColumns[fi], out double[] raw) && s < raw.Length)
                    feat[fi] = raw[s];
                else
                    feat[fi] = TryParseNumber(GetCell(row, featureColumns[fi]).Trim(), out double d) ? d : 0.0;
            }
            string label = syntheticCategoricalText.TryGetValue(target, out string[] txt) && s < txt.Length
                ? txt[s] ?? ""
                : GetCell(row, target);
            result.Add((feat, label));
        }
        return result;
    }

    // Returns index of closest minority to 'from' (distance
    // Euclidean over numeric features), excluding 'from'.
    private static int NearestMinorityIndex(double[][] feats, int from)
    {
        int best = -1;
        double bestDist = double.PositiveInfinity;
        for (int i = 0; i < feats.Length; i++)
        {
            if (i == from) continue;
            double d = 0;
            for (int c = 0; c < feats[i].Length; c++)
            {
                double diff = feats[i][c] - feats[from][c];
                if (double.IsNaN(diff)) diff = 0;
                d += diff * diff;
            }
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Public API for app UI to choose imputation method,
    // same as with imbalanceMethod. After calling any of these,
    // Reprocess() must be called again for the change to take effect.
    // ─────────────────────────────────────────────────────────────────────

    public void SetImputationMethod(string columnName, ImputationMethod method)
    {
        ColumnImputationOverride existing = imputationOverrides.FirstOrDefault(o => o.columnName == columnName);
        if (existing != null) existing.method = method;
        else imputationOverrides.Add(new ColumnImputationOverride { columnName = columnName, method = method });
    }

    public void ClearImputationOverride(string columnName)
    {
        imputationOverrides.RemoveAll(o => o.columnName == columnName);
    }

    public ImputationMethod GetEffectiveImputationMethod(string columnName)
    {
        ColumnImputationOverride existing = imputationOverrides.FirstOrDefault(o => o.columnName == columnName);
        return existing != null ? existing.method : defaultImputationMethod;
    }

    // ─────────────────────────────────────────────────────────────────────
    // 9. DIVISIÓN TRAIN / VALIDATION (sin data leakage)
    // ─────────────────────────────────────────────────────────────────────

    // Returns the set of rows to be used to "learn"
    // parameters (imputation, normalization, encoding). If no split,
    // all rows are used.
    private HashSet<int> GetTrainSet()
    {
        var set = new HashSet<int>();
        if (createTrainValidationSplit && TrainIindexs.Count > 0) set.UnionWith(TrainIindexs);
        else for (int r = 0; r < Rows.Count; r++) set.Add(r);
        return set;
    }

    private void TrainValidationSplit()
    {
        TrainIindexs.Clear();
        ValidationIindexs.Clear();
        int n = Rows.Count;
        if (n == 0) return;

        var order = new List<int>();
        for (int i = 0; i < n; i++) order.Add(i);
        // Deterministic shuffle: uses configurable seed for reproducibility.
        int seed = randomSeed;
        var rng = new System.Random(seed);
        for (int i = n - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
        }
        int trainCount = Mathf.FloorToInt(n * 0.8f);
        for (int i = 0; i < n; i++)
        {
            if (i < trainCount) TrainIindexs.Add(order[i]);
            else ValidationIindexs.Add(order[i]);
        }
        Debug.Log("Split train/validation: " + TrainIindexs.Count + " / " + ValidationIindexs.Count +
                  " (imputation parameters will be calculated ONLY with train to avoid leakage).");
    }

    // ─────────────────────────────────────────────────────────────────────
    // 10. REPORTE
    // ─────────────────────────────────────────────────────────────────────

    private string GenerateReport()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== DATA QUALITY REPORT ===");
        sb.AppendLine("File: " + (string.IsNullOrEmpty(LastSourceFile) ? "(no file)" : Path.GetFileName(LastSourceFile)));
        sb.AppendLine("Rows: original=" + OriginalRowCount + "  final=" + Rows.Count +
                      "  (exact duplicates=-" + RemovedExactDuplicates + ", versions=-" + RemovedVersionDuplicates +
                      ", listwise=-" + RemovedListwiseRows + ")");
        sb.AppendLine("Columns: original=" + OriginalColumnCount + "  final=" + Columns.Count +
                      "  dropped=" + DroppedColumns.Count + (DroppedColumns.Count > 0 ? " [" + string.Join(", ", DroppedColumns) + "]" : ""));

        // The null percentage is the one measured on the SOURCE data: rows may have
        // been deleted since (listwise) and columns filled, so it is labelled as such
        // instead of reading like a property of the table the user ends up with.
        sb.AppendLine("\n-- Column type (nulls measured on the source file) --");
        foreach (string col in Columns)
        {
            ColumnType t = ColumnTypes.TryGetValue(col, out ColumnType tt) ? tt : ColumnType.Unknown;
            double miss = MissingPercent.TryGetValue(col, out double m) ? m * 100.0 : 0.0;
            MissingType mt = MissingClassification.TryGetValue(col, out MissingType mm) ? mm : MissingType.None;
            string how = ImputationInfo.TryGetValue(col, out ImputeMethod im) &&
                         im != ImputeMethod.Used && im != ImputeMethod.None
                ? "  imputed=" + im
                : "";
            sb.AppendLine("  " + col + ": " + t + "  nulls=" + miss.ToString("0.0") + "%  (" + mt + ")" + how);
        }

        sb.AppendLine("\n-- Outliers per numeric column (train rows) --");
        foreach (KeyValuePair<string, List<int>> kv in OutlierInfo)
            sb.AppendLine("  " + kv.Key + ": " + kv.Value.Count + " outliers (train rows)");
        foreach (string col in OutlierNotApplicable)
            sb.AppendLine("  " + col + ": not applicable (binary / IQR = 0)");

        if (useIsolationForest)
            sb.AppendLine("-- Multivariate anomalies (Isolation Forest): " +
                          IsolationForestOutlierRows.Count + " rows over " +
                          isolationForestFeatureCount + " features --");

        sb.AppendLine("\n-- Imputation --");
        sb.AppendLine("  Numeric: mean=" + ImputedWithMeanBase + "  median=" + ImputedWithMedianBase +
                      "  (RandomForest refined " + RfRefinedColumns + " column(s))");
        sb.AppendLine("  Categorical (mode): " + ImputedCategoricalCells);
        // Clamped at 0: listwise deletion removes whole rows, so the accounted-for
        // cells can exceed the original missing count and the subtraction used to
        // print a negative "unfilled" figure.
        int unaccounted = MissingCells - ImputedNumericCells - ImputedCategoricalCells - DroppedCells;
        sb.AppendLine("  Unfilled / dropped: " + Math.Max(0, unaccounted));

        if (normalizeData) sb.AppendLine("\nZ-score normalization: ACTIVE");
        if (encodeCategorical) sb.AppendLine("Categorical encoding: ACTIVE (" + (oneHotEncoding ? "One-Hot" : "Label") + ")");
        if (encodeCategorical && EncodingSkippedIdColumns.Count > 0)
            sb.AppendLine("  Not encoded (possible ID columns): " + string.Join(", ", EncodingSkippedIdColumns));
        if (createTrainValidationSplit) sb.AppendLine("Train/Validation: " + TrainIindexs.Count + "/" + ValidationIindexs.Count);

        if (imbalanceMethod != ImbalanceHandling.None && !string.IsNullOrEmpty(targetColumn))
        {
            sb.AppendLine("\nClass rebalancing (" + imbalanceMethod + " on '" + targetColumn + "'):");
            foreach (KeyValuePair<string, float> kv in ClassWeights)
                sb.AppendLine("  class '" + kv.Key + "': weight=" + kv.Value.ToString("0.000"));
            if (HasBalancedTraining)
                sb.AppendLine("  balanced training set (decision tree only, not in the rows above): " +
                              BalancedTrainCount + " rows (" + SyntheticTrainCount + " synthetic)");
        }

        if (LikelyIdColumns.Count > 0)
            sb.AppendLine("\nPossible ID columns (high cardinality): " + string.Join(", ", LikelyIdColumns));

        return sb.ToString();
    }

    /// <summary>
    /// The DATA QUALITY REPORT above, as TextMeshPro rich text for the in-app
    /// "Processing summary" panel: the same fields, laid out to be read on screen
    /// instead of in the Unity console, with one aligned row per column (type, %
    /// missing, missingness type, treatment). Keep the two in step when either
    /// gains a field.
    /// </summary>
    public string BuildProcessingSummary()
    {
        if (!HasData) return "No processed data yet. Load a file first.";

        var sb = new System.Text.StringBuilder();
        const string Dim = "<color=#A8A8B8>";

        sb.AppendLine("<b>File:</b> " + (string.IsNullOrEmpty(LastSourceFile) ? "(no file)" : Path.GetFileName(LastSourceFile)));
        sb.AppendLine();

        sb.AppendLine("<b>ROWS</b>");
        sb.AppendLine("  Original " + OriginalRowCount + "  →  final " + Rows.Count);
        sb.AppendLine("  Removed: " + RemovedExactDuplicates + " exact duplicates · " + RemovedVersionDuplicates +
                      " older versions · " + RemovedListwiseRows + " by listwise deletion");
        if (createTrainValidationSplit)
            sb.AppendLine("  Train / validation: " + TrainIindexs.Count + " / " + ValidationIindexs.Count);
        sb.AppendLine();

        sb.AppendLine("<b>COLUMNS</b>");
        sb.AppendLine("  Original " + OriginalColumnCount + "  →  final " + Columns.Count +
                      "  (" + DroppedColumns.Count + " dropped" +
                      (DroppedColumns.Count > 0 ? ": " + string.Join(", ", DroppedColumns) : "") + ")");
        var steps = new List<string>();
        if (normalizeData) steps.Add("Z-score normalization");
        if (encodeCategorical) steps.Add((oneHotEncoding ? "One-Hot" : "Label") + " encoding of categoricals");
        if (steps.Count > 0) sb.AppendLine("  " + string.Join(" · ", steps));
        if (encodeCategorical && EncodingSkippedIdColumns.Count > 0)
            sb.AppendLine("  Not encoded (possible ID columns): " + string.Join(", ", EncodingSkippedIdColumns));
        if (LikelyIdColumns.Count > 0)
            sb.AppendLine("  Possible ID columns (high cardinality): " + string.Join(", ", LikelyIdColumns));
        sb.AppendLine();

        sb.AppendLine("<b>IMPUTED CELLS</b>");
        sb.AppendLine("  Numeric: " + ImputedWithMeanBase + " with mean · " + ImputedWithMedianBase + " with median" +
                      (RfRefinedColumns > 0 ? "  (Random Forest refined " + RfRefinedColumns + " column(s))" : ""));
        sb.AppendLine("  Categorical: " + ImputedCategoricalCells + " with mode");
        // Same clamp as the report: listwise deletion can make the accounted-for
        // cells exceed the original missing count.
        int unaccounted = MissingCells - ImputedNumericCells - ImputedCategoricalCells - DroppedCells;
        sb.AppendLine("  Left unfilled or dropped: " + Math.Max(0, unaccounted));
        sb.AppendLine();

        // Column table. <pos> puts every field at a fixed offset, so the rows line
        // up without a monospace font. Missing % is measured on the source file.
        const string PType = "<pos=34%>", PMiss = "<pos=52%>", PKind = "<pos=64%>", PHow = "<pos=76%>";
        sb.AppendLine("<b>COLUMNS IN DETAIL</b>  " + Dim + "(missing % measured on the source file)</color>");
        sb.AppendLine(Dim + "  Column" + PType + "Type" + PMiss + "Missing" + PKind + "Kind" + PHow + "Treatment</color>");
        foreach (string col in Columns) sb.AppendLine(SummaryColumnRow(col, false, PType, PMiss, PKind, PHow));
        foreach (string col in DroppedColumns) sb.AppendLine(SummaryColumnRow(col, true, PType, PMiss, PKind, PHow));
        sb.AppendLine();

        sb.AppendLine("<b>OUTLIERS PER NUMERIC COLUMN</b>  " + Dim + "(train rows)</color>");
        if (OutlierInfo.Count == 0 && OutlierNotApplicable.Count == 0) sb.AppendLine("  none detected");
        foreach (KeyValuePair<string, List<int>> kv in OutlierInfo)
            sb.AppendLine("  " + kv.Key + ": " + kv.Value.Count + " outliers");
        foreach (string col in OutlierNotApplicable)
            sb.AppendLine("  " + col + ": not applicable (binary / IQR = 0)");
        if (useIsolationForest)
            sb.AppendLine("  Multivariate anomalies (Isolation Forest): " + IsolationForestOutlierRows.Count +
                          " rows over " + isolationForestFeatureCount + " features");

        if (imbalanceMethod != ImbalanceHandling.None && !string.IsNullOrEmpty(targetColumn))
        {
            sb.AppendLine();
            sb.AppendLine("<b>CLASS REBALANCING</b>  " + Dim + "(" + imbalanceMethod + " on '" + targetColumn + "')</color>");
            foreach (KeyValuePair<string, float> kv in ClassWeights)
                sb.AppendLine("  class '" + kv.Key + "': weight " + kv.Value.ToString("0.000"));
            if (HasBalancedTraining)
                sb.AppendLine("  Balanced training set (decision tree only): " + BalancedTrainCount +
                              " rows (" + SyntheticTrainCount + " synthetic)");
        }

        return sb.ToString();
    }

    private string SummaryColumnRow(string col, bool dropped, string pType, string pMiss, string pKind, string pHow)
    {
        ColumnType t = ColumnTypes.TryGetValue(col, out ColumnType tt) ? tt : ColumnType.Unknown;
        // A label-encoded column is Numeric by now; say what it was.
        string type = CategoryLabels.ContainsKey(col) ? "Categorical (encoded)" : t.ToString();
        if (IsIdColumn(col)) type = "ID";
        else if (EncodingSkippedIdColumns.Contains(col)) type = "Possible ID";
        else if (IsUpdateColumn(col)) type += " (date/version)";

        double miss = MissingPercent.TryGetValue(col, out double m) ? m * 100.0 : 0.0;
        MissingType mt = MissingClassification.TryGetValue(col, out MissingType mm) ? mm : MissingType.None;

        string how;
        if (dropped) how = "column dropped";
        else if (ImputationInfo.TryGetValue(col, out ImputeMethod im))
        {
            switch (im)
            {
                case ImputeMethod.Mean:         how = "imputed with mean"; break;
                case ImputeMethod.Median:       how = "imputed with median"; break;
                case ImputeMethod.Mode:         how = "imputed with mode"; break;
                case ImputeMethod.RandomForest: how = "imputed with Random Forest"; break;
                case ImputeMethod.Indicator:    how = "missing indicator added"; break;
                case ImputeMethod.Dropped:      how = "rows with gaps dropped"; break;
                default:                        how = miss > 0 ? "kept as is" : "—"; break;
            }
        }
        else how = "—";

        string name = col.Length > 26 ? col.Substring(0, 25) + "…" : col;
        string missColor = miss >= 40 ? "<color=#E0685A>" : miss > 0 ? "<color=#E8C15A>" : "<color=#A8A8B8>";
        return "  <noparse>" + name + "</noparse>" + pType + type + pMiss + missColor + miss.ToString("0.0") + "%</color>" +
               pKind + (mt == MissingType.None ? "—" : mt.ToString()) + pHow + how;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Utilidades estadísticas
    // ─────────────────────────────────────────────────────────────────────

    private (double[] v, bool[] p) ColumnToDoubles(string col)
    {
        int n = Rows.Count;
        var v = new double[n];
        var p = new bool[n];
        for (int r = 0; r < n; r++)
        {
            string s = GetCell(Rows[r], col).Trim();
            p[r] = s.Length > 0 && TryParseNumber(s, out v[r]);
        }
        return (v, p);
    }

    // Variant that only considers a subset of rows (e.g. training),
    // compressing result to those rows to avoid data leakage.
    private (double[] v, bool[] p) ColumnToDoubles(string col, HashSet<int> subset)
    {
        var vals = new List<double>();
        var pres = new List<bool>();
        foreach (int r in subset)
        {
            string s = GetCell(Rows[r], col).Trim();
            double d = 0.0;
            bool ok = s.Length > 0 && TryParseNumber(s, out d);
            pres.Add(ok);
            vals.Add(ok ? d : 0.0);
        }
        return (vals.ToArray(), pres.ToArray());
    }

    private static double Correlation(double[] a, bool[] ap, double[] b, bool[] bp)
    {
        double sa = 0, sb = 0, sab = 0, saa = 0, sbb = 0;
        int n = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (!ap[i] || !bp[i]) continue;
            sa += a[i]; sb += b[i]; sab += a[i] * b[i]; saa += a[i] * a[i]; sbb += b[i] * b[i]; n++;
        }
        if (n < 2) return double.NaN;
        double cov = sab - sa * sb / n;
        double da = saa - sa * sa / n;
        double db = sbb - sb * sb / n;
        if (da <= 0 || db <= 0) return double.NaN;
        return cov / Math.Sqrt(da * db);
    }

    // Sample standard deviation (n-1, Bessel's correction), matching
    // ComputeMeanStd and ColumnStats.From. This one used to divide by n, so the
    // pooled SD behind the MAR test followed a different convention from the rest
    // of the pipeline.
    private static double StdOf(double[] a)
    {
        if (a.Length < 2) return 0;
        double s = 0; foreach (double x in a) s += x;
        double mean = s / a.Length;
        double sq = 0; foreach (double x in a) sq += (x - mean) * (x - mean);
        return Math.Sqrt(sq / (a.Length - 1));
    }

    private static double MeanOf(double[] a)
    {
        if (a.Length == 0) return 0;
        double s = 0; foreach (double x in a) s += x;
        return s / a.Length;
    }

    internal static double Median(List<double> sorted)
    {
        int n = sorted.Count;
        if (n == 0) return double.NaN;
        if (n % 2 == 1) return sorted[n / 2];
        return (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0;
    }

    internal static double Percentile(List<double> values, double p)
    {
        if (values.Count == 0) return double.NaN;
        var s = new List<double>(values);
        s.Sort();
        double rank = p * (s.Count - 1);
        int lower = Mathf.FloorToInt((float)rank);
        int upper = Mathf.CeilToInt((float)rank);
        if (lower == upper) return s[lower];
        double frac = rank - lower;
        return s[lower] + (s[upper] - s[lower]) * frac;
    }

    internal static double Skewness(List<double> sorted, double mean, double std)
    {
        int n = sorted.Count;
        if (n < 3 || std <= 1e-12) return 0;
        double sum = 0;
        foreach (double v in sorted) sum += Math.Pow((v - mean) / std, 3);
        return sum * n / ((n - 1.0) * (n - 2.0));
    }

    private void RemoveExactDuplicates()
    {
        var seen = new HashSet<string>();
        var result = new List<Dictionary<string, object>>();
        foreach (Dictionary<string, object> row in Rows)
        {
            var key = new System.Text.StringBuilder();
            foreach (string col in Columns)
                key.Append(GetCell(row, col)).Append('\u0001');
            if (seen.Add(key.ToString())) result.Add(row);
        }
        RemovedExactDuplicates = Rows.Count - result.Count;
        Rows = result;
    }

    private void RemoveOldVersions()
    {
        // Resolve the configured names against the real header, case-insensitively,
        // so "ID"/"Fecha" still match a configured "id"/"fecha".
        string idCol = ResolveColumnName(idColumn);
        string updateCol = ResolveColumnName(updateColumn);
        if (idCol == null || updateCol == null) return;

        var groups = new Dictionary<string, List<int>>();
        var singles = new List<int>();
        for (int i = 0; i < Rows.Count; i++)
        {
            string id = GetCell(Rows[i], idCol).Trim();
            if (id.Length == 0) { singles.Add(i); continue; }
            if (!groups.TryGetValue(id, out List<int> list)) groups[id] = list = new List<int>();
            list.Add(i);
        }

        var kept = new List<int>(singles);
        foreach (KeyValuePair<string, List<int>> kv in groups)
        {
            int best = kv.Value[0];
            for (int k = 1; k < kv.Value.Count; k++)
                if (CompareUpdate(GetCell(Rows[kv.Value[k]], updateCol), GetCell(Rows[best], updateCol)) > 0)
                    best = kv.Value[k];
            kept.Add(best);
        }

        RemovedVersionDuplicates = Rows.Count - kept.Count;
        var result = new List<Dictionary<string, object>>();
        foreach (int i in kept) result.Add(Rows[i]);
        Rows = result;
    }

    private static int CompareUpdate(string a, string b)
    {
        bool aEmpty = string.IsNullOrWhiteSpace(a);
        bool bEmpty = string.IsNullOrWhiteSpace(b);
        if (aEmpty && bEmpty) return 0;
        if (aEmpty) return -1;
        if (bEmpty) return 1;

        if (DateTime.TryParse(a, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime da) &&
            DateTime.TryParse(b, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime db))
            return da.CompareTo(db);
        if (TryParseNumber(a, out double na) &&
            TryParseNumber(b, out double nb))
            return na.CompareTo(nb);
        return string.CompareOrdinal(a, b);
    }

    private static string GetCell(Dictionary<string, object> row, string col)
    {
        return row.TryGetValue(col, out object raw) && raw != null
            ? Convert.ToString(raw, CultureInfo.InvariantCulture) ?? ""
            : "";
    }

    private static string Fmt(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>
    /// Parses a number written either Anglo-Saxon style ("1234.56", "1,234.56")
    /// or European style ("1234,56", "1.234,56"). The CSV reader already accepts
    /// ';' as a separator — which is what a Spanish-locale export uses — but every
    /// parse was InvariantCulture-only, so "0,58" was not a number and the whole
    /// column silently degraded to Categorical/Text.
    /// Only strings the invariant parse rejects go through the conversion, so no
    /// value that already parsed changes meaning.
    /// </summary>
    internal static bool TryParseNumber(string s, out double value)
    {
        value = 0.0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();

        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;

        int lastDot = s.LastIndexOf('.');
        int lastComma = s.LastIndexOf(',');
        if (lastDot < 0 && lastComma < 0) { value = 0.0; return false; }

        string normalized;
        if (lastDot >= 0 && lastComma >= 0)
        {
            // Both present: the rightmost one is the decimal separator, the other
            // groups thousands. "1.234,56" -> 1234.56 and "1,234.56" -> 1234.56.
            if (lastComma > lastDot) normalized = s.Replace(".", string.Empty).Replace(',', '.');
            else normalized = s.Replace(",", string.Empty);
        }
        else if (lastComma >= 0)
        {
            // Commas only. A single one is a decimal separator ("0,58"); several
            // can only be thousands groupings ("1,234,567").
            bool single = s.IndexOf(',') == lastComma;
            normalized = single ? s.Replace(',', '.') : s.Replace(",", string.Empty);
        }
        else
        {
            // Dots only: already handled by the invariant attempt above, so
            // getting here means it is not a number at all.
            value = 0.0;
            return false;
        }

        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        value = 0.0;
        return false;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Parsing CSV / JSON (sin cambios de comportamiento respecto al original)
    // ─────────────────────────────────────────────────────────────────────

    private static List<List<string>> CsvToTable(string content)
    {
        int firstNewline = content.IndexOf('\n');
        string firstLine = firstNewline > 0 ? content.Substring(0, firstNewline) : content;

        int commaCount = firstLine.Count(c => c == ',');
        int semicolonCount = firstLine.Count(c => c == ';');

        char separator = semicolonCount > commaCount ? ';' : ',';
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new System.Text.StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"') { cell.Append('"'); i++; }
                    else inQuotes = false;
                }
                else cell.Append(c);
            }
            else
            {
                if (c == '"') inQuotes = true;
                else if (c == separator) { row.Add(cell.ToString()); cell.Clear(); }
                else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>(); }
                else if (c != '\r') cell.Append(c);
            }
        }

        row.Add(cell.ToString());
        rows.Add(row);
        rows.RemoveAll(r => r.TrueForAll(string.IsNullOrWhiteSpace));
        return rows;
    }

    private static List<List<string>> JsonToTable(string content)
    {
        int i = 0;
        object parsed;
        try { parsed = ParseJsonValue(content, ref i); }
        catch (Exception e) { Debug.LogError("Error parsing JSON: " + e.Message); return null; }

        var rowObjects = new List<Dictionary<string, object>>();
        if (parsed is List<object> list)
        {
            foreach (object item in list)
                if (item is Dictionary<string, object> dict) rowObjects.Add(dict);
        }
        else if (parsed is Dictionary<string, object> obj)
        {
            bool nestedFound = false;
            foreach (KeyValuePair<string, object> kv in obj)
            {
                if (kv.Value is List<object> sub && sub.Count > 0 && sub[0] is Dictionary<string, object>)
                {
                    foreach (object item in sub)
                        if (item is Dictionary<string, object> d) rowObjects.Add(d);
                    nestedFound = true;
                    break;
                }
            }
            if (!nestedFound) rowObjects.Add(obj);
        }
        else { Debug.LogError("JSON is not an object nor an array of objects."); return null; }

        if (rowObjects.Count == 0) { Debug.LogError("JSON contains no valid objects."); return null; }

        var columns = new List<string>();
        var seen = new HashSet<string>();
        foreach (Dictionary<string, object> r in rowObjects)
            foreach (string key in r.Keys)
                if (seen.Add(key)) columns.Add(key);

        var table = new List<List<string>> { columns };
        foreach (Dictionary<string, object> r in rowObjects)
        {
            var line = new List<string>();
            foreach (string col in columns)
                line.Add(r.TryGetValue(col, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "");
            table.Add(line);
        }
        return table;
    }

    private static object ParseJsonValue(string s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;

        if (i >= s.Length) throw new InvalidOperationException("JSON unexpectedly truncated.");

        char c = s[i];
        if (c == '{')
        {
            i++;
            var obj = new Dictionary<string, object>();
            while (true)
            {
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i >= s.Length) throw new InvalidOperationException("Unclosed JSON object.");
                if (s[i] == '}') { i++; break; }
                string key = (string)ParseJsonValue(s, ref i);
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i < s.Length && s[i] == ':') i++;
                obj[key] = ParseJsonValue(s, ref i);
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i < s.Length && s[i] == ',') i++;
            }
            return obj;
        }
        if (c == '[')
        {
            i++;
            var arr = new List<object>();
            while (true)
            {
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i >= s.Length) throw new InvalidOperationException("Unclosed JSON array.");
                if (s[i] == ']') { i++; break; }
                arr.Add(ParseJsonValue(s, ref i));
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i < s.Length && s[i] == ',') i++;
            }
            return arr;
        }
        if (c == '"')
        {
            i++;
            var sb = new System.Text.StringBuilder();
            while (i < s.Length)
            {
                char ch = s[i];
                if (ch == '\\' && i + 1 < s.Length)
                {
                    i++;
                    switch (s[i])
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        default: sb.Append(s[i]); break;
                    }
                    i++;
                }
                else if (ch == '"') { i++; return sb.ToString(); }
                else { sb.Append(ch); i++; }
            }
            throw new InvalidOperationException("Unclosed JSON string.");
        }
        else
        {
            int start = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != ',' && s[i] != '}' && s[i] != ']') i++;
            string token = s.Substring(start, i - start);
            if (token == "true") return true;
            if (token == "false") return false;
            if (token == "null") return null;
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double num)) return num;
            return token;
        }
    }
}

// ─────────────────────────────────────────────────────────────────────
// Tipos de diagnóstico
// ─────────────────────────────────────────────────────────────────────

public enum ColumnType { Unknown, Numeric, Categorical, DateTime, Text }
public enum MissingType { None, MCAR, MAR, MNAR }
public enum ImputeMethod { None, Used, Dropped, Mean, Median, Mode, RandomForest, Indicator }

public struct ColumnStats
{
    public double Mean, Median, Std, P25, P75, Min, Max, Skewness;
    public static ColumnStats From(List<double> vals)
    {
        var s = new ColumnStats();
        if (vals.Count == 0) return s;
        var sorted = new List<double>(vals);
        sorted.Sort();
        double sum = 0; foreach (double v in sorted) sum += v;
        s.Mean = sum / sorted.Count;
        s.Median = DataProcessor.Median(sorted);
        s.Min = sorted[0];
        s.Max = sorted[sorted.Count - 1];
        s.P25 = DataProcessor.Percentile(sorted, 0.25);
        s.P75 = DataProcessor.Percentile(sorted, 0.75);
        double sq = 0; foreach (double v in sorted) sq += (v - s.Mean) * (v - s.Mean);
        // FIX 1b: desviación típica muestral (n-1) — coherente con ComputeMeanStd.
        s.Std = sorted.Count > 1 ? Math.Sqrt(sq / (sorted.Count - 1)) : 0;
        s.Skewness = DataProcessor.Skewness(sorted, s.Mean, s.Std);
        return s;
    }
}

// ─────────────────────────────────────────────────────────────────────
// Random Forest (se mantiene igual que en el original)
// ─────────────────────────────────────────────────────────────────────

internal sealed class RegressionTree
{
    public bool IsLeaf;
    public double Value;
    public int FeatureIndex;
    public double Threshold;
    public RegressionTree Left;
    public RegressionTree Right;
}

internal sealed class RandomForest
{
    private readonly int numTrees;
    private readonly int maxDepth;
    private readonly int minLeaf;
    private readonly System.Random rng;
    private RegressionTree[] trees;
    private double fallbackMean;

    public RandomForest(int numTrees, int maxDepth, int minLeaf, int seed)
    {
        this.numTrees = Math.Max(1, numTrees);
        this.maxDepth = Math.Max(1, maxDepth);
        this.minLeaf = Math.Max(1, minLeaf);
        rng = new System.Random(seed);
    }

    public void Fit(double[][] X, double[] y)
    {
        double m = 0;
        for (int i = 0; i < y.Length; i++) m += y[i];
        fallbackMean = y.Length > 0 ? m / y.Length : 0.0;
        int n = X.Length;
        int featureCount = X[0].Length;
        trees = new RegressionTree[numTrees];
        var samples = new int[n];
        for (int t = 0; t < numTrees; t++)
        {
            for (int i = 0; i < n; i++) samples[i] = rng.Next(n);
            trees[t] = BuildTree(X, y, samples, featureCount, 0);
        }
    }

    public double Predict(double[] x)
    {
        if (trees == null || trees.Length == 0) return fallbackMean;
        double sum = 0;
        foreach (RegressionTree tree in trees) sum += PredictTree(tree, x);
        return sum / trees.Length;
    }

    private static double PredictTree(RegressionTree node, double[] x)
    {
        while (!node.IsLeaf)
            node = x[node.FeatureIndex] <= node.Threshold ? node.Left : node.Right;
        return node.Value;
    }

    private RegressionTree BuildTree(double[][] X, double[] y, int[] samples, int featureCount, int depth)
    {
        int n = samples.Length;
        var node = new RegressionTree();

        if (n < minLeaf || depth >= maxDepth || NodeVariance(y, samples) < 1e-9)
        {
            node.IsLeaf = true;
            node.Value = Mean(y, samples);
            return node;
        }

        int numFeatures = Math.Max(1, (int)Math.Sqrt(featureCount));

        var candidates = new int[featureCount];
        for (int i = 0; i < featureCount; i++) candidates[i] = i;
        for (int i = 0; i < numFeatures; i++)
        {
            int j = i + rng.Next(featureCount - i);
            int tmp = candidates[i]; candidates[i] = candidates[j]; candidates[j] = tmp;
        }

        int bestFeature = -1;
        double bestThreshold = 0;
        double bestScore = double.PositiveInfinity;

        for (int fTry = 0; fTry < numFeatures; fTry++)
        {
            int f = candidates[fTry];

            var order = new int[n];
            var vals = new double[n];
            double total = 0;
            double totalSq = 0;
            bool allSame = true;
            for (int i = 0; i < n; i++)
            {
                order[i] = samples[i];
                vals[i] = X[order[i]][f];
                if (i > 0 && vals[i] != vals[0]) allSame = false;
                total += y[order[i]];
                totalSq += y[order[i]] * y[order[i]];
            }
            if (allSame) continue;

            Array.Sort(vals, order);

            double leftSum = 0;
            double leftSq = 0;
            for (int i = 0; i < n - 1; i++)
            {
                double vy = y[order[i]];
                leftSum += vy;
                leftSq += vy * vy;
                if (vals[i] == vals[i + 1]) continue;

                int leftN = i + 1;
                int rightN = n - leftN;
                double rightSum = total - leftSum;
                double rightSq = totalSq - leftSq;
                double sseLeft = leftN > 1 ? leftSq - leftSum * leftSum / leftN : 0;
                double sseRight = rightN > 1 ? rightSq - rightSum * rightSum / rightN : 0;
                double score = sseLeft + sseRight;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestFeature = f;
                    bestThreshold = (vals[i] + vals[i + 1]) / 2.0;
                }
            }
        }

        if (bestFeature < 0)
        {
            node.IsLeaf = true;
            node.Value = Mean(y, samples);
            return node;
        }

        node.FeatureIndex = bestFeature;
        node.Threshold = bestThreshold;

        var left = new List<int>();
        var right = new List<int>();
        foreach (int idx in samples)
        {
            if (X[idx][bestFeature] <= bestThreshold) left.Add(idx);
            else right.Add(idx);
        }

        node.Left = BuildTree(X, y, left.ToArray(), featureCount, depth + 1);
        node.Right = BuildTree(X, y, right.ToArray(), featureCount, depth + 1);
        return node;
    }

    private static double Mean(double[] y, int[] samples)
    {
        double s = 0;
        foreach (int idx in samples) s += y[idx];
        return samples.Length > 0 ? s / samples.Length : 0;
    }

    private static double NodeVariance(double[] y, int[] samples)
    {
        double s = 0, sq = 0;
        foreach (int idx in samples) { s += y[idx]; sq += y[idx] * y[idx]; }
        int n = samples.Length;
        return n > 1 ? (sq - s * s / n) / n : 0;
    }
}