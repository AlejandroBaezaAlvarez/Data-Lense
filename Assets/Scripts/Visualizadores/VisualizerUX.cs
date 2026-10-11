using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Shared readability helpers: colorblind-safe palette, formatting,
// robust percentiles and small anchor/label utilities.
// Intentionally static + dependency-free so every visualizer can use it
// without a refactor of their own label canvas code.
public static class VisualizerUX
{
    // Okabe-Ito (colorblind-safe): blue for low/negative, vermillion for high/positive.
    public static readonly Color SafeNegative = new Color(0f, 0.45f, 0.70f);
    public static readonly Color SafePositive = new Color(0.83f, 0.37f, 0f);
    public static readonly Color SafeNeutral = new Color(0.60f, 0.60f, 0.61f);
    public static readonly Color SafeDarkGrey = new Color(0.35f, 0.35f, 0.38f);
    public const float TitleFontSize = 18f;
    public const float LabelFontSize = 16f;
    public const float SmallFontSize = 14f;

    public static string Header(string col, int n, double mean, double med, bool normalized)
    {
        string vals = string.Format("{0} | N={1} | mean {2} | median {3}", col, n, FormatSmart(mean, normalized), FormatSmart(med, normalized));
        if (normalized) vals += " | normalized data";
        return vals;
    }

    /// <summary>
    /// Suffix for a series header saying what the X axis actually is. A trend or a
    /// forecast drawn against row order is not a time series, and the reader has no
    /// way to tell from the picture, so the label has to say it.
    /// </summary>
    public static string OrderNote(bool chronological, string dateColumn)
    {
        if (chronological)
            return " | ordered by " + (string.IsNullOrEmpty(dateColumn) ? "date" : dateColumn);
        return " | X = row order (no usable date column: not a time axis)";
    }

    // Prompt status colours. Every prompt used to hard-code its own red; a warning
    // needs a second colour, and it is worth only having one definition of each.
    public static readonly Color ErrorText = new Color(1f, 0.35f, 0.35f);
    public static readonly Color WarningText = new Color(1f, 0.78f, 0.25f);

    /// <summary>
    /// First name that appears twice in the list (case-insensitive), or null.
    /// Repeating a column is never what the user meant: it correlates a column with
    /// itself, or plots the same axis twice.
    /// </summary>
    public static string FirstDuplicate(IEnumerable<string> names)
    {
        if (names == null) return null;
        var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (string n in names)
            if (!seen.Add(n)) return n;
        return null;
    }

    /// <summary>
    /// Parses a comma-separated column list typed in a prompt: trims each name,
    /// drops empty entries (trailing or doubled commas) and removes repeated names
    /// (case-insensitive, first spelling kept). <paramref name="removed"/> lists
    /// each repeated name once, so the caller can tell the user.
    /// </summary>
    public static List<string> ParseColumnList(string raw, out List<string> removed)
    {
        var result = new List<string>();
        removed = new List<string>();
        var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        var reported = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (string part in (raw ?? "").Split(','))
        {
            string name = part.Trim();
            if (name.Length == 0) continue;
            if (seen.Add(name)) result.Add(name);
            else if (reported.Add(name)) removed.Add(name);
        }
        return result;
    }

    /// <summary>Short notice for the names ParseColumnList removed.</summary>
    public static string RepeatedColumnsNotice(List<string> removed) =>
        (removed.Count == 1 ? "Repeated column removed: " : "Repeated columns removed: ") + string.Join(", ", removed);

    /// <summary>
    /// True when a column has no variation at all, in which case correlation,
    /// regression and outlier fences are all undefined rather than zero.
    /// </summary>
    public static bool IsConstant(double[] values) => CountDistinct(values, 2) < 2;

