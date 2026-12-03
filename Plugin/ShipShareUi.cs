using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UI;

namespace CrapMechanics
{
    /// <summary>0.31.40 Ship Share, round 2 (Andre: "a little icon to click besides Ctrl+E, and do I have to move the file to the Inbox in
    /// Explorer?"): buttons in the game's blueprint menu, the exported file put in the Windows clipboard (Ctrl+V in Discord) and an
    /// "Import ship" button that opens the Windows file window in Downloads. The buttons are copies of the game's own buttons (same look);
    /// the share icon is drawn by the mod (no font glyph needed).</summary>
    internal static partial class ShipShare
    {
        const string ItemButtonName = "CM_ShareButton", ImportButtonName = "CM_ImportButton";
        static float tUi = 9f; static int uiErr; static bool loggedItem, loggedImport;
        static readonly ConcurrentQueue<Action> queued = new ConcurrentQueue<Action>();
        static bool refreshMenu;
        static readonly System.Collections.Generic.List<(UIBlueprintSave item, GameObject go)> shareButtons = new System.Collections.Generic.List<(UIBlueprintSave, GameObject)>();
        /// <summary>Every frame with the menu open: each share icon is shown while the mouse is on its blueprint (like Load / Save / Delete).</summary>
        static void HoverStep()
        {
            for (int i = shareButtons.Count - 1; i >= 0; i--)
            {
                var (item, go) = shareButtons[i];
                bool alive; try { alive = item != null && go != null; } catch (Exception) { alive = false; }
                if (!alive) { shareButtons.RemoveAt(i); continue; }
                bool want; try { want = item._isMouseOver; } catch (Exception) { shareButtons.RemoveAt(i); continue; }
                if (go.activeSelf != want) go.SetActive(want);
            }
        }
        /// <summary>The game's blueprint menu reads the *.bpmeta files in OnEnable and drops its items in OnDisable (UIBlueprintMenu.asm):
        /// switching it off and on in the same frame is what closing and opening it does, so a ship just imported shows up at once.</summary>
        static void RefreshMenu()
        {
            try { var m = UIManager._singleton._blueprintMenu; if (m == null) return; var go = m.gameObject; go.SetActive(false); go.SetActive(true); ModLog.Info("share: blueprint menu reopened (new ship listed)"); }
            catch (Exception ex) { ModLog.Warn("share: reopening the blueprint menu: " + ex.Message); Toast(T("SC_Share_Reopen", "(close and reopen the menu)")); }
        }
        static void RunQueued() { while (queued.TryDequeue(out var a)) { try { a(); } catch (Exception ex) { ModLog.Warn("share: " + ex.Message); } } }

        /// <summary>Twice a second while the blueprint menu is open: adds the buttons that are missing (the game makes the items again when
        /// the menu opens and when blueprints are saved or deleted).</summary>
        static void UiStep(float dt)
        {
            tUi += dt; if (tUi < 0.5f) return; tUi = 0f;
            var m = UIManager._singleton._blueprintMenu; if (m == null) return;
            ImportButton(m);
            string dir = BlueprintsDir();
            foreach (var s in m.GetComponentsInChildren<UIBlueprintSave>(false))
            {
                if (s == null) continue;
                try { ItemButton(s, dir); } catch (Exception ex) { if (uiErr++ < 3) ModLog.Warn("share: blueprint button: " + ex.Message); }
            }
        }

