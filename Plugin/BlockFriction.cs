using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;
using Unity.Physics;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.43.0 (2Cent: "can you add the ability to change the friction force for wheels and other blocks?"). The Wrench has a
    /// "Friction" row on every block (the mod's and the game's): 1.7 is what the game gives every block; lower slides, higher grips.
    /// How: after the launch a block's collider is a child of its part's compound collider (a copy inside the part's own blob, with the
    /// block's entity beside it: CompoundCollider.Child, 40 bytes, the collider's offset at +28, the entity at +32). A convex collider
    /// (box, cylinder, sphere, capsule, hull: types 0..6) has its Material right after the header: the friction's combine policy at +21,
    /// the friction at +24 [types_layout: Unity.Physics.ConvexColliderHeader / Material]. For a block with a Friction of its own those
    /// two are written in the part's blob: the value, and the policy "arithmetic mean" — the game's ground uses "maximum", which would
    /// hide a low value; the mean is the only policy that goes over it, so the grip is half the block's and half what it touches.
    /// Nothing is written for a block left at 1.7 (one that was changed and put back gets the game's own two bytes again), mesh colliders
    /// are left alone, and only the machine that runs the physics does it. The game builds a part's collider again when the part changes:
    /// every half second the values are looked at and written again where they are gone.</summary>
    internal static class BlockFriction
    {
        public const float Game = 1.7f, Max = 3f;
        sealed class Done { public float fr0; public byte pol0; }
        static readonly Dictionary<string, float> want = new Dictionary<string, float>(StringComparer.Ordinal);
        static readonly Dictionary<string, Entity> ents = new Dictionary<string, Entity>(StringComparer.Ordinal);
        static readonly Dictionary<long, Done> done = new Dictionary<long, Done>();
        static readonly Dictionary<long, (long owner, float v, bool back)> map = new Dictionary<long, (long, float, bool)>();
        static readonly Dictionary<long, Entity> parts = new Dictionary<long, Entity>(); static readonly HashSet<long> live = new HashSet<long>();
        static float t = 9f, tKeys = 9f, tMap = 99f; static EntityQuery q; static IntPtr qWorld; static int count = -1, said = -1; static TypeIndex tiPc; static bool pcOk, pcFailed, oddSaid;
        public static void Forget() { done.Clear(); ents.Clear(); count = -1; tMap = 99f; tKeys = 9f; said = -1; }

        public static unsafe void Step(EntityManager em, float dt)
        {
            if (pcFailed || !Signal.Launched || !Multi.Authoritative(em)) return;
            t += dt; if (t < 0.5f) return; t = 0f; tKeys += 0.5f; tMap += 0.5f;
            if (tKeys >= 2f) { tKeys = 0f; Knobs.Suffixed("fric", want, Game, 0.005f); }
            if (want.Count == 0 && done.Count == 0) return;
            if (!pcOk) { try { tiPc = TypeManager.GetTypeIndex(Il2CppType.Of<PhysicsCollider>()); pcOk = true; } catch (Exception ex) { pcFailed = true; ModLog.Warn("friction: no PhysicsCollider type (" + ex.Message + ") — the Wrench's Friction does nothing"); return; } }
            var w = World.DefaultGameObjectInjectionWorld; if (w == null || !w.IsCreated) return;
            if (qWorld != w.Pointer)
            {
                var ti = TypeManager.GetTypeIndex(Il2CppType.Of<SCGuid>());
                var a = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ComponentType>(1); a[0] = ComponentType.ReadOnly(ti);
                q = em.CreateEntityQuery(a); qWorld = w.Pointer; count = -1;
            }
            int n = q.CalculateEntityCountWithoutFiltering();
            bool missing = false; foreach (var g in want.Keys) if (!ents.TryGetValue(g, out var e0) || !Ecs.Alive(em, e0)) { missing = true; break; }
            if (n != count || (missing && tMap >= 5f))
            {
                count = n; tMap = 0f; ents.Clear();
                if (want.Count > 0) foreach (var e in Ecs.QueryList(q)) { var g = Ecs.Guid(em, e); if (g.Length == 32 && want.ContainsKey(g)) ents[g] = e; }
            }
            // which entities stand for which block, and what each gets: its own value, or (a block put back to 1.7) what the game had
            map.Clear(); parts.Clear(); live.Clear();
            foreach (var kv in want)
            {
                if (!ents.TryGetValue(kv.Key, out var b) || !Ecs.Alive(em, b)) continue;
                var p = Ecs.Parent(em, b); if (!Ecs.IsPart(em, p)) continue;
                long kb = Ecs.K(b); float v = Math.Max(0f, Math.Min(Max, kv.Value)); live.Add(kb);
                map[kb] = (kb, v, false); foreach (var c in Ecs.Children(em, b)) map[Ecs.K(c)] = (kb, v, false);
                parts[Ecs.K(p)] = p;
            }
            int set = 0, back = 0;
            if (done.Count > live.Count || map.Count == 0)
            {
                // blocks that were changed and are no longer asked for: every part is looked at once, to give them the game's values back
                foreach (var p in Ecs.Parts(em)) parts[Ecs.K(p)] = p;
            }
            foreach (var p in parts.Values)
            {
                if (!Ecs.Alive(em, p) || !Ecs.HasC(em, p, tiPc)) continue;
                var c = (byte*)*(IntPtr*)Ecs.RO(em, p, tiPc); if (c == null || c[0] != 8) continue;   // (the game makes every part a compound)
                int off = *(int*)(c + 24), nc = *(int*)(c + 28); if (nc <= 0 || nc > 4000000 || off <= 0) continue;
                byte* kids = c + 24 + off;
                for (int i = 0; i < nc; i++)
                {
                    byte* ch = kids + 40 * i; long ke = Ecs.K(*(Entity*)(ch + 32));
                    bool asked = map.TryGetValue(ke, out var m);
                    if (!asked && !done.ContainsKey(ke)) continue;
                    int o2 = *(int*)(ch + 28); if (o2 == 0) continue; byte* col = ch + 28 + o2;
                    if (col[0] > 6) continue;                                         // a mesh or a nested compound: no single material
                    float fr = *(float*)(col + 24); byte pol = col[21];
                    if (!(fr >= 0f && fr <= 100f) || pol > 3) { if (!oddSaid) { oddSaid = true; ModLog.Warn("friction: a collider's material does not look as expected (friction " + fr + ", policy " + pol + ") — left alone"); } continue; }
                    if (asked)
                    {
                        if (!done.ContainsKey(m.owner)) done[m.owner] = new Done { fr0 = fr, pol0 = pol };
                        if (Math.Abs(fr - m.v) > 1e-4f || pol != 3) { *(float*)(col + 24) = m.v; col[21] = 3; set++; }
                    }
                    else if (done.TryGetValue(ke, out var d0) && !live.Contains(ke))
                    {
                        if (Math.Abs(fr - d0.fr0) > 1e-4f || pol != d0.pol0) { *(float*)(col + 24) = d0.fr0; col[21] = d0.pol0; back++; }
                    }
                }
            }
            if (done.Count > live.Count) { var gone = new List<long>(); foreach (var k in done.Keys) if (!live.Contains(k)) gone.Add(k); foreach (var k in gone) done.Remove(k); }
            if (set > 0 || back > 0 || live.Count != said)
            {
                said = live.Count;
                ModLog.Info("friction: " + live.Count + " block(s) in flight with a Friction of their own (Wrench)" + (set > 0 ? "; " + set + " collider(s) set (the grip is half the block's value, half what it touches)" : "") + (back > 0 ? "; " + back + " collider(s) given the game's friction back" : ""));
            }
        }
    }
}
