using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;
using Unity.Mathematics;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre: "when I copy something with G it has to come with the mod's settings right already"). The game's selection tool
    /// moves CLONES of the selected blocks (GarageGrabber: em.Instantiate of each one, the originals hidden where they were), and a copy leaves
    /// blocks with NEW SCGuids from the game's pool — while the mod keeps its settings and names by SCGuid, so a copy came out with the
    /// defaults. Here: while a selection is being moved its originals are remembered (id, prefab, garage pose); a block that shows up with an
    /// id that was not there (and is not in the hand, and is no longer being moved) is looked for as a copy — one turn + offset that puts at
    /// least 90 % of the originals on new blocks of the same prefab, the blueprint ids' way (BpIds.cs) — and every saved value and name of
    /// each original goes to its copy. A move keeps the ids and is left alone. Garage only, on the machine that owns the values.
    /// 0.43.0e (Andre: "the copy did not work", and nothing in the log): the first version only remembered the selection while its moving
    /// clones existed and forgot it 1.5 s later — a copy that goes through the hand like a blueprint (new pieces, tagged
    /// GarageBlueprintPlacingEntity) was never seen. Now the selection is remembered as soon as there is one, and kept while the tool is in
    /// any state but plain mounting or pieces are being placed; and the log says what it saw.</summary>
    internal static partial class Chip
    {
        static List<RecPose> gcSel; static HashSet<string> gcKnown; static int gcSelCount = -1, gcTries; static long gcFirst; static float tGc, gcIdle;
        static TypeIndex tiPlacing; static bool gcTypeOk, gcTypeFailed;

        /// <summary>The selection tool's map: its keys (the selected blocks) and whether their moving clones exist.</summary>
        static unsafe List<Entity> SelectionPairs(EntityManager em, out bool placing)
        {
            var sel = new List<Entity>(); placing = false;
            var g = Single(em, qGar, tiGar); if (g == null) return sel;
            var map = *(byte**)(g + GameFields.Of(typeof(GarageGrabberSingleton), "_selectionEntitiesMapPtr", 224));
            if (map == null) return sel;
            var vals = *(Entity**)map; var keys = *(Entity**)(map + 8); var next = *(int**)(map + 16); var buckets = *(int**)(map + 24); int bucketCap = *(int*)(map + 44);
            if (vals == null || keys == null || next == null || buckets == null || bucketCap <= 0 || bucketCap >= (1 << 24)) return sel;
            for (int b = 0; b < bucketCap; b++)
                for (int i = buckets[b], n = 0; i >= 0 && n < 100000; i = next[i], n++)
                {
                    sel.Add(keys[i]);
                    if (!placing && !Ecs.IsNull(vals[i]) && Ecs.Alive(em, vals[i])) placing = true;
                }
            return sel;
        }

        static EntityQuery qPlacing; static int offGcState = -1; static bool gcSaid, gcSaidMiss; static int gcSeenFresh, gcCarriedOps, gcWaitMax, gcStateMax;
        /// <summary>The tool was put away: one line on what became of the remembered selection (so a copy that was not recognised can be told
        /// from one that kept its ids, or from no copy at all).</summary>
        static void GCopySummary(EntityManager em)
        {
            if (!gcSaid || gcSel == null) return;
            var ids = new Dictionary<string, int>(StringComparer.Ordinal); foreach (var o in gcSel) ids[o.g] = 0;
            int total = 0; foreach (var e in Ecs.QueryList(qGarageBlocks)) { var g = Ecs.Guid(em, e); if (g.Length > 0 && ids.TryGetValue(g, out int c)) { ids[g] = c + 1; total++; } }
            int gone = 0, twins = 0; foreach (var kv in ids) { if (kv.Value == 0) gone++; else if (kv.Value > 1) twins += kv.Value - 1; }
            ModLog.Info("G copy: selection tool put away (highest state " + gcStateMax + "): of the " + gcSel.Count + " remembered block(s), " + gone + " no longer exist and " + twins + " have a twin with the SAME id; "
                + gcSeenFresh + " block(s) with new ids were seen (" + gcCarriedOps + " copy operation(s) carried over), up to " + gcWaitMax + " at a time waited in the hand or being placed");
        }
        static unsafe void GCopyStep(EntityManager em, float dt)
        {
            tGc += dt; if (tGc < 0.25f) return; float el = tGc; tGc = 0f;
            if (!Multi.Authoritative(em)) { gcSel = null; gcKnown = null; gcSelCount = -1; return; }
            if (!gcTypeOk && !gcTypeFailed)
            {
                try { tiPlacing = TypeManager.GetTypeIndex(Il2CppType.Of<GarageBlueprintPlacingEntity>()); qPlacing = One(em, tiPlacing); offGcState = GameFields.Of(typeof(GarageGrabberSingleton), "_state", 61); gcTypeOk = true; }
                catch (Exception) { gcTypeFailed = true; }
            }
            // armed = the selection tool is at work: something selected, its state is not the plain mounting one, or pieces are being placed
            var sel = SelectionPairs(em, out bool clones);
            var gg = Single(em, qGar, tiGar); int state = gg != null && offGcState >= 0 ? gg[offGcState] : 0;
            int tagged = gcTypeOk ? qPlacing.CalculateEntityCountWithoutFiltering() : 0;
            bool armed = state >= 2 || tagged > 0;   // (not the selection alone: nothing says the game empties its map when the tool is put away)
            // 1. the selected blocks, as they are before anything is copied (they keep their place and their ids while a copy or a move goes on)
            if (sel.Count > 0 && armed && (gcSel == null || sel.Count != gcSelCount || Ecs.K(sel[0]) != gcFirst))
            {
                bool first = gcKnown == null;
                if (first) { gcKnown = new HashSet<string>(StringComparer.Ordinal); foreach (var e in Ecs.QueryList(qGarageBlocks)) { var g = Ecs.Guid(em, e); if (g.Length > 0) gcKnown.Add(g); } }
                var l = new List<RecPose>(sel.Count); bool own = true;
                foreach (var o in sel)
                {
                    if (!Ecs.Alive(em, o) || !Ecs.HasC(em, o, tiGT)) continue;
                    string g = Ecs.Guid(em, o); if (g.Length == 0) continue;
                    if (!gcKnown.Contains(g)) { own = false; break; }   // the selection now holds the COPIES (ids that came after): keep what was remembered
                    var gt = (float*)Ecs.RO(em, o, tiGT);
                    l.Add(new RecPose { h = Ecs.Prefab(em, o), g = g, r = *(quaternion*)gt, p = new float3 { x = gt[4], y = gt[5], z = gt[6] } });
                }
                gcSelCount = sel.Count; gcFirst = Ecs.K(sel[0]);
                if (own) { gcSel = l; gcSaid = false; gcSaidMiss = false; gcSeenFresh = 0; gcCarriedOps = 0; gcWaitMax = 0; gcStateMax = 0; }
            }
            if (armed) gcIdle = 0f;
            else if (gcSel != null || gcKnown != null) { gcIdle += el; if (gcIdle > 2f) { try { GCopySummary(em); } catch (Exception) { } gcSel = null; gcKnown = null; gcSelCount = -1; gcTries = 0; return; } }
            if (gcSel == null || gcKnown == null || gcSel.Count == 0) return;
            if (!gcSaid && (clones || state >= 2 && state != 4 || tagged > 0))
            {
                gcSaid = true; int withValues = 0; foreach (var o in gcSel) if (Knobs.HasGuid(o.g) || Names.HasGuid(o.g)) withValues++;
                ModLog.Info("G copy: " + gcSel.Count + " selected block(s) remembered (" + withValues + " with settings or names of the mod); selection tool state " + state + ", " + tagged + " piece(s) being placed" + (clones ? ", moving clones" : ""));
            }
            // 2. blocks whose id was not there: not the hand's, not one that is still being placed
            var hand = new HashSet<long>(); foreach (var he in Ecs.QueryList(qHand)) foreach (var x in Ecs.BufferEntities(em, he, tiHand)) hand.Add(Ecs.K(x));
            var fresh = new List<RecPose>(); int waiting = 0;
            foreach (var e in Ecs.QueryList(qGarageBlocks))
            {
                var g = Ecs.Guid(em, e); if (g.Length == 0 || gcKnown.Contains(g)) continue;
                if (hand.Contains(Ecs.K(e)) || (gcTypeOk && Ecs.Has(em, e, tiPlacing))) { waiting++; continue; }
                if (!Ecs.HasC(em, e, tiGT)) continue;
                var gt = (float*)Ecs.RO(em, e, tiGT);
                fresh.Add(new RecPose { h = Ecs.Prefab(em, e), g = g, r = *(quaternion*)gt, p = new float3 { x = gt[4], y = gt[5], z = gt[6] } });
            }
            if (waiting > gcWaitMax) gcWaitMax = waiting; if (state > gcStateMax) gcStateMax = state;
            if (fresh.Count == 0) { gcTries = 0; return; }
            if (GCopyCarry(fresh, out int best, out int need)) { gcSeenFresh += fresh.Count; gcCarriedOps++; foreach (var f in fresh) gcKnown.Add(f.g); gcTries = 0; return; }
            if (++gcTries < 4) return;
            gcSeenFresh += fresh.Count;
            foreach (var f in fresh) gcKnown.Add(f.g); gcTries = 0;
            if (!gcSaidMiss) { gcSaidMiss = true; ModLog.Info("G copy: " + fresh.Count + " new block(s) showed up that are not a copy of the " + gcSel.Count + " selected (best fit " + best + ", needed " + need + "; " + waiting + " more in the hand or being placed) — nothing carried over"); }
        }

        static (ulong, int, int, int) GcKey(ulong h, float3 p) => (h, (int)Math.Round(p.x * 16f), (int)Math.Round(p.y * 16f), (int)Math.Round(p.z * 16f));
        static bool GCopyCarry(List<RecPose> fresh, out int best, out int need)
        {
            best = -1; need = 1;
            // the new blocks by prefab and place (garage poses sit on a 1/16 m grid)
            var at = new Dictionary<(ulong, int, int, int), List<RecPose>>(); var count = new Dictionary<ulong, int>();
            foreach (var f in fresh)
            {
                var k = GcKey(f.h, f.p); if (!at.TryGetValue(k, out var l)) at[k] = l = new List<RecPose>(1);
                l.Add(f); count.TryGetValue(f.h, out int c); count[f.h] = c + 1;
            }
            // the anchor: the original whose prefab has the fewest new blocks (fewest placements to try)
            int ai = -1, an = int.MaxValue;
            for (int i = 0; i < gcSel.Count; i++) if (count.TryGetValue(gcSel[i].h, out int c) && c < an) { an = c; ai = i; if (c == 1) break; }
            if (ai < 0) return false;
            var anchor = gcSel[ai];
            int step = Math.Max(1, gcSel.Count / 256); int nSample = 0; for (int i = 0; i < gcSel.Count; i += step) nSample++;
            bool Find(quaternion q, float3 t, RecPose o, out RecPose w)
            {
                var want = t + math.mul(q, o.p); var wr = math.mul(q, o.r);
                if (at.TryGetValue(GcKey(o.h, want), out var l))
                    foreach (var x in l) if (math.distancesq(x.p, want) < 0.0004f && math.abs(math.dot(x.r.value, wr.value)) > 0.999f) { w = x; return true; }
                w = default; return false;
            }
            quaternion bq = default; float3 bt = default;
            foreach (var c in fresh)
            {
                if (c.h != anchor.h) continue;
                var q = math.mul(c.r, math.inverse(anchor.r)); var t = c.p - math.mul(q, anchor.p);
                int hits = 0; for (int i = 0; i < gcSel.Count; i += step) if (Find(q, t, gcSel[i], out _)) hits++;
                if (hits > best) { best = hits; bq = q; bt = t; }
            }
            need = Math.Max(1, (int)Math.Ceiling(nSample * 0.9f));
            if (best < need) return false;
            int nk = 0, nn = 0, nb = 0, placed = 0;
            foreach (var o in gcSel)
            {
                if (!Find(bq, bt, o, out var w)) continue;
                placed++;
                if (w.g == o.g || (!Knobs.HasGuid(o.g) && !Names.HasGuid(o.g))) continue;
                int a = Knobs.CopyGuid(o.g, w.g), b = Names.CopyGuid(o.g, w.g);
                if (a + b > 0) nb++; nk += a; nn += b;
            }
            ModLog.Info("G copy: " + placed + " of " + gcSel.Count + " selected block(s) came out as copies with new ids: " + nk + " setting(s) and " + nn + " name(s) carried over to " + nb + " block(s)");
            return true;
        }
    }
}