        static void ItemButton(UIBlueprintSave s, string dir)
        {
            var root = s._rectTransform; if (root == null || root.Find(ItemButtonName) != null) return;
            string f = s._filenameWithoutExtension;
            if (string.IsNullOrEmpty(f) || !File.Exists(Path.Combine(dir, f + ".bp"))) return;   // the empty "new blueprint" slot
            var src = s._buttonLoad; if (src == null) return;
            var go = UnityEngine.Object.Instantiate(src.gameObject, root, false); go.name = ItemButtonName;
            var rt = go.GetComponent<RectTransform>();
            var le = go.GetComponent<LayoutElement>(); if (le == null) le = go.AddComponent<LayoutElement>(); le.ignoreLayout = true;
            rt.anchorMin = new Vector2(1f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(1f, 1f);
            rt.sizeDelta = new Vector2(34f, 34f); rt.anchoredPosition = new Vector2(-6f, -6f); rt.localScale = Vector3.one; rt.localRotation = Quaternion.identity;
            rt.SetAsLastSibling();
            foreach (var t in go.GetComponentsInChildren<TMPro.TMP_Text>(true)) t.enabled = false;
            // 0.31.40c (Andre: "the share button only showed on one blueprint"): the copy keeps the state the Load button had at that moment,
            // and the game hides an item's buttons while the mouse is not on it — copies made then were invisible for good. Fully visible
            // here; the mod shows it while the mouse is on the item, like the game's buttons (HoverStep).
            go.SetActive(true);
            foreach (var cg in go.GetComponentsInChildren<CanvasGroup>(true)) { cg.alpha = 1f; cg.interactable = true; cg.blocksRaycasts = true; }
            foreach (var g in go.GetComponentsInChildren<Image>(true)) { var c = g.color; if (c.a < 0.6f) { c.a = 0.85f; g.color = c; } g.enabled = true; g.raycastTarget = true; }
            var ic = new GameObject("CM_ShareIcon"); ic.transform.SetParent(go.transform, false);
            var irt = ic.AddComponent<RectTransform>(); irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one; irt.offsetMin = new Vector2(5f, 5f); irt.offsetMax = new Vector2(-5f, -5f);
            var img = ic.AddComponent<Image>(); img.sprite = Icon(); img.raycastTarget = false; img.preserveAspect = true; img.color = Color.white;
            var bt = go.GetComponent<Button>(); if (bt == null) bt = go.GetComponentInChildren<Button>(true);
            if (bt == null) { UnityEngine.Object.Destroy(go); return; }
            // 0.31.40d (Andre: "the button shows but can't be clicked"): a hidden Load button is not a raycast target either — the copy
            // must catch the click itself (its background takes the clicks, the icon on it does not)
            bt.onClick = new Button.ButtonClickedEvent(); bt.interactable = true; bt.enabled = true;
            { var bg = go.GetComponent<Image>(); if (bg != null) { bg.raycastTarget = true; bt.targetGraphic = bg; } }
            var item = s;
            bt.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() =>
            {
                string fb = null; try { fb = item != null ? item._filenameWithoutExtension : null; } catch (Exception) { }
                if (string.IsNullOrEmpty(fb)) return;
                try { Export(fb); } catch (Exception ex) { ModLog.Warn("share: export " + fb + ": " + ex); Toast(T("SC_Share_ExportFailed", "Export failed: {0}").Replace("{0}", ex.Message)); }
            }));
            shareButtons.Add((item, go)); go.SetActive(item._isMouseOver);
            if (!loggedItem) { loggedItem = true; ModLog.Info("share: export icon added to the blueprints (item " + root.rect.width.ToString("F0") + "x" + root.rect.height.ToString("F0") + " px, copied from the Load button " + src.GetComponent<RectTransform>().rect.size + ")"); }
        }

