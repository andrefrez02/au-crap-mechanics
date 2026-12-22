using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Physics;

namespace CrapMechanics
{
    /// <summary>0.42.5 (Andre: "a button in the Wrench to turn a bearing into a bearing with slip ring keeping the settings, and the other way
    /// round"): in the garage the Wrench panel of a Bearing / Arm Bearing / Arm Bearing 3-Axis (and their M versions) swaps the block for its
    /// pair with or without the ring, in the same place and turn. Done the way the game removes and mounts a block itself, so the garage's
    /// own undo takes it back in one step:
    ///   GarageGrabberUndo.AddStep → GarageGrabber.DestroyMountedComponent (the old one goes into the step as "Destroy", the cables in front of
    ///   its ports are re-evaluated, the network hears it) → a fresh instance of the pair's prefab with a new SCGuid, the old GarageTransform
    ///   (SetGarageTransform), GarageAwake, the old paint (SetSpaceshipComponentColor), NetcoreGarageAwake → a few frames later (once the
    ///   transform system has placed its knobs) the old controls' values on the new ones, and the new block goes into the same step as "Mount".
    /// Every port both blocks have sits in the same cell (gen_prefabs: the ring's four are extra), so their cables connect again by
    /// themselves; the ring's own come loose when the ring goes (the panel asks first). Knob values, names and every Wrench setting the mod
    /// keeps by SCGuid are copied to the new id (the old id keeps them, for the undo). Host / solo only.</summary>
    internal static class SlipSwap
    {
        static readonly string[,] Pairs = { { "SC_Bearing", "SC_BearingRing" }, { "SC_BearingArm", "SC_BearingArmRing" }, { "SC_BearingArm3", "SC_BearingArm3Ring" } };

        /// <summary>The kind without ring ("SC_BearingArmRing" → "SC_BearingArm"); any other name as it is. Copy / Paste / Paste to all go by it.</summary>
        public static string Family(string baseName)
        {
            if (baseName == null) return null;
            for (int i = 0; i < Pairs.GetLength(0); i++) if (baseName == Pairs[i, 1]) return Pairs[i, 0];
            return baseName;
        }
        /// <summary>The pair of a block's full prefab name (M kept), or null.</summary>
        public static string Partner(string fullName, out bool toRing)
        {
            toRing = false; if (fullName == null) return null;
            bool m = fullName.EndsWith(" M", StringComparison.Ordinal); string b = m ? fullName.Substring(0, fullName.Length - 2) : fullName;
            for (int i = 0; i < Pairs.GetLength(0); i++)
            {
                if (b == Pairs[i, 0]) { toRing = true; return Pairs[i, 1] + (m ? " M" : ""); }
                if (b == Pairs[i, 1]) { toRing = false; return Pairs[i, 0] + (m ? " M" : ""); }
            }
            return null;
        }
        public static bool CanSwap(EntityManager em, Entity block)
        {
            if (Signal.Launched || Ecs.IsNull(block) || !Ecs.Alive(em, block)) return false;
            try { return Partner(BlockSettings.NameOf(Ecs.Prefab(em, block)), out _) != null; } catch (Exception) { return false; }
        }

