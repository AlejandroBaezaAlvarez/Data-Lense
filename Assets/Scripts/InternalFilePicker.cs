using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public static class InternalFilePicker
{
    static GameObject panel;

    public static void Show(Transform parent, Action<string> onPicked, Action onCancel)
    {
        Hide();
        if (parent == null)
        {
            var c = UnityEngine.Object.FindFirstObjectByType<Canvas>();
            if (c != null) parent = c.transform;
            else return;
        }

        panel = new GameObject("InternalFilePicker");
        panel.transform.SetParent(parent, false);
        var bg = panel.AddComponent<Image>();
        bg.color = new Color(0, 0, 0, 0.7f);
        var rt = panel.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

        var box = new GameObject("Box");
        box.transform.SetParent(panel.transform, false);
        var boxImg = box.AddComponent<Image>();
        boxImg.color = new Color(0.12f, 0.13f, 0.18f, 1f);
        var brt = box.GetComponent<RectTransform>();
        brt.anchorMin = new Vector2(0.5f, 0.5f); brt.anchorMax = new Vector2(0.5f, 0.5f);
        brt.sizeDelta = new Vector2(
            Mathf.Min(700, Screen.width * 0.9f),
            Mathf.Min(500, Screen.height * 0.7f)
        );
        brt.anchoredPosition = Vector2.zero;

        var title = new GameObject("Title");
        title.transform.SetParent(box.transform, false);
        var tt = title.AddComponent<TextMeshProUGUI>();
        tt.text = "Choose CSV or JSON (internal picker - works in build)";
        tt.fontSize = 20; tt.alignment = TextAlignmentOptions.Center;
        tt.color = Color.white;
        var trt = tt.GetComponent<RectTransform>();
        trt.anchorMin = new Vector2(0, 1); trt.anchorMax = new Vector2(1, 1);
        trt.offsetMin = new Vector2(10, -40); trt.offsetMax = new Vector2(-10, -10);

        var scrollGO = new GameObject("Scroll");
        scrollGO.transform.SetParent(box.transform, false);
        var srt = scrollGO.AddComponent<RectTransform>();
        srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(1, 1);
        srt.offsetMin = new Vector2(10, 54); srt.offsetMax = new Vector2(-10, -50);
        var scroll = scrollGO.AddComponent<ScrollRect>();
        scroll.horizontal = false;

        var viewport = new GameObject("Viewport");
        viewport.transform.SetParent(scrollGO.transform, false);
        var vrt = viewport.AddComponent<RectTransform>();
        vrt.anchorMin = Vector2.zero; vrt.anchorMax = Vector2.one;
        vrt.offsetMin = Vector2.zero; vrt.offsetMax = Vector2.zero;
        var mask = viewport.AddComponent<Mask>();
        mask.showMaskGraphic = false;
        var vimg = viewport.AddComponent<Image>();
        vimg.color = new Color(1, 1, 1, 0.05f);
        scroll.viewport = vrt;

        var content = new GameObject("Content");
        content.transform.SetParent(viewport.transform, false);
        var crt = content.AddComponent<RectTransform>();
        crt.anchorMin = new Vector2(0, 1); crt.anchorMax = new Vector2(1, 1);
        crt.offsetMin = new Vector2(0, 0); crt.offsetMax = new Vector2(0, 0);
        crt.pivot = new Vector2(0.5f, 1);
        var layout = content.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 6; layout.padding = new RectOffset(6, 6, 6, 6);
        layout.childForceExpandHeight = false;
        var fitter = content.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.content = crt;

        RequestStorageAccess();

        foreach (var f in CollectFiles())
            AddButton(content.transform, Path.GetFileName(f) + "\n<size=70%>" + f, f, () => { Hide(); onPicked?.Invoke(f); });

        if (crt.childCount == 0)
            AddButton(content.transform, EmptyListMessage(), "", () => { });

        AddBottomBtn(box, "CLOSE", new Vector4(0, 0, 1, 0), 10, 200, () => { Hide(); onCancel?.Invoke(); });
    }

    static void AddBottomBtn(GameObject box, string label, Vector4 hRange, float bottom, float w, Action cb)
    {
        var go = new GameObject("Btn_" + label);
        go.transform.SetParent(box.transform, false);
        var r = go.AddComponent<RectTransform>();
        r.anchorMin = new Vector2(hRange.x, hRange.y); r.anchorMax = new Vector2(hRange.z, hRange.w);
        r.offsetMin = new Vector2(10, bottom); r.offsetMax = new Vector2(-10, bottom + 34);
        var img = go.AddComponent<Image>();
        img.color = new Color(0.25f, 0.42f, 1f, 1f);
        var b = go.AddComponent<Button>();
        b.targetGraphic = img;
        var t = new GameObject("T");
        t.transform.SetParent(go.transform, false);
        var tt = t.AddComponent<TextMeshProUGUI>();
        tt.text = label; tt.fontSize = 15; tt.alignment = TextAlignmentOptions.Center; tt.color = Color.white;
        var tr = tt.GetComponent<RectTransform>();
        tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
        tr.offsetMin = Vector2.zero; tr.offsetMax = Vector2.zero;
        b.onClick.AddListener(() => cb?.Invoke());
    }

    static void AddButton(Transform content, string label, string fullPath, Action cb)
    {
        var go = new GameObject("FileBtn");
        go.transform.SetParent(content, false);
        var img = go.AddComponent<Image>();
        img.color = new Color(1, 1, 1, 0.1f);
        var b = go.AddComponent<Button>();
        b.targetGraphic = img;
        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = 52;
        var t = new GameObject("T");
        t.transform.SetParent(go.transform, false);
        var tt = t.AddComponent<TextMeshProUGUI>();
        tt.text = label; tt.fontSize = 14; tt.color = Color.white;
        var tr = tt.GetComponent<RectTransform>();
        tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
        tr.offsetMin = new Vector2(8, 2); tr.offsetMax = new Vector2(-8, -2);
        b.onClick.AddListener(() => cb?.Invoke());
    }

    /// <summary>
    /// Asks for read access to shared storage on Android. Without this the scan
    /// below silently returned nothing: the permission was never requested and,
    /// on API 33+, the old READ_EXTERNAL_STORAGE was replaced by the granular
    /// READ_MEDIA_* permissions.
    /// NOTE: even with the permission granted, Android 11+ scoped storage does not
    /// let an app enumerate arbitrary documents in shared storage. Listing
    /// Download/Documents therefore only works on API 29-30 devices; on newer ones
    /// the app-specific folder reported by EmptyListMessage() is the reliable
    /// route, and a proper fix needs a Java plugin exposing
    /// Intent.ACTION_OPEN_DOCUMENT (the Storage Access Framework), because Unity
    /// gives C# no hook for onActivityResult.
    /// </summary>
    static void RequestStorageAccess()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            // API 33+ granular permissions, then the legacy one as a fallback.
            string[] wanted =
            {
                "android.permission.READ_MEDIA_IMAGES",
                UnityEngine.Android.Permission.ExternalStorageRead,
            };
            foreach (string permission in wanted)
            {
                if (string.IsNullOrEmpty(permission)) continue;
                if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(permission))
                    UnityEngine.Android.Permission.RequestUserPermission(permission);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[InternalFilePicker] Could not request storage permission: " + e.Message);
        }
