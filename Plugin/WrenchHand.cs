using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

namespace CrapMechanics
{
    /// <summary>0.41.0 (Andre: "make it show in 3D in the hand"): the Wrench drawn in front of the camera while it is in the hand (garage: the
    /// game's hand; flight: the mod's hotbar) — the phone-in-the-hand's way (Hotbar.cs): ONE render entity, a copy of the CRP components of
    /// the Wrench Rack prefab's Wrench (the rack's toggle: one mesh with the orange grip in its colours), no hierarchy, no physics, no
    /// actionable; its LocalToWorld is written every frame in the PresentationSystemGroup prefix, low on the right, the jaw up and forward.
    /// Hidden (layer 31, like the game hides parts) while the panel is open, a menu is open or the Wrench is not in the hand. If the copy
    /// cannot be made the Wrench simply is not drawn (nothing else changes).</summary>
    internal static partial class Wrench
    {
        static EPC_SpaceshipComponent rackEpc; static Entity handE; static World handWorld; static bool handFailed, handTypesOk, handHidden = true;
        static TypeIndex tiLayerH, tiAWWH, tiToggleH, tiHeaderH, tiCamH; static bool headerOkH, camOkH; static int handLayer; static float tHand = 9f;
        public static void ConnectHand(IReadOnlyList<EPC_SpaceshipComponent> regs)
        {
            try { if (regs != null) foreach (var e in regs) if (e != null && e.name == "SC_WrenchRack") rackEpc = e; } catch (Exception) { }
        }
        static bool HandTypes()
        {
            if (handTypesOk) return true;
            try
            {
                tiLayerH = TypeManager.GetTypeIndex(Il2CppType.Of<CRPLayerID>()); tiAWWH = TypeManager.GetTypeIndex(Il2CppType.Of<ActiveWormholeWorld>());
                tiToggleH = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableToggle>());
                try { tiHeaderH = TypeManager.GetTypeIndex(Il2CppType.Of<CRPRenderMemoryHeader>()); headerOkH = true; } catch (Exception) { }
                try { tiCamH = TypeManager.GetTypeIndex(Il2CppType.Of<CRPCameraData>()); camOkH = true; } catch (Exception) { }
                handTypesOk = true; return true;
            }
            catch (Exception ex) { handFailed = true; ModLog.Warn("wrench: the 3D Wrench in the hand is off (" + ex.Message + ")"); return false; }
        }
        /// <summary>The Wrench Rack prefab's Wrench (its toggle child).</summary>
        static unsafe Entity HandSource(EntityManager em)
        {
            if (rackEpc == null) return Entity.Null;
            var map = EntityPrefabComponent.GameObjectToEntityMap; if (map == null) return Entity.Null;
            var go = rackEpc.gameObject; if (go == null || !map.ContainsKey(go)) return Entity.Null;
            Entity pe = map[go];
            foreach (var f in Ecs.Children(em, pe)) if (Ecs.HasC(em, f, tiToggleH) && Ecs.HasC(em, f, tiLayerH)) return f;
            // fallback: the prefab's LinkedEntityGroup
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
        static unsafe void EnsureHand(EntityManager em)
        {
            if (Ecs.Alive(em, handE) || handFailed || !HandTypes()) return;
            handE = Entity.Null;
            tHand += Time.unscaledDeltaTime; if (tHand < 1f) return; tHand = 0f;
            var src = HandSource(em); if (!Ecs.Alive(em, src)) return;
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
                    string n = null; try { var t = TypeManager.GetType(ti); if (t != null) n = t.Name; } catch (Exception) { }
                    if (n == null || !n.StartsWith("CRP") || n.Contains("Outline") || n.Contains("Text3D")) continue;
                    keep.Add(ti); if (n == "CRPRendererData") data = true;
                }
                if (!data) throw new InvalidOperationException("the rack's Wrench has no CRPRendererData");
                if (!keep.Contains(Ecs.tiLTW)) keep.Add(Ecs.tiLTW);
                if (!aww) keep.Add(tiAWWH);
                var arr = new Il2CppStructArray<ComponentType>(keep.Count);
                for (int i = 0; i < keep.Count; i++) arr[i] = ComponentType.ReadWrite(keep[i]);
                var e = Ecs.Create(em, arr);
                try
                {
                    foreach (var ti in keep)
                    {
                        if (ti.IsBuffer || ti.IsZeroSized || !Ecs.HasC(em, src, ti)) continue;
                        int size = Ecs.ComponentSize(ti);
                        if (size <= 0 || size > 1024) throw new InvalidOperationException("component size unknown (" + size + ")");
                        var s = (byte*)Ecs.RO(em, src, ti); var d = (byte*)em.GetComponentDataRawRW(e, ti);
                        if (s != null && d != null) Buffer.MemoryCopy(s, d, size, size);
                    }
                    if (headerOkH && Ecs.HasC(em, e, tiHeaderH)) { var hp0 = (uint*)em.GetComponentDataRawRW(e, tiHeaderH); if (hp0 != null) *hp0 = 0u; }
                    var lp = (int*)em.GetComponentDataRawRW(e, tiLayerH);
                    handLayer = *lp == 31 ? 0 : *lp; *lp = 31; handHidden = true;
                }
                catch (Exception) { try { Ecs.Destroy(em, e); } catch (Exception) { } throw; }
                handE = e; handWorld = World.DefaultGameObjectInjectionWorld;
                ModLog.Info("wrench: drawn in 3D in the hand (entity " + e.Index + ", copy of the rack prefab's Wrench " + src.Index + ", layer " + handLayer + ")");
            }
            catch (Exception ex) { handFailed = true; ModLog.Warn("wrench: the 3D Wrench could not be made (" + ex.Message + ") — the Wrench works the same, only it is not drawn"); }
        }
        static void DestroyHand(EntityManager em)
        {
            if (Ecs.IsNull(handE)) return;
            try { if (handWorld != null && handWorld == World.DefaultGameObjectInjectionWorld && handWorld.IsCreated && Ecs.Alive(em, handE)) Ecs.Destroy(em, handE); } catch (Exception) { }
            handE = Entity.Null; handWorld = null; handHidden = true;
        }
        public static void BeforeUnload()
        {
            try { var w = World.DefaultGameObjectInjectionWorld; if (w != null && w.IsCreated && w == handWorld && !Ecs.IsNull(handE)) DestroyHand(w.EntityManager); } catch (Exception) { }
            handE = Entity.Null; handWorld = null;
        }
        /// <summary>Wrench.Frame: makes the entity when the Wrench is in the hand.</summary>
        static void HandStep(EntityManager em) { if (inHand && !open && Signal.Launched) EnsureHand(em); }   // 0.42.0 (Andre): only in flight; the garage keeps the game's tool hand

        // 0.42.0 (Andre: "the 3D phone's place is much better than the wrench's, it could be the same"): the phone's rest pose (Hotbar.PlaceHand:
        // RestNdcX 0.62, Hotbar.HandLow, RestDist 0.30, pitch 15, yaw 12, tilt -22), the Wrench stood up (its length along +Y, flat face to the eye)
        const float HScale = 0.2f, HDist = 0.30f, HNdcX = 0.62f, HPitch = 15f, HYaw = 12f, HTilt = -22f;   // 0.42.1: the camera's real FOV (was 60 fixed: the Wrench sat in the middle, too big)
        static float[] RotX(float deg) { float a = deg * (float)Math.PI / 180f, c = (float)Math.Cos(a), s = (float)Math.Sin(a); return new[] { 1f, 0f, 0f, 0f, c, -s, 0f, s, c }; }
        static float[] RotY(float deg) { float a = deg * (float)Math.PI / 180f, c = (float)Math.Cos(a), s = (float)Math.Sin(a); return new[] { c, 0f, s, 0f, 1f, 0f, -s, 0f, c }; }
        static float[] RotZ(float deg) { float a = deg * (float)Math.PI / 180f, c = (float)Math.Cos(a), s = (float)Math.Sin(a); return new[] { c, -s, 0f, s, c, 0f, 0f, 0f, 1f }; }
        static float[] Mul(float[] A, float[] B)
        {
            var r = new float[9];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i * 3 + j] = A[i * 3] * B[j] + A[i * 3 + 1] * B[3 + j] + A[i * 3 + 2] * B[6 + j];
            return r;
        }
        static Entity camH; static float tCamH = 9f;
        /// <summary>PresentationSystemGroup prefix: the 3D Wrench's LocalToWorld from the camera's (or hidden).</summary>
        public static unsafe void PlaceHand()
        {
            if (Ecs.IsNull(handE) || !JointSystem.EmOk || !ok) return;
            var em = JointSystem.CurrentEm;
            try
            {
                if (!Ecs.Alive(em, handE)) { handE = Entity.Null; return; }
                bool show = inHand && !open && !Phone.IsOpen && Signal.Launched && Time.frameCount - lastFrame <= 3 && !Unloading.Active;
                tCamH += Time.unscaledDeltaTime;
                if (show && (!Ecs.Alive(em, camH) || tCamH > 2f))
                {
                    tCamH = 0f; camH = Entity.Null;
                    var l = Ecs.QueryList(qMine); if (l.Count > 0 && Ecs.HasC(em, l[0], tiPCD)) camH = *(Entity*)((byte*)Ecs.RO(em, l[0], tiPCD) + 0xE8);
                }
                LocalToWorld* cp = show && Ecs.Alive(em, camH) && Ecs.HasC(em, camH, Ecs.tiLTW) ? (LocalToWorld*)Ecs.RO(em, camH, Ecs.tiLTW) : null;
                if (cp == null) show = false;
                var lr = (int*)Ecs.RO(em, handE, tiLayerH); if (lr == null) return;
                if (!show) { if (*lr != 31) { var lw = (int*)em.GetComponentDataRawRW(handE, tiLayerH); if (lw != null) *lw = 31; } handHidden = true; return; }
                float fov = 60f;
                if (camOkH && Ecs.HasC(em, camH, tiCamH)) { float fv = *(float*)((byte*)Ecs.RO(em, camH, tiCamH) + 56); if (fv > 10f && fv < 170f) fov = fv; }   // CRPCameraData._cameraFOV, like the phone
                float tanH = (float)Math.Tan(fov * 0.5f * Math.PI / 180.0), aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 1.7778f;
                float px = HNdcX * tanH * aspect * HDist, py = Hotbar.HandLow * tanH * HDist, pz = HDist;
                var L = Mul(RotY(HYaw), Mul(RotX(HPitch), Mul(RotX(HTilt), RotX(-90f))));
                for (int i = 0; i < 9; i++) L[i] *= HScale;
                var m = cp->Value;
                float[] C = { m.c0.x, m.c1.x, m.c2.x, m.c0.y, m.c1.y, m.c2.y, m.c0.z, m.c1.z, m.c2.z };
                var W = Mul(C, L);
                float wx = m.c3.x + C[0] * px + C[1] * py + C[2] * pz, wy = m.c3.y + C[3] * px + C[4] * py + C[5] * pz, wz = m.c3.z + C[6] * px + C[7] * py + C[8] * pz;
                var hp = (LocalToWorld*)em.GetComponentDataRawRW(handE, Ecs.tiLTW); if (hp == null) return;
                var o = hp->Value;
                o.c0 = new float4 { x = W[0], y = W[3], z = W[6], w = 0f }; o.c1 = new float4 { x = W[1], y = W[4], z = W[7], w = 0f };
                o.c2 = new float4 { x = W[2], y = W[5], z = W[8], w = 0f }; o.c3 = new float4 { x = wx, y = wy, z = wz, w = 1f };
                hp->Value = o;
                var lp = (int*)em.GetComponentDataRawRW(handE, tiLayerH); if (lp != null && *lp != handLayer) *lp = handLayer;
                handHidden = false;
            }
            catch (Exception ex) { if (placeWarnH++ < 3) ModLog.Warn("wrench: 3D hand: " + ex.Message); }
        }
        static int placeWarnH;
    }
}