    /// <summary>
    /// World point a label should sit at: clear of the anchor's own geometry plus a
    /// margin that scales with the visualization. Every visualizer used to hard-code
    /// this offset in world units, but the visualization is drawn at a large scale,
    /// so a flat 0.12 came out microscopic and the label ended up lying on top of
    /// the very thing it names. Anchors with no geometry of their own (the empty
    /// transforms used for axis ticks and headers) contribute no half-height.
    /// </summary>
    public static Vector3 LabelWorldPosition(Transform anchor, float visualizerScale, float margin = 0.12f)
    {
        if (anchor == null) return Vector3.zero;
        float half = anchor.TryGetComponent(out Renderer _) ? anchor.lossyScale.y * 0.5f : 0f;
        return anchor.position + Vector3.up * (half + margin * Mathf.Max(0.2f, visualizerScale));
    }

    /// <summary>
    /// Sizes a label's background box to the text it holds, capping the width.
    /// <para>
    /// Every visualizer wrote its own version of this, all of them
    /// <c>new Vector2(Mathf.Max(minW, preferredWidth + pad), someFixedHeight)</c>,
    /// which gets both axes wrong. The height was a constant, so any label with a
    /// second line spilled out of its own background; and the width was unbounded, so
    /// one long header grew into a banner hundreds of pixels wide, which is then what
    /// <see cref="LabelDeclutterer"/> has to find room for -- a single long chrome
    /// string was enough to push every data label off the thing it names.
    /// </para>
    /// <para>
    /// Past <paramref name="maxWidth"/> the text wraps and the box grows downwards
    /// instead. The share of the box the text rect actually occupies is read off its
    /// own anchors, so this works both for the callers that stretch the text edge to
    /// edge and for the ones that inset it.
    /// </para>
    /// </summary>
    public static void FitLabelBox(TMPro.TMP_Text txt, RectTransform box,
                                   float minWidth, float maxWidth = 360f,
                                   float padX = 20f, float padY = 12f)
    {
        if (txt == null || box == null) return;

        Vector2 share = txt.rectTransform.anchorMax - txt.rectTransform.anchorMin;
        float fx = Mathf.Clamp(share.x, 0.1f, 1f);
        float fy = Mathf.Clamp(share.y, 0.1f, 1f);

        txt.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        txt.overflowMode = TMPro.TextOverflowModes.Overflow;
        txt.ForceMeshUpdate();

        float boxW = txt.preferredWidth / fx + padX;
        float textH;
        if (boxW > maxWidth)
        {
            boxW = maxWidth;
            txt.textWrappingMode = TMPro.TextWrappingModes.Normal;
            textH = txt.GetPreferredValues(txt.text, (boxW - padX) * fx, 0f).y;
        }
        else textH = txt.preferredHeight;

        box.sizeDelta = new Vector2(Mathf.Max(minWidth, boxW), Mathf.Max(36f, textH / fy + padY));
    }

    /// <summary>
    /// Keeps screen-space labels from covering each other. Labels are placed in
    /// priority order — whoever matters most keeps the spot its anchor earned — and
    /// every later one is moved along its own axis until it clears what is already
    /// placed. A label that would need an absurd move is hidden instead of covering
    /// one that has a legitimate place.
    /// <para>
    /// Feed it every frame: <see cref="Begin"/>, one <see cref="Add"/> per visible
    /// label already positioned at its anchor, then <see cref="Resolve"/>.
    /// </para>
    /// </summary>
    public class LabelDeclutterer
    {
        public float Gap = 4f;        // canvas units of breathing room between boxes
        public float MaxShift = 150f; // past this a label hides rather than float away

        private struct Item
        {
            public RectTransform rect;
            public int priority;
            public int order;   // insertion order: a stable tiebreaker, so nothing flickers
            public bool down;   // push down instead of up (labels hanging under their anchor)
        }

        private readonly List<Item> items = new List<Item>();
        private readonly List<Rect> placed = new List<Rect>();
        private readonly List<RectTransform> drawOrder = new List<RectTransform>();

        public void Begin() { items.Clear(); }

        public void Add(RectTransform rect, int priority, bool pushDown = false)
        {
            if (rect == null) return;
            items.Add(new Item { rect = rect, priority = priority, order = items.Count, down = pushDown });
        }

        public void Clear() { items.Clear(); placed.Clear(); drawOrder.Clear(); }