        // ------------------------------------------------------------------ types
        static bool ready, failed; static TypeIndex tiGar, tiCore, tiUniv, tiUndo, tiGT, tiGuid, tiPaint, tiMount, tiPrefabTag;
        static EntityQuery qGar, qCore, qUniv, qUndo, qPrefabs; static CollisionWorld noWorld;
        static bool Prepare(EntityManager em)
        {
            if (ready) return true; if (failed) return false;
            try
            {
                tiGar = TypeManager.GetTypeIndex(Il2CppType.Of<GarageGrabberSingleton>());
                tiCore = TypeManager.GetTypeIndex(Il2CppType.Of<Core.Singleton>());
                tiUniv = TypeManager.GetTypeIndex(Il2CppType.Of<UniverseCoreSingleton>());
                tiUndo = TypeManager.GetTypeIndex(Il2CppType.Of<GarageGrabberUndo>());
                tiGT = TypeManager.GetTypeIndex(Il2CppType.Of<GarageTransform>());
                tiGuid = TypeManager.GetTypeIndex(Il2CppType.Of<SCGuid>());
                tiPaint = TypeManager.GetTypeIndex(Il2CppType.Of<SCPaintableColor>());
                tiMount = TypeManager.GetTypeIndex(Il2CppType.Of<SCGarageMountColor>());
                tiPrefabTag = TypeManager.GetTypeIndex(Il2CppType.Of<Unity.Entities.Prefab>());
                qGar = One(em, tiGar); qCore = One(em, tiCore); qUniv = One(em, tiUniv); qUndo = One(em, tiUndo);
                var d = new EntityQueryDesc(); var all = new Il2CppStructArray<ComponentType>(2); all[0] = ComponentType.ReadOnly(Ecs.tiPrefab); all[1] = ComponentType.ReadOnly(tiPrefabTag);
                d.All = all; d.Options = EntityQueryOptions.IncludePrefab;
                var arr = new Il2CppReferenceArray<EntityQueryDesc>(1); arr[0] = d; qPrefabs = em.CreateEntityQuery(arr);
                noWorld = new CollisionWorld();   // DestroyMountedComponent reads it only for pipes (to find the whole run); a bearing is not one
                ready = true; return true;
            }
            catch (Exception ex) { failed = true; ModLog.Warn("slip ring swap: not available (" + ex.Message + ")"); return false; }
        }
        static EntityQuery One(EntityManager em, TypeIndex ti)
        {
            var d = new EntityQueryDesc(); var all = new Il2CppStructArray<ComponentType>(1); all[0] = ComponentType.ReadOnly(ti);
            d.All = all; d.Options = EntityQueryOptions.IncludeSystems;   // some singletons sit on a system's entity
            var arr = new Il2CppReferenceArray<EntityQueryDesc>(1); arr[0] = d; return em.CreateEntityQuery(arr);
        }
        static unsafe byte* Single(EntityManager em, EntityQuery q, TypeIndex ti, bool rw = false, Entity[] holder = null)
        {
            var l = Ecs.QueryList(q); if (l.Count == 0 || !Ecs.HasC(em, l[0], ti)) return null;
            if (holder != null) holder[0] = l[0];
            return rw ? (byte*)em.GetComponentDataRawRW(l[0], ti) : (byte*)Ecs.RO(em, l[0], ti);
        }

        /// <summary>The ring's four ports of a block with ring (the four before the angle output and the side input) that have a cable or a
        /// wire on them: what comes loose if the ring goes.</summary>
        public static int RingCables(EntityManager em, Entity block)
        {
            try
            {
                string n = BlockSettings.NameOf(Ecs.Prefab(em, block)); Partner(n, out bool toRing); if (toRing) return 0;
                var ports = Ecs.Ports(em, block); if (ports.Length < 6) return 0;
                int c = 0;
                for (int i = ports.Length - 6; i < ports.Length - 2; i++)
                    if (Ecs.RawPortPub(em, ports[i], out _, out _, out var end, out _) && !Ecs.IsNull(end)) c++;
                return c;
            }
            catch (Exception) { return 0; }
        }

        // ------------------------------------------------------------------ swap
        sealed class Pending
        {
            public Entity e, old, pf; public string oldG, newG, name, oldName; public Dictionary<string, float> controls; public GarageGrabberUndo.Step step; public int frames, waited;
            public bool reopen, toRing, creating, painted; public GarageTransform gt; public SpaceshipComponentColorsSet paint;
        }
        static Pending pending;
        public static bool Busy => pending != null;
        /// <summary>The block it became, once its settings are in (the panel reopens on it); Entity.Null until then.</summary>
        public static Entity Done = Entity.Null;

