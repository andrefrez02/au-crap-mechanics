using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre: "just a ring with a sensor and an output that gives a signal ... two versions, the ring alone and the ring with a
    /// block round it, one ring per ball size"). SC_BallRing* (a hoop on a bracket) and SC_BallHole* (a tile with the opening in its middle):
    /// the opening is really open (the colliders are the ring's own pieces), and when the centre of one of the mod's balls goes through it —
    /// from either side — the output is 1 for a moment (Wrench: how long) and the little light is on. What becomes of the ball is up to what
    /// the player built under it. Checked every physics tick on the machine that runs the physics, in the ring's own axes (so a ring on a
    /// ship that moves does not count the ship's own movement), with the ball's place the tick before: a fast ball cannot skip it.</summary>
    internal sealed class BallRing
    {
        public Entity block; public float rIn, zc; public bool tile;
        public float pulse = 0.5f, on, tRead = 9f, lastOut = float.NaN, tOut; public int count; public bool logged;
        public Entity led; public float tFind = 9f; public int ledState = -1;
        public readonly Dictionary<long, float3> was = new Dictionary<long, float3>();   // each ball's place in the ring's axes, the tick before
    }

    internal static partial class JointSystem
    {
        internal static readonly string[] RingSizes = { "Tiny", "Small", "Medium", "Large" };
        static readonly float[] RingIn = { 0.22f, 0.44f, 0.9f, 1.4f };          // models_v2.RING: the opening's diameter
        static readonly Dictionary<long, BallRing> rings = new Dictionary<long, BallRing>(); static readonly ulong[] hashRing = new ulong[8]; static bool ringHashOk;
        static void ForgetRings() { rings.Clear(); }
        internal static bool IsRingBlock(string bn) => bn != null && (bn.StartsWith("SC_BallRing", StringComparison.Ordinal) || bn.StartsWith("SC_BallHole", StringComparison.Ordinal));

        // ---------------------------------------------------------------- every frame: which there are, their setting, their light
        static void RingStep(EntityManager em, float dt)
        {
            if (!ringHashOk) { for (int i = 0; i < 8; i++) hashRing[i] = Ecs.HashPrefab((i < 4 ? "SC_BallRing" : "SC_BallHole") + RingSizes[i & 3]); ringHashOk = hashRing[0] != 0; if (!ringHashOk) return; }
            var ga = Garage.Set(em); var fl = Ecs.Launched(em);
            for (int s = 0; s < 2; s++)
                for (int i = 0; i < 8; i++)
                    foreach (var e in (s == 0 ? ga : fl).Of(hashRing[i]))
                    {
                        long k = Ecs.K(e); if (rings.TryGetValue(k, out var r) && r.block.Version == e.Version) continue;
                        rings[k] = new BallRing { block = e, rIn = RingIn[i & 3] * 0.5f, tile = i >= 4, zc = i >= 4 ? 0f : 0.0625f };
                    }
            if (rings.Count == 0) return;
            List<long> dead = null;
            foreach (var kv in rings)
            {
                var r = kv.Value;
                if (!Ecs.Alive(em, r.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                try
                {
                    r.tRead += dt; if (r.tRead >= 0.5f) { r.tRead = 0f; r.pulse = ClampF(Knobs.StoredOr(em, r.block, "rgpulse", 0.5f), 0.05f, 10f); }
                    if (Ecs.IsNull(r.led) || !Ecs.Alive(em, r.led))
                    {
                        r.tFind += dt; if (r.tFind < 1f) continue; r.tFind = 0f; r.ledState = -1; r.led = Entity.Null;
                        foreach (var f in Ecs.Children(em, r.block))
                        {
                            if (!Ecs.HasC(em, f, Ecs.tiLT) || Ecs.HasC(em, f, Ecs.tiPort)) continue;
                            if (Math.Abs(Ecs.LT(em, f).Position.y - 0.0625f) < 0.0005f) { r.led = f; Led.Ready(); break; }   // the only renderer that sits on the top face
                        }
                        if (Ecs.IsNull(r.led)) continue;
                    }
                    int st = r.on > 0f ? 1 : 0;
                    if (st != r.ledState && Led.PaintColor(em, r.led, st == 1 ? new float4(0.3f, 1.7f, 0.4f, 1f) : new float4(0.03f, 0.05f, 0.03f, 1f))) r.ledState = st;
                }
                catch (Exception ex) { WarnLimited("ball ring " + r.block.Index + ": " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) rings.Remove(k);
        }

        // ---------------------------------------------------------------- every physics tick (after the balls' own, in GravTick)
        static unsafe void RingTick(EntityManager em, float dt)
        {
            if (rings.Count == 0) return;
            foreach (var r in rings.Values)
            {
                try
                {
                    if (!Ecs.Alive(em, r.block) || !Ecs.IsPart(em, Ecs.Parent(em, r.block))) continue;
                    var ps = Ecs.Ports(em, r.block); if (ps == null || ps.Length < 1) continue;
                    Ecs.Pose(em, r.block, out var pos, out var rot); var inv = Ecs.Inv(rot);
                    foreach (var kv in ballOfPart)
                    {
                        var b = kv.Value; var part = Ecs.Parent(em, b.block);
                        if (!Ecs.IsPart(em, part) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) continue;
                        var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var plt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT);
                        var c = Ecs.Rot(inv, Ecs.Sub(Ecs.Add(plt->Position, Ecs.Rot(plt->Rotation, pm->Transform.pos)), pos)); c.z -= r.zc;
                        long bk = Ecs.K(b.block);
                        if (Math.Abs(c.x) > r.rIn + 3f || Math.Abs(c.z) > r.rIn + 3f || Math.Abs(c.y) > 3f) { r.was.Remove(bk); continue; }   // far: nothing to follow
                        if (r.was.TryGetValue(bk, out var w) && (w.y > 0f) != (c.y > 0f))
                        {
                            float t = w.y / (w.y - c.y), x = w.x + (c.x - w.x) * t, z = w.z + (c.z - w.z) * t;      // where it crossed the ring's plane
                            if (x * x + z * z <= r.rIn * r.rIn)
                            {
                                r.on = r.pulse; r.count++;
                                if (!r.logged || DetailedLog) { r.logged = true; ModLog.Info("ball ring " + r.block.Index + (r.tile ? " (tile)" : " (hoop)") + ": ball " + b.block.Index + " went through, " + (w.y > 0f ? "downwards" : "upwards") + " — output 1 for " + r.pulse.ToString("0.00") + " s (" + r.count + " so far)"); }
                            }
                        }
                        r.was[bk] = c;
                    }
                    if (r.was.Count > 256) r.was.Clear();
                    if (r.on > 0f) r.on = Math.Max(0f, r.on - dt);
                    float o = r.on > 0f ? 1f : 0f; r.tOut += dt; bool force = r.tOut >= 0.5f; if (force) r.tOut = 0f;
                    if (force || o != r.lastOut) { r.lastOut = o; Ecs.WritePort(em, ps[0], o); }
                }
                catch (Exception ex) { WarnLimited("ball ring " + r.block.Index + " (tick): " + ex.Message); }
            }
        }
    }
}