        public void Resolve()
        {
            items.Sort((a, b) =>
            {
                if (a.priority != b.priority) return b.priority.CompareTo(a.priority);
                return a.order.CompareTo(b.order);
            });

            placed.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                Item item = items[i];
                Vector2 size = item.rect.sizeDelta;
                Vector2 pos = item.rect.anchoredPosition;
                float sign = item.down ? -1f : 1f;
                float moved = 0f;

                // One pass per placed box is enough: each pass clears at least the
                // blocker furthest along the push direction and never adds a new one.
                for (int pass = 0; pass <= placed.Count; pass++)
                {
                    Rect box = Box(pos, size, Gap);
                    float shift = 0f;
                    for (int k = 0; k < placed.Count; k++)
                    {
                        Rect other = placed[k];
                        if (!box.Overlaps(other)) continue;
                        shift = Mathf.Max(shift, sign > 0f ? other.yMax - box.yMin
                                                           : box.yMax - other.yMin);
                    }
                    if (shift <= 0f) break;
                    pos.y += sign * shift;
                    moved += shift;
                }

                bool fits = moved <= MaxShift;
                if (fits)
                {
                    item.rect.anchoredPosition = pos;
                    placed.Add(Box(pos, size, Gap));
                }
                if (item.rect.gameObject.activeSelf != fits) item.rect.gameObject.SetActive(fits);
            }

            ApplyDrawOrder();
        }

        private static Rect Box(Vector2 centre, Vector2 size, float gap)
        {
            return new Rect(centre.x - size.x * 0.5f - gap, centre.y - size.y * 0.5f - gap,
                            size.x + gap * 2f, size.y + gap * 2f);
        }