        /// <summary>Swaps the block for its pair. False (and why) if it can't; the panel closes on true and reopens on the new block.</summary>
        public static unsafe bool Swap(EntityManager em, Entity block, out string why)
        {
            why = "";
            if (pending != null) { why = "another swap is still finishing"; return false; }
            if (Signal.Launched) { why = "only in the garage"; return false; }
            if (!Multi.Authoritative(em)) { why = "only the host can swap blocks"; return false; }
            if (!Prepare(em)) { why = "not available"; return false; }
            string oldName = BlockSettings.NameOf(Ecs.Prefab(em, block)); string newName = Partner(oldName, out bool toRing);
            if (newName == null) { why = "this block has no version with / without slip ring"; return false; }
            ulong hNew = Ecs.HashPrefab(newName); Entity pf = Entity.Null;
            foreach (var p in Ecs.QueryList(qPrefabs)) if (Ecs.Prefab(em, p) == hNew) { pf = p; break; }
            if (Ecs.IsNull(pf)) { why = newName + " is not in the game (Deploy?)"; return false; }
            var core = Single(em, qCore, tiCore); var gar = Single(em, qGar, tiGar); var univ = Single(em, qUniv, tiUniv);
            var undoHolder = new Entity[1]; var undo = Single(em, qUndo, tiUndo, true, undoHolder);
            if (core == null || gar == null || univ == null || undo == null) { why = "the garage is not ready"; return false; }
            if (!Ecs.HasC(em, block, tiGT)) { why = "the block is not mounted in the garage"; return false; }

            // what the old one had
            var gt = *(GarageTransform*)Ecs.RO(em, block, tiGT);
            bool painted = Ecs.HasC(em, block, tiPaint); SpaceshipComponentColorsSet paint = default;
            if (painted) paint = ((SCPaintableColor*)Ecs.RO(em, block, tiPaint))->_painted;
            string oldG = Ecs.Guid(em, block);
            var controls = new Dictionary<string, float>();
            foreach (var kv in ControlKeys(em, block)) controls[kv.Key] = kv.Value.value;

            // the game's own removal, into one undo step
            var step = ((GarageGrabberUndo*)undo)->AddStep();
            bool net = Multi.Networked(em);   // alone, the network event is not needed (and a block with no network id would not be removed)
            GarageGrabber.DestroyMountedComponent(em, noWorld, *(UniverseCoreSingleton*)univ, block, false, net, step);
            Ecs.Dirty();
            // 0.42.5b (Andre: "it only deleted the block"): the old one was asked through the mod's read cache right after, which still said
            // "alive", and the swap stopped there. Now the real question; if the game removes it later (a deferred destroy), the new block
            // is made then (Step), and if it never goes the swap stops with the old one in place.
            pending = new Pending { old = block, oldName = oldName, pf = pf, gt = gt, painted = painted, paint = paint, oldG = oldG, name = newName, controls = controls, step = step, reopen = true, toRing = toRing, creating = true };
            Done = Entity.Null;
            if (Exists(em, block)) { ModLog.Info("slip ring swap: " + oldName + " is still there right after the removal — waiting for the game"); return true; }
            Create(em, pending);
            return true;
        }
        static bool Exists(EntityManager em, Entity e) { try { return em.Exists(e); } catch (Exception) { return false; } }

        static unsafe void Create(EntityManager em, Pending p)
        {
            p.creating = false;
            var pf = p.pf; var gt = p.gt; var paint = p.paint; bool painted = p.painted; string oldName = p.oldName, newName = p.name, oldG = p.oldG; bool toRing = p.toRing;
            var controls = p.controls; var core = Single(em, qCore, tiCore); var gar = Single(em, qGar, tiGar);
            if (core == null || gar == null) { pending = null; ModLog.Warn("slip ring swap: the garage went away before " + newName + " was made — the garage's undo brings the old block back"); return; }

            // the pair, mounted where it was
            Entity e; try { e = em.Instantiate(pf); } finally { Ecs.Dirty(); }
            var g = System.Guid.NewGuid().ToByteArray();
            var gp = (byte*)em.GetComponentDataRawRW(e, tiGuid); for (int i = 0; i < 16; i++) gp[i] = g[i];
            core = Single(em, qCore, tiCore); gar = Single(em, qGar, tiGar);
            GarageGrabber.SetGarageTransform(em, gt, e, *(GarageGrabberSingleton*)gar, default);
            if (Ecs.HasC(em, e, tiMount)) ((SCGarageMountColor*)em.GetComponentDataRawRW(e, tiMount))->_flags = 0;
            GarageGrabber.GarageAwake(em, *(Core.Singleton*)core, e, true);
            Ecs.Dirty();
            if (painted && Ecs.HasC(em, e, tiPaint)) { gar = Single(em, qGar, tiGar); GarageGrabber.SetSpaceshipComponentColor(em, *(GarageGrabberSingleton*)gar, e, paint, true); }
            core = Single(em, qCore, tiCore);
            GarageGrabber.NetcoreGarageAwake(em, *(Core.Singleton*)core, e, true);
            Ecs.Dirty();

            string newG = Ecs.Guid(em, e); int nk = 0, nn = 0;
            if (oldG.Length == 32 && newG.Length == 32) { nk = Knobs.CopyGuid(oldG, newG); nn = Names.CopyGuid(oldG, newG); }
            p.e = e; p.newG = newG; p.frames = 0;
            ModLog.Info("slip ring swap: " + oldName + " → " + newName + " (" + (toRing ? "ring added" : "ring removed") + "), " + controls.Count + " control(s) to copy, "
                + nk + " stored value(s) and " + nn + " name(s) copied to the new id");
        }