#endif
    }

    // Directories the picker scans, most useful first. Kept in one place so the
    // "nothing found" message can name them.
    static List<string> ScanRoots()
    {
        var dirs = new List<string>();
        try
        {
            // Always readable by the app itself, on every platform and API level.
            dirs.Add(Application.persistentDataPath);
            dirs.Add(Application.streamingAssetsPath);
#if UNITY_ANDROID && !UNITY_EDITOR
            // App-specific external folder (/sdcard/Android/data/<pkg>/files):
            // visible over USB/MTP, so the user can drop a CSV in it, and readable
            // without any permission at all.
            try
            {
                using (var env = new AndroidJavaClass("android.os.Environment"))
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var file = activity.Call<AndroidJavaObject>("getExternalFilesDir", (string)null))
                {
                    if (file != null) dirs.Add(file.Call<string>("getAbsolutePath"));
                }
            }
            catch { }
            // Shared folders: only enumerable on API 29-30 (see RequestStorageAccess).
            dirs.Add("/storage/emulated/0/Download");
            dirs.Add("/storage/emulated/0/Documents");
            dirs.Add("/storage/emulated/0/DataLense");
#endif
            dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home)) dirs.Add(Path.Combine(home, "Downloads"));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[InternalFilePicker] Could not resolve scan roots: " + e.Message);
        }
        return dirs;
    }

    static string EmptyListMessage()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        return "No CSV/JSON files found.\n<size=70%>Copy the file to this folder and reopen:\n" +
               Application.persistentDataPath + "</size>";
#else
        return "No CSV/JSON files found.\n<size=70%>Put them in Desktop, Documents or Downloads.</size>";
#endif
    }

    static List<string> CollectFiles()
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var d in ScanRoots())
        {
            if (string.IsNullOrEmpty(d)) continue;
            bool exists;
            try { exists = Directory.Exists(d); }
            catch { continue; }
            if (!exists) continue;

            try
            {
                foreach (var ext in new[] { "*.csv", "*.json" })
                    foreach (var f in Directory.GetFiles(d, ext, SearchOption.TopDirectoryOnly))
                    {
                        if (seen.Add(f)) found.Add(f);
                        if (found.Count >= 200) { found.Sort(); return found; }
                    }
            }
            catch (Exception e)
            {
                // Was an empty catch, which is exactly why the Android failure was
                // invisible: the permission error never reached the log.
                Debug.LogWarning("[InternalFilePicker] Could not list '" + d + "': " + e.Message);
            }
        }
        found.Sort();
        return found;
    }

    public static void Hide()
    {
        if (panel != null) { try { UnityEngine.Object.Destroy(panel); } catch { } panel = null; }
    }
}
