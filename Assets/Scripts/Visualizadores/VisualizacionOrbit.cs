using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

public class VisualizacionOrbit : MonoBehaviour
{
    [Header("Zoom")]
    [Tooltip("Zoom speed per 100 wheel units.")]
    public float zoomSpeed = 1f;
    [Tooltip("Minimum scale, as a fraction of the initial size.")]
    public float minScaleFactor = 0.3f;
    [Tooltip("Maximum scale, as a multiple of the initial size.")]
    public float maxScaleFactor = 4f;

    private Vector3 initialScale = Vector3.one;
    private bool hasInitialScale;

    // Awake, not Start: the menu resets the zoom of every orbit it can find as part
    // of tearing the visualizers down, and that can land in the same frame the AR
    // objects are switched on — before Start has run anywhere. Capturing that late
    // meant resetting to the Vector3.one placeholder instead of the authored scale,
    // which on this content is the difference between 250 and 1.
    void Awake()
    {
        if (transform.localScale.x > 0.0001f)
        {
            initialScale = transform.localScale;
            hasInitialScale = true;
        }
    }

    /// <summary>
    /// Back to the size the object was authored at. Does nothing before Awake has
    /// captured it: an object that has never been awake has never been zoomed
    /// either, and writing the placeholder over its real scale would shrink it away.
    /// </summary>
    public void ResetZoom()
    {
        if (!hasInitialScale) return;
        if (transform.localScale == initialScale) return;
        // Logged because "the zoom did not reset" is otherwise impossible to tell
        // apart from "the zoom reset and then something set it again": this fires
        // exactly once per real reset, with the value it came from.
        Debug.Log($"[Zoom] {name}: reset {transform.localScale.x:0.##} -> {initialScale.x:0.##}");
        transform.localScale = initialScale;
    }

    void Update()
    {
        // Puntero sobre la UI (panel DATA PREPROCESSING, desplegables...): la rueda y
        // el pinch son para esa UI, no para hacer zoom.
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return;

        // 1. Rueda de ratón (Editor / PC / dispositivos con ratón)
        if (Mouse.current != null)
        {
            Vector2 scroll = Mouse.current.scroll.ReadValue();
            if (scroll.y != 0f)
            {
                Vector3 s = transform.localScale;
                float factor = initialScale.x > 0.0001f ? s.x / initialScale.x : 1f;
                float target = factor * (1f + scroll.y * zoomSpeed * 0.01f);
                target = Mathf.Clamp(target, minScaleFactor, maxScaleFactor);

                float newScale = initialScale.x * target;
                if (!Mathf.Approximately(s.x, newScale))
                {
                    transform.localScale = new Vector3(newScale, newScale, newScale);
                }
            }
        }

        // 2. Pinch to zoom con dos dedos (Móviles / Touchscreen)
        var ts = Touchscreen.current;
        if (ts != null)
        {
            TouchControl a = null, b = null;
            foreach (var t in ts.touches)
            {
                if (!t.press.isPressed) continue;
                if (a == null) a = t;
                else { b = t; break; }
            }

            if (a != null && b != null)
            {
                Vector2 aPos = a.position.ReadValue();
                Vector2 bPos = b.position.ReadValue();
                Vector2 aPrev = aPos - a.delta.ReadValue();
                Vector2 bPrev = bPos - b.delta.ReadValue();

                float prevDist = Vector2.Distance(aPrev, bPrev);
                float currDist = Vector2.Distance(aPos, bPos);
                float delta = currDist - prevDist;

                if (Mathf.Abs(delta) >= 0.1f)
                {
                    Vector3 s = transform.localScale;
                    float factor = initialScale.x > 0.0001f ? s.x / initialScale.x : 1f;
                    float target = factor * (1f + delta * zoomSpeed * 0.001f);
                    target = Mathf.Clamp(target, minScaleFactor, maxScaleFactor);

                    float newScale = initialScale.x * target;
                    if (!Mathf.Approximately(s.x, newScale))
                    {
                        transform.localScale = new Vector3(newScale, newScale, newScale);
                    }
                }
            }
        }
    }
}