        /// <summary>Every frame (garage): the copied controls go onto the new block once the transform system has placed its knobs, and the new
        /// block joins the undo step.</summary>
        public static void Step(EntityManager em)
        {
            var p = pending; if (p == null) return;
            if (p.creating)
            {
                if (Exists(em, p.old))
                {
                    if (++p.waited < 10) return;
                    pending = null;
                    try { p.step.ClearData(false); } catch (Exception) { }
                    ModLog.Warn("slip ring swap: the game did not remove " + p.oldName + " — nothing changed"); return;
                }
                try { Create(em, p); }
                catch (Exception ex) { pending = null; ModLog.Warn("slip ring swap: " + p.name + " could not be made (" + ex + ") — the garage's undo brings the old block back"); }
                return;
            }
            if (!Exists(em, p.e)) { pending = null; ModLog.Warn("slip ring swap: the new block went away before its settings were copied"); return; }
            if (++p.frames < 3) return;
            pending = null;
            int n = 0;
            try
            {
                var keys = ControlKeys(em, p.e);
                foreach (var kv in keys)
                    if (p.controls.TryGetValue(kv.Key, out var v) && !kv.Value.readOnly) { BlockSettings.Set(em, p.e, kv.Value, v); n++; }
            }
            catch (Exception ex) { ModLog.Warn("slip ring swap: the controls could not be copied (" + ex.Message + ")"); }
            try
            {
                if (Prepare(em))
                    unsafe
                    {
                        var core = Single(em, qCore, tiCore);
                        if (core != null) p.step.AddComponent(em, *(Core.Singleton*)core, p.e, GarageGrabberUndo.UndoType.Mount);
                    }
            }
            catch (Exception ex) { ModLog.Warn("slip ring swap: the new block could not join the undo step (" + ex.Message + ") — the garage's undo may not take this swap back"); }
            if (n != p.controls.Count) ModLog.Info("slip ring swap: " + n + " of " + p.controls.Count + " control value(s) copied (the rest have no match on " + p.name + ")");
            else ModLog.Info("slip ring swap: " + n + " control value(s) copied");
            Done = p.reopen ? p.e : Entity.Null;
        }
        public static void Forget() { pending = null; Done = Entity.Null; }

        /// <summary>The block's knobs and switches (the CONTROLS rows) by what they are, not by their place in the list: switch / side switch
        /// / knob of each role, numbered in the model's order. The same on both blocks of a pair.</summary>
        static Dictionary<string, BlockSettings.Entry> ControlKeys(EntityManager em, Entity block)
        {
            var r = new Dictionary<string, BlockSettings.Entry>(); var count = new Dictionary<string, int>();
            foreach (var en in BlockSettings.Of(em, block))
            {
                if (en.suffix != null || en.dbg != 0 || en.Vanilla || Ecs.IsNull(en.act)) continue;
                string k;
                if (en.kind == BlockSettings.K.Toggle) k = Knobs.IsSideSwitch(em, block, en.act) ? "side" : "sw";
                else k = "k" + Knobs.Role(em, block, en.act);
                count.TryGetValue(k, out int c); count[k] = c + 1;
                r[k + "#" + c] = en;
            }
            return r;
        }
    }
}
