using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

public static class FilePicker
{
    private const uint OFN_PATHMUSTEXIST = 0x00000800;
    private const uint OFN_FILEMUSTEXIST = 0x00001000;
    private const uint OFN_EXPLORER = 0x00080000;
    private const uint OFN_NOCHANGEDIR = 0x00000008;
    private const int MAX_PATH_LEN = 32768;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpstrFilter;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public IntPtr lpstrFileTitle;
        public int nMaxFileTitle;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpstrInitialDir;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpstrTitle;
        public uint Flags;
        public short nFileOffset;
        public short nFileExtension;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public uint FlagsEx;
    }

#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetOpenFileNameW")]
    private static extern bool GetOpenFileName(ref OpenFileName ofn);

    [DllImport("comdlg32.dll", SetLastError = true)]
    private static extern uint CommDlgExtendedError();

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);
    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    private const uint COINIT_APARTMENTTHREADED = 0x2;
    private const uint COINIT_DISABLE_OLE1DDE = 0x4;

    private const uint FOS_PATHMUSTEXIST = 0x00000800;
    private const uint FOS_FILEMUSTEXIST = 0x00001000;
    private const uint FOS_FORCEFILESYSTEM = 0x00000040;
    private const uint FOS_NOCHANGEDIR = 0x00000008;
    private const int S_OK = 0;
    private const int HRESULT_CANCELLED = unchecked((int)0x800704C7);
    // SIGDN_FILESYSPATH: ask IShellItem for a real filesystem path.
    private const int SIGDN_FILESYSPATH = unchecked((int)0x80058000);

    private static readonly Guid CLSID_FileOpenDialog = new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    private static readonly Guid IID_IFileOpenDialog = new Guid("D57C7288-D4AD-4768-BE02-9D969532D960");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct COMDLG_FILTERSPEC
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pszName;
        [MarshalAs(UnmanagedType.LPWStr)] public string pszSpec;
    }

    // IMPORTANT: for a ComImport interface declared as InterfaceIsIUnknown, the
    // method ORDER *is* the vtable layout — the names mean nothing to the runtime.
    // Every method must be listed, in exactly the order of ShObjIdl.h, starting
    // with IModalWindow::Show which IFileDialog derives from.
    //
    // The previous declaration omitted GetFolder, GetCurrentSelection, GetFileName
    // and Close, and placed SetDefaultExtension in slot 10. Everything from slot 10
    // on was therefore shifted: SetTitle() actually invoked SetFileName() (the
    // title showed up in the file-name box) and GetResult() actually invoked
    // SetOkButtonLabel(), so the out parameter was never written, `item` stayed
    // null, and the picker reported "cancelled" for every successful selection.
    [ComImport, Guid("42F85136-DB40-4390-9C9B-D3AE42CFA6B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        // IModalWindow
        [PreserveSig] int Show(IntPtr parent);
        // IFileDialog
        void SetFileTypes(uint cFileTypes, [MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IntPtr psi);
        void SetFolder(IntPtr psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IntPtr psi, int alignment);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close([MarshalAs(UnmanagedType.Error)] int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter([MarshalAs(UnmanagedType.Interface)] object pFilter);
    }

    // IFileOpenDialog adds GetResults/GetSelectedItems after IFileDialog. They are
    // only needed for multi-select, but they are declared so the vtable stays
    // honest if someone adds multi-select later.
    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog : IFileDialog
    {
        void GetResults([MarshalAs(UnmanagedType.Interface)] out object ppenum);
        void GetSelectedItems([MarshalAs(UnmanagedType.Interface)] out object ppsai);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(int sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IntPtr psi, uint hint, out int piOrder);
    }

    [DllImport("ole32.dll", PreserveSig = false)]
    private static extern void CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IFileOpenDialog ppv);

    private static bool TryModernDialog(IntPtr owner, out string picked, out bool cancelled)
    {
        picked = null; cancelled = false;
        bool comInit = false;
        IFileOpenDialog dlg = null;
        IShellItem item = null;
        try
        {
            int hrInit = CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
            comInit = (hrInit == S_OK || hrInit == 1); // S_OK or S_FALSE (already init)
            var clsid = CLSID_FileOpenDialog;
            var iid = IID_IFileOpenDialog;
            CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out dlg);
            if (dlg == null) return false;
            dlg.SetOptions(FOS_PATHMUSTEXIST | FOS_FILEMUSTEXIST | FOS_FORCEFILESYSTEM | FOS_NOCHANGEDIR);
            dlg.SetTitle("Select data file (CSV or JSON)");
            dlg.SetFileTypes(3, new[]
            {
                new COMDLG_FILTERSPEC { pszName = "Data files (*.csv;*.json)", pszSpec = "*.csv;*.json" },
                new COMDLG_FILTERSPEC { pszName = "CSV (*.csv)", pszSpec = "*.csv" },
                new COMDLG_FILTERSPEC { pszName = "JSON (*.json)", pszSpec = "*.json" },
            });
            int hr = dlg.Show(owner);
            if (hr == HRESULT_CANCELLED) { cancelled = true; return false; }
            if (hr != S_OK) return false;
            dlg.GetResult(out item);
            // A null result here is a failure of this dialog, not a user cancel:
            // reporting it as a cancel suppressed the legacy fallback below.
            if (item == null) return false;
            item.GetDisplayName(SIGDN_FILESYSPATH, out string p);
            picked = p;
            return !string.IsNullOrEmpty(picked);
        }
        catch { return false; }
        finally
        {
            if (item != null) Marshal.ReleaseComObject(item);
            if (dlg != null) Marshal.ReleaseComObject(dlg);
            if (comInit) CoUninitialize();
        }
    }

    private static bool TryLegacyDialog(IntPtr owner, out string picked, out uint extErr)
    {
        picked = null; extErr = 0;
        IntPtr fileBuf = IntPtr.Zero;
        IntPtr titleBuf = IntPtr.Zero;
        try
        {
            int bytes = MAX_PATH_LEN * 2;
            fileBuf = Marshal.AllocHGlobal(bytes);
            titleBuf = Marshal.AllocHGlobal(bytes);
            for (int i = 0; i < bytes; i += 2) { Marshal.WriteInt16(fileBuf, i, 0); Marshal.WriteInt16(titleBuf, i, 0); }

            var ofn = new OpenFileName();
            ofn.lStructSize = Marshal.SizeOf(typeof(OpenFileName));
            ofn.hwndOwner = owner;
            ofn.lpstrFilter = "Data files (*.csv;*.json)\0*.csv;*.json\0CSV (*.csv)\0*.csv\0JSON (*.json)\0*.json\0All (*.*)\0*.*\0";
            ofn.nFilterIndex = 1;
            ofn.lpstrFile = fileBuf;
            ofn.nMaxFile = MAX_PATH_LEN;
            ofn.lpstrFileTitle = titleBuf;
            ofn.nMaxFileTitle = MAX_PATH_LEN;
            ofn.lpstrTitle = "Select data file (CSV or JSON)";
            ofn.Flags = OFN_EXPLORER | OFN_PATHMUSTEXIST | OFN_FILEMUSTEXIST | OFN_NOCHANGEDIR;

            bool ok = GetOpenFileName(ref ofn);
            if (!ok)
            {
                try { extErr = CommDlgExtendedError(); } catch { }
                return false;
            }
            picked = Marshal.PtrToStringUni(fileBuf);
            return !string.IsNullOrEmpty(picked);
        }
        catch { return false; }
        finally
        {
            if (fileBuf != IntPtr.Zero) Marshal.FreeHGlobal(fileBuf);
            if (titleBuf != IntPtr.Zero) Marshal.FreeHGlobal(titleBuf);
        }
    }
#endif

    public static bool TryPickDataFile(out string path)
    {
        path = null;

#if UNITY_EDITOR
        string editorPath = EditorUtility.OpenFilePanelWithFilters(
            "Select data file (CSV or JSON)",
            "",
            new[] { "Data files (*.csv;*.json)", "csv,json", "CSV (*.csv)", "csv", "JSON (*.json)", "json" });
        if (string.IsNullOrEmpty(editorPath)) return false;
        path = editorPath;
        return true;
#elif UNITY_STANDALONE_WIN
        // Igual que en editor: dialogo nativo bloqueante en el hilo principal, sin popups ni fallback.
        IntPtr owner = IntPtr.Zero;
        try { owner = GetActiveWindow(); } catch { }

        if (TryModernDialog(owner, out string modernPath, out bool modernCancel))
        {
            path = modernPath;
            return true;
        }
        if (modernCancel) return false;

        // Si el moderno no esta disponible, legacy. Si owner falla, reintentar sin owner.
        if (TryLegacyDialog(owner, out string legacyPath, out uint err))
        {
            path = legacyPath;
            return true;
        }
        if (err != 0 && owner != IntPtr.Zero)
        {
            if (TryLegacyDialog(IntPtr.Zero, out string retryPath, out uint err2))
            {
                path = retryPath;
                return true;
            }
            err = err2;
        }
        if (err != 0) Debug.LogWarning("[FilePicker] comdlg32 error 0x" + err.ToString("X8"));
        else Debug.Log("[FilePicker] canceled by user (or no selection).");
        return false;
#elif UNITY_ANDROID
        // En Android no existe comdlg32.dll (dialogo nativo de Windows).
        // Se usa el InternalFilePicker (selector interno), cuyo resultado llega
        // por callback, no por return directo. Main_Menu ya gestiona ese callback.
        Debug.Log("[FilePicker] Android: usar InternalFilePicker (callback), no dialogo nativo.");
        return false;
#else
        Debug.LogError("[FilePicker] Editor and Standalone Windows only.");
        return false;
#endif
    }
}
