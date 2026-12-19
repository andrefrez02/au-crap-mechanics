using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Unity.Entities;
using Unity.Mathematics;

namespace CrapMechanics
{
    /// <summary>0.38.18 (Andre and 2Cent: "the bearings came without the spring mode" / knobs lost on ships): the mod keeps its knob values
    /// and names by SCGuid, and the game gives EVERY block a NEW SCGuid when a blueprint goes through the hand (added to a garage that already
    /// has something: GarageGrabber AddNewGUID from the GGFreeGuid pool). A plain Load keeps the file's ids. So: the blueprint under the mouse
    /// when the menu closes is the one loaded; the blocks that weren't in the world when the menu opened (and are no longer in the hand) are
    /// its copy; its records are made for a moment from their prefabs to read their poses (the circuit chip's way), the placement (turn +
    /// offset) is found from one block that has saved values, checked against a sample of the others, and every saved value of the file's
    /// blocks is copied to the new ids. Only blocks that are new since the menu opened are written: a ship already in the garage is never touched.</summary>
    internal static partial class Chip
    {
        static HashSet<string> idsBefore; static string bpLastHovered, bpPending; static float tHover, tPending, tStable; static int lastNewCount = -1;
        /// <summary>Plugin: the blueprint menu just opened (the mod cycle pauses from now on): which block ids exist.</summary>
        internal static void BpMenuOpened(EntityManager em)
        {
            bpLastHovered = null; bpPending = null;
            try
            {
                if (!Prepare(em)) return;
                var s = new HashSet<string>(StringComparer.Ordinal);
                foreach (var e in Ecs.QueryList(qGarageBlocks)) { var g = Ecs.Guid(em, e); if (g.Length > 0) s.Add(g); }
                idsBefore = s;
            }
            catch (Exception ex) { idsBefore = null; ModLog.Warn("blueprint ids: " + ex.Message); }
        }
        /// <summary>ShipShare.Frame, while the menu is open: the blueprint under the mouse (the one a click loads).</summary>
        internal static void BpMenuFrame(float dt)
        {
            tHover += dt; if (tHover < 0.1f) return; tHover = 0f;
            var h = ShipShare.Hovered(); if (h != null) bpLastHovered = h;
        }
        internal static void BpMenuClosed()
        {
            if (idsBefore == null || bpLastHovered == null) return;
            bpPending = bpLastHovered; tPending = 0f; tStable = 0f; lastNewCount = -1;
        }

        /// <summary>Garage frames after a load: waits for the copy to leave the hand and stop changing, then carries the values over.</summary>
        static void BpIdsStep(EntityManager em, float dt)
        {
            if (bpPending == null) return;
            tPending += dt; if (tPending > 900f) { bpPending = null; return; }   // held in the hand for 15 min: give up
            tStable += dt; if (tStable < 0.5f) return; tStable = 0f;
            if (!Multi.Authoritative(em)) { bpPending = null; return; }
            var hand = new HashSet<long>(); foreach (var he in Ecs.QueryList(qHand)) foreach (var x in Ecs.BufferEntities(em, he, tiHand)) hand.Add(Ecs.K(x));
            if (hand.Count > 0) { lastNewCount = -1; return; }   // still in the hand: wait
            var fresh = new List<(Entity e, string g)>();
            foreach (var e in Ecs.QueryList(qGarageBlocks)) { var g = Ecs.Guid(em, e); if (g.Length > 0 && !idsBefore.Contains(g)) fresh.Add((e, g)); }
            if (fresh.Count == 0 && tPending < 3f) return;   // the copy may take a moment to show up
            if (fresh.Count != lastNewCount) { lastNewCount = fresh.Count; return; }   // one more look: the count must hold still
            string name = bpPending; bpPending = null;
            if (fresh.Count == 0) return;   // nothing came in (menu closed without a load)
            try { CarryIds(em, name, fresh); } catch (Exception ex) { ModLog.Warn("blueprint ids: " + ex); }
        }

