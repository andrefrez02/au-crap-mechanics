using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;
using UnityEngine;

namespace CrapMechanics
{
    /// <summary>0.40.0 — the Circuit Chip's collision box (Andre: "I put a little ship miniature on my ship's panel, but it hits the TVs that
    /// move on bearings and pistons; for this one I want the collision of a MicroFrame, for others a much bigger one, with x, y, z I can set").
    /// Wrench, Advanced: "colmode" = Block (the whole 0.5 m cube, as before) / MicroFrame (one 0.125 m cell in the middle of the bottom face) /
    /// Custom ("colx", "coly", "colz" in metres, standing on the bottom face, centred across it) / None (the block's box, pushing nothing).
    ///
    /// How (the Rubber Seal's way, RubberSeal.cs): every part collider of a ship — launch, split, client, time rewind — is built from each block's
    /// SCColliderBlobInstances buffer, so the chip's buffer entry is pointed to another box made by the game's own collider cache
    /// (Core.getOrCreateCollider with the chip prefab's box authoring set to the wanted size for that one call: a separate cached blob that
    /// lives as long as the game's). The garage keeps the block's own box for placing (its _colliderBAR). A change in the garage counts from
    /// the next launch; in flight from the next time the part's collider is built (a split or a time rewind) — the Wrench says so.</summary>
    internal static class ChipCollision
    {
        const int ElemSize = 48, ElemCollider = 32;
        public const int ModeBlock = 0, ModeMicro = 1, ModeCustom = 2, ModeNone = 3;
        const byte FlagTrigger = 1, FlagEvents = 2, FlagNoCollisions = 0x10;
        static EPC_SpaceshipComponent epc; static ulong hChip; static TypeIndex tiBlob; static bool ok, failed;
        static readonly Dictionary<string, IntPtr> made = new Dictionary<string, IntPtr>();
        static float tStep = 9f; static int stampG = -1, stampF = -1, gen, genSeen = -1, warns;
        public static void Connect(IReadOnlyList<EPC_SpaceshipComponent> regs)
        {
            try { if (regs != null) foreach (var e in regs) if (e != null && e.name == "SC_CircuitChip") epc = e; } catch (Exception) { }
        }
        /// <summary>The Wrench changed a collision setting: every chip is looked at again now.</summary>
        public static void Changed() { gen++; tStep = 9f; }
        static bool Prepare()
        {
            if (ok) return true; if (failed) return false;
            try { tiBlob = TypeManager.GetTypeIndex(Il2CppType.Of<SCColliderBlobInstances>()); hChip = Ecs.HashPrefab("SC_CircuitChip"); ok = hChip != 0 && epc != null; if (!ok) failed = true; return ok; }
            catch (Exception ex) { failed = true; ModLog.Warn("circuit chip: collision setting off (" + ex.Message + ")"); return false; }
        }
        /// <summary>Every 0.5 s (garage and flight): the chips whose buffer does not point to the box their setting wants.</summary>
        public static void Step(EntityManager em, float dt)
        {
            tStep += dt; if (tStep < 0.5f) return; tStep = 0f;
            if (Unloading.Active || !Prepare() || !Multi.Authoritative(em)) return;
            var ga = Garage.Set(em); var fl = Ecs.Launched(em);
            if (ga.stamp == stampG && fl.stamp == stampF && gen == genSeen) return;
            stampG = ga.stamp; stampF = fl.stamp; genSeen = gen;
            foreach (var e in ga.Of(hChip)) Fix(em, e);
            foreach (var e in fl.Of(hChip)) Fix(em, e);
        }
        static unsafe void Fix(EntityManager em, Entity e)
        {
            try
            {
                if (!Ecs.Alive(em, e) || !Ecs.HasC(em, e, tiBlob)) return;
                int n = em.GetBufferLength(e, tiBlob); if (n < 1 || n > 8) return;
                int mode = (int)Math.Round(Knobs.StoredOr(em, e, "colmode", 0f));
                float x = Knobs.StoredOr(em, e, "colx", 0.5f), y = Knobs.StoredOr(em, e, "coly", 0.5f), z = Knobs.StoredOr(em, e, "colz", 0.5f);
                IntPtr want = Want(mode, x, y, z); if (want == IntPtr.Zero) return;
                var ro = (byte*)em.GetBufferRawRO(e, tiBlob); if (ro == null) return;
                bool same = true; for (int k = 0; k < n; k++) if (*(IntPtr*)(ro + ElemSize * k + ElemCollider) != want) same = false;
                if (same) return;
                var buf = (byte*)em.GetBufferRawRW(e, tiBlob); if (buf == null) return;
                for (int k = 0; k < n; k++) *(IntPtr*)(buf + ElemSize * k + ElemCollider) = want;   // (one box on the chip: every entry the same)
                ModLog.Info("circuit chip " + e.Index + ": collision " + Text(mode, x, y, z) + (Ecs.IsPart(em, Ecs.Parent(em, e)) ? " (in flight: from the next time its part is rebuilt)" : " (from the next launch)"));
            }
            catch (Exception ex) { if (warns++ < 5) ModLog.Warn("circuit chip " + e.Index + ": collision: " + ex.Message); }
        }
        static string Text(int mode, float x, float y, float z) => mode == ModeMicro ? "MicroFrame (0.125 m)" : mode == ModeCustom ? "custom " + x.ToString("0.00") + " x " + y.ToString("0.00") + " x " + z.ToString("0.00") + " m" : mode == ModeNone ? "none (pushes nothing)" : "the whole block";
        /// <summary>The cached box for a setting (made once per size by the game's collider cache).</summary>
        static IntPtr Want(int mode, float x, float y, float z)
        {
            if (mode == ModeMicro) { x = y = z = 0.125f; }
            else if (mode != ModeCustom) { x = y = z = 0.5f; }
            x = Mathf.Clamp(x, 0.05f, 4f); y = Mathf.Clamp(y, 0.05f, 4f); z = Mathf.Clamp(z, 0.05f, 4f);
            bool soft = mode == ModeNone;
            string key = x.ToString("0.000") + "|" + y.ToString("0.000") + "|" + z.ToString("0.000") + "|" + soft;
            if (made.TryGetValue(key, out var p)) return p;
            var core = Core._singleton; if (core == null) return IntPtr.Zero;
            var cols = epc._colliders; if (cols == null || cols.Length < 1) return IntPtr.Zero;
            var box = cols[0] != null ? cols[0].TryCast<DOTSColliderBox>() : null; if (box == null) return IntPtr.Zero;
            var o0 = box._offset; var s0 = box._scale;
            try
            {
                box._offset = new Vector3(0f, -0.25f + y * 0.5f, 0f);   // standing on the bottom face, centred across it
                box._scale = new Vector3(x, y, z);
                var filter = epc.GetCollisionFilter(); var mat = epc.GetPhysicsMaterial();
                if (soft) mat.Flags = (Unity.Physics.Material.MaterialFlags)(((byte)mat.Flags & ~(FlagTrigger | FlagEvents)) | FlagNoCollisions);
                DOTSCollider d = cols[0];
                var bar = core.getOrCreateCollider(ref d, filter, mat);
                p = !ReferenceEquals(bar, null) ? bar.m_data.m_Ptr : IntPtr.Zero;
            }
            finally { box._offset = o0; box._scale = s0; }
            if (p != IntPtr.Zero) made[key] = p;
            return p;
        }
        public static void Forget() { made.Clear(); stampG = stampF = -1; }
    }
}
