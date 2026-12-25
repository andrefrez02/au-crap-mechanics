using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace CrapMechanics
{
    /// <summary>0.32.9 (Andre: "organise the mod's inventory tab ... a player did not know some items existed" — one tab, "ordered and grouped,
    /// with empty space between the groups"). The game's inventory is a grid of 8 columns drawn in the order of the children of
    /// UIInventory._itemsContainerContent, and RefreshItems walks _allListItems in order [recon_managed/UIInventory.cs].
    ///  - Order: once per inventory, the mod's items go to the end of both (the list and the children), group by group (Groups below).
    ///    Every tab shows them in that order.
    ///  - Space: after each group there are 7 invisible cells; on the Mechanics tab (and no search text) as many of them are switched on as it
    ///    takes to finish the group's row, so the next group starts on a new row. They are switched off before the game's own code runs
    ///    (OnEnable picks the first active child as the selected item).
    ///  - Frames: the game picks each item's 4 corner sprites from its neighbours by INDEX in the visible list, but only for blocks of a family
    ///    (EPC_SpaceshipComponent._scGroup != 0: frames, knobs, buttons...) — a block with _scGroup 0 is always drawn as a tile of its own
    ///    [recon_managed/UIInventory.cs, RefreshItems]. Every block of the mod has _scGroup 0, so the gaps change nothing in how they are drawn.</summary>
    [HarmonyPatch]
    internal static class InventoryOrder
    {
        public static bool Enabled = true;   // [General] inventory_groups
        static readonly string[][] Groups = {
            new[] { "SC_Wrench" },   // 0.39.0: the tool first
            new[] { "SC_Bearing", "SC_MiniBearing", "SC_GyroBearing", "SC_MiniGyroBearing", "SC_BearingRing", "SC_BearingArm", "SC_BearingArm3", "SC_BearingArmRing", "SC_BearingArm3Ring", "SC_Piston", "SC_MiniPiston", "SC_PistonEnd", "SC_MiniPistonEnd", "SC_Suspension", "SC_SlipRing", "SC_MiniSlipRing", "SC_Recoupler" },   // 0.33.1: + Suspension
            new[] { "SC_MotorSmall", "SC_MotorMedium", "SC_MotorLarge", "SC_MotorFuelSmall", "SC_MotorFuelMedium", "SC_MotorFuelLarge", "SC_DriveShaft", "SC_Differential", "SC_ShaftReverser", "SC_ShaftTransmitter" },
            new[] { "SC_WheelSportsSmall", "SC_WheelSportsMedium", "SC_WheelSportsLarge", "SC_WheelOffroadSmall", "SC_WheelOffroadMedium", "SC_WheelOffroadLarge", "SC_WheelRail" },
            new[] { "SC_SteeringWheel", "SC_Pedal", "SC_TurretSeat", "SC_PilotSeat", "SC_RemoteComputer", "SC_PhoneDock", "SC_WrenchRack" },
            new[] { "SC_Gyroscope", "SC_ReactionWheel", "SC_Stabilizer", "SC_MiniStabilizer", "SC_GravityGenerator", "SC_CircuitChip", "SC_ChipPin", "SC_ChipPinPower" },   // 0.38.0: + Circuit Chip   // 0.33.1: + Stabilizer
            new[] { "SC_SingleCellBattery", "SC_SolarPanelMini", "SC_LongRangeTransmitter", "SC_Beacon", "SC_MiniElectricThruster" },
            new[] { "SC_RubberSeal1", "SC_RubberSeal2", "SC_RubberSeal4", "SC_RubberSealCorner", "SC_MiniRubberSeal1", "SC_MiniRubberSeal2", "SC_MiniRubberSeal4", "SC_MiniRubberSealCorner", "SC_TankSmallBlue", "SC_TankSmallGreen" },
            new[] { "SC_RubberTile1x1", "SC_RubberTile1x2", "SC_RubberTile1x4", "SC_RubberTile2x2", "SC_RubberTile2x4", "SC_RubberTile4x4", "SC_RubberRamp1x1", "SC_RubberRamp1x2", "SC_RubberRamp1x4", "SC_RubberBlock8x8x4", "SC_RubberBlock4x8x4", "SC_RubberBlock4x4x4", "SC_RubberRamp8x8x4", "SC_RubberRamp4x8x4", "SC_RubberRamp4x4x4" },   // 0.37.0: Rubber Tiles
        };
        const int Columns = 8;
        static UIInventory done;
        static readonly List<List<UIInventoryListItem>> groupItems = new List<List<UIInventoryListItem>>();
        static readonly List<List<GameObject>> gaps = new List<List<GameObject>>();
        static bool warned, gapsLogged;

        static void Warn(string s, Exception ex) { if (warned) return; warned = true; ModLog.Warn("inventory groups: " + s + ": " + ex.Message + " — the tab stays as the game draws it"); }

        [HarmonyPostfix, HarmonyPatch(typeof(UIInventory), nameof(UIInventory.PreAwake))]
        static void AfterPreAwake(UIInventory __instance) { try { Arrange(__instance); } catch (Exception ex) { Warn("ordering", ex); } }

        [HarmonyPrefix, HarmonyPatch(typeof(UIInventory), nameof(UIInventory.OnEnable))]
        static void BeforeOpen(UIInventory __instance) { GapsOff(__instance); }
        [HarmonyPrefix, HarmonyPatch(typeof(UIInventory), "RefreshItems")]
        static void BeforeRefresh(UIInventory __instance) { GapsOff(__instance); }

        [HarmonyPostfix, HarmonyPatch(typeof(UIInventory), nameof(UIInventory.OnEnable))]
        static void AfterOpen(UIInventory __instance) { After(__instance); }
        [HarmonyPostfix, HarmonyPatch(typeof(UIInventory), "RefreshItems")]
        static void AfterRefresh(UIInventory __instance) { After(__instance); }
        [HarmonyPostfix, HarmonyPatch(typeof(UIInventory), nameof(UIInventory.ShowHeaderTab))]
        static void AfterTab(UIInventory __instance) { After(__instance); }

        static void GapsOff(UIInventory inv)
        {
            if (inv == null || inv != done) return;
            try { foreach (var l in gaps) foreach (var g in l) if (g != null && g.activeSelf) g.SetActive(false); } catch (Exception) { }
        }

        static void Arrange(UIInventory inv)
        {
            if (!Enabled || inv == null || done == inv) return;
            var list = inv._allListItems; var cont = inv._itemsContainerContent;
            if (list == null || cont == null) return;
            var byName = new Dictionary<string, UIInventoryListItem>(); var others = new List<UIInventoryListItem>();
            var inGroup = new HashSet<string>(); foreach (var g in Groups) foreach (var n in g) inGroup.Add(n);
            for (int i = 0; i < list.Count; i++)
            {
                var li = list[i]; var pf = li != null ? li._prefab : null; if (pf == null) continue;
                string n = pf.name; if (string.IsNullOrEmpty(n) || n.EndsWith(" M")) continue;
                if (inGroup.Contains(n)) byName[n] = li;
                else { long mask = 0; try { mask = Convert.ToInt64(li.GetCategoriesMask()); } catch (Exception) { } if ((mask & (1L << InventoryTab.Bit)) != 0) others.Add(li); }
            }
            groupItems.Clear(); gaps.Clear();
            int moved = 0;
            for (int g = 0; g <= Groups.Length; g++)
            {
                var items = new List<UIInventoryListItem>();
                if (g < Groups.Length) { foreach (var n in Groups[g]) if (byName.TryGetValue(n, out var li)) items.Add(li); }
                else items.AddRange(others);   // blocks of the tab the table does not know (a newer bundle): last, in a group of their own
                foreach (var li in items) { list.Remove(li); list.Add(li); li.transform.SetAsLastSibling(); moved++; }
                groupItems.Add(items);
                var gl = new List<GameObject>();
                for (int k = 0; k < Columns - 1; k++)
                {
                    var go = new GameObject("CrapMechanics_Gap"); go.AddComponent<RectTransform>();
                    go.transform.SetParent(cont, false); go.transform.SetAsLastSibling(); go.SetActive(false);
                    gl.Add(go);
                }
                gaps.Add(gl);
            }
            done = inv;
            string layout = "?"; try { var gr = cont.GetComponent<GridLayoutGroup>(); layout = gr != null ? "grid, " + gr.constraintCount + " per row" : "no GridLayoutGroup"; } catch (Exception) { }
            ModLog.Info("inventory groups: " + moved + " item(s) of the Mechanics tab put in order, in " + groupItems.Count + " group(s) (" + others.Count + " not in the table); container: " + layout);
        }

        static void After(UIInventory inv)
        {
            if (!Enabled || inv == null) return;
            try
            {
                if (done != inv) Arrange(inv);
                if (done != inv) return;
                bool on = inv._currentHeaderTab == InventoryTab.Bit && string.IsNullOrEmpty(inv._currentSearchText);
                if (!on) { GapsOff(inv); return; }
                // how many items of each group are shown, and whether anything comes after it
                var shown = new int[groupItems.Count]; int lastWith = -1;
                for (int g = 0; g < groupItems.Count; g++) { foreach (var li in groupItems[g]) if (li != null && li.gameObject.activeSelf) shown[g]++; if (shown[g] > 0) lastWith = g; }
                int total = 0;
                for (int g = 0; g < groupItems.Count; g++)
                {
                    int pad = shown[g] > 0 && g < lastWith ? (Columns - shown[g] % Columns) % Columns : 0; total += pad;
                    for (int k = 0; k < gaps[g].Count; k++) { var go = gaps[g][k]; if (go != null && go.activeSelf != (k < pad)) go.SetActive(k < pad); }
                }
                if (!gapsLogged) { gapsLogged = true; ModLog.Info("inventory groups: Mechanics tab drawn with " + total + " empty cell(s) between the groups (items per group: " + string.Join(", ", shown) + ")"); }
            }
            catch (Exception ex) { Warn("drawing", ex); }
        }
    }
}
