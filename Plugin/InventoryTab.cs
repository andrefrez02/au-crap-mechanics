using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace CrapMechanics
{
    /// <summary>"Mechanics" tab in the garage inventory.
    /// The inventory filters by `_categories & (1 << tab)` (tab = bit index; -1 = All). The game's categories use bits
    /// 0..8 (Frame..Other); the mod's blocks use bit 9 (512), which no game tab shows. Here I clone the button of the
    /// last tab, swap its text and click (-> ShowHeaderTab(9)), and copy the selected/unselected look from the game's tabs.
    /// 0.43.0 (Andre: the fun blocks "with a tab of their own like CM's in the inventory menu"): a second tab, "Entertainment", on bit 10
    /// (1024: the balls, the chess boards), made the same way and placed after "Mechanics".</summary>
    [HarmonyPatch]
    internal static class InventoryTab
    {
        public const int Bit = 9;          // 1 << 9 = 512 = unused SpaceshipComponentUICategory
        public const int BitFun = 10;      // 1 << 10 = 1024
        public const string Name = "Mechanics", LocKey = "MenuInventoryCatMechanics";
        static readonly int[] Bits = { Bit, BitFun };
        static readonly string[] Names = { Name, "Entertainment" }, LocKeys = { LocKey, "MenuInventoryCatEntertainment" };
        static string Text(int i) { try { var t = Localization.Get(LocKeys[i]); if (!string.IsNullOrEmpty(t) && !t.StartsWith("?")) return t; } catch (Exception) { } return Names[i]; }
        static readonly RectTransform[] ours = new RectTransform[2]; static readonly TMPro.TMP_Text[] labelText = new TMPro.TMP_Text[2]; static UIInventory inv;
        static float altSel, altUnsel; static bool didWarn;

        [HarmonyPostfix, HarmonyPatch(typeof(UIInventory), nameof(UIInventory.OnEnable))]
        static void AfterOpen(UIInventory __instance)
        {
            ModLog.Trace("InventoryTab.AfterOpen");
            try
            {
                if (ours[0] != null && inv == __instance && ours[0].gameObject != null) { Paint(__instance._currentHeaderTab); return; }
                var hs = __instance._headerItems;
                if (hs == null || hs.Length < 2) { Warn("inventory has no tabs (" + (hs == null ? "null" : hs.Length.ToString()) + ")"); return; }
                var last = hs[hs.Length - 1];
                if (last == null || last._rt == null) { Warn("game tab has no RectTransform"); return; }
                inv = __instance;
                // selected / unselected heights read from the game's tabs (the current one is selected); the width stays the layout's
                // (the parent 'Content' has HorizontalLayoutGroup, a new tab goes at the end by itself)
                int current = __instance._currentHeaderTab + 1;
                altUnsel = last._rt.sizeDelta.y; altSel = altUnsel;
                for (int i = 0; i < hs.Length; i++) if (hs[i] != null && hs[i]._rt != null) { if (i == current) altSel = hs[i]._rt.sizeDelta.y; else altUnsel = hs[i]._rt.sizeDelta.y; }
                float prefOrig = 0f, w0 = last._rt.rect.width; TMPro.TMP_Text lblOrig = null;
                try { lblOrig = last._rt.GetComponentInChildren<TMPro.TMP_Text>(true); if (lblOrig != null) prefOrig = lblOrig.GetPreferredValues(lblOrig.text).x; } catch (Exception) { }
                for (int t = 0; t < Bits.Length; t++)
                {
                    var go = UnityEngine.Object.Instantiate(last._rt.gameObject, last._rt.parent);
                    go.name = t == 0 ? "CrapMechanics_Tab" : "CrapMechanics_TabFun";
                    ours[t] = go.GetComponent<RectTransform>();
                    // the order on screen is the order of the children of 'Content' (not of _headerItems): LAST, after "Other" (0.11.2)
                    ours[t].SetAsLastSibling();
                    // text: the label is a TMProLocalizedText (the game's TextMeshProUGUI that translates itself from the key): swap the key
                    // (in Localization.json) and the text
                    labelText[t] = go.GetComponentInChildren<TMPro.TMP_Text>(true);
                    if (labelText[t] != null)
                    {
                        var loc = labelText[t].TryCast<TMProLocalizedText>();
                        if (loc != null) loc._initLocalizationKey = LocKeys[t];
                        labelText[t].text = Text(t);
                    }
                    // click: throws away the copied click (ShowHeaderTab_Other) and adds ours
                    var bt = go.GetComponentInChildren<Button>(true);
                    if (bt != null)
                    {
                        bt.onClick = new Button.ButtonClickedEvent();
                        if (t == 0) bt.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)Click); else bt.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)ClickFun);
                    }
                    else Warn("the copied tab has no Button — clicking won't work");
                    // 0.11.2: let the tab measure itself like the others (the clone's own ContentSizeFitter/layout), only force the layout to
                    // recalculate after the text is swapped; if it still comes out too narrow (<30 px), set a minimum width from the text
                    float prefMine = 0f; try { if (lblOrig != null) prefMine = lblOrig.GetPreferredValues(Text(t)).x; } catch (Exception) { }
                    var readOld = go.GetComponent<LayoutElement>(); if (readOld != null) UnityEngine.Object.Destroy(readOld);
                    ours[t].sizeDelta = new Vector2(last._rt.sizeDelta.x, ours[t].sizeDelta.y);
                    try { LayoutRebuilder.ForceRebuildLayoutImmediate(ours[t]); LayoutRebuilder.ForceRebuildLayoutImmediate(last._rt.parent.GetComponent<RectTransform>()); } catch (Exception) { }
                    float wNow = ours[t].rect.width;
                    if (wNow < 30f && prefMine > 1f)
                    {
                        var rd = go.AddComponent<LayoutElement>(); rd.minWidth = prefMine + 24f; rd.preferredWidth = prefMine + 24f; rd.flexibleWidth = 0f; rd.layoutPriority = 10;
                        try { LayoutRebuilder.ForceRebuildLayoutImmediate(last._rt.parent.GetComponent<RectTransform>()); } catch (Exception) { }
                    }
                    ModLog.Info("tab '" + Names[t] + "' created in the inventory (" + hs.Length + " game tabs, parent " + last._rt.parent.name + ", position " + ours[t].GetSiblingIndex() + ", active " + go.activeInHierarchy + ", size " + ours[t].sizeDelta
                        + ", copied tab text " + prefOrig.ToString("F0") + " px, ours " + prefMine.ToString("F0") + " px, width " + w0.ToString("F0") + " -> " + wNow.ToString("F0") + " -> " + ours[t].rect.width.ToString("F0") + " px" + (bt != null ? "" : ", NO Button") + ")");
                }
                Paint(__instance._currentHeaderTab);
                pending = 3;   // 0.11.2: check again on the next frames (the game's layout runs after OnEnable)
            }
            catch (Exception ex) { Warn("creating the tabs failed: " + ex); }
        }

        // 0.11.2: on the frames after OnEnable the inventory layout has already run: make sure they are last and log the final width
        static int pending = 0;
        /// <summary>Called by Cycle (the plugin's Update) every frame.</summary>
        public static void Step()
        {
            try
            {
                if (pending <= 0 || ours[0] == null || inv == null || !inv.gameObject.activeInHierarchy) return;
                pending--;
                for (int t = 0; t < Bits.Length; t++) if (ours[t] != null) ours[t].SetAsLastSibling();
                if (pending == 0) ModLog.Info("tab: final width " + ours[0].rect.width.ToString("F0") + " px, position " + ours[0].GetSiblingIndex() + " of " + ours[0].parent.childCount + " (siblings: " + string.Join(", ", Widths(ours[0].parent as RectTransform)) + ")");
            }
            catch (Exception) { }
        }
        static System.Collections.Generic.List<string> Widths(RectTransform parent)
        {
            var r = new System.Collections.Generic.List<string>();
            if (parent == null) return r;
            for (int i = 0; i < parent.childCount; i++) { var c = parent.GetChild(i) as RectTransform; if (c != null && c.gameObject.activeSelf) r.Add(c.name + "=" + c.rect.width.ToString("F0")); }
            return r;
        }

        /// <summary>When the game switches tabs, ours go back to the unselected look.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(UIInventory), nameof(UIInventory.ShowHeaderTab))]
        static void AfterSwap(UIInventory __instance, int tabID)
        {
            ModLog.Trace("InventoryTab.AfterSwap " + tabID);
            try { if (__instance == inv) Paint(tabID); } catch (Exception) { }
        }

        static void Click() { Show(0); }
        static void ClickFun() { Show(1); }
        static void Show(int t)
        {
            try { if (inv == null) return; UIManager.PlaySoundUIClick(); inv.ShowHeaderTab(Bits[t], true); }
            catch (Exception ex) { Warn("tab click: " + ex.Message); }
        }

        static void Paint(int selectedTab)
        {
            if (inv == null) return;
            for (int t = 0; t < Bits.Length; t++)
            {
                if (ours[t] == null) continue; bool selected = selectedTab == Bits[t];
                ours[t].sizeDelta = new Vector2(ours[t].sizeDelta.x, selected ? altSel : altUnsel);
                if (labelText[t] != null) { labelText[t].color = selected ? inv._selectedHeaderItemLabelColor : inv._unselectedHeaderItemLabelColor; labelText[t].text = Text(t); }
            }
        }

        static void Warn(string s) { if (didWarn) return; didWarn = true; ModLog.Warn("tab: " + s); }
    }

    /// <summary>0.10.0: tells JointSystem when the player loads a time rewind moment (Load button of the P menu).</summary>
    [HarmonyLib.HarmonyPatch(typeof(UITimebackMenu), nameof(UITimebackMenu.OnClick_Load))]
    internal static class Rewind
    {
        [HarmonyLib.HarmonyPostfix] static void After() { JointSystem.RewindRequested = true; ModLog.Info("time rewind: Load button"); }
    }
}
