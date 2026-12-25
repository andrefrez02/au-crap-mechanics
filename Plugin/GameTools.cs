using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.43.0: a tool drawn in 3D in the hand — the Wrench's way (WrenchHand.cs) for any rack: ONE render entity, a copy of the CRP
    /// components of the rack prefab's tool (the rack's toggle child), placed in front of the camera in the PresentationSystemGroup prefix.</summary>
    internal static partial class Wrench
    {
        internal static void FillBox(Rect r, Color32 c, int rad = 4) => Box(r, c, rad);
        internal sealed class HandModel
        {
            readonly string rack; EPC_SpaceshipComponent epc; Entity e; World world; bool failed; int layer; float t = 9f; int warn;
            public HandModel(string rackName) { rack = rackName; }
            public void Connect(IReadOnlyList<EPC_SpaceshipComponent> regs) { try { if (regs != null) foreach (var x in regs) if (x != null && x.name == rack) epc = x; } catch (Exception) { } }
            public static float[] Pose(float yaw, float pitch, float roll, float scale)
            {
                var L = Mul(RotY(yaw), Mul(RotX(pitch), RotZ(roll)));
                for (int i = 0; i < 9; i++) L[i] *= scale;
                return L;
            }
            unsafe Entity Source(EntityManager em)
            {
                if (epc == null) return Entity.Null;
                var map = EntityPrefabComponent.GameObjectToEntityMap; if (map == null) return Entity.Null;
                var go = epc.gameObject; if (go == null || !map.ContainsKey(go)) return Entity.Null;
                Entity pe = map[go];
                foreach (var f in Ecs.Children(em, pe)) if (Ecs.HasC(em, f, tiToggleH) && Ecs.HasC(em, f, tiLayerH)) return f;
                try
                {
                    var tiLeg = TypeManager.GetTypeIndex(Il2CppType.Of<LinkedEntityGroup>());
                    if (Ecs.HasC(em, pe, tiLeg))
                    {
                        int n = em.GetBufferLength(pe, tiLeg); var b = (Entity*)em.GetBufferRawRO(pe, tiLeg);
                        for (int i = 0; b != null && i < n; i++) if (Ecs.HasC(em, b[i], tiToggleH) && Ecs.HasC(em, b[i], tiLayerH)) return b[i];
                    }
                }
                catch (Exception) { }
                return Entity.Null;
            }
            public unsafe void Ensure(EntityManager em)
            {
                if (Ecs.Alive(em, e) || failed || !HandTypes()) return;
                e = Entity.Null;
                t += Time.unscaledDeltaTime; if (t < 1f) return; t = 0f;
                var src = Source(em); if (!Ecs.Alive(em, src)) return;
                try
                {
                    var types = em.GetComponentTypes(src, Unity.Collections.Allocator.Temp);
                    var keep = new List<TypeIndex>(); bool aww = false, data = false;
                    for (int i = 0; i < types.Length; i++)
                    {
                        var ti = types[i].TypeIndex;
                        if (ti.Value == Ecs.tiLTW.Value) { keep.Add(ti); continue; }
                        if (ti.Value == tiAWWH.Value) { keep.Add(ti); aww = true; continue; }
                        if (ti.IsSharedComponentType || ti.IsManagedComponent || ti.IsChunkComponent || ti.IsCleanupComponent || ti.HasEntityReferences) continue;
                        string n = null; try { var ty = TypeManager.GetType(ti); if (ty != null) n = ty.Name; } catch (Exception) { }
                        if (n == null || !n.StartsWith("CRP") || n.Contains("Outline") || n.Contains("Text3D")) continue;
                        keep.Add(ti); if (n == "CRPRendererData") data = true;
                    }
                    if (!data) throw new InvalidOperationException("the rack's tool has no CRPRendererData");
                    if (!keep.Contains(Ecs.tiLTW)) keep.Add(Ecs.tiLTW);
                    if (!aww) keep.Add(tiAWWH);
                    var arr = new Il2CppStructArray<ComponentType>(keep.Count);
                    for (int i = 0; i < keep.Count; i++) arr[i] = ComponentType.ReadWrite(keep[i]);
                    var ne = Ecs.Create(em, arr);
                    try
                    {
                        foreach (var ti in keep)
                        {
                            if (ti.IsBuffer || ti.IsZeroSized || !Ecs.HasC(em, src, ti)) continue;
                            int size = Ecs.ComponentSize(ti);
                            if (size <= 0 || size > 1024) throw new InvalidOperationException("component size unknown (" + size + ")");
                            var s = (byte*)Ecs.RO(em, src, ti); var d = (byte*)em.GetComponentDataRawRW(ne, ti);
                            if (s != null && d != null) Buffer.MemoryCopy(s, d, size, size);
                        }
                        if (headerOkH && Ecs.HasC(em, ne, tiHeaderH)) { var hp0 = (uint*)em.GetComponentDataRawRW(ne, tiHeaderH); if (hp0 != null) *hp0 = 0u; }
                        var lp = (int*)em.GetComponentDataRawRW(ne, tiLayerH);
                        layer = *lp == 31 ? 0 : *lp; *lp = 31;
                    }
                    catch (Exception) { try { Ecs.Destroy(em, ne); } catch (Exception) { } throw; }
                    e = ne; world = World.DefaultGameObjectInjectionWorld;
                    ModLog.Info("game tools: " + rack + "'s tool drawn in 3D in the hand (entity " + ne.Index + ", copy of " + src.Index + ", layer " + layer + ")");
                }
                catch (Exception ex) { failed = true; ModLog.Warn("game tools: the 3D tool of " + rack + " could not be made (" + ex.Message + ") — it works the same, only it is not drawn"); }
            }
            public void BeforeUnload()
            {
                try { var w = World.DefaultGameObjectInjectionWorld; if (w != null && w.IsCreated && w == world && !Ecs.IsNull(e) && Ecs.Alive(w.EntityManager, e)) Ecs.Destroy(w.EntityManager, e); } catch (Exception) { }
                e = Entity.Null; world = null;
            }
            /// <summary>PresentationSystemGroup prefix. L = the tool's axes in the camera's (3x3, scale included); the place is in screen
            /// halves (ndc) at `dist` metres.</summary>
            public unsafe void Place(bool show, float[] L, float ndcX, float ndcY, float dist)
            {
                if (Ecs.IsNull(e) || !JointSystem.EmOk) return;
                var em = JointSystem.CurrentEm;
                try
                {
                    if (!Ecs.Alive(em, e)) { e = Entity.Null; return; }
                    show = show && Time.frameCount - lastFrame <= 3 && !Unloading.Active && ok;
                    tCamH += Time.unscaledDeltaTime;
                    if (show && (!Ecs.Alive(em, camH) || tCamH > 2f))
                    {
                        tCamH = 0f; camH = Entity.Null;
                        var l = Ecs.QueryList(qMine); if (l.Count > 0 && Ecs.HasC(em, l[0], tiPCD)) camH = *(Entity*)((byte*)Ecs.RO(em, l[0], tiPCD) + 0xE8);
                    }
                    LocalToWorld* cp = show && Ecs.Alive(em, camH) && Ecs.HasC(em, camH, Ecs.tiLTW) ? (LocalToWorld*)Ecs.RO(em, camH, Ecs.tiLTW) : null;
                    if (cp == null) show = false;
                    var lr = (int*)Ecs.RO(em, e, tiLayerH); if (lr == null) return;
                    if (!show) { if (*lr != 31) { var lw = (int*)em.GetComponentDataRawRW(e, tiLayerH); if (lw != null) *lw = 31; } return; }
                    float fov = 60f;
                    if (camOkH && Ecs.HasC(em, camH, tiCamH)) { float fv = *(float*)((byte*)Ecs.RO(em, camH, tiCamH) + 56); if (fv > 10f && fv < 170f) fov = fv; }
                    float tanH = (float)Math.Tan(fov * 0.5f * Math.PI / 180.0), aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 1.7778f;
                    float px = ndcX * tanH * aspect * dist, py = ndcY * tanH * dist, pz = dist;
                    var m = cp->Value;
                    float[] C = { m.c0.x, m.c1.x, m.c2.x, m.c0.y, m.c1.y, m.c2.y, m.c0.z, m.c1.z, m.c2.z };
                    var W = Mul(C, L);
                    float wx = m.c3.x + C[0] * px + C[1] * py + C[2] * pz, wy = m.c3.y + C[3] * px + C[4] * py + C[5] * pz, wz = m.c3.z + C[6] * px + C[7] * py + C[8] * pz;
                    var hp = (LocalToWorld*)em.GetComponentDataRawRW(e, Ecs.tiLTW); if (hp == null) return;
                    var o = hp->Value;
                    o.c0 = new float4 { x = W[0], y = W[3], z = W[6], w = 0f }; o.c1 = new float4 { x = W[1], y = W[4], z = W[7], w = 0f };
                    o.c2 = new float4 { x = W[2], y = W[5], z = W[8], w = 0f }; o.c3 = new float4 { x = wx, y = wy, z = wz, w = 1f };
                    hp->Value = o;
                    var lp = (int*)em.GetComponentDataRawRW(e, tiLayerH); if (lp != null && *lp != layer) *lp = layer;
                }
                catch (Exception ex) { if (warn++ < 3) ModLog.Warn("game tools: 3D hand (" + rack + "): " + ex.Message); }
            }
        }
    }

    /// <summary>0.43.0 (Andre: "make the cues", "make the ball rack like the wrench and the cues, so I can use it again in the simulation").
    /// Three tools taken from their racks with E in flight and carried in the mod's hotbar (Hotbar.cs kinds Cue, Putter, Triangle):
    ///  - POOL CUE and PUTTER: aim at a loose ball; the shot goes where the player faces, level (across the gravity), so the ball is not
    ///    driven into the table. Two ways to shoot ([Entertainment] cue_pull_mouse): hold the left button to build the power (it goes up and
    ///    down) and release; or hold it and pull the mouse back — the pull is the power — and release. The cue is strong
    ///    and made for the small balls, the putter is gentle; a heavy ball leaves slower.
    ///  - BALL TRIANGLE: aim at the table and click: the loose balls of one size nearest that point are put there touching each other,
    ///    the apex towards the player; the right button picks the shape (triangle of 15, 10 or 6, diamond of 9, a line).
    /// Host / solo only, like every force of the mod.</summary>
    internal static partial class JointSystem
    {
        public static bool CuePull; public static float CueSpeed = 12f, PutterSpeed = 5f, CueChargeTime = 1.2f, ToolReach = 3.2f, RackRadius = 4f; public static int RackFormation;
        static readonly Wrench.HandModel[] toolHand = { new Wrench.HandModel("SC_CueRack"), new Wrench.HandModel("SC_PutterRack"), new Wrench.HandModel("SC_TriangleRack") };
        public static void ToolsConnect(IReadOnlyList<EPC_SpaceshipComponent> regs) { foreach (var h in toolHand) h.Connect(regs); }
        public static void ToolsBeforeUnload() { foreach (var h in toolHand) h.BeforeUnload(); }
        struct Strike { public Ball b; public float3 dir; public float speed; public int tool; }
        static int toolNow = -1; static Ball toolBall; static bool toolDown, toolPulled; static float toolCharge, toolPull, toolRate, toolJab, toolBar = -1f; static float3 toolDir; static string toolHint;
        static readonly List<Strike> strikes = new List<Strike>(); static List<KeyValuePair<Ball, float3>> rackAsk;   // (several: a client's come over the network)
        static readonly int[] RackCount = { 15, 10, 6, 9, 15 };
        static string RackName(int f) => f == 1 ? LocText("SC_Tool_Rack10", "triangle of 10") : f == 2 ? LocText("SC_Tool_Rack6", "triangle of 6") : f == 3 ? LocText("SC_Tool_Rack9", "diamond of 9") : f == 4 ? LocText("SC_Tool_RackLine", "line") : LocText("SC_Tool_Rack15", "triangle of 15");
        static void ToolReset() { toolDown = false; toolBall = null; toolBar = -1f; toolHint = null; }

        // ---------------------------------------------------------------- every frame
        // 0.43.0 (Andre: "the pull mode has to lock the aim on the ball"): while the mouse is pulled the game must not turn the view with it.
        // The game's own way: any bit of PlayerControllerData._freeze (+508; bit 0 = rotating a part in the garage, bit 1 = holding an
        // actionable, bit 2 = dragging a blueprint, bit 4 = dead) makes MyPlayerControllerFrameInit zero the frame's inputs — the mouse
        // axes the camera turns by, and the walking keys. The mod uses a bit of its own and always takes it back.
        const uint ToolFreezeBit = 0x100u; static Entity toolFrozen, toolPlayer; static TypeIndex tiPcdT; static bool pcdTOk, freezeSaid;
        static unsafe void ToolFreeze(EntityManager em, bool on)
        {
            try
            {
                if (!pcdTOk) { tiPcdT = TypeManager.GetTypeIndex(Il2CppType.Of<PlayerControllerData>()); pcdTOk = true; }
                if (on)
                {
                    if (!Ecs.Alive(em, toolPlayer) || !Ecs.HasC(em, toolPlayer, tiPcdT)) return;
                    var p = (byte*)em.GetComponentDataRawRW(toolPlayer, tiPcdT); if (p == null) return;
                    if ((*(uint*)(p + 508) & ToolFreezeBit) == 0) *(uint*)(p + 508) |= ToolFreezeBit;
                    toolFrozen = toolPlayer;
                    if (!freezeSaid) { freezeSaid = true; ModLog.Info("pool cue (mouse): the view is locked while the mouse is pulled (the player's freeze flag 0x100)"); }
                }
                else if (!Ecs.IsNull(toolFrozen))
                {
                    var e = toolFrozen; toolFrozen = Entity.Null;
                    if (Ecs.Alive(em, e) && Ecs.HasC(em, e, tiPcdT)) { var p = (byte*)em.GetComponentDataRawRW(e, tiPcdT); if (p != null) *(uint*)(p + 508) &= ~ToolFreezeBit; }
                }
            }
            catch (Exception ex) { WarnLimited("pool cue (view lock): " + ex.Message); }
        }
        static void ToolsFrame(EntityManager em, float dt)
        {
            try { ToolsFrameCore(em, dt); }
            finally { bool want = toolDown && CuePull && toolNow >= 2 && toolNow <= 3; if (want) ToolFreeze(em, true); else if (!Ecs.IsNull(toolFrozen)) ToolFreeze(em, false); }
        }
        static unsafe void ToolsFrameCore(EntityManager em, float dt)
        {
            toolHint = null; toolBar = -1f;
            if (toolJab > 0f) toolJab = Math.Max(0f, toolJab - dt);
            int tool = Signal.Launched ? Hotbar.SelectedTool : -1;   // (0.43.0: on a client too — what the tool does is sent to the host)
            toolNow = tool >= 2 && tool <= 4 ? tool : -1;
            if (toolNow < 0) { ToolReset(); return; }
            toolHand[toolNow - 2].Ensure(em);
            bool free = Wrench.View(em, out var eye, out var fwd, out var camUp, out var player) && !Wrench.AnyOverlay(em) && !Hotbar.SeatedNow(em) && !Phone.Dead(em) && !FreeCursor;
            if (!free || held != null) { ToolReset(); return; }
            var up = camUp; if (Ecs.HasC(em, player, Ecs.tiLT)) up = Ecs.Rot(((LocalTransform*)Ecs.RO(em, player, Ecs.tiLT))->Rotation, Ecs.UY);
            bool down = false, isDown = false, rdown = false; float dy = 0f;
            try { var m = Mouse.current; if (m != null) { down = m.leftButton.wasPressedThisFrame; isDown = m.leftButton.isPressed; rdown = m.rightButton.wasPressedThisFrame; dy = m.delta.ReadValue().y; } } catch (Exception) { }
            if (toolNow == 4) { TriangleFrame(em, eye, fwd, up, down, rdown); return; }
            var flat = Ecs.Sub(fwd, Ecs.Mul(up, Ecs.Dot(fwd, up))); float fl = Ecs.Len(flat);
            string how = CuePull ? LocText("SC_Tool_HintPull2", "hold left click, pull the mouse back: power     release: shot") : LocText("SC_Tool_HintCharge", "hold left click: power     release: shot");
            if (!toolDown)
            {
                Ball aim = null; float best = ToolReach;
                foreach (var b in balls.Values)
                {
                    if (b.alone == 0 || !Ecs.Alive(em, b.block)) continue;
                    var d = Ecs.Sub(Ecs.Position(em, b.block), eye); float t = Ecs.Dot(d, fwd); if (t <= 0f) continue;
                    float ra = Math.Max(b.r, 0.1f), perp2 = Ecs.Dot(d, d) - t * t, r2 = ra * ra; if (perp2 > r2) continue;
                    float hit = t - (float)Math.Sqrt(r2 - perp2);
                    if (hit < best) { best = hit; aim = b; }
                }
                if (aim == null) { toolHint = LocText("SC_Tool_HintAim", "aim at a ball"); return; }
                toolHint = how;
                if (down && fl > 0.05f) { toolDown = true; toolPlayer = player; toolBall = aim; toolCharge = 0f; toolPull = 0f; toolRate = 0f; toolPulled = false; toolDir = Ecs.Mul(flat, 1f / fl); }
                return;
            }
            if (toolBall == null || !Ecs.Alive(em, toolBall.block) || toolBall.alone == 0) { ToolReset(); return; }
            toolHint = how;
            if (CuePull)
            {
                // the direction and the ball are the ones of the press; the view is locked meanwhile (ToolFreeze). Andre: "instead of the push
                // to hit, just letting go of the click hits" — the pull is the power (pushing forward only takes some of it back)
                toolPull = ClampF(toolPull - dy / (Screen.height * 0.22f), 0f, 1f);
                toolBar = toolPull;
                if (!isDown) { if (toolPull > 0.03f) ToolStrike(em, Math.Max(0.05f, toolPull)); else ToolReset(); }
            }
            else
            {
                if (fl > 0.05f) toolDir = Ecs.Mul(flat, 1f / fl);   // the aim can still be corrected while the power builds up
                toolCharge += dt; float x = toolCharge / Math.Max(0.2f, CueChargeTime); x -= 2f * (float)Math.Floor(x / 2f); float pw = Math.Max(0.05f, x <= 1f ? x : 2f - x);
                toolBar = pw;
                if (!isDown) ToolStrike(em, pw);
            }
        }
        static void ToolStrike(EntityManager em, float power)
        {
            var st = new Strike { b = toolBall, dir = toolDir, speed = power * (toolNow == 3 ? PutterSpeed : CueSpeed), tool = toolNow };
            if (Multi.Authoritative(em)) strikes.Add(st); else ModNet.SendShot(BallGuid(em, st.b), st.dir, st.speed, (byte)st.tool);   // a client: the host makes the shot
            toolJab = 0.18f; ToolReset();
            try { UIManager.PlaySoundUIClickAction(); } catch (Exception) { }
        }
        static void TriangleFrame(EntityManager em, float3 eye, float3 fwd, float3 up, bool down, bool rdown)
        {
            int f = ((RackFormation % 5) + 5) % 5;
            toolHint = LocText("SC_Tool_HintRack", "left click: rack the balls here ({0})     right click: other shape").Replace("{0}", RackName(f));
            if (rdown)
            {
                f = (f + 1) % 5; RackFormation = f;
                try { if (CrapMechanicsPlugin.RackFormationCfg != null) CrapMechanicsPlugin.RackFormationCfg.Value = f; } catch (Exception) { }
                ShipShare.Toast(LocText("SC_Tool_RackShape", "Ball Triangle: {0}").Replace("{0}", RackName(f))); return;
            }
            if (!down) return;
            // the table's level: the loose ball nearest the line of sight
            Ball rb = null; float bd = float.MaxValue; var rc = new float3();
            foreach (var b in balls.Values)
            {
                if (b.alone == 0 || b == held || !Ecs.Alive(em, b.block)) continue;
                var c = Ecs.Position(em, b.block); var d = Ecs.Sub(c, eye); float t = Ecs.Dot(d, fwd); if (t < 0f || t > 12f) continue;
                float perp = (float)Math.Sqrt(Math.Max(0f, Ecs.Dot(d, d) - t * t));
                if (perp < bd) { bd = perp; rb = b; rc = c; }
            }
            float den = Ecs.Dot(fwd, up);
            if (rb == null || bd > RackRadius) { ShipShare.Toast(LocText("SC_Tool_RackNone", "Ball Triangle: no loose ball near where you aim")); return; }
            if (den > -0.05f) { ShipShare.Toast(LocText("SC_Tool_RackAim", "Ball Triangle: aim down at the table")); return; }
            float tt = Ecs.Dot(Ecs.Sub(rc, eye), up) / den;
            if (tt <= 0f || tt > 12f) { ShipShare.Toast(LocText("SC_Tool_RackAim", "Ball Triangle: aim down at the table")); return; }
            var P = Ecs.Add(eye, Ecs.Mul(fwd, tt));
            var fd = Ecs.Norm(Ecs.Sub(fwd, Ecs.Mul(up, den))); var right = Ecs.Cross(up, fd);
            var list = new List<KeyValuePair<float, Ball>>();
            foreach (var b in balls.Values)
            {
                if (b.alone == 0 || b == held || !Ecs.Alive(em, b.block) || Math.Abs(b.r - rb.r) > 0.02f * rb.r) continue;
                var dv = Ecs.Sub(Ecs.Position(em, b.block), P); float h = Ecs.Dot(dv, up); if (Math.Abs(h) > 2f * b.r) continue;
                float hd = Ecs.Len(Ecs.Sub(dv, Ecs.Mul(up, h))); if (hd > RackRadius) continue;
                list.Add(new KeyValuePair<float, Ball>(hd, b));
            }
            list.Sort((a, b2) => a.Key.CompareTo(b2.Key));
            float dd = rb.r * 2f * 1.004f; int n = Math.Min(RackCount[f], list.Count);
            var spots = new List<float2>();
            if (f == 4) for (int i = 0; i < n; i++) spots.Add(new float2 { x = 0f, y = i * dd });
            else
            {
                int[] rows = f == 3 ? new[] { 1, 2, 3, 2, 1 } : f == 2 ? new[] { 1, 2, 3 } : f == 1 ? new[] { 1, 2, 3, 4 } : new[] { 1, 2, 3, 4, 5 };
                for (int i = 0; i < rows.Length; i++) for (int k = 0; k < rows[i]; k++) spots.Add(new float2 { x = (k - (rows[i] - 1) * 0.5f) * dd, y = i * dd * 0.8660254f });
            }
            var ask = new List<KeyValuePair<Ball, float3>>();
            for (int i = 0; i < n && i < spots.Count; i++) ask.Add(new KeyValuePair<Ball, float3>(list[i].Value, Ecs.Add(P, Ecs.Add(Ecs.Mul(fd, spots[i].y), Ecs.Mul(right, spots[i].x)))));
            if (Multi.Authoritative(em)) rackAsk = ask;
            else
            {
                // a client: the host moves the balls — each one's place as an offset from the reference ball, as this machine sees it
                var items = new List<KeyValuePair<string, float3>>();
                foreach (var kv in ask) items.Add(new KeyValuePair<string, float3>(BallGuid(em, kv.Key), Ecs.Sub(kv.Value, rc)));
                ModNet.SendRack(BallGuid(em, rb), items);
            }
            toolJab = 0.18f;
            try { UIManager.PlaySoundUIClickAction(); } catch (Exception) { }
            ModLog.Info("ball triangle: " + n + " ball(s) of " + (rb.r * 2f).ToString("0.000") + " m racked (" + RackName(f) + "), " + list.Count + " within " + RackRadius.ToString("0.0") + " m");
        }

        // ---------------------------------------------------------------- the physics tick (end of GravTick)
        static unsafe void ToolsTick(EntityManager em, float dt)
        {
            for (int si = 0; si < strikes.Count; si++)
            {
                var s = strikes[si];
                try
                {
                    var part = s.b != null && Ecs.Alive(em, s.b.block) ? Ecs.Parent(em, s.b.block) : Entity.Null;
                    if (s.tool == 0 && Ecs.IsPart(em, part) && Ecs.HasC(em, part, Ecs.tiVel))
                    {
                        // a ball a client threw: it leaves with the speed that client gave it
                        var pvt = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel); pvt->Linear = Ecs.Mul(s.dir, s.speed * Math.Min(1f, (float)Math.Sqrt(10f / Math.Max(0.1f, s.b.mass))));
                    }
                    else if (Ecs.IsPart(em, part) && Ecs.HasC(em, part, Ecs.tiVel))
                    {
                        float sp = s.speed * Math.Min(1f, (float)Math.Sqrt((s.tool == 3 ? 2f : 0.5f) / Math.Max(0.02f, s.b.mass)));
                        // across the gravity AT THE BALL (the table's, inside a Gravity Generator), not the player's up: the shot must not press the ball into the table
                        var d = s.dir; if (s.b.gOk) { var d2 = Ecs.Sub(d, Ecs.Mul(s.b.gDir, Ecs.Dot(d, s.b.gDir))); if (Ecs.Len(d2) > 0.2f) d = Ecs.Norm(d2); }
                        var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel); pv->Linear = Ecs.Add(pv->Linear, Ecs.Mul(d, sp));
                        // (Andre: "more force"): the ball leaves rolling — struck dead in the middle it slides first and the floor takes two
                        // sevenths of its speed before it rolls
                        if (s.b.gOk && Ecs.HasC(em, part, Ecs.tiMass) && Ecs.HasC(em, part, Ecs.tiLT))
                        {
                            var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var lt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT); var q = Ecs.QMul(lt->Rotation, pm->InertiaOrientation);
                            var wAdd = Ecs.Mul(Ecs.Cross(Ecs.Mul(s.b.gDir, -1f), d), sp / Math.Max(0.01f, s.b.r));
                            pv->Angular = Ecs.Add(pv->Angular, Ecs.Rot(Ecs.Inv(q), wAdd));
                        }
                        ModLog.Info((s.tool == 3 ? "putter" : "pool cue") + ": ball " + s.b.block.Index + " (" + s.b.mass.ToString("0.00") + " kg) hit at " + sp.ToString("0.0") + " m/s" + (CuePull ? " (mouse)" : " (power)") + "; " + ballSmoothed + " seam kick(s) undone on all balls since the shot before"); ballSmoothed = 0;
                        traceBall = s.b; traceN = 40; traceSb.Clear();
                    }
                }
                catch (Exception ex) { WarnLimited("pool cue: " + ex.Message); }
            }
            strikes.Clear();
            if (rackAsk != null)
            {
                var l = rackAsk; rackAsk = null;
                try
                {
                    var avg = new float3(); int n = 0;
                    foreach (var kv in l) { var part = Ecs.Parent(em, kv.Key.block); if (Ecs.IsPart(em, part) && Ecs.HasC(em, part, Ecs.tiVel)) { avg = Ecs.Add(avg, ((PhysicsVelocity*)Ecs.RO(em, part, Ecs.tiVel))->Linear); n++; } }
                    if (n > 0) avg = Ecs.Mul(avg, 1f / n); if (Ecs.Len(avg) < 0.3f) avg = new float3();
                    foreach (var kv in l)
                    {
                        var part = Ecs.Parent(em, kv.Key.block);
                        if (!Ecs.Alive(em, kv.Key.block) || !Ecs.IsPart(em, part) || !Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) continue;
                        var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var lt = (LocalTransform*)em.GetComponentDataRawRW(part, Ecs.tiLT); var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel);
                        lt->Position = Ecs.Sub(kv.Value, Ecs.Rot(lt->Rotation, pm->Transform.pos)); pv->Linear = avg; pv->Angular = new float3(); kv.Key.gndTicks = 0; kv.Key.airT = 0; kv.Key.kickN = 0;
                    }
                }
                catch (Exception ex) { WarnLimited("ball triangle: " + ex.Message); }
            }
        }

        // ---------------------------------------------------------------- the tool in the hand (PresentationSystemGroup prefix)
        public static void ToolsPlaceHands()
        {
            bool vis = Signal.Launched && !Phone.IsOpen && !Wrench.IsOpen;
            float bar = toolBar < 0f ? 0f : toolBar, jab = toolJab / 0.18f;
            toolHand[0].Place(vis && toolNow == 2, Wrench.HandModel.Pose(-7f, -5f, 0f, 0.5f), 0.45f, -0.62f, 0.55f - 0.10f * bar + 0.12f * jab);
            toolHand[1].Place(vis && toolNow == 3, Wrench.HandModel.Pose(-10f, 50f - 25f * bar + 20f * jab, 0f, 0.5f), 0.5f, -0.45f, 0.5f);
            toolHand[2].Place(vis && toolNow == 4, Wrench.HandModel.Pose(-15f, -55f + 25f * jab, 0f, 0.4f), 0.5f, -0.6f, 0.55f);
        }

        // ---------------------------------------------------------------- the hint and the power bar under the crosshair
        static GUIStyle sTool, sToolShadow; static float sToolFs = -1f;
        internal static void ToolsGui()
        {
            if (toolNow < 2 || (toolHint == null && toolBar < 0f)) return;
            float fs = Math.Max(12f, Screen.height / 60f);
            if (sTool == null || Math.Abs(fs - sToolFs) > 0.5f) { sToolFs = fs; sTool = Wrench.TextStyle(fs, new Color(1f, 1f, 1f, 0.95f), TextAnchor.MiddleCenter, false); sToolShadow = Wrench.TextStyle(fs, new Color(0f, 0f, 0f, 0.8f), TextAnchor.MiddleCenter, false); }
            float cx = Screen.width * 0.5f, y = Screen.height * 0.5f + fs * 5.2f;
            if (toolBar >= 0f)
            {
                float w = fs * 14f, h = fs * 0.9f; var r = new Rect(cx - w * 0.5f, y, w, h);
                Wrench.FillBox(r, new Color32(0, 0, 0, 170));
                byte g = (byte)(230 - 150 * toolBar), rd = (byte)(80 + 170 * toolBar);
                if (toolBar > 0.01f) Wrench.FillBox(new Rect(r.x + 2f, r.y + 2f, (w - 4f) * toolBar, h - 4f), new Color32(rd, g, 60, 235), 3);
                y += h + fs * 0.4f;
            }
            if (toolHint != null) { var r = new Rect(cx - 500f, y, 1000f, fs * 1.6f); GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), toolHint, sToolShadow); GUI.Label(r, toolHint, sTool); }
        }
    }
}
