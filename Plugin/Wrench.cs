using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CrapMechanics
{
    /// <summary>0.39.0 — the WRENCH (Andre: "a new tool, like a wrench (it replaces the chip's K) ... a UI with the individual settings of
    /// each block that has a switch, button, knob ... as many settings as we want, and more in a hidden Advanced tab"; "make it a real tool").
    ///
    /// A real inventory tool of the game: SC_Wrench is an EPC_SCInventoryTool prefab (like the welder and the paint rollers, Tools tab and
    /// the mod's Mechanics tab) with its own tool type, 40. The game takes any SCInventoryTool into the garage hand without a hand entity
    /// and never mounts it; a type above 22 is neither the welder (0) nor a colour (1..22), so the game does nothing with it
    /// [recon/GarageGrabber_03/04: "> 22 -> nothing"]. The mod sees it in GarageGrabberSingleton._handPrefab and does the rest:
    ///   garage — aim at a block of the mod (the camera's ray against the block's box, 5 m): its name and "click: settings" under the
    ///            crosshair; LEFT CLICK opens its panel;
    ///   flight — a wrench in the game's hotbar row when the ship launches goes into the mod's in-flight hotbar (Hotbar.cs, same slot);
    ///            with it in the hand, the same aim and click.
    /// The panel (IMGUI, the phone's look): the block's name, its settings in collapsible groups — "Settings" (the knobs and switches of
    /// the model) open, "Advanced" closed — each row with its value, a tooltip line at the bottom, and Default / Copy / Paste / Apply to
    /// all of this kind / Close. While it is open the game's input is off and its cursor is shown (the phone's lock, its own overlay bit).
    /// Esc or Close closes it. On a client in flight the panel only shows the values (the host owns the settings). The Circuit Chip's
    /// panel has its two K actions as buttons.</summary>
    internal static partial class Wrench
    {
        public const int ToolType = 40;
        public const string PrefabName = "SC_Wrench";
        const uint MyBit = 1u << 21, MenuMask = 0x3FCF;
        static ulong hWrench; static bool ok, failed;
        static TypeIndex tiGar, tiOverlay, tiInput, tiPCD; static EntityQuery qGar, qOverlay, qInput, qMine, qBlocks, qAll;
        static int offHand, offState = 61;

        static bool Prepare(EntityManager em)
        {
            if (ok) return true; if (failed) return false;
            try
            {
                tiGar = TypeManager.GetTypeIndex(Il2CppType.Of<GarageGrabberSingleton>());
                tiOverlay = TypeManager.GetTypeIndex(Il2CppType.Of<OverlaySingleton>());
                tiInput = TypeManager.GetTypeIndex(Il2CppType.Of<CRPInputOverride>());
                tiPCD = TypeManager.GetTypeIndex(Il2CppType.Of<PlayerControllerData>());
                qGar = Q1(em, tiGar); qOverlay = Q1(em, tiOverlay); qInput = Q1(em, tiInput);
                var m = new Il2CppStructArray<ComponentType>(2); m[0] = ComponentType.ReadOnly(TypeManager.GetTypeIndex(Il2CppType.Of<MyPlayerController>())); m[1] = ComponentType.ReadOnly(tiPCD);
                qMine = em.CreateEntityQuery(m);
                var tiGT = TypeManager.GetTypeIndex(Il2CppType.Of<GarageTransform>());
                var a = new Il2CppStructArray<ComponentType>(2); a[0] = ComponentType.ReadOnly(Ecs.tiPrefab); a[1] = ComponentType.ReadOnly(tiGT);
                qBlocks = em.CreateEntityQuery(a);
                var b = new Il2CppStructArray<ComponentType>(2); b[0] = ComponentType.ReadOnly(Ecs.tiPrefab); b[1] = ComponentType.ReadOnly(Ecs.tiLT);
                qAll = em.CreateEntityQuery(b);
                offHand = GameFields.Of(typeof(GarageGrabberSingleton), "_handPrefab", 0);
                offState = GameFields.Of(typeof(GarageGrabberSingleton), "_state", 61);
                hWrench = Ecs.HashPrefab(PrefabName);
                ok = true; return true;
            }
            catch (Exception ex) { failed = true; ModLog.Warn("wrench: game types not found, the Wrench is off: " + ex.Message); return false; }
        }
        static EntityQuery Q1(EntityManager em, TypeIndex ti) { var a = new Il2CppStructArray<ComponentType>(1); a[0] = ComponentType.ReadOnly(ti); return em.CreateEntityQuery(a); }
        static Entity First(EntityQuery q) { foreach (var e in Ecs.QueryList(q)) return e; return Entity.Null; }
        static unsafe byte* Ptr(EntityManager em, EntityQuery q, TypeIndex ti, bool rw)
        {
            var e = First(q); if (!Ecs.HasC(em, e, ti)) return null;
            return rw ? (byte*)em.GetComponentDataRawRW(e, ti) : (byte*)Ecs.RO(em, e, ti);
        }
        static unsafe uint Overlay(EntityManager em) { var p = Ptr(em, qOverlay, tiOverlay, false); return p == null ? 0u : *(uint*)p; }

        /// <summary>The Wrench is in the hand: garage = the game's hand prefab; flight = the mod's hotbar.</summary>
        static unsafe bool InHand(EntityManager em)
        {
            if (Signal.Launched) return Hotbar.SelectedIsWrench;
            var g = Ptr(em, qGar, tiGar, false); if (g == null) return false;
            // 0.42.3 (Andre: "with the wrench in the hand, when I press G to move the ship and click inside G the wrench opens"): the garage hand is
            // the Wrench's only in the game's normal state (GarageGrabberSingleton._state 0 = Mounting; 2-5 = blueprint / G selection and placing)
            if (g[offState] != 0) return false;
            var hp = *(Entity*)(g + offHand);
            if (Ecs.IsNull(hp) || !Ecs.Alive(em, hp)) return false;
            try { return Ecs.Prefab(em, hp) == hWrench; } catch (Exception) { return false; }
        }

        // ------------------------------------------------------------------ aim
        /// <summary>0.43.0 (BallPlay.cs): the local player and their camera — where it is, where it looks, its up.</summary>
        internal static unsafe bool View(EntityManager em, out float3 e, out float3 f, out float3 u, out Entity player)
        {
            e = default; f = default; u = default; player = Entity.Null;
            if (!Prepare(em)) return false;
            var l = Ecs.QueryList(qMine); if (l.Count == 0 || !Ecs.HasC(em, l[0], tiPCD)) return false;
            player = l[0];
            var cam = *(Entity*)((byte*)Ecs.RO(em, l[0], tiPCD) + 0xE8);
            if (!Ecs.Alive(em, cam) || !Ecs.HasC(em, cam, Ecs.tiLTW)) return false;
            var w = ((LocalToWorld*)Ecs.RO(em, cam, Ecs.tiLTW))->Value;
            e = new float3 { x = w.c3.x, y = w.c3.y, z = w.c3.z }; f = Ecs.Norm(new float3 { x = w.c2.x, y = w.c2.y, z = w.c2.z }); u = Ecs.Norm(new float3 { x = w.c1.x, y = w.c1.y, z = w.c1.z });
            return true;
        }
        /// <summary>Any overlay of the game or of the mod is open (a menu, the phone, this panel).</summary>
        internal static bool AnyOverlay(EntityManager em) { try { return open || !Prepare(em) || Overlay(em) != 0u; } catch (Exception) { return true; } }
        static float3 eye, fwd;
        static unsafe bool CamRay(EntityManager em)
        {
            var l = Ecs.QueryList(qMine); if (l.Count == 0 || !Ecs.HasC(em, l[0], tiPCD)) return false;
            var cam = *(Entity*)((byte*)Ecs.RO(em, l[0], tiPCD) + 0xE8);   // PlayerControllerData._cameraEntity (Chip.CamRay)
            if (!Ecs.Alive(em, cam) || !Ecs.HasC(em, cam, Ecs.tiLTW)) return false;
            var w = ((LocalToWorld*)Ecs.RO(em, cam, Ecs.tiLTW))->Value;
            eye = new float3 { x = w.c3.x, y = w.c3.y, z = w.c3.z }; fwd = Ecs.Norm(new float3 { x = w.c2.x, y = w.c2.y, z = w.c2.z });
            return true;
        }
        /// <summary>[Wrench] (0.39.2, Andre: "a Wrench tab in the config, the UI configurable"): looks and places of the panel and the summary.</summary>
        public static float BgOpacity = 0.94f, TextOpacity = 1f, TextSize = 1f, PanelSize = 1f, PanelX = 1f, PanelY = 0.5f, SumOpacity = 0.72f, SumSize = 1f, SumX = 1f, SumY = 0f, Reach = 5f;
        public static bool SumOn = true;
        static float RayBox(EntityManager em, Entity e, float3 size)
        {
            Ecs.Pose(em, e, out var p, out var r); var inv = Ecs.Inv(r);
            var o = Ecs.Rot(inv, Ecs.Sub(eye, p)); var d = Ecs.Rot(inv, fwd);
            float t0 = 0f, t1 = Reach;
            for (int a = 0; a < 3; a++)
            {
                float h = (a == 0 ? size.x : a == 1 ? size.y : size.z) * 0.5f + 0.01f;
                float oa = a == 0 ? o.x : a == 1 ? o.y : o.z, da = a == 0 ? d.x : a == 1 ? d.y : d.z;
                if (Math.Abs(da) < 1e-6f) { if (oa < -h || oa > h) return -1f; continue; }
                float ta = (-h - oa) / da, tb = (h - oa) / da; if (ta > tb) { var x = ta; ta = tb; tb = x; }
                t0 = Math.Max(t0, ta); t1 = Math.Min(t1, tb); if (t0 > t1) return -1f;
            }
            return t0;
        }
        static readonly List<Entity> cands = new List<Entity>(); static float tCands = 9f;
        static readonly List<Entity> pool = new List<Entity>(); static readonly Dictionary<ulong, bool> kindHas = new Dictionary<ulong, bool>(); static int poolCount = -1; static float tPool; static bool poolFlight;
        static Entity Aimed(EntityManager em, float dt)
        {
            if (!CamRay(em)) return Entity.Null;
            tCands += dt;
            if (tCands >= 0.5f)
            {
                tCands = 0f; cands.Clear();
                // 0.42.3 (performance: with the Wrench in the hand every block of the ship was looked at twice a second — 10,000 on Andre's):
                // the blocks that HAVE settings are listed when the number of blocks changes (and every 10 s); twice a second only those
                // are measured against the reach. Whether a kind of block has settings is found once per kind, on the first one seen.
                var q = Signal.Launched ? qAll : qBlocks;
                int n = q.CalculateEntityCountWithoutFiltering(); tPool += 0.5f;
                if (n != poolCount || tPool >= 10f || poolFlight != Signal.Launched)
                {
                    if (poolFlight != Signal.Launched) kindHas.Clear();   // in flight a block with data ports has its Debug rows
                    poolCount = n; tPool = 0f; poolFlight = Signal.Launched; pool.Clear();
                    foreach (var e in Ecs.QueryList(q))
                    {
                        ulong h; try { h = Ecs.Prefab(em, e); } catch (Exception) { continue; }
                        if (h == hWrench || !BlockSettings.Wrenchable(h)) continue;
                        if (!kindHas.TryGetValue(h, out var has))
                        {
                            try { has = BlockSettings.Base(BlockSettings.NameOf(h)) == "SC_CircuitChip" || BlockSettings.Of(em, e, true).Count > 0; } catch (Exception) { has = false; }
                            kindHas[h] = has;
                        }
                        if (has) pool.Add(e);
                    }
                }
                foreach (var e in pool)
                {
                    try { if (!Ecs.Alive(em, e) || Ecs.Len(Ecs.Sub(Ecs.Position(em, e), eye)) > Reach + 3f) continue; } catch (Exception) { continue; }
                    cands.Add(e);
                }
            }
            Entity best = Entity.Null; float bd = 1e9f;
            foreach (var e in cands)
            {
                if (!Ecs.Alive(em, e)) continue;
                float d; try { d = RayBox(em, e, BlockSettings.SizeOf(Ecs.Prefab(em, e))); } catch (Exception) { continue; }
                if (d >= 0f && d < bd) { bd = d; best = e; }
            }
            return best;
        }

        // ------------------------------------------------------------------ state
        public static bool IsOpen => open;
        internal static bool IsInHand => inHand;
        static bool open, inHand, inputOffByMod, bitByMod, restorePending, looking;
        static Entity aimed, target; static string targetBase, aimedTitle;
        static List<BlockSettings.Entry> rows = new List<BlockSettings.Entry>();
        static bool advOpen, dbgOpen, setOpen = true; static float scroll, tRefresh; static int hoverRow = -1, dragRow = -1, lastFrame = -1;
        static Dictionary<string, float> clip; static string clipBase; static string note; static float noteUntil;
        static List<BlockSettings.Entry> summary = new List<BlockSettings.Entry>(); static float tSummary; static string aimedBase;
        static int typingRow = -1; static string typed = "";   // 0.41.0: a number label of a game block being typed
        static bool swapOn; static float swapArmedUntil = -1f; static int swapLoose;   // 0.42.5: the slip ring swap button (SlipSwap.cs)
        static float allArmedUntil = -1f, undoUntil = -1f; static readonly List<(Entity b, Dictionary<string, float> v)> undo = new List<(Entity, Dictionary<string, float>)>();

        /// <summary>Main thread, every frame of the mod cycle (garage and flight).</summary>
        public static void Frame(EntityManager em, float dt)
        {
            if (!Prepare(em)) return;
            lastFrame = Time.frameCount;
            try { PortDebug.Step(em); } catch (Exception) { }
            bool menu = (Overlay(em) & MenuMask) != 0;
            inHand = !menu && InHand(em);
            try { HandStep(em); } catch (Exception) { }   // 0.41.0: the 3D Wrench
            if (!Signal.Launched)
            {
                try { SlipSwap.Step(em); } catch (Exception ex) { ModLog.Warn("slip ring swap: " + ex.Message); }
                var sd = SlipSwap.Done;
                if (!Ecs.IsNull(sd)) { SlipSwap.Done = Entity.Null; if (Ecs.Alive(em, sd)) { Open(em, sd, BlockSettings.Base(BlockSettings.NameOf(Ecs.Prefab(em, sd)))); Toast(T("SC_Wrench_Swapped", "Swapped: {0}. The garage's undo takes it back.").Replace("{0}", BlockSettings.Title(targetBase))); } }
            }
            if (open)
            {
                // 0.43.0 (Andre: "with the Wrench's menu open, right click + drag to move the camera"): while the right button is held the
                // panel lets go of the game (its overlay bit off, the input back on), so the game locks the cursor and turns the view as
                // always; the panel stays drawn and takes the mouse back when the button is released. A press that started before the
                // panel opened (the click that opened it) does not count.
                if (!looking && RightClick() && typingRow < 0 && dragRow < 0) { looking = true; ClearBit(em); if (inputOffByMod) RestoreInputNow(em); }
                else if (looking && !RightHeld()) looking = false;
                if (looking) { if (!Ecs.Alive(em, target)) Close(em, "the block is gone"); return; }
                Keep(em);
                if (!Ecs.Alive(em, target)) { Close(em, "the block is gone"); return; }
                tRefresh += dt; if (tRefresh >= 0.1f) { tRefresh = 0f; BlockSettings.Refresh(em, target, rows); }
                PanelInput(em);
                return;
            }
            // 0.42.4 (2Cent: "in the garage not as a separate item, but as a button"; Andre: "the K, and the Wrench stays too"): in the garage
            // the garage key (K) opens the panel of the block you aim at, with or without the Wrench in the hand. With blocks selected by the
            // game's selection tool (G) K still makes a Circuit Chip (Chip.cs); in flight K belongs to the ship's key bindings
            if (!Signal.Launched && !menu && !Phone.IsOpen && GarageKey != Key.None && InputKeys.Pressed(GarageKey) && !InputKeys.Holding(Key.LeftCtrl) && !InputKeys.Holding(Key.RightCtrl)
                && !ShipShare.UIOpen() && !Chip.HasSelection(em))
            {
                tCands = 1f; var k = Aimed(em, 0f);
                if (Ecs.IsNull(k)) { ShipShare.Toast(T("SC_Wrench_KNothing", "Wrench: aim at a block that has settings and press {0}").Replace("{0}", GarageKey.ToString())); return; }
                Open(em, k, BlockSettings.Base(BlockSettings.NameOf(Ecs.Prefab(em, k)))); return;
            }
            if (!inHand || Phone.IsOpen) { aimed = Entity.Null; aimedTitle = null; return; }
            var a = Aimed(em, dt);
            if (Ecs.IsNull(a)) { aimed = Entity.Null; aimedTitle = null; return; }
            string bn = BlockSettings.Base(BlockSettings.NameOf(Ecs.Prefab(em, a)));
            tSummary += dt;
            if (a.Index != aimed.Index || a.Version != aimed.Version || tSummary >= 0.25f)
            {
                tSummary = 0f; aimed = a; aimedTitle = DisplayName(em, a, bn); aimedBase = bn;
                try { summary = BlockSettings.Of(em, a); } catch (Exception) { summary = new List<BlockSettings.Entry>(); }
            }
            if (RightClick()) Open(em, aimed, bn);   // 0.39.1 (Andre): the left click stays the game's (buttons, switches)
        }
        static string DisplayName(EntityManager em, Entity b, string bn)
        {
            string t = BlockSettings.Title(bn);
            try { string g = Ecs.Guid(em, b); string own = Names.Get(g, "name"); if (!string.IsNullOrEmpty(own)) t = own + "  (" + t + ")"; } catch (Exception) { }
            return t;
        }
        static void Open(EntityManager em, Entity b, string bn)
        {
            var list = BlockSettings.Of(em, b, true);
            if (list.Count == 0 && bn != "SC_CircuitChip") { Sound(2); return; }   // 0.39.2: a block with no settings opens nothing
            target = b; targetBase = bn; rows = list; BlockSettings.FillDefaults(em, b, rows); longRow.Clear();
            swapOn = SlipSwap.CanSwap(em, b); swapArmedUntil = -1f;
            foreach (var r in rows) if (float.IsNaN(r.def) && r.suffix == null && r.dbg == 0) r.def = r.value;   // no prefab found: "Default" leaves it
            open = true; scroll = 0f; dragRow = -1; hoverRow = -1; note = null; looking = false;
            restorePending = false; Keep(em); Sound(0);
            int nAdv = 0; foreach (var r in rows) if (r.advanced) nAdv++;
            ModLog.Info("wrench: panel of " + bn + " " + b.Index + " opened (" + (rows.Count - nAdv) + " control(s), " + nAdv + " advanced)" + (Multi.Authoritative(em) ? "" : " — client: read only"));
        }
        static void Close(EntityManager em, string why)
        {
            if (!open) return; open = false; dragRow = -1; looking = false;
            if (typingRow >= 0) { typingRow = -1; typed = ""; TextInput.End(); }
            try { ClearBit(em); } catch (Exception) { }
            restorePending = inputOffByMod;
            ModLog.Info("wrench: panel closed (" + why + ")");
        }
        /// <summary>Start of every cycle (before its early returns): gives the game its input back once the keys are up, closes a panel the
        /// cycle stopped updating.</summary>
        public static void Guard()
        {
            if (!open && !restorePending) return;
            var w = World.DefaultGameObjectInjectionWorld; if (w == null || !w.IsCreated || !ok) return;
            var em = w.EntityManager;
            try
            {
                if (Unloading.Window) { open = false; restorePending = false; inputOffByMod = false; bitByMod = false; return; }
                if (open && lastFrame >= 0 && Time.frameCount - lastFrame > 30) Close(em, "the mod cycle stopped updating it");
                if (restorePending && !open && KeysUp()) RestoreInput(em);
            }
            catch (Exception) { }
        }
        static unsafe void Keep(EntityManager em)
        {
            var o = Ptr(em, qOverlay, tiOverlay, false);
            if (o != null && (*(uint*)o & MyBit) == 0) { var w = Ptr(em, qOverlay, tiOverlay, true); if (w != null) { *(uint*)w |= MyBit; bitByMod = true; } }
            var i = Ptr(em, qInput, tiInput, false);
            if (i != null && *i != 0) { var w = Ptr(em, qInput, tiInput, true); if (w != null) { *w = 0; inputOffByMod = true; } }
        }
        static unsafe void ClearBit(EntityManager em)
        {
            if (!bitByMod) return; bitByMod = false;
            var w = Ptr(em, qOverlay, tiOverlay, true); if (w != null) *(uint*)w &= ~MyBit;
        }
        static unsafe void RestoreInputNow(EntityManager em) { inputOffByMod = false; var w = Ptr(em, qInput, tiInput, true); if (w != null) *w = 1; }
        static unsafe void RestoreInput(EntityManager em)
        {
            restorePending = false;
            if (!inputOffByMod) return; inputOffByMod = false;
            var w = Ptr(em, qInput, tiInput, true); if (w != null) *w = 1;
        }
        static bool KeysUp()
        {
            if (InputKeys.Holding(Key.Escape) || InputKeys.Holding(Phone.ActionKey) || InputKeys.Holding(Key.Enter)) return false;
            try { var m = Mouse.current; if (m != null && (m.leftButton.isPressed || m.rightButton.isPressed)) return false; } catch (Exception) { }
            return true;
        }
        public static void Forget() { PortDebug.Forget(); SlipSwap.Forget(); pool.Clear(); poolCount = -1; open = false; target = Entity.Null; aimed = Entity.Null; rows = new List<BlockSettings.Entry>(); cands.Clear(); }

        // ------------------------------------------------------------------ input
        static Vector2 MouseGui()
        {
            try { var m = Mouse.current; if (m == null) return new Vector2(-1f, -1f); var p = m.position.ReadValue(); return new Vector2(p.x, Screen.height - p.y); } catch (Exception) { return new Vector2(-1f, -1f); }
        }
        static bool Click() { try { var m = Mouse.current; return m != null && m.leftButton.wasPressedThisFrame; } catch (Exception) { return false; } }
        public static Key GarageKey = Key.K;
        static bool RightClick() { try { var m = Mouse.current; return m != null && m.rightButton.wasPressedThisFrame; } catch (Exception) { return false; } }
        static bool RightHeld() { try { var m = Mouse.current; return m != null && m.rightButton.isPressed; } catch (Exception) { return false; } }
        static bool MouseHeld() { try { var m = Mouse.current; return m != null && m.leftButton.isPressed; } catch (Exception) { return false; } }
        static float Wheel() { try { var m = Mouse.current; return m == null ? 0f : m.scroll.ReadValue().y; } catch (Exception) { return 0f; } }

        static void PanelInput(EntityManager em)
        {
            var L = Layout();
            var mp = MouseGui(); bool click = Click();
            if (typingRow >= 0 && Typing(em, L, mp, click)) return;
            if (InputKeys.Pressed(Key.Escape)) { Close(em, "Esc"); return; }
            float wh = Wheel();
            hoverRow = -1; Item hov = null;
            for (int i = 0; i < L.items.Count; i++) { var it = L.items[i]; if (it.row >= 0 && it.r.Contains(mp) && it.r.y >= L.list.y && it.r.yMax <= L.list.yMax + 1f) { hoverRow = it.row; hov = it; } }
            // 0.42.0 (Andre: "numeric values could react to the mouse wheel / the arrow keys"): the wheel over a row's value (its right half)
            // changes it, anywhere else it scrolls; Left / Right change the row under the mouse. Shift x10, Ctrl x0.1.
            if (wh != 0f && hov != null && mp.x >= hov.r.x + hov.r.width * 0.5f && Nudgeable(rows[hoverRow])) Nudge(em, rows[hoverRow], Math.Sign(wh));
            else if (wh != 0f && L.body.Contains(mp)) { scroll -= Math.Sign(wh) * L.rowH * 1.5f; ClampScroll(L); L = Layout(); }
            if (hoverRow >= 0 && dragRow < 0)
            {
                if (InputKeys.Pressed(Key.RightArrow) || InputKeys.Pressed(Key.UpArrow)) Nudge(em, rows[hoverRow], 1);
                else if (InputKeys.Pressed(Key.LeftArrow) || InputKeys.Pressed(Key.DownArrow)) Nudge(em, rows[hoverRow], -1);
            }
            if (dragRow >= 0)
            {
                if (!MouseHeld()) { dragRow = -1; return; }
                foreach (var it in L.items) if (it.row == dragRow && it.ctl.width > 0f) { SetFromSlider(em, rows[dragRow], it.ctl, mp.x); break; }
                return;
            }
            if (!click) return;
            if (L.close.Contains(mp) || L.bClose.Contains(mp)) { Sound(0); Close(em, "Close"); return; }
            if (!L.body.Contains(mp)) { Close(em, "click outside"); return; }
            if (L.bDefault.Contains(mp)) { int n = 0; foreach (var r in rows) if (!float.IsNaN(r.def) && !r.readOnly) { BlockSettings.Set(em, target, r, r.def); n++; } Toast(T("SC_Wrench_Defaulted", "Back to the defaults ({0})").Replace("{0}", n.ToString())); Sound(1); return; }
            if (L.bCopy.Contains(mp)) { clip = BlockSettings.Copy(rows); clipBase = targetBase; Toast(T("SC_Wrench_Copied", "Settings copied")); Sound(1); return; }
            if (L.bPaste.Contains(mp))
            {
                if (!HasClip) { Sound(2); return; }
                int n = BlockSettings.Paste(em, target, rows, clip); Toast(T("SC_Wrench_Pasted", "Pasted ({0})").Replace("{0}", n.ToString())); Sound(1); return;
            }
            if (L.bAll.Contains(mp))
            {
                float now = Time.unscaledTime;
                if (now < undoUntil) { UndoAll(em); return; }
                if (!HasClip) { Sound(2); return; }
                int n = SameKind(em).Count;
                if (now > allArmedUntil) { allArmedUntil = now + 4f; Toast(T("SC_Wrench_AllConfirm2", "This pastes the copied settings on all {0} block(s) of this kind on the ship. Click again to confirm.").Replace("{0}", n.ToString())); Sound(0); return; }
                allArmedUntil = -1f; ApplyAll(em); return;
            }
            if (swapOn && L.bChip.width > 0f && L.bChip.Contains(mp)) { SwapClick(em); return; }
            if (L.bChip.width > 0f && L.bChip.Contains(mp)) { Sound(1); Close(em, "Circuit Chip action"); Chip.WrenchFill(em, target); return; }
            if (L.bChip2.width > 0f && L.bChip2.Contains(mp)) { Sound(1); Close(em, "Circuit Chip action"); Chip.WrenchFromSelection(em); return; }
            foreach (var it in L.items)
            {
                if (!it.r.Contains(mp) || it.r.y < L.list.y - 1f || it.r.yMax > L.list.yMax + 1f) continue;
                if (it.group == 1) { setOpen = !setOpen; Sound(0); ClampScroll(Layout()); return; }
                if (it.group == 2) { advOpen = !advOpen; Sound(0); ClampScroll(Layout()); return; }
                if (it.group == 3) { dbgOpen = !dbgOpen; Sound(0); ClampScroll(Layout()); return; }
                if (it.row < 0) continue;
                var en = rows[it.row];
                if (en.display) return;
                if (en.readOnly) { Toast(T("SC_Wrench_ReadOnly", "Only the host can change settings in flight")); Sound(2); return; }
                if (en.kind == BlockSettings.K.Toggle) { BlockSettings.Set(em, target, en, en.value >= 0.5f ? 0f : 1f); Sound(1); return; }
                if (en.kind == BlockSettings.K.Typed) { typingRow = it.row; typed = ""; TextInput.Begin(Key.None); Sound(0); return; }
                if (en.kind == BlockSettings.K.Choice)
                {
                    int n = en.options.Length, v = (int)Math.Round(en.value);
                    v = it.left.Contains(mp) ? (v + n - 1) % n : (v + 1) % n;
                    BlockSettings.Set(em, target, en, v); Sound(1); return;
                }
                if (it.ctl.Contains(mp) || it.ctl.width > 0f && mp.x >= it.ctl.x - 8f && mp.x <= it.ctl.xMax + 8f) { dragRow = it.row; SetFromSlider(em, en, it.ctl, mp.x); return; }
            }
        }
        /// <summary>0.41.0: typing a number into a game label (Enter = OK, Esc = cancel, Backspace, a click elsewhere = OK). true = the frame
        /// is taken.</summary>
        static bool Typing(EntityManager em, Lay L, Vector2 mp, bool click)
        {
            if (typingRow >= rows.Count) { typingRow = -1; TextInput.End(); return false; }
            foreach (char c in TextInput.Take())
            {
                if (c == '\b') { if (typed.Length > 0) typed = typed.Substring(0, typed.Length - 1); continue; }
                if (typed.Length >= 12) continue;
                if ((c >= '0' && c <= '9') || c == '.' || c == ',' || (c == '-' && typed.Length == 0) || "kKmMbB".IndexOf(c) >= 0) typed += c;
            }
            if (InputKeys.Pressed(Key.Escape)) { typingRow = -1; typed = ""; TextInput.End(); Sound(0); return true; }
            if (InputKeys.Pressed(Key.Delete)) typed = "";
            bool enter = InputKeys.Pressed(Key.Enter) || InputKeys.Pressed(Key.NumpadEnter);
            bool elsewhere = false;
            if (click) { elsewhere = true; foreach (var it in L.items) if (it.row == typingRow && it.r.Contains(mp)) elsewhere = false; if (!elsewhere) return true; }
            if (!enter && !elsewhere) return true;
            var en = rows[typingRow]; int row = typingRow; typingRow = -1; TextInput.End();
            if (typed.Length > 0)
            {
                if (BlockSettings.Parse(typed, out var v)) { BlockSettings.Set(em, target, en, v); Sound(1); ModLog.Info("wrench: " + targetBase + " " + en.label + " = " + v); }
                else { Toast(T("SC_Wrench_V_NotNumber", "Not a number: {0}").Replace("{0}", typed)); Sound(2); }
            }
            typed = "";
            return !elsewhere;   // a click elsewhere also does what it clicked
        }
        static int Grp(BlockSettings.Entry e) => e.debug ? 3 : e.advanced ? 2 : 1;
        static bool Nudgeable(BlockSettings.Entry e) => !e.readOnly && !e.display && e.kind != BlockSettings.K.Toggle;
        /// <summary>One step of a row's value up (+1) or down (-1): a choice one option, a numbered knob one position, a slider 5 %
        /// (its own steps when it has some), a typed number 1; Shift x10, Ctrl x0.1.</summary>
        static void Nudge(EntityManager em, BlockSettings.Entry en, int dir)
        {
            if (en.readOnly) { Toast(T("SC_Wrench_ReadOnly", "Only the host can change settings in flight")); Sound(2); return; }
            if (en.display) return;
            bool sh = InputKeys.Holding(Key.LeftShift) || InputKeys.Holding(Key.RightShift), ct = InputKeys.Holding(Key.LeftCtrl) || InputKeys.Holding(Key.RightCtrl);
            float m = sh ? 10f : ct ? 0.1f : 1f, v = en.value;
            switch (en.kind)
            {
                case BlockSettings.K.Toggle: v = dir > 0 ? 1f : 0f; break;
                case BlockSettings.K.Choice: v = Math.Max(0, Math.Min((en.options?.Length ?? 1) - 1, (int)Math.Round(v) + dir)); break;
                case BlockSettings.K.Number: { float st = en.step > 0f ? en.step : (en.max - en.min) / 20f; if (st >= 1f && ct) m = 1f; v = Math.Max(en.min, Math.Min(en.max, v + dir * st * m)); break; }
                case BlockSettings.K.Typed: v = (float)Math.Round(v + dir * m * (en.step > 0f ? en.step : 1f), 4); break;
                default: v = Math.Max(0f, Math.Min(1f, v + dir * (en.steps > 0 ? Math.Max(1f, m) / en.steps : 0.05f * m))); break;
            }
            if (v == en.value && en.kind != BlockSettings.K.Toggle) return;
            BlockSettings.Set(em, target, en, v); Sound(0);
        }
        static void SetFromSlider(EntityManager em, BlockSettings.Entry en, Rect ctl, float mx)
        {
            float t = Mathf.Clamp01((mx - ctl.x) / Math.Max(1f, ctl.width));
            float v = en.kind == BlockSettings.K.Number ? en.min + t * (en.max - en.min) : t;
            BlockSettings.Set(em, target, en, v);
        }
        static void ApplyAll(EntityManager em)
        {
            var src = clip; int blocks = 0; undo.Clear();
            foreach (var e in new List<Entity>(SameKind(em)))
            {
                bool self = e.Index == target.Index && e.Version == target.Version;
                var l = self ? rows : BlockSettings.Of(em, e); var before = BlockSettings.Copy(l);
                if (BlockSettings.Paste(em, e, l, src) > 0) { blocks++; undo.Add((e, before)); }
            }
            undoUntil = Time.unscaledTime + 20f;
            Toast(T("SC_Wrench_PastedAll", "Pasted on {0} block(s) of this kind. The same button undoes it for 20 s.").Replace("{0}", blocks.ToString())); Sound(1);
            ModLog.Info("wrench: " + targetBase + " settings applied to " + blocks + " other block(s)");
        }
        static void UndoAll(EntityManager em)
        {
            int n = 0;
            foreach (var (b, v) in undo) { if (!Ecs.Alive(em, b)) continue; var l = b.Index == target.Index && b.Version == target.Version ? rows : BlockSettings.Of(em, b); if (BlockSettings.Paste(em, b, l, v) > 0) n++; }
            undo.Clear(); undoUntil = -1f;
            Toast(T("SC_Wrench_Undone", "Undone: {0} block(s) back to what they had").Replace("{0}", n.ToString())); Sound(1);
            ModLog.Info("wrench: 'all like it' undone on " + n + " block(s)");
        }
        static readonly List<Entity> same = new List<Entity>(); static float tSame = -9f; static string sameBase;
        static List<Entity> SameKind(EntityManager em)
        {
            if (sameBase == targetBase && Time.unscaledTime - tSame < 1f) return same;
            same.Clear(); sameBase = targetBase; tSame = Time.unscaledTime;
            float3 at = new float3(); try { at = Ecs.Position(em, target); } catch (Exception) { }
            foreach (var e in Ecs.QueryList(Signal.Launched ? qAll : qBlocks))
            {
                ulong h; try { h = Ecs.Prefab(em, e); } catch (Exception) { continue; }
                if (SlipSwap.Family(BlockSettings.Base(BlockSettings.NameOf(h))) != SlipSwap.Family(targetBase)) continue;
                if (Signal.Launched) { try { if (Ecs.Len(Ecs.Sub(Ecs.Position(em, e), at)) > 300f) continue; } catch (Exception) { continue; } }
                same.Add(e);
            }
            return same;
        }
        /// <summary>0.42.5: the "Add / Remove slip ring" button. Removing it with cables on the ring's ports asks a second click first.</summary>
        static void SwapClick(EntityManager em)
        {
            if (Signal.Launched) { swapOn = false; Sound(2); return; }
            if (!Multi.Authoritative(em)) { Toast(T("SC_Wrench_SwapClient", "Only the host can swap blocks")); Sound(2); return; }
            float now = Time.unscaledTime;
            if (now > swapArmedUntil)
            {
                swapLoose = SlipSwap.RingCables(em, target);
                if (swapLoose > 0) { swapArmedUntil = now + 4f; Toast(T("SC_Wrench_RingConfirm", "{0} cable(s) on the ring's ports will come loose. Click again to remove the ring.").Replace("{0}", swapLoose.ToString())); Sound(0); return; }
            }
            swapArmedUntil = -1f;
            var b = target;
            bool okSwap; string why;
            try { okSwap = SlipSwap.Swap(em, b, out why); }
            catch (Exception ex) { okSwap = false; why = ex.Message; ModLog.Warn("slip ring swap failed: " + ex + (Ecs.Alive(em, b) ? "" : " — the old block is gone: the garage's undo brings it back")); }
            if (okSwap) { Sound(1); Close(em, "slip ring swap"); }
            else { Toast(T("SC_Wrench_SwapFail", "Could not swap: {0}").Replace("{0}", why)); Sound(2); }
        }
        static void Toast(string s) { note = s; noteUntil = Time.unscaledTime + 2.5f; }
        static string T(string k, string d) => BlockSettings.T(k, d);
        static void Sound(int which)
        {
            try { if (which == 1) UIManager.PlaySoundUIClickAction(); else if (which == 2) UIManager.PlaySoundUIClickInvalid(); else UIManager.PlaySoundUIClick(); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ layout (shared by input and drawing)
        sealed class Item { public Rect r, ctl, left, right; public int row = -1, group; }
        sealed class Lay { public Rect body, head, close, list, tip, foot, bDefault, bCopy, bPaste, bAll, bClose, bChip, bChip2; public float fs, rowH; public float content; public readonly List<Item> items = new List<Item>(); }
        static readonly Lay lay = new Lay();
        static Lay Layout()
        {
            var L = lay; L.items.Clear();
            float H = Mathf.Clamp(Screen.height * 0.78f * PanelSize, 300f, Screen.height - 20f), W = Mathf.Clamp(Screen.width * 0.30f * PanelSize, 360f, Screen.width - 20f);
            float fs = Mathf.Clamp(H / 40f * TextSize, 9f, 34f); L.fs = fs; L.rowH = fs * 2.6f;
            float mg = Mathf.Clamp(Screen.height / 50f, 8f, 30f);
            L.body = new Rect(mg + (Screen.width - W - 2f * mg) * Mathf.Clamp01(PanelX), mg + (Screen.height - H - 2f * mg) * Mathf.Clamp01(PanelY), W, H);
            float pad = fs * 0.9f, x0 = L.body.x + pad, w0 = W - 2f * pad;
            L.head = new Rect(L.body.x, L.body.y, W, fs * 3.6f);
            L.close = new Rect(L.body.xMax - fs * 2.6f, L.body.y + fs * 0.6f, fs * 2f, fs * 2f);
            bool chip = targetBase == "SC_CircuitChip", sw = swapOn && !Signal.Launched;
            float footH = fs * 2.4f, tipH = fs * 3.4f, chipH = chip || sw ? fs * 2.6f : 0f;
            L.foot = new Rect(x0, L.body.yMax - pad - footH, w0, footH);
            float bw = (w0 - fs * 0.6f * 4f) / 5f;
            L.bDefault = new Rect(x0, L.foot.y, bw, footH); L.bCopy = new Rect(x0 + (bw + fs * 0.6f), L.foot.y, bw, footH);
            L.bPaste = new Rect(x0 + 2f * (bw + fs * 0.6f), L.foot.y, bw, footH); L.bAll = new Rect(x0 + 3f * (bw + fs * 0.6f), L.foot.y, bw, footH);
            L.bClose = new Rect(x0 + 4f * (bw + fs * 0.6f), L.foot.y, bw, footH);
            L.tip = new Rect(x0, L.foot.y - fs * 0.6f - tipH, w0, tipH);
            if (chip) { float cw = (w0 - fs * 0.6f) / 2f; L.bChip = new Rect(x0, L.tip.y - fs * 0.5f - chipH, cw, chipH); L.bChip2 = new Rect(x0 + cw + fs * 0.6f, L.bChip.y, cw, chipH); }
            else if (sw) { L.bChip = new Rect(x0, L.tip.y - fs * 0.5f - chipH, w0, chipH); L.bChip2 = new Rect(); }
            else { L.bChip = new Rect(); L.bChip2 = new Rect(); }
            float listTop = L.head.yMax + fs * 0.4f, listBot = (chip || sw ? L.bChip.y : L.tip.y) - fs * 0.5f;
            L.list = new Rect(x0, listTop, w0, listBot - listTop);
            float y = listTop - scroll, rh = L.rowH;
            void Group(int g, bool isOpen, bool has)
            {
                if (!has) return;
                L.items.Add(new Item { r = new Rect(x0, y, w0, rh * 0.85f), group = g }); y += rh * 0.85f + fs * 0.3f;
                if (!isOpen) return;
                for (int i = 0; i < rows.Count; i++)
                {
                    if (Grp(rows[i]) != g) continue;
                    var it = new Item { r = new Rect(x0 + fs * 1.2f, y, w0 - fs * 1.2f, rh), row = i };
                    float cw = it.r.width * 0.42f, cx = it.r.xMax - cw - fs * 0.5f;
                    var en = rows[i];
                    if (en.kind == BlockSettings.K.Slider || en.kind == BlockSettings.K.Number) it.ctl = new Rect(cx, it.r.y + rh * 0.62f, cw, rh * 0.2f);
                    else if (en.kind == BlockSettings.K.Choice) { it.left = new Rect(cx, it.r.y + rh * 0.18f, rh * 0.64f, rh * 0.64f); it.right = new Rect(it.r.xMax - fs * 0.5f - rh * 0.64f, it.r.y + rh * 0.18f, rh * 0.64f, rh * 0.64f); it.ctl = new Rect(); }
                    else it.ctl = new Rect();
                    L.items.Add(it); y += rh + fs * 0.2f;
                }
                y += fs * 0.4f;
            }
            bool hasSet = false, hasAdv = false, hasDbg = false; foreach (var r in rows) { int g = Grp(r); if (g == 3) hasDbg = true; else if (g == 2) hasAdv = true; else hasSet = true; }
            Group(1, setOpen, true); Group(2, advOpen, hasAdv); Group(3, dbgOpen, hasDbg);
            L.content = y + scroll - listTop;
            return L;
        }
        static void ClampScroll(Lay L) { scroll = Mathf.Clamp(scroll, 0f, Math.Max(0f, L.content - L.list.height)); }

        // ------------------------------------------------------------------ drawing (IMGUI, Cycle.OnGUI)
        static readonly Dictionary<string, (Texture2D t, GUIStyle s)> bgs = new Dictionary<string, (Texture2D, GUIStyle)>();
        static readonly List<IntPtr> pins = new List<IntPtr>();
        static Texture2D Round(Color32 c, int size, int rad)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            t.hideFlags = HideFlags.HideAndDontSave; t.wrapMode = TextureWrapMode.Clamp; t.filterMode = FilterMode.Bilinear;
            var px = new Il2CppStructArray<Color32>(size * size);
            for (int yy = 0; yy < size; yy++)
                for (int xx = 0; xx < size; xx++)
                {
                    float cx = Math.Max(rad - 0.5f - xx, xx - (size - rad - 0.5f)), cy = Math.Max(rad - 0.5f - yy, yy - (size - rad - 0.5f));
                    float a = 1f;
                    if (cx > 0f && cy > 0f) { float d = (float)Math.Sqrt(cx * cx + cy * cy); a = Mathf.Clamp01(rad - d + 0.5f); }
                    px[yy * size + xx] = new Color32(c.r, c.g, c.b, (byte)(c.a * a));
                }
            t.SetPixels32(px); t.Apply(false, false);
            pins.Add(IL2CPP.il2cpp_gchandle_new(t.Pointer, false));
            return t;
        }
        static GUIStyle Bg(Color32 c, int rad)
        {
            string key = c.r + "," + c.g + "," + c.b + "," + c.a + "/" + rad;
            if (bgs.TryGetValue(key, out var v) && v.t != null) return v.s;
            var t = Round(c, rad * 2 + 4, rad);
            var s = new GUIStyle(); var n = s.normal; n.background = t; s.normal = n; s.border = new RectOffset(rad, rad, rad, rad);
            bgs[key] = (t, s); return s;
        }
        static void Box(Rect r, Color32 c, int rad = 6) { if (r.width > 0f && r.height > 0f) GUI.Box(r, "", Bg(c, rad)); }
        internal static GUIStyle TextStyle(float size, Color c, TextAnchor a, bool bold, bool wrap = false)
        {
            var s = new GUIStyle(); s.fontSize = Math.Max(8, (int)size); var n = s.normal; n.textColor = c; s.normal = n; s.alignment = a; s.wordWrap = wrap; s.clipping = TextClipping.Clip; s.richText = true;
            if (bold) s.fontStyle = FontStyle.Bold; return s;
        }
        static GUIStyle sTitle, sSub, sLabel, sValue, sGroup, sBtn, sTip, sHint, sArrow, sSmallL; static float stylesFs = -1f, stylesTa = -1f;
        static void Styles(float fs)
        {
            if (Math.Abs(fs - stylesFs) < 0.5f && sLabel != null && Math.Abs(TextOpacity - stylesTa) < 0.01f) return; stylesFs = fs; stylesTa = TextOpacity;
            float ta = Mathf.Clamp(TextOpacity, 0.2f, 1f);
            var white = new Color(0.94f, 0.95f, 0.97f, ta); var grey = new Color(0.66f, 0.69f, 0.74f, ta);
            sTitle = TextStyle(fs * 1.35f, white, TextAnchor.MiddleLeft, true);
            sSub = TextStyle(fs * 0.85f, grey, TextAnchor.MiddleLeft, false);
            sLabel = TextStyle(fs * 1.0f, white, TextAnchor.MiddleLeft, false);
            sValue = TextStyle(fs * 1.0f, white, TextAnchor.MiddleCenter, true);
            sGroup = TextStyle(fs * 1.05f, new Color(1f, 0.62f, 0.2f, ta), TextAnchor.MiddleLeft, true);
            sArrow = TextStyle(fs * 1.0f, new Color(1f, 0.62f, 0.2f, ta), TextAnchor.MiddleRight, true);
            sBtn = TextStyle(fs * 0.9f, white, TextAnchor.MiddleCenter, true);
            sTip = TextStyle(fs * 0.85f, grey, TextAnchor.UpperLeft, false, true);
            sHint = TextStyle(fs * 1.0f, white, TextAnchor.MiddleCenter, true);
            sSmallL = TextStyle(fs * 0.9f, white, TextAnchor.MiddleLeft, false);
        }
        static Color32 CPanel => new Color32(24, 26, 30, (byte)(255f * Mathf.Clamp01(BgOpacity)));
        static readonly Color32 CBlue = new Color32(74, 112, 150, 255), CBlueHi = new Color32(96, 138, 178, 255), CGreen = new Color32(52, 140, 78, 255), CGreenHi = new Color32(70, 165, 98, 255),
            CRed = new Color32(160, 52, 52, 255), CRedHi = new Color32(190, 70, 70, 255), CAmber = new Color32(176, 120, 36, 255), CAmberHi = new Color32(200, 140, 50, 255), COffBtn = new Color32(44, 47, 53, 255);
        static readonly Color32 CHead = new Color32(40, 43, 49, 255), CRow = new Color32(255, 255, 255, 10), CHover = new Color32(255, 255, 255, 26),
            CTrack = new Color32(70, 74, 82, 255), CFill = new Color32(255, 140, 26, 255), CBtn = new Color32(56, 60, 68, 255), CBtnHi = new Color32(78, 84, 94, 255), COn = new Color32(255, 140, 26, 255), COff = new Color32(70, 74, 82, 255),
            CGroup = new Color32(48, 51, 58, 255), CTipBg = new Color32(16, 18, 21, 200);

        public static void Draw()
        {
            if (open && Time.frameCount - lastFrame <= 3) { try { DrawPanel(); } catch (Exception ex) { ModLog.Warn("wrench: drawing: " + ex.Message); open = false; } return; }
            if (!inHand || aimedTitle == null || Time.frameCount - lastFrame > 3) return;
            if (summary.Count == 0 && aimedBase != "SC_CircuitChip") return;   // 0.39.2: blocks with no settings show nothing
            // 0.39.1 (Andre): the aimed block's everyday settings, small, in the upper right corner; right click opens the panel
            if (!SumOn) return;
            float fs = Mathf.Clamp(Screen.height / 60f * SumSize * TextSize, 8f, 30f); Styles(fs);
            int n = 0; foreach (var e in summary) if (!e.advanced) n++;
            float W = Mathf.Clamp(Screen.width * 0.22f * SumSize, 220f, Screen.width - 20f), lh = fs * 1.45f, H = fs * 3.2f + Math.Max(1, n) * lh + fs * 0.6f;
            float mg = fs * 1.5f;
            var r = new Rect(mg + (Screen.width - W - 2f * mg) * Mathf.Clamp01(SumX), mg + (Screen.height - H - 2f * mg) * Mathf.Clamp01(SumY), W, H);
            Box(r, new Color32(16, 18, 21, (byte)(255f * Mathf.Clamp01(SumOpacity))), 8);
            GUI.Label(new Rect(r.x + fs * 0.8f, r.y + fs * 0.3f, W - fs * 1.6f, fs * 1.6f), "<b>" + aimedTitle + "</b>", sLabel);
            GUI.Label(new Rect(r.x + fs * 0.8f, r.y + fs * 1.7f, W - fs * 1.6f, fs * 1.2f), "<color=#ffa033>" + T("SC_Wrench_RightClick", "right click: all settings") + "</color>", sSub);
            float y = r.y + fs * 3.2f;
            if (n == 0) GUI.Label(new Rect(r.x + fs * 0.8f, y, W - fs * 1.6f, lh), T("SC_Wrench_NoKnobs", "no knobs or switches"), sSub);
            foreach (var e in summary)
            {
                if (e.advanced) continue;
                string v = e.kind == BlockSettings.K.Toggle ? e.Text() : e.kind == BlockSettings.K.Slider ? "" : e.Text();
                GUI.Label(new Rect(r.x + fs * 0.8f, y, W - fs * 1.6f, lh), Fit(e.label, sSmallL, W - fs * (v.Length > 0 ? 6f : 1.6f)) + (v.Length > 0 ? "  <color=#9aa2ad>" + v + "</color>" : ""), sSmallL);
                y += lh;
            }
        }
        static void DrawPanel()
        {
            var L = Layout(); Styles(L.fs); var mp = MouseGui(); float fs = L.fs;
            Box(L.body, CPanel, 10);
            Box(L.head, CHead, 10);
            GUI.Label(new Rect(L.body.x + fs, L.body.y + fs * 0.4f, L.body.width - fs * 4f, fs * 1.8f), BlockSettings.Title(targetBase), sTitle);
            GUI.Label(new Rect(L.body.x + fs, L.body.y + fs * 2.0f, L.body.width - fs * 4f, fs * 1.3f), "Crap Mechanics · " + T("SC_Wrench_Name", "Wrench") + (Multi.Authoritative(JointSystem.CurrentEm) || !Signal.Launched ? "" : "  · " + T("SC_Wrench_ReadOnlyTag", "read only (client)")), sSub);
            Box(L.close, L.close.Contains(mp) ? CRedHi : CRed, 6); GUI.Label(L.close, "✕", sBtn);
            GUI.BeginGroup(L.list);
            foreach (var it in L.items)
            {
                var r = new Rect(it.r.x - L.list.x, it.r.y - L.list.y, it.r.width, it.r.height);
                if (r.yMax < 0f || r.y > L.list.height) continue;
                if (it.group > 0)
                {
                    bool isOpen = it.group == 1 ? setOpen : it.group == 2 ? advOpen : dbgOpen;
                    Box(r, it.r.Contains(mp) ? CBtnHi : CGroup, 6);
                    GUI.Label(new Rect(r.x + fs * 0.8f, r.y, r.width, r.height), it.group == 1 ? T("SC_Wrench_GroupSettings", "Settings") : it.group == 2 ? T("SC_Wrench_GroupAdvanced", "Advanced") : T("SC_Wrench_GroupDebug", "Debug (this flight only)"), sGroup);
                    GUI.Label(new Rect(r.x, r.y, r.width - fs * 0.8f, r.height), isOpen ? "▼" : "◀", sArrow);
                    continue;
                }
                var en = rows[it.row];
                Box(r, hoverRow == it.row ? CHover : CRow, 6);
                float cw = r.width * 0.42f;
                float lw = r.width - cw - fs * 1.6f; string shown = Fit(en.label, sLabel, lw); if (shown != en.label) longRow[it.row] = true;
                GUI.Label(new Rect(r.x + fs * 0.7f, r.y, lw, r.height), shown, sLabel);
                var ctl = new Rect(it.ctl.x - L.list.x, it.ctl.y - L.list.y, it.ctl.width, it.ctl.height);
                float cx = r.xMax - cw - fs * 0.5f;
                if (en.kind == BlockSettings.K.Slider || en.kind == BlockSettings.K.Number)
                {
                    float t = en.kind == BlockSettings.K.Number ? (en.value - en.min) / Math.Max(1e-6f, en.max - en.min) : en.value; t = Mathf.Clamp01(t);
                    GUI.Label(new Rect(cx, r.y + r.height * 0.06f, cw, r.height * 0.5f), en.Text(), sValue);
                    Box(ctl, CTrack, 3); Box(new Rect(ctl.x, ctl.y, ctl.width * t, ctl.height), en.readOnly ? CBtnHi : CFill, 3);
                    float k = ctl.height * 2.2f; Box(new Rect(ctl.x + ctl.width * t - k * 0.5f, ctl.y + ctl.height * 0.5f - k * 0.5f, k, k), new Color32(240, 240, 244, 255), (int)(k * 0.5f));
                }
                else if (en.kind == BlockSettings.K.Toggle)
                {
                    bool on = en.value >= 0.5f; var pill = new Rect(r.xMax - fs * 0.5f - fs * 4.6f, r.y + r.height * 0.22f, fs * 4.6f, r.height * 0.56f);
                    Box(pill, on ? COn : COff, (int)(pill.height * 0.5f)); GUI.Label(pill, en.Text(), sBtn);
                }
                else if (en.kind == BlockSettings.K.Typed)
                {
                    bool ty = typingRow == it.row;
                    var fld = new Rect(cx, r.y + r.height * 0.16f, cw, r.height * 0.68f);
                    Box(fld, ty ? CBlue : (en.readOnly || en.display) ? CBtn : CTrack, 5);
                    string txt = ty ? typed + (((int)(Time.unscaledTime * 2f) & 1) == 0 ? "|" : " ") : en.Text();
                    GUI.Label(fld, txt, sValue);
                }
                else if (en.kind == BlockSettings.K.Choice)
                {
                    var lf = new Rect(it.left.x - L.list.x, it.left.y - L.list.y, it.left.width, it.left.height); var rt = new Rect(it.right.x - L.list.x, it.right.y - L.list.y, it.right.width, it.right.height);
                    Box(lf, it.left.Contains(mp) ? CBtnHi : CBtn, 5); GUI.Label(lf, "◀", sBtn);
                    Box(rt, it.right.Contains(mp) ? CBtnHi : CBtn, 5); GUI.Label(rt, "▶", sBtn);
                    GUI.Label(new Rect(lf.xMax, r.y, rt.x - lf.xMax, r.height), en.Text(), sValue);
                }
            }
            if (L.items.Count <= 1 && rows.Count == 0) GUI.Label(new Rect(fs, L.rowH * 1.2f, L.list.width - 2f * fs, L.rowH), T("SC_Wrench_NoSettings", "This block has no settings."), sTip);
            GUI.EndGroup();
            // scroll bar
            if (L.content > L.list.height + 1f)
            {
                float bh = L.list.height * L.list.height / L.content, by = L.list.y + (L.list.height - bh) * (scroll / Math.Max(1f, L.content - L.list.height));
                Box(new Rect(L.body.xMax - fs * 0.55f, by, fs * 0.3f, bh), CTrack, 2);
            }
            // tooltip / note
            Box(L.tip, CTipBg, 6);
            string tip;
            if (note != null && Time.unscaledTime < noteUntil) tip = "<color=#ffa033>" + note + "</color>";
            else if (hoverRow >= 0 && hoverRow < rows.Count)
            {
                var hr = rows[hoverRow]; bool lg = longRow.ContainsKey(hoverRow);
                tip = (lg ? "<color=#e8ebef>" + hr.label + "</color>" + (string.IsNullOrEmpty(hr.tip) ? "" : "\n") : "") + (hr.tip ?? "");
            }
            else tip = T("SC_Wrench_TipIdle", "Point at a setting to see what it does. Esc closes.");
            GUI.Label(new Rect(L.tip.x + fs * 0.5f, L.tip.y + fs * 0.35f, L.tip.width - fs, L.tip.height - fs * 0.5f), tip, sTip);
            if (L.bChip.width > 0f && swapOn)
            {
                bool hasRing = SlipSwap.Family(targetBase) != targetBase;
                if (Time.unscaledTime < swapArmedUntil) Btn(L.bChip, T("SC_Wrench_RingRemoveConfirm", "Remove the ring? ({0} cable(s) come loose)").Replace("{0}", swapLoose.ToString()), mp, CAmber, CAmberHi, true);
                else Btn(L.bChip, hasRing ? T("SC_Wrench_RingRemove", "Remove the slip ring") : T("SC_Wrench_RingAdd", "Add a slip ring"), mp, CBtn, CBtnHi, !SlipSwap.Busy);
            }
            else if (L.bChip.width > 0f)
            {
                Btn(L.bChip, T("SC_Wrench_ChipFill", "Fill from a blueprint"), mp); Btn(L.bChip2, T("SC_Wrench_ChipSelection", "Make from the selection (G)"), mp);
            }
            float tn = Time.unscaledTime; bool hc = HasClip;
            Btn(L.bDefault, T("SC_Wrench_Default", "Default"), mp, CBtn, CBtnHi, true);
            Btn(L.bCopy, T("SC_Wrench_Copy", "Copy"), mp, CBlue, CBlueHi, true);
            Btn(L.bPaste, T("SC_Wrench_Paste", "Paste"), mp, CBlue, CBlueHi, hc);
            if (tn < undoUntil) Btn(L.bAll, T("SC_Wrench_Undo", "Undo"), mp, CAmber, CAmberHi, true);
            else if (tn < allArmedUntil) Btn(L.bAll, T("SC_Wrench_Confirm", "Confirm?"), mp, CGreen, CGreenHi, true);
            else Btn(L.bAll, T("SC_Wrench_PasteAll", "Paste to all"), mp, CBlue, CBlueHi, hc);
            Btn(L.bClose, T("SC_Wrench_Close", "Close"), mp, CRed, CRedHi, true);
        }
        static bool HasClip => clip != null && SlipSwap.Family(clipBase) == SlipSwap.Family(targetBase);   // 0.42.5: with / without slip ring paste on each other
        static void Btn(Rect r, string s, Vector2 mp) => Btn(r, s, mp, CBtn, CBtnHi, true);
        static void Btn(Rect r, string s, Vector2 mp, Color32 c, Color32 hi, bool on)
        {
            Box(r, !on ? COffBtn : r.Contains(mp) ? hi : c, 6);
            var old = GUI.color; if (!on) GUI.color = new Color(1f, 1f, 1f, 0.35f);
            GUI.Label(r, s, sBtn); GUI.color = old;
        }
        static readonly Dictionary<int, bool> longRow = new Dictionary<int, bool>();
        static readonly Dictionary<string, string> fitCache = new Dictionary<string, string>(); static GUIContent fitC;
        /// <summary>The text cut with "…" to fit the width (the full text goes to the line at the bottom).</summary>
        static string Fit(string s, GUIStyle st, float w)
        {
            if (string.IsNullOrEmpty(s) || w <= 10f) return s ?? "";
            string key = s + "|" + (int)w + "|" + st.fontSize;
            if (fitCache.TryGetValue(key, out var r)) return r;
            try
            {
                fitC ??= new GUIContent();
                fitC.text = s; if (st.CalcSize(fitC).x <= w) { r = s; }
                else
                {
                    int lo = 1, hi = s.Length;
                    while (lo < hi) { int mid = (lo + hi + 1) / 2; fitC.text = s.Substring(0, mid) + "…"; if (st.CalcSize(fitC).x <= w) lo = mid; else hi = mid - 1; }
                    r = s.Substring(0, lo).TrimEnd() + "…";
                }
            }
            catch (Exception) { r = s; }
            if (fitCache.Count > 2000) fitCache.Clear();
            fitCache[key] = r; return r;
        }
    }
}