        struct RecPose { public ulong h; public string g; public quaternion r; public float3 p; }
        static unsafe void CarryIds(EntityManager em, string fileBase, List<(Entity e, string g)> fresh)
        {
            string path = Path.Combine(ShipShare.BlueprintsDir(), fileBase + ".bp");
            if (!File.Exists(path)) return;
            var recs = ReadRecords(File.ReadAllBytes(path));
            if (recs == null || recs.Count == 0) return;
            var freshIds = new HashSet<string>(StringComparer.Ordinal); foreach (var f in fresh) freshIds.Add(f.g);
            // 0.42.1: the values saved WITH the blueprint (CmBp, <id>.cmbp) win over knobs.txt
            bool hasCm = CmBp.Read(fileBase, out var cmK, out var cmN); var cmG = hasCm ? CmBp.GuidsOf(cmK, cmN) : new HashSet<string>(StringComparer.Ordinal);
            // the file's blocks that have something saved
            var keyed = new List<int>(); int kept = 0; var keptG = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < recs.Count; i++)
            {
                string g = Hex16(recs[i].p);
                if (!Knobs.HasGuid(g) && !Names.HasGuid(g) && !cmG.Contains(g)) continue;
                if (freshIds.Contains(g)) { kept++; keptG.Add(g); } else keyed.Add(i);
            }
            if (hasCm && keptG.Count > 0) { int a0 = CmBp.Apply(cmK, cmN, keptG, out var b0); ModLog.Info("cmbp: " + fileBase + CmBp.Ext + " loaded with the blueprint: " + a0 + " value(s), " + b0 + " name(s)"); }
            else if (!hasCm && kept > 0) ModLog.Info("cmbp: " + fileBase + " has no " + CmBp.Ext + " yet: the values come from knobs.txt");
            if (keyed.Count == 0) { if (kept > 0) ModLog.Info("blueprint ids: '" + fileBase + "' kept its block ids (" + kept + " with saved values)"); return; }
            // poses of the keyed records + a sample of the others (every 'step'-th) to check the placement
            var pick = new List<int>(keyed); int step = Math.Max(1, recs.Count / 64);
            var keyedSet = new HashSet<int>(keyed);
            for (int i = 0; i < recs.Count; i += step) if (!keyedSet.Contains(i)) pick.Add(i);
            var poses = RecordPoses(em, recs, pick);
            if (poses.Count == 0) return;
            // the new blocks by prefab
            var byPrefab = new Dictionary<ulong, List<(string g, quaternion r, float3 p)>>();
            foreach (var (e, g) in fresh)
            {
                if (!Ecs.HasC(em, e, tiGT)) continue;
                var gt = (float*)Ecs.RO(em, e, tiGT); ulong h = Ecs.Prefab(em, e);
                if (!byPrefab.TryGetValue(h, out var l)) byPrefab[h] = l = new List<(string, quaternion, float3)>();
                l.Add((g, *(quaternion*)gt, new float3 { x = gt[4], y = gt[5], z = gt[6] }));
            }
            // the placement: from the first keyed record that has a pose, against every new block of the same prefab
            RecPose anchor = default; bool haveAnchor = false;
            foreach (var kv in poses) if (keyedSet.Contains(kv.Key)) { anchor = kv.Value; haveAnchor = true; break; }
            if (!haveAnchor || !byPrefab.TryGetValue(anchor.h, out var cands)) { ModLog.Warn("blueprint ids: '" + fileBase + "' — the copy's blocks were not found"); return; }
            int best = -1; quaternion bq = default; float3 bp = default; Dictionary<int, string> bestMap = null;
            foreach (var c in cands)
            {
                var q = math.mul(c.r, math.inverse(anchor.r)); var t = c.p - math.mul(q, anchor.p);
                var map = new Dictionary<int, string>(); int hits = 0;
                foreach (var kv in poses)
                {
                    if (!byPrefab.TryGetValue(kv.Value.h, out var l)) continue;
                    var want = t + math.mul(q, kv.Value.p); var wr = math.mul(q, kv.Value.r);
                    foreach (var w in l)
                        if (math.distancesq(w.p, want) < 0.0004f && math.abs(math.dot(w.r.value, wr.value)) > 0.999f) { hits++; map[kv.Key] = w.g; break; }
                }
                if (hits > best) { best = hits; bq = q; bp = t; bestMap = map; }
            }
            if (bestMap == null || best < Math.Max(1, (int)(poses.Count * 0.9f)))
            { ModLog.Warn("blueprint ids: '" + fileBase + "' — the copy did not match the file (" + best + " of " + poses.Count + " blocks); values not carried over"); return; }
            int nk = 0, nn = 0, nb = 0;
            foreach (int i in keyed)
            {
                if (!bestMap.TryGetValue(i, out var ng)) continue;
                string og = Hex16(recs[i].p); if (og == ng) continue;
                int a, b;
                if (cmG.Contains(og)) a = CmBp.ApplyAs(cmK, cmN, og, ng, out b);   // 0.42.1: from the blueprint's own .cmbp
                else { a = Knobs.CopyGuid(og, ng); b = Names.CopyGuid(og, ng); }
                if (a + b > 0) nb++; nk += a; nn += b;
            }
            ModLog.Info("blueprint ids: '" + fileBase + "' came in with new block ids (" + fresh.Count + " blocks; placement checked on " + best + " of " + poses.Count + "): "
                + nk + " knob value(s) and " + nn + " name(s) carried over to " + nb + " block(s)");
        }
        static string Hex16(byte[] p) { var sb = new System.Text.StringBuilder(32); for (int i = 0; i < 16 && i < p.Length; i++) sb.Append(p[i].ToString("x2")); return sb.ToString(); }
        static List<(ulong h, byte[] p)> ReadRecords(byte[] bytes)
        {
            if (bytes.Length < 4) return null;
            int off = 4; uint ns = BitConverter.ToUInt32(bytes, 0); if (ns > 4096) return null; var sizes = new List<int>();
            for (int i = 0; i < ns; i++) { if (off + 16 > bytes.Length) return null; sizes.Add((int)BitConverter.ToUInt32(bytes, off + 8)); off += 16 + 16 * (int)BitConverter.ToUInt32(bytes, off + 12); }
            var recs = new List<(ulong, byte[])>();
            while (off + 16 <= bytes.Length)
            {
                ulong h = BitConverter.ToUInt64(bytes, off); int idx = (int)BitConverter.ToUInt32(bytes, off + 8); off += 16;
                if (idx < 0 || idx >= sizes.Count || off + sizes[idx] > bytes.Length) return null;
                var pl = new byte[sizes[idx]]; Buffer.BlockCopy(bytes, off, pl, 0, pl.Length); off += pl.Length; recs.Add((h, pl));
            }
            return recs;
        }
        /// <summary>Each picked record made for a moment from its prefab (random id) to read its GarageTransform, destroyed at once.</summary>
        static unsafe Dictionary<int, RecPose> RecordPoses(EntityManager em, List<(ulong h, byte[] p)> recs, List<int> pick)
        {
            var r = new Dictionary<int, RecPose>();
            var core = Single(em, qCore, tiCore); var gar = Single(em, qGar, tiGar); var univ = Single(em, qUniv, tiUniv);
            if (core == null || gar == null || univ == null) return r;
            var prefabs = new Dictionary<ulong, Entity>(); foreach (var pe in Ecs.QueryList(qPrefabs)) { ulong h = Ecs.Prefab(em, pe); if (h != 0 && !prefabs.ContainsKey(h)) prefabs[h] = pe; }
            var buf = (byte*)Marshal.AllocHGlobal(1024); var rng = new System.Random();
            try
            {
                foreach (int i in pick)
                {
                    var (h, pl) = recs[i];
                    if (pl.Length > RecSize || !prefabs.TryGetValue(h, out var pf)) continue;
                    Entity e; try { e = em.Instantiate(pf); } finally { Ecs.Dirty(); }
                    try
                    {
                        if (Ecs.Has(em, e, tiWhite)) continue;
                        for (int k = 0; k < 1024; k++) buf[k] = 0;
                        Marshal.Copy(pl, 0, (IntPtr)buf, pl.Length);
                        for (int k = 0; k < 16; k++) buf[k] = (byte)rng.Next(256);
                        BlueprintUtility.ComponentFromBinary(em, *(Core.Singleton*)core, *(GarageGrabberSingleton*)gar, *(UniverseCoreSingleton*)univ, e, (void*)buf, null);
                        if (!Ecs.HasC(em, e, tiGT)) continue;
                        var gt = (float*)Ecs.RO(em, e, tiGT);
                        r[i] = new RecPose { h = h, g = Hex16(pl), r = *(quaternion*)gt, p = new float3 { x = gt[4], y = gt[5], z = gt[6] } };
                    }
                    finally { try { Ecs.Destroy(em, e); } catch (Exception) { } }
                }
            }
            finally { Marshal.FreeHGlobal((IntPtr)buf); }
            return r;
        }
    }
}
