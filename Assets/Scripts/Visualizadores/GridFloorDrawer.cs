using System.Collections.Generic;
using UnityEngine;

public class GridFloorDrawer : MonoBehaviour
{
    public int lines = 5;
    public float footprint = 1f;
    public Color gridColor = new Color(0.3f, 0.6f, 1f, 0.5f);
    public float lineScale = 0.03f;

    [Tooltip("Background plane that resizes to match the grid (assumes Unity standard plane, 10x10 units).")]
    public Transform backgroundPlane;

    private List<GameObject> spawned = new List<GameObject>();
    // Whether a visualizer currently wants a floor at all, as opposed to whether it
    // is being shown right now. Disabling this component hides a floor that is still
    // wanted (the marker went out of view); ClearGrid is what says it is not wanted
    // any more, and nothing brings that one back but another Redraw.
    private bool gridWanted;

    void Start()
    {
        // Start empty: the grid only appears once a visualizer renders real data.
        Clear();
        if (backgroundPlane != null) backgroundPlane.gameObject.SetActive(false);
    }

    // Callers all over the visualizers write `gridFloorDrawer.enabled = isTracked`
    // meaning "hide the floor while the marker is out of view". That did nothing at
    // all: this component has no per-frame work, so disabling it left every grid
    // line and the base plane on screen — they are plain child objects, and unlike
    // the visualizers' own spawned objects nothing was switching them off. Honouring
    // the flag here makes those fifteen call sites mean what they say.
    void OnEnable()  => ApplyVisibility(true);
    void OnDisable() => ApplyVisibility(false);

    private void ApplyVisibility(bool visible)
    {
        bool show = visible && gridWanted;
        foreach (var go in spawned) if (go != null) go.SetActive(show);
        if (backgroundPlane != null && backgroundPlane.gameObject.activeSelf != show)
            backgroundPlane.gameObject.SetActive(show);
    }

    public void Redraw(float width, float depth)
    {
        Clear();
        gridWanted = true;

        width = Mathf.Max(0.001f, width);
        depth = Mathf.Max(0.001f, depth);

        if (backgroundPlane != null)
        {
            if (!backgroundPlane.gameObject.activeSelf) backgroundPlane.gameObject.SetActive(true);
            backgroundPlane.localScale = new Vector3(width / 10f, backgroundPlane.localScale.y, depth / 10f);
        }

        int lineCount = Mathf.Max(1, lines);
        float stepX = width / lineCount;
        float stepZ = depth / lineCount;
        float halfWidth = width / 2f;
        float halfDepth = depth / 2f;
        float lineWidth = lineScale * Mathf.Max(width, depth);

        for (int i = 0; i <= lineCount; i++)
        {
            float x = -halfWidth + i * stepX;
            CreateLine(new Vector3(x, 0, -halfDepth), new Vector3(x, 0, halfDepth), lineWidth);

            float z = -halfDepth + i * stepZ;
            CreateLine(new Vector3(-halfWidth, 0, z), new Vector3(halfWidth, 0, z), lineWidth);
        }

        // A floor drawn while hidden (a render that landed on a frame the marker was
        // out of view) must come out hidden, not pop into sight on its own.
        ApplyVisibility(enabled);
    }

    void CreateLine(Vector3 start, Vector3 end, float width)
    {
        GameObject lineObj = new GameObject("GridLine");
        lineObj.transform.SetParent(transform, false);
        LineRenderer lr = lineObj.AddComponent<LineRenderer>();
        lr.material = VisualizerUX.CreateMaterial(VisualizerUX.DefaultLineShader());
        lr.startColor = gridColor;
        lr.endColor = gridColor;
        lr.startWidth = width;
        lr.endWidth = width;
        lr.positionCount = 2;
        lr.useWorldSpace = false;
        lr.SetPosition(0, start);
        lr.SetPosition(1, end);
        spawned.Add(lineObj);
    }

    void Clear()
    {
        VisualizerUX.DestroySpawned(spawned);
    }

    /// <summary>
    /// Takes the floor away for good: no lines, no base plane, and nothing left for
    /// a later SetVisible to bring back. This is what a visualizer being torn down
    /// calls, as opposed to one that is merely out of view.
    /// </summary>
    public void ClearGrid()
    {
        Clear();
        gridWanted = false;
        if (backgroundPlane != null) backgroundPlane.gameObject.SetActive(false);
    }
}
