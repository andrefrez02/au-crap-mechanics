using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace CrapMechanics
{
    /// <summary>0.33.1 (Andre: "the stabilizer like Zelda's, only it uses a lot of power, and it is a big heavy block as if it had a magnetic
    /// field"; earlier: "weak, with a config to make it overpowered, and it acts only on its own joint, not the whole ship"). SC_Stabilizer keeps
    /// the PART it is glued to level: its top (+Y) toward "up" (against the local gravity), pitch and roll only — the heading stays free.
    ///
    /// Why it is not a reaction wheel and still not a cheat: it pulls against the planet's field, the way a satellite's magnetorquer does, so
    /// what it gives the part goes to the planet (like a thruster's push goes to its exhaust). Its strength follows the field: the local
    /// gravity over 9.81 (capped at 1.5), nothing in deep space. It acts on its own part only.
    /// Control: a critically damped pull back to level (natural frequency [Stabilizer] response), sized with the part's real inertia and capped
    /// by [Stabilizer] torque x field x the STRENGTH input (0..1; nothing connected = 1).
    /// Ports: 0 = strength input, 1 = effort output (0..1, how much of its torque it is using), 2 = power ([Stabilizer] power P/s at full
    /// torque, 1/10 of it to keep the field up). Runs inside the physics tick with the reaction wheels, on the machine that runs the physics.</summary>
    internal sealed class StabBlock
    {
        public Entity block; public byte pState = 255; public float lastOut = float.NaN; public bool pushLogged, noFieldLogged;
        public Entity rotor, outer, inner, led; public float tFind = 9f, angle, drawn = float.NaN, ga, gb, dga, dgb; public bool visLogged; public int ledLevel = -1;   // 0.33.1e: gimbal rings, light ring
    }

    internal static partial class JointSystem
    {
        public static float StabTorque = 150000f, StabPower = 60f, StabFullAt = 4f;   // [Stabilizer]
        static readonly Dictionary<long, StabBlock> stabs = new Dictionary<long, StabBlock>();

        internal static void StabTrack(Entity e)
        {
            long k = Ecs.K(e);
            if (stabs.TryGetValue(k, out var s) && s.block.Version == e.Version) return;
            stabs[k] = new StabBlock { block = e };
            ModLog.Info("SC_Stabilizer found: block " + e.Index + " (up to " + StabTorque.ToString("F0") + " N·m at surface gravity, " + StabPower.ToString("F0") + " P/s at full torque)");
        }

        /// <summary>Once per physics tick, after the reaction wheels.</summary>
        internal static unsafe void StabTick(EntityManager em)
        {
            if (stabs.Count == 0 || !Multi.Authoritative(em)) return;
            const float dt = 1f / 60f;
            bool grav = Gravity(em, dt, out var g); float gm = grav ? Ecs.Len(g) : 0f;
            float field = gm > 0.05f ? System.Math.Min(1.5f, gm / 9.81f) : 0f;
            List<long> dead = null;
            foreach (var kv in stabs)
            {
                var s = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, s.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                    var part = Ecs.Parent(em, s.block);
                    if (!Ecs.IsPart(em, part)) { s.pushLogged = false; s.noFieldLogged = false; continue; }
                    var ps = Ecs.Ports(em, s.block); if (ps == null || ps.Length < 3) continue;
                    float strength = 1f;
                    if (Ecs.ReadInput(em, ps[0], out var v0, out _, out _)) strength = ClampF(v0, 0f, 1f);
                    float effort = 0f;
                    bool on = strength > 0f && field > 0f;
                    if (!on || !Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT))
                    {
                        Ecs.SetConsumption(em, s.block, 0f);
                        if (field <= 0f && !s.noFieldLogged) { s.noFieldLogged = true; ModLog.Info("SC_Stabilizer " + s.block.Index + ": no field here (no gravity) — it does nothing"); }
                        Out(em, s, ps[1], 0f); continue;
                    }
                    s.noFieldLogged = false;
                    bool power = Ecs.HasPower(em, s.block, out var st) || StabPower <= 0f;
                    if (st != s.pState) { s.pState = st; ModLog.Info("SC_Stabilizer " + s.block.Index + ": power " + StateName(st)); }
                    if (!power) { Ecs.SetConsumption(em, s.block, StabPower * 0.1f); Out(em, s, ps[1], 0f); continue; }
                    if (!Multi.MyPart(em, part)) continue;
                    var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var lt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT);
                    if (!(pm->InverseInertia.x > 0f) && !(pm->InverseInertia.y > 0f) && !(pm->InverseInertia.z > 0f)) { Out(em, s, ps[1], 0f); continue; }
                    var up = Ecs.Mul(g, -1f / gm);
                    Ecs.Pose(em, s.block, out _, out var rotB);
                    var yb = Ecs.Rot(rotB, new float3 { y = 1f });
                    var cr = Ecs.Cross(yb, up); float sn = Ecs.Len(cr), cs = Ecs.Dot(yb, up);
                    var th = sn > 1e-6f ? Ecs.Mul(cr, (float)System.Math.Atan2(sn, cs) / sn) : default;        // rotation vector that takes the top to up (world)
                    var qi = Ecs.QMul(lt->Rotation, pm->InertiaOrientation);
                    var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel);
                    var wv = Ecs.Rot(qi, pv->Angular);                                                           // the part's spin (world)
                    wv = Ecs.Sub(wv, Ecs.Mul(up, Ecs.Dot(wv, up)));                                              // the heading stays free
                    // 0.33.1f (Andre: "the stabilizer did not hold the mech", with torque 150000): the pull was sized for the part's own
                    // inertia at a fixed, gentle frequency, so a tall mech — whose weight pulls with m·g·h, far more than its torso's inertia
                    // suggests — got a small fraction of the torque and fell. Now the whole torque is in by [Stabilizer] full_at degrees of
                    // lean: stiffness = torque / (inertia x that angle), no stiffer than the 60 Hz tick can take (15 rad/s), damped 1.5x critical.
                    float max0 = StabTorque * field * strength;
                    float iRef = 0f; { float a = pm->InverseInertia.x, b = pm->InverseInertia.y, c2 = pm->InverseInertia.z; if (a > 0f) iRef = System.Math.Max(iRef, 1f / a); if (b > 0f) iRef = System.Math.Max(iRef, 1f / b); if (c2 > 0f) iRef = System.Math.Max(iRef, 1f / c2); }
                    float kp = iRef > 0f ? System.Math.Min(225f, max0 / (iRef * System.Math.Max(0.005f, StabFullAt * 0.017453292f))) : 0f;
                    float kd = 3f * (float)System.Math.Sqrt(kp);
                    var acc = Ecs.Sub(Ecs.Mul(th, kp), Ecs.Mul(wv, kd));                                         // wanted angular acceleration (world)
                    var ai = Ecs.Rot(Ecs.Inv(qi), acc);
                    var ti = new float3 { x = pm->InverseInertia.x > 0f ? ai.x / pm->InverseInertia.x : 0f, y = pm->InverseInertia.y > 0f ? ai.y / pm->InverseInertia.y : 0f, z = pm->InverseInertia.z > 0f ? ai.z / pm->InverseInertia.z : 0f };
                    var tw = Ecs.Rot(qi, ti);
                    tw = Ecs.Sub(tw, Ecs.Mul(up, Ecs.Dot(tw, up)));
                    float max = max0, tm = Ecs.Len(tw);
                    if (tm > max && tm > 0f) { tw = Ecs.Mul(tw, max / tm); tm = max; }
                    effort = StabTorque > 0f ? tm / System.Math.Max(1f, StabTorque * field) : 0f;
                    Ecs.SetConsumption(em, s.block, StabPower * (0.1f + 0.9f * ClampF(effort, 0f, 1f)));
                    if (tm > 0f)
                    {
                        var tI = Ecs.Rot(Ecs.Inv(qi), tw);
                        var dw = new float3 { x = tI.x * pm->InverseInertia.x * dt, y = tI.y * pm->InverseInertia.y * dt, z = tI.z * pm->InverseInertia.z * dt };
                        if (!float.IsNaN(dw.x + dw.y + dw.z) && !float.IsInfinity(dw.x + dw.y + dw.z)) pv->Angular = Ecs.Add(pv->Angular, dw);
                        if (!s.pushLogged)
                        {
                            s.pushLogged = true;
                            float mass = pm->InverseMass > 0f ? 1f / pm->InverseMass : 0f;
                            ModLog.Info("SC_Stabilizer " + s.block.Index + ": levelling part " + part.Index + " (" + mass.ToString("F0") + " kg), " + (System.Math.Atan2(sn, cs) * 57.29578).ToString("F0")
                                + " degrees off level; field " + field.ToString("F2") + " (gravity " + gm.ToString("F1") + " m/s2) — up to " + max.ToString("F0") + " N·m, all of it by " + (kp > 0f ? max / (iRef * kp) * 57.29578f : 0f).ToString("F1") + " degrees of lean (part inertia " + iRef.ToString("F0") + " kg·m2, stiffness " + (float)System.Math.Sqrt(kp) + " rad/s); " + StabPower.ToString("F0") + " P/s at full torque");
                        }
                    }
                    Out(em, s, ps[1], ClampF(effort, 0f, 1f));
                }
                catch (Exception ex) { WarnLimited("stabilizer " + s.block.Index + ": " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) stabs.Remove(k);
        }
        static void Out(EntityManager em, StabBlock s, Entity port, float v)
        {
            if (float.IsNaN(s.lastOut) || System.Math.Abs(v - s.lastOut) > 0.002f) { s.lastOut = v; try { Ecs.WritePort(em, port, v); } catch (Exception) { } }
        }

        /// <summary>0.33.1e (Andre picked the sketch "coil ring + glass dome + gyroscope"; "this model only works with an animation"). Every
        /// frame, every machine, drawing only. Under the dome sits a compass gimbal: the outer ring turns about the block's X, the inner ring
        /// about Z inside it, and they are kept LEVEL (their axis along "up") while the block leans around them — what a gyroscope does, and the
        /// reference the Stabilizer pulls its part toward. The rotor spins slowly while the field is up and faster with the effort; the light
        /// ring on the coils glows with the effort. Effort = the output port, so clients see the same. At rest in the garage / with no power.
        /// The three gimbal renderers share one centre; they are told apart by 4 mm steps in height (models_v2.STAB_GYRO_Y).</summary>
        const float StabGyroY = 0.055f, StabLedY = 0.031f, StabTiltMax = 33f * 0.017453292f;
        static unsafe void StabVisual(EntityManager em, float dt)
        {
            if (stabs.Count == 0) return;
            bool grav = false; float3 g = default;
            foreach (var kv in stabs)
            {
                var s = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, s.block)) continue;
                    s.tFind += dt;
                    if ((Ecs.IsNull(s.rotor) || Ecs.IsNull(s.outer) || Ecs.IsNull(s.inner) || Ecs.IsNull(s.led)) && s.tFind >= 1f)
                    {
                        s.tFind = 0f;
                        foreach (var f in Ecs.Children(em, s.block))
                        {
                            if (!Ecs.HasC(em, f, Ecs.tiLT) || Ecs.HasC(em, f, Ecs.tiPort)) continue;
                            var p = Ecs.LT(em, f).Position;
                            if (System.Math.Abs(p.x) > 1e-3f || System.Math.Abs(p.z) > 1e-3f) continue;
                            if (System.Math.Abs(p.y - StabGyroY) < 0.0015f) s.outer = f;
                            else if (System.Math.Abs(p.y - StabGyroY - 0.004f) < 0.0015f) s.inner = f;
                            else if (System.Math.Abs(p.y - StabGyroY - 0.008f) < 0.0015f) s.rotor = f;
                            else if (System.Math.Abs(p.y - StabLedY) < 0.0015f) s.led = f;
                        }
                        if (!s.visLogged) { s.visLogged = true; Led.Ready(); ModLog.Info("SC_Stabilizer " + s.block.Index + ": gimbal " + (Ecs.IsNull(s.outer) || Ecs.IsNull(s.inner) ? "NOT found" : "found") + ", rotor " + (Ecs.IsNull(s.rotor) ? "NOT found" : "found") + ", light ring " + (Ecs.IsNull(s.led) ? "NOT found" : "found")); }
                    }
                    bool flying = Ecs.IsPart(em, Ecs.Parent(em, s.block));
                    float eff = 0f; bool lit = false; float ta = 0f, tb = 0f;
                    if (flying)
                    {
                        var ps = Ecs.Ports(em, s.block);
                        if (ps != null && ps.Length >= 3 && Ecs.Port(em, ps[1], out _, out var v, out _) && !float.IsNaN(v)) eff = ClampF(v, 0f, 1f);
                        lit = Ecs.HasPower(em, s.block, out _) || StabPower <= 0f;
                        if (!grav) grav = Gravity(em, dt, out g);
                        float gm = grav ? Ecs.Len(g) : 0f;
                        if (lit && gm > 0.05f)
                        {
                            // "up" in the block's own axes; outer ring about X by ta, inner about Z by tb: Rx(ta)·Rz(tb)·Y = up
                            Ecs.Pose(em, s.block, out _, out var rotB);
                            var u = Ecs.Rot(Ecs.Inv(rotB), Ecs.Mul(g, -1f / gm));
                            ta = ClampF((float)System.Math.Atan2(u.z, u.y), -StabTiltMax, StabTiltMax);
                            tb = ClampF((float)System.Math.Asin(ClampF(-u.x, -1f, 1f)), -StabTiltMax, StabTiltMax);
                        }
                        s.angle += (lit ? 0.2f + 3f * eff : 0f) * 6.2831853f * dt;
                        if (s.angle > 6.2831853f) s.angle -= 6.2831853f;
                    }
                    else s.angle = 0f;
                    // the rings ease to where they should be (no snap when the power comes and goes)
                    float kk = System.Math.Min(1f, dt * 8f);
                    s.ga += (ta - s.ga) * kk; s.gb += (tb - s.gb) * kk;
                    if (float.IsNaN(s.drawn) || System.Math.Abs(s.angle - s.drawn) > 0.003f || System.Math.Abs(s.ga - s.dga) > 0.002f || System.Math.Abs(s.gb - s.dgb) > 0.002f)
                    {
                        var qa = new quaternion { value = new float4 { x = (float)System.Math.Sin(s.ga * 0.5f), y = 0f, z = 0f, w = (float)System.Math.Cos(s.ga * 0.5f) } };
                        var qb = new quaternion { value = new float4 { x = 0f, y = 0f, z = (float)System.Math.Sin(s.gb * 0.5f), w = (float)System.Math.Cos(s.gb * 0.5f) } };
                        var qi = Ecs.QMul(qa, qb);
                        Put(em, s.outer, qa, StabGyroY); Put(em, s.inner, qi, StabGyroY + 0.004f); Put(em, s.rotor, Ecs.QMul(qi, AboutY(s.angle)), StabGyroY + 0.008f);
                        s.drawn = s.angle; s.dga = s.ga; s.dgb = s.gb;
                    }
                    // light ring: off without power, a dim glow with the field up, bright with the effort
                    int level = !flying || !lit ? 0 : 1 + (int)System.Math.Round(eff * 20f);
                    if (level != s.ledLevel && !Ecs.IsNull(s.led))
                    {
                        float b = level == 0 ? 0f : 0.25f + 0.95f * (level - 1) / 20f;
                        if (Led.PaintColor(em, s.led, level == 0 ? new float4(0f, 0f, 0f, 0f) : new float4(0.15f * b, 1.25f * b, 1.7f * b, 1f))) s.ledLevel = level;
                    }
                }
                catch (Exception ex) { WarnLimited("stabilizer (drawing) " + s.block.Index + ": " + ex.Message); }
            }
        }
        static unsafe void Put(EntityManager em, Entity e, quaternion q, float y)
        {
            if (Ecs.IsNull(e) || !Ecs.Alive(em, e) || !Ecs.HasC(em, e, Ecs.tiLT)) return;
            var lt = (LocalTransform*)em.GetComponentDataRawRW(e, Ecs.tiLT);
            if (lt != null) { lt->Rotation = q; lt->Position = new float3 { x = 0f, y = y, z = 0f }; }
        }
    }
}