        static void ImportButton(UIBlueprintMenu m)
        {
            var src = m._buttonWorkshop; if (src == null) return;
            var parent = src.transform.parent; if (parent == null || parent.Find(ImportButtonName) != null) return;
            var go = UnityEngine.Object.Instantiate(src.gameObject, parent, false); go.name = ImportButtonName;
            go.transform.SetSiblingIndex(src.transform.GetSiblingIndex() + 1);
            var label = go.GetComponentInChildren<TMPro.TMP_Text>(true);
            if (label != null)
            {
                var loc = label.TryCast<TMProLocalizedText>(); if (loc != null) loc._initLocalizationKey = "SC_Share_ImportButton";
                label.text = T("SC_Share_ImportButton", "Import ship");
            }
            var bt = go.GetComponent<Button>(); if (bt == null) bt = go.GetComponentInChildren<Button>(true);
            if (bt == null) { UnityEngine.Object.Destroy(go); return; }
            bt.onClick = new Button.ButtonClickedEvent(); bt.interactable = true;
            bt.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)OpenImportDialog);
            // no layout group above the Workshop button: put ours right under it (its own height + 6 px)
            var rt = go.GetComponent<RectTransform>(); var srt = src.GetComponent<RectTransform>();
            bool layout = parent.GetComponent<HorizontalOrVerticalLayoutGroup>() != null || parent.GetComponent<GridLayoutGroup>() != null;
            if (!layout && rt != null && srt != null) rt.anchoredPosition = srt.anchoredPosition + new Vector2(0f, -(srt.rect.height + 6f));
            if (!loggedImport) { loggedImport = true; ModLog.Info("share: 'Import ship' button added next to the Workshop button (parent '" + parent.name + "', " + (layout ? "layout group" : "no layout group: placed under it") + ", Workshop button at " + (srt != null ? srt.anchoredPosition + " " + srt.rect.size : "?") + ")"); }
        }

        // ------------------------------------------------------------------ the Windows file window (its own thread: the game keeps drawing)
        static volatile bool dialogOpen;
        static void OpenImportDialog()
        {
            if (dialogOpen) return; dialogOpen = true;
            IntPtr owner = IntPtr.Zero; try { owner = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; } catch (Exception) { }
            string start = Downloads(), title = T("SC_Share_ImportTitle", "Import a shared ship (.aupship)");
            var th = new System.Threading.Thread(() =>
            {
                try
                {
                    var files = PickFiles(owner, start, title);
                    if (files != null && files.Length > 0) queued.Enqueue(() => { foreach (var f in files) ImportPicked(f); });
                }
                catch (Exception ex) { queued.Enqueue(() => ModLog.Warn("share: file window: " + ex.Message)); }
                finally { dialogOpen = false; }
            });
            th.SetApartmentState(System.Threading.ApartmentState.STA); th.IsBackground = true; th.Start();
        }
        /// <summary>The picked file is left where it is (it is yours, in Downloads); only the Inbox files are moved.</summary>
        static void ImportPicked(string f)
        {
            try { Import(f); }
            catch (Exception ex) { ModLog.Warn("share: import " + f + " failed: " + ex.Message); Toast(T("SC_Share_ImportFailedPick", "Import failed: {0}").Replace("{0}", Path.GetFileName(f)) + " — " + ex.Message); }
        }
        static string Downloads()
        {
            try
            {
                var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
                if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) == 0 && p != IntPtr.Zero) { string s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); if (Directory.Exists(s)) return s; }
            }
            catch (Exception) { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        static string[] PickFiles(IntPtr owner, string dir, string title)
        {
            const int Max = 32768;
            IntPtr buf = Marshal.AllocHGlobal(Max * 2);
            try
            {
                for (int i = 0; i < Max; i++) Marshal.WriteInt16(buf, i * 2, 0);
                var ofn = new OPENFILENAME();
                ofn.lStructSize = Marshal.SizeOf<OPENFILENAME>(); ofn.hwndOwner = owner;
                ofn.lpstrFilter = "Crap Mechanics ship (*.aupship)\0*.aupship\0\0"; ofn.nFilterIndex = 1;
                ofn.lpstrFile = buf; ofn.nMaxFile = Max; ofn.lpstrInitialDir = dir; ofn.lpstrTitle = title;
                ofn.Flags = 0x00080000 | 0x00000200 | 0x00001000 | 0x00000800 | 0x00000008;   // EXPLORER | ALLOWMULTISELECT | FILEMUSTEXIST | PATHMUSTEXIST | NOCHANGEDIR
                if (!GetOpenFileNameW(ref ofn)) return null;
                // one file: "C:\dir\file.aupship\0\0"; several: "C:\dir\0a.aupship\0b.aupship\0\0"
                var parts = new System.Collections.Generic.List<string>(); int o = 0;
                while (o < Max)
                {
                    string s = Marshal.PtrToStringUni(buf + o * 2); if (string.IsNullOrEmpty(s)) break;
                    parts.Add(s); o += s.Length + 1;
                }
                if (parts.Count == 0) return null;
                if (parts.Count == 1) return new[] { parts[0] };
                var r = new string[parts.Count - 1]; for (int i = 1; i < parts.Count; i++) r[i - 1] = Path.Combine(parts[0], parts[i]);
                return r;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // ------------------------------------------------------------------ the exported file in the clipboard (CF_HDROP, like Explorer's Copy)
        static bool CopyFileToClipboard(string path)
        {
            IntPtr owner = IntPtr.Zero; try { owner = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; } catch (Exception) { }
            bool open = false;
            for (int i = 0; i < 5 && !open; i++) { open = OpenClipboard(owner); if (!open) System.Threading.Thread.Sleep(20); }
            if (!open) return false;
            try
            {
                EmptyClipboard();
                // DROPFILES { DWORD pFiles = 20; POINT pt; BOOL fNC; BOOL fWide = 1 } + the path in UTF-16 + "\0\0"
                var chars = (path + "\0\0").ToCharArray(); int size = 20 + chars.Length * 2;
                IntPtr h = GlobalAlloc(0x0042, (UIntPtr)size);   // GMEM_MOVEABLE | GMEM_ZEROINIT
                if (h == IntPtr.Zero) return false;
                IntPtr p = GlobalLock(h);
                Marshal.WriteInt32(p, 0, 20); Marshal.WriteInt32(p, 16, 1);
                Marshal.Copy(chars, 0, p + 20, chars.Length);
                GlobalUnlock(h);
                if (SetClipboardData(15, h) == IntPtr.Zero) { GlobalFree(h); return false; }   // CF_HDROP; the clipboard owns h from here
                // "Preferred DropEffect" = copy (so a paste in Explorer copies instead of moving)
                uint fmt = RegisterClipboardFormatW("Preferred DropEffect");
                IntPtr e = GlobalAlloc(0x0042, (UIntPtr)4);
                if (fmt != 0 && e != IntPtr.Zero) { IntPtr ep = GlobalLock(e); Marshal.WriteInt32(ep, 1); GlobalUnlock(e); if (SetClipboardData(fmt, e) == IntPtr.Zero) GlobalFree(e); }
                return true;
            }
            finally { CloseClipboard(); }
        }

        // ------------------------------------------------------------------ the share icon (three dots joined by two lines), drawn once
        static Sprite icon; static Texture2D iconTex;
        static Sprite Icon()
        {
            if (icon != null && iconTex != null) return icon;
            const int N = 48; iconTex = new Texture2D(N, N, TextureFormat.RGBA32, false); iconTex.hideFlags = HideFlags.HideAndDontSave; iconTex.filterMode = FilterMode.Bilinear;
            Vector2 a = new Vector2(12f, 24f), b = new Vector2(36f, 37f), c = new Vector2(36f, 11f);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    var q = new Vector2(x + 0.5f, y + 0.5f);
                    float d = Math.Min(Math.Min(Vector2.Distance(q, a), Vector2.Distance(q, b)), Vector2.Distance(q, c)) - 6f;
                    d = Math.Min(d, Math.Min(Seg(q, a, b), Seg(q, a, c)) - 1.8f);
                    float al = Mathf.Clamp01(0.5f - d);   // 1 inside, soft 1 px edge
                    iconTex.SetPixel(x, y, new Color(1f, 1f, 1f, al));
                }
            iconTex.Apply(false, false);
            icon = Sprite.Create(iconTex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f); icon.hideFlags = HideFlags.HideAndDontSave;
            return icon;
        }
        static float Seg(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t);
        }

        // ------------------------------------------------------------------ Win32
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OPENFILENAME
        {
            public int lStructSize; public IntPtr hwndOwner, hInstance; public string lpstrFilter; public IntPtr lpstrCustomFilter; public int nMaxCustFilter, nFilterIndex;
            public IntPtr lpstrFile; public int nMaxFile; public IntPtr lpstrFileTitle; public int nMaxFileTitle; public string lpstrInitialDir, lpstrTitle;
            public int Flags; public short nFileOffset, nFileExtension; public string lpstrDefExt; public IntPtr lCustData, lpfnHook; public string lpTemplateName;
            public IntPtr pvReserved; public int dwReserved, FlagsEx;
        }
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr mem);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormatW(string name);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr mem);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr mem);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr mem);
    }
}