        // Highest priority draws last (on top). Reordering dirties the canvas, so only
        // touch the hierarchy when the order actually changed.
        private void ApplyDrawOrder()
        {
            bool same = drawOrder.Count == items.Count;
            if (same)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (drawOrder[i] == items[i].rect) continue;
                    same = false;
                    break;
                }
            }
            if (same) return;

            drawOrder.Clear();
            for (int i = items.Count - 1; i >= 0; i--) items[i].rect.SetAsLastSibling();
            for (int i = 0; i < items.Count; i++) drawOrder.Add(items[i].rect);
        }
    }

    /// <summary>
    /// Bin count for a histogram, by the Freedman-Diaconis rule: bin width
    /// 2·IQR/∛n, which adapts to how spread the data actually is instead of only
    /// to how many rows there are. Falls back to Sturges when the IQR is zero
    /// (more than half the values identical), and is clamped to the range the
    /// visualizer can draw legibly.
    /// <para>
    /// A fixed count treats 20 rows and 8000 rows the same way: eight bars either
    /// hide the shape of a large file or invent detail a small one does not have.
    /// </para>
    /// </summary>
    public static int SuggestBinCount(double[] values, int min, int max)
    {
        if (values == null || values.Length < 2) return min;

        var sorted = (double[])values.Clone();
        System.Array.Sort(sorted);
        double range = sorted[sorted.Length - 1] - sorted[0];
        if (range <= 0) return min;

        double q1 = sorted[Mathf.Clamp(Mathf.FloorToInt(0.25f * (sorted.Length - 1)), 0, sorted.Length - 1)];
        double q3 = sorted[Mathf.Clamp(Mathf.FloorToInt(0.75f * (sorted.Length - 1)), 0, sorted.Length - 1)];
        double iqr = q3 - q1;

        int bins;
        if (iqr > 1e-12)
        {
            double width = 2.0 * iqr / System.Math.Pow(sorted.Length, 1.0 / 3.0);
            bins = width > 1e-12 ? Mathf.CeilToInt((float)(range / width)) : min;
        }
        else
        {
            bins = Mathf.CeilToInt(Mathf.Log(sorted.Length, 2f)) + 1;
        }

        // Freedman-Diaconis assumes plenty of rows, and on a short or a repetitive
        // column it asks for more bars than the data can fill: 79 bins for 20 rows,
        // or 14 for a column that only ever holds 0 and 1. Two ceilings fix that —
        // never more bars than the square root of the sample, and never more than
        // the column has distinct values.
        int sampleCap = Mathf.CeilToInt(Mathf.Sqrt(sorted.Length));
        int valueCap = CountDistinct(sorted, max + 1);
        int ceiling = Mathf.Max(min, Mathf.Min(Mathf.Min(sampleCap, valueCap), max));
        return Mathf.Clamp(bins, min, ceiling);
    }

    /// <summary>
    /// Distinct values in a numeric column, giving up as soon as
    /// <paramref name="stopAt"/> is reached so a continuous column costs nothing.
    /// </summary>
    public static int CountDistinct(double[] values, int stopAt)
    {
        if (values == null || values.Length == 0) return 0;
        var seen = new HashSet<double>();
        for (int i = 0; i < values.Length; i++)
        {
            seen.Add(values[i]);
            if (seen.Count >= stopAt) break;
        }
        return seen.Count;
    }

    /// <summary>
    /// Warning for a column with only a handful of distinct values drawn as a
    /// series. Averaging a 0/1 column into buckets turns it into a rate, which
    /// looks like a trend and is mostly sampling noise, so say so where it is read.
    /// </summary>
    public static string LowCardinalityNote(int distinctValues, int rowsPerPoint)
    {
        if (distinctValues > 2) return "";
        return rowsPerPoint > 1
            ? string.Format(" | binary column: each point is the share of 1s across {0} rows, not a value", rowsPerPoint)
            : " | binary column: only two values, the shape is not a trend";
    }

    public static string FormatSmart(double v, bool normalized)
    {
        if (normalized) return v.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        double a = System.Math.Abs(v);
        if (a >= 1000) return v.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        if (a >= 100) return v.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        return v.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
    }

    // Sequential ramp for counts and densities. It replaces a blue -> grey -> orange
    // diverging ramp, which told the eye there was a meaningful middle value when a
    // count has none: the old centre was just maxCount/2. This one is monotonic in
    // luminance (deep blue -> purple -> orange -> yellow), so "brighter" always reads
    // as "more" — in greyscale, for a deuteranope, and through the washed-out
    // pass-through of an AR device, where the diverging version lost its midpoint.
    private static readonly Color[] DensityRamp = new Color[]
    {
        new Color(0.050f, 0.030f, 0.528f),  // 0.00 — deep blue
        new Color(0.494f, 0.012f, 0.658f),  // 0.25 — purple
        new Color(0.798f, 0.280f, 0.470f),  // 0.50 — magenta
        new Color(0.973f, 0.585f, 0.255f),  // 0.75 — orange
        new Color(0.940f, 0.975f, 0.131f),  // 1.00 — yellow
    };

    public static Color DensityColor(float t)
    {
        float scaled = Mathf.Clamp01(t) * (DensityRamp.Length - 1);
        int i = Mathf.Min((int)scaled, DensityRamp.Length - 2);
        return Color.Lerp(DensityRamp[i], DensityRamp[i + 1], scaled - i);
    }

    // Ordered so that every prefix is as separable as possible: taking the first 3
    // colours for K=3 gives the 3 most distinct, and so on up to 10. Chosen by
    // maximising the smallest CIELAB distance over the prefix, measured in normal
    // vision *and* under deuteranope/protanope simulation, so raising K never
    // produces two groups that read as the same colour. The previous palette was
    // print-oriented and collapsed badly: from K=6 on, two of its colours were
    // 5.8 apart for a deuteranope, which is indistinguishable.
    private static readonly Color[] ClusterPalette = new Color[]
    {
        new Color(1.00f, 0.25f, 0.40f),   // 1 — coral red
        new Color(0.10f, 0.37f, 1.00f),   // 2 — strong blue
        new Color(0.74f, 0.90f, 0.09f),   // 3 — lime
        new Color(0.10f, 0.91f, 1.00f),   // 4 — cyan
        new Color(0.80f, 0.08f, 0.73f),   // 5 — magenta
        new Color(0.80f, 0.44f, 0.08f),   // 6 — amber
        new Color(0.10f, 0.64f, 1.00f),   // 7 — sky blue
        new Color(0.09f, 0.90f, 0.66f),   // 8 — turquoise
        new Color(0.80f, 0.44f, 0.66f),   // 9 — dusty pink
        new Color(0.80f, 0.80f, 0.44f),   // 10 — khaki
    };

    /// <summary>
    /// Colour for group <paramref name="i"/>. It took a `total` parameter that it
    /// never read past a guard, which suggested K changed the answer: it does not,
    /// and deliberately so -- the palette above is ordered so that every prefix is
    /// already the most separable set of that size, which is what keeps a group the
    /// same colour when K changes.
    /// </summary>
    public static Color ClusterColor(int i)
    {
        return ClusterPalette[((i % ClusterPalette.Length) + ClusterPalette.Length) % ClusterPalette.Length];
    }

    public static Color Diverging(float r, Color neg, Color zero, Color pos)
    {
        float t = Mathf.Clamp01(Mathf.Abs(r));
        return r >= 0 ? Color.Lerp(zero, pos, t) : Color.Lerp(zero, neg, t);
    }

    public static string Pct(int part, int total)
    {
        if (total <= 0) return "0%";
        return (100f * part / total).ToString("0.#") + "%";
    }

    public static void Percentiles(double[] vals, double pLow, double pHigh, out double low, out double high)
    {
        // An empty array made Mathf.Clamp(x, 0, -1) return -1 and the indexer throw
        // IndexOutOfRangeException; every caller reaches this with data straight out
        // of a CSV, so an all-null column was enough to take the visualizer down.
        low = 0; high = 0;
        if (vals == null || vals.Length == 0) return;

        double[] s = (double[])vals.Clone();
        System.Array.Sort(s);
        low = s[Mathf.Clamp(Mathf.FloorToInt((float)(pLow * (s.Length - 1))), 0, s.Length - 1)];
        high = s[Mathf.Clamp(Mathf.FloorToInt((float)(pHigh * (s.Length - 1))), 0, s.Length - 1)];
    }

    /// <summary>
    /// Pearson correlation between two equally indexed series. Lived as three
    /// byte-identical private copies (CorrelationVisualizer,
    /// CorrelationNetworkVisualizer and DataProcessor); one definition means one
    /// place to fix if the numerics ever need to change.
    /// </summary>
    public static double PearsonCorrelation(double[] x, double[] y)
    {
        if (x == null || y == null) return 0;
        int n = System.Math.Min(x.Length, y.Length);
        if (n < 2) return 0;

        double meanX = 0, meanY = 0;
        for (int k = 0; k < n; k++) { meanX += x[k]; meanY += y[k]; }
        meanX /= n; meanY /= n;

        double num = 0, denomX = 0, denomY = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = x[i] - meanX, dy = y[i] - meanY;
            num += dx * dy; denomX += dx * dx; denomY += dy * dy;
        }
        double denom = System.Math.Sqrt(denomX * denomY);
        return denom < 1e-12 ? 0 : num / denom;
    }

    public static double Median(double[] vals)
    {
        if (vals == null || vals.Length == 0) return 0;
        double[] s = (double[])vals.Clone();
        System.Array.Sort(s);
        int m = s.Length / 2;
        return s.Length % 2 == 1 ? s[m] : (s[m - 1] + s[m]) * 0.5;
    }

    // ── Runtime material ownership ────────────────────────────────────────────
    //
    // Unity only appends "(Instance)" to the clone that the `renderer.material`
    // GETTER creates. A `new Material(...)` handed to the setter keeps the shader's
    // name, so the old "name ends with (Instance)" test never matched the materials
    // the visualizers actually build -- one per grid line, per tree branch, per
    // network edge, rebuilt on every single render and never reclaimed.
    //
    // Create runtime materials through CreateMaterial() and DestroySpawned() will
    // reclaim them along with the GameObject that carries them.
    private static readonly HashSet<Material> runtimeMaterials = new HashSet<Material>();

    /// <summary>New material from a shader, tracked so DestroySpawned reclaims it.</summary>
    public static Material CreateMaterial(Shader shader)
    {
        if (shader == null) return null;
        return Register(new Material(shader));
    }

    /// <summary>New material copied from another, tracked so DestroySpawned reclaims it.</summary>
    public static Material CreateMaterial(Material source)
    {
        if (source == null) return null;
        return Register(new Material(source));
    }

    /// <summary>Takes ownership of a material created elsewhere.</summary>
    public static Material Register(Material mat)
    {
        if (mat != null) runtimeMaterials.Add(mat);
        return mat;
    }

    /// <summary>
    /// First shader in <paramref name="names"/> that exists. Every visualizer had
    /// its own Shader.Find fallback ladder written out by hand.
    /// </summary>
    public static Shader FindShader(params string[] names)
    {
        if (names == null) return null;
        for (int i = 0; i < names.Length; i++)
        {
            Shader s = Shader.Find(names[i]);
            if (s != null) return s;
        }
        return null;
    }

    /// <summary>Unlit-ish shader used for grid lines and flat backgrounds.</summary>
    public static Shader DefaultLineShader() =>
        FindShader("Sprites/Default", "Unlit/Color", "Universal Render Pipeline/Unlit", "Standard");

    /// <summary>
    /// Destroys every GameObject a visualizer spawned and empties the list.
    /// <para>
    /// Also destroys the materials those objects instantiated. Reading
    /// <c>renderer.material</c> (as the visualizers do to tint a bar) clones the
    /// shared material, and Unity does not reclaim that clone when the GameObject
    /// dies — it leaks for the rest of the session, once per bar, per render.
    /// </para>
    /// <para>
    /// Use this instead of hand-rolling the loop: OutlierVisualizer.Clear() used to
    /// call spawned.Clear() with no Destroy at all, so every render leaked its
    /// anchors and labels.
    /// </para>
    /// </summary>
    public static void DestroySpawned(List<GameObject> spawned)
    {
        if (spawned == null) return;
        for (int i = 0; i < spawned.Count; i++) DestroyWithMaterials(spawned[i]);
        spawned.Clear();
    }

    /// <summary>
    /// Destroys one GameObject and reclaims the runtime materials it carries. Use
    /// this instead of Object.Destroy for anything a visualizer built itself but
    /// keeps outside its <c>spawned</c> list (ribbons, surface meshes, towers):
    /// those paths destroyed the object and leaked its material.
    /// </summary>
    public static void DestroyWithMaterials(GameObject go)
    {
        if (go == null) return;

        var renderers = go.GetComponentsInChildren<Renderer>(true);
        for (int r = 0; r < renderers.Length; r++)
        {
            Renderer rend = renderers[r];
            if (rend == null) continue;
            Material[] mats = rend.sharedMaterials;
            for (int m = 0; m < mats.Length; m++)
            {
                Material mat = mats[m];
                if (mat == null) continue;
                // Reclaim two kinds of material and nothing else: the ones we
                // created ourselves (registry) and the clones Unity made when
                // someone read renderer.material (the "(Instance)" suffix).
                // Destroying a shared project material would corrupt the asset.
                bool owned = runtimeMaterials.Remove(mat);
                if (owned || mat.name.EndsWith("(Instance)")) Object.Destroy(mat);
            }
        }

        Object.Destroy(go);
    }

    // Small world anchor parented to the visualizer, tracked in spawned so Clear() removes it.
    public static Transform Anchor(Transform parent, List<GameObject> spawned, Vector3 localPos, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        spawned.Add(go);
        return go.transform;
    }

    // Grey semitransparent floor so bars stand out (same look as Joint's floor).
    // Uses a flat cube with a transparent material; tracked in spawned so Clear() removes it.
    public static void GreyBackground(Transform parent, List<GameObject> spawned, float width, float depth, float y = -0.002f)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "GreyBackground";
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, y, 0f);
        go.transform.localScale = new Vector3(Mathf.Max(0.01f, width), 0.004f, Mathf.Max(0.01f, depth));
        var col = go.GetComponent<Collider>();
        if (col != null) Object.Destroy(col);
        var rend = go.GetComponent<Renderer>();
        if (rend != null)
        {
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            Material mat = CreateMaterial(DefaultLineShader());
            if (mat != null)
            {
                mat.color = new Color(0.5f, 0.5f, 0.55f, 0.35f);
                rend.material = mat;
            }
        }
        spawned.Add(go);
    }
}
