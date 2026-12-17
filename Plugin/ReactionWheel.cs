using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace CrapMechanics
{
    /// <summary>0.32.0 (Andre: "both are cool to have" — the sensor and the actuator; the game has nothing that turns a part but thrusters).
    /// SC_ReactionWheel: inputs 0 pitch (nose up +), 1 yaw (right +), 2 roll (right side down +), each -1..1 of the maximum torque, in the
    /// block's axes (+Z forward, +Y up), like the gyroscope reads them. It turns the PART it is glued to; the flywheel takes the opposite spin
    /// (angular momentum = torque x time, kept per axis in the block's axes) and once it holds [Reaction Wheel] capacity on an axis it stops
    /// pushing that way — only the other way empties it. Nothing comes from nowhere: what the part gains the flywheel holds. Output 3 = how full
    /// the flywheel is on its fullest axis (-1..1). Port 4 = power: [Reaction Wheel] power P/s at full torque (none = no torque).
    /// Runs inside the physics tick (end of SpaceshipComponentsTickPreGroup, with the thrust), on the machine that runs the physics.</summary>
    internal sealed class WheelBlock
    {
        public Entity block; public float3 H; public byte pState = 255; public float lastOut = float.NaN, tLog; public bool fullLogged;
        public Entity fly; public float tFind = 9f, angle, drawn = float.NaN; public bool visLogged, pushLogged;
        public float autoF, tAutoF = -99f, capP, tCapP = -99f; public bool autoLogged;   // 0.35.0 auto_size
        // 0.32.8: hold switches (pitch, yaw): the actionables, their state (read on the main thread each frame), the reference pose
        public Entity swP, swY; public float tSw = 9f; public bool holdP, holdY, tickWasP, tickWasY, refOk; public quaternion refRot; public int hP = -1, hY = -1; public bool holdLogged;   // 0.32.1: the flywheel renderer
    }

    internal static partial class JointSystem
    {
        public static float WheelTorque = 2000f, WheelCapacity = 10000f, WheelPower = 10f;   // [Reaction Wheel] torque (N·m), capacity (N·m·s), power (P/s at full torque)
        static readonly Dictionary<long, WheelBlock> wheels = new Dictionary<long, WheelBlock>();

        internal static void WheelTrack(Entity e)
        {
            long k = Ecs.K(e);
            if (wheels.TryGetValue(k, out var w) && w.block.Version == e.Version) return;
            wheels[k] = new WheelBlock { block = e };
            ModLog.Info("SC_ReactionWheel found: block " + e.Index + " (torque " + WheelTorque.ToString("F0") + " N·m, flywheel holds " + WheelCapacity.ToString("F0") + " N·m·s)");
        }

        /// <summary>Once per physics tick (CrapMechanicsPlugin, TickPre postfix). dt = the game's fixed 1/60.</summary>
        static float wT = 2000f, wC = 10000f, wP = 10f;   // this wheel's torque, capacity and power in the tick that is running
        internal static unsafe void WheelsTick(EntityManager em)
        {
            if (wheels.Count == 0 || !Multi.Authoritative(em)) return;
            const float dt = 1f / 60f;
            List<long> dead = null;
            foreach (var kv in wheels)
            {
                var w = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, w.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                    var part = Ecs.Parent(em, w.block);
                    if (!Ecs.IsPart(em, part)) { w.H = default; w.pushLogged = false; continue; }
                    var ps = Ecs.Ports(em, w.block); if (ps == null || ps.Length < 5) continue;
                    // 0.35.0: [Physics] auto_size — torque and capacity grow with what the wheel has to turn (AutoSize.cs)
                    float af = WheelAuto(em, w.block, part, ref w.autoF, ref w.tAutoF, ref w.autoLogged);
                    wT = WheelTorque * af; wC = WheelCapacity * af; wP = AutoPower(em, ps[4], WheelPower, af, ref w.capP, ref w.tCapP);
                    float cp = 0f, cy = 0f, cr = 0f;
                    if (Ecs.ReadInput(em, ps[0], out var v0, out _, out _)) cp = ClampF(v0, -1f, 1f);
                    if (Ecs.ReadInput(em, ps[1], out var v1, out _, out _)) cy = ClampF(v1, -1f, 1f);
                    if (Ecs.ReadInput(em, ps[2], out var v2, out _, out _)) cr = ClampF(v2, -1f, 1f);
                    float use = System.Math.Max(System.Math.Abs(cp), System.Math.Max(System.Math.Abs(cy), System.Math.Abs(cr)));
                    Ecs.SetConsumption(em, w.block, wP * use);
                    bool power = Ecs.HasPower(em, w.block, out var st) || wP <= 0f;
                    if (st != w.pState) { w.pState = st; ModLog.Info("SC_ReactionWheel " + w.block.Index + ": power " + StateName(st)); }
                    // torque in the block's axes (Unity: +X rotation tips the nose DOWN, +Y turns right, +Z lifts the right side)
                    var tb = power ? new float3 { x = -cp * wT, y = cy * wT, z = -cr * wT } : default;
                    // 0.32.8: an axis on HOLD ignores its input — the wheel pushes back toward the pose it had when the switch went on
                    if (w.holdP || w.holdY)
                    {
                        if (power) HoldTorque(em, w, part, ref tb);
                        if (w.holdP) use = System.Math.Max(use, System.Math.Abs(tb.x) / System.Math.Max(1f, wT));
                        if (w.holdY) use = System.Math.Max(use, System.Math.Abs(tb.y) / System.Math.Max(1f, wT));
                        Ecs.SetConsumption(em, w.block, wP * use);
                    }
                    else { w.refOk = false; w.tickWasP = w.tickWasY = false; }
                    // the flywheel takes -torque x dt; it cannot go past the capacity on any axis
                    float cap = System.Math.Max(1f, wC);
                    tb.x = Limit(tb.x, w.H.x, cap, dt); tb.y = Limit(tb.y, w.H.y, cap, dt); tb.z = Limit(tb.z, w.H.z, cap, dt);
                    if (tb.x != 0f || tb.y != 0f || tb.z != 0f)
                    {
                        if (!Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) continue;
                        if (!Multi.MyPart(em, part)) continue;
                        var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var lt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT);
                        if (!(pm->InverseInertia.x > 0f) && !(pm->InverseInertia.y > 0f) && !(pm->InverseInertia.z > 0f)) continue;   // a part the physics does not turn
                        Ecs.Pose(em, w.block, out _, out var rotB);
                        var tw = Ecs.Rot(rotB, tb);                                                   // world
                        var qi = Ecs.QMul(lt->Rotation, pm->InertiaOrientation);
                        var ti = Ecs.Rot(Ecs.Inv(qi), tw);                                            // the part's inertia frame
                        var dw = new float3 { x = ti.x * pm->InverseInertia.x * dt, y = ti.y * pm->InverseInertia.y * dt, z = ti.z * pm->InverseInertia.z * dt };
                        if (float.IsNaN(dw.x + dw.y + dw.z) || float.IsInfinity(dw.x + dw.y + dw.z)) continue;
                        var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel);
                        pv->Angular = Ecs.Add(pv->Angular, dw);
                        // 0.32.6 (Andre: "I did not understand how the reaction wheel works"): once per flight, what it is turning and how hard
                        if (!w.pushLogged)
                        {
                            w.pushLogged = true;
                            float mass = pm->InverseMass > 0f ? 1f / pm->InverseMass : 0f;
                            float acc = Ecs.Len(dw) / dt * 57.29578f;
                            ModLog.Info("SC_ReactionWheel " + w.block.Index + ": pushing part " + part.Index + " (" + mass.ToString("F0") + " kg) with " + Ecs.Len(tb).ToString("F0") + " N·m — it gains "
                                + acc.ToString("F2") + " degrees/s every second" + (acc < 1f ? " (too heavy for this torque: raise [Reaction Wheel] torque and capacity, or put the wheel on a lighter piece)" : "")
                                + "; full in " + (wC / System.Math.Max(1f, Ecs.Len(tb))).ToString("F0") + " s");
                        }
                        w.H = Ecs.Sub(w.H, Ecs.Mul(tb, dt));
                    }
                    float fx = w.H.x / cap, fy = w.H.y / cap, fz = w.H.z / cap;
                    float fill = System.Math.Abs(fx) >= System.Math.Abs(fy) && System.Math.Abs(fx) >= System.Math.Abs(fz) ? fx : System.Math.Abs(fy) >= System.Math.Abs(fz) ? fy : fz;
                    if (float.IsNaN(w.lastOut) || System.Math.Abs(fill - w.lastOut) > 0.001f) { w.lastOut = fill; Ecs.WritePort(em, ps[3], fill); }
                    bool full = System.Math.Abs(fill) > 0.999f;
                    if (full && !w.fullLogged) { w.fullLogged = true; ModLog.Info("SC_ReactionWheel " + w.block.Index + ": the flywheel is full on one axis — it pushes only the other way until it empties"); }
                    else if (!full && System.Math.Abs(fill) < 0.9f) w.fullLogged = false;
                }
                catch (Exception ex) { WarnLimited("reaction wheel " + w.block.Index + ": " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) wheels.Remove(k);
        }
        /// <summary>0.32.1 (Andre: the wheel's model; "it could be an animation"): every frame, every machine — the "Flywheel" renderer (a child
        /// on the block's axis, models_v2.WHEEL_FLY_Y) spins as fast as the flywheel is full (WheelSpin turns per second at full), its direction
        /// the sign of the fill; the fill is the output port's value, so clients see it too. Back at rest in the garage.</summary>
        const float WheelFlyY = 0.0535f, WheelSpin = 3f;
        static unsafe void WheelsVisual(EntityManager em, float dt)
        {
            if (wheels.Count == 0) return;
            foreach (var kv in wheels)
            {
                var w = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, w.block)) continue;
                    WheelSwitches(em, w, dt);   // 0.32.8
                    w.tFind += dt;
                    if (Ecs.IsNull(w.fly) && w.tFind >= 1f)
                    {
                        w.tFind = 0f;
                        foreach (var f in Ecs.Children(em, w.block))
                        {
                            if (!Ecs.HasC(em, f, Ecs.tiLT)) continue;
                            var p = Ecs.LT(em, f).Position;
                            if (System.Math.Abs(p.x) < 1e-3f && System.Math.Abs(p.z) < 1e-3f && System.Math.Abs(p.y - WheelFlyY) < 0.002f) { w.fly = f; break; }
                        }
                        if (!w.visLogged) { w.visLogged = true; ModLog.Info("SC_ReactionWheel " + w.block.Index + ": flywheel renderer " + (Ecs.IsNull(w.fly) ? "NOT found" : "found (" + w.fly.Index + ")")); }
                    }
                    if (Ecs.IsNull(w.fly) || !Ecs.Alive(em, w.fly) || !Ecs.HasC(em, w.fly, Ecs.tiLT)) continue;
                    float fill = 0f;
                    if (Ecs.IsPart(em, Ecs.Parent(em, w.block)))
                    {
                        var ps = Ecs.Ports(em, w.block);
                        if (ps != null && ps.Length >= 5 && Ecs.Port(em, ps[3], out _, out var v, out _) && !float.IsNaN(v)) fill = ClampF(v, -1f, 1f);
                        w.angle += fill * WheelSpin * 6.2831853f * dt;
                        if (w.angle > 6.2831853f) w.angle -= 6.2831853f; else if (w.angle < 0f) w.angle += 6.2831853f;
                    }
                    else w.angle = 0f;
                    if (!float.IsNaN(w.drawn) && System.Math.Abs(w.angle - w.drawn) < 0.003f) continue;
                    var lt = (LocalTransform*)em.GetComponentDataRawRW(w.fly, Ecs.tiLT);
                    if (lt != null) { lt->Rotation = AboutY(w.angle); lt->Position = new float3 { x = 0f, y = WheelFlyY, z = 0f }; w.drawn = w.angle; }
                }
                catch (Exception ex) { WarnLimited("reaction wheel (drawing) " + w.block.Index + ": " + ex.Message); }
            }
        }
        /// <summary>0.32.8 (Andre: "two switches so the reaction wheel locks at any angle, so it doesn't move at all"): a PD hold on the block's X
        /// (pitch) and / or Y (yaw) axis — the torque that brings the part back to the reference pose (taken when a hold switch goes on) with a
        /// critically damped response (about 1 s to settle), sized with the part's real inertia about that axis and capped by [Reaction Wheel]
        /// torque. It is the same wheel: the flywheel still takes the opposite spin and, once full, stops holding that way — nothing comes from
        /// nowhere (a mech leaning on that axis against gravity fills it in capacity / weight torque seconds).</summary>
        const float HoldOmega = 3f;   // rad/s: natural frequency of the hold
        static unsafe void HoldTorque(EntityManager em, WheelBlock w, Entity part, ref float3 tb)
        {
            if (!Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) return;
            Ecs.Pose(em, w.block, out _, out var rotB);
            bool rising = (w.holdP && !w.tickWasP) || (w.holdY && !w.tickWasY);
            w.tickWasP = w.holdP; w.tickWasY = w.holdY;
            if (!w.refOk || rising) { w.refRot = rotB; w.refOk = true; }
            var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var lt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT); var pv = (PhysicsVelocity*)Ecs.RO(em, part, Ecs.tiVel);
            var qi = Ecs.QMul(lt->Rotation, pm->InertiaOrientation);
            var wb = Ecs.Rot(Ecs.Inv(rotB), Ecs.Rot(qi, pv->Angular));                 // the part's spin in the block's axes (rad/s)
            var qe = Ecs.QMul(Ecs.Inv(w.refRot), rotB); var e = qe.value;                // where the block is, from the reference, in the block's axes
            if (e.w < 0f) { e.x = -e.x; e.y = -e.y; e.z = -e.z; e.w = -e.w; }
            float sn = (float)System.Math.Sqrt(e.x * e.x + e.y * e.y + e.z * e.z), k = sn > 1e-6f ? 2f * (float)System.Math.Atan2(sn, e.w) / sn : 2f;
            var th = new float3 { x = e.x * k, y = e.y * k, z = e.z * k };                 // rotation vector (rad)
            float kp = HoldOmega * HoldOmega, kd = 2f * HoldOmega;
            if (w.holdP) tb.x = HoldAxis(rotB, qi, pm, new float3 { x = 1f }, -kp * th.x - kd * wb.x);
            if (w.holdY) tb.y = HoldAxis(rotB, qi, pm, new float3 { y = 1f }, -kp * th.y - kd * wb.y);
            if (!w.holdLogged)
            {
                w.holdLogged = true;
                ModLog.Info("SC_ReactionWheel " + w.block.Index + ": holding " + (w.holdP && w.holdY ? "pitch and yaw" : w.holdP ? "pitch" : "yaw") + " where it is now (up to "
                    + wT.ToString("F0") + " N·m; the flywheel fills while it pushes against gravity or another force)");
            }
        }
        static unsafe float HoldAxis(quaternion rotB, quaternion qi, PhysicsMass* pm, float3 axisB, float accel)
        {
            var ei = Ecs.Rot(Ecs.Inv(qi), Ecs.Rot(rotB, axisB));                          // the axis in the part's inertia frame
            float invI = ei.x * ei.x * pm->InverseInertia.x + ei.y * ei.y * pm->InverseInertia.y + ei.z * ei.z * pm->InverseInertia.z;
            if (!(invI > 0f)) return 0f;
            float t = accel / invI;
            return t > wT ? wT : t < -wT ? -wT : t;
        }

        /// <summary>0.32.8: the hold switches, every frame on the main thread (garage too: hints and the stored state).</summary>
        static readonly float3[] WheelSwitchActs = { new float3 { x = -0.0625f, y = 0f, z = -0.246f }, new float3 { x = -0.1875f, y = 0f, z = -0.246f } };   // models_v2 WHEEL_SWITCHES
        static void WheelSwitches(EntityManager em, WheelBlock w, float dt)
        {
            w.tSw += dt;
            if (w.tSw >= 3f || (Ecs.IsNull(w.swP) && w.tSw >= 0.5f) || (w.tSw >= 0.1f && Knobs.FocusUnknownOn(w.block, w.swP, w.swY)))
            { w.tSw = 0f; var a = FindActs(em, w.block, WheelSwitchActs); w.swP = a[0]; w.swY = a[1]; }
            float v = ActValue(em, w.swP); if (!float.IsNaN(v)) w.holdP = Knobs.Persist(em, w.swP, w.block, v, "holdp") >= 0.5f;
            v = ActValue(em, w.swY); if (!float.IsNaN(v)) w.holdY = Knobs.Persist(em, w.swY, w.block, v, "holdy") >= 0.5f;
            if (!w.holdP && !w.holdY) w.holdLogged = false;
            int hp = w.holdP ? 1 : 0, hy = w.holdY ? 1 : 0;
            if (hp != w.hP && !Ecs.IsNull(w.swP)) { w.hP = hp; Knobs.Hint(em, w.swP, w.holdP ? LocText("SC_ReactionWheel_HoldPitchOn", "Pitch: HELD where it is") : LocText("SC_ReactionWheel_HoldPitchOff", "Pitch: follows its input")); }
            if (hy != w.hY && !Ecs.IsNull(w.swY)) { w.hY = hy; Knobs.Hint(em, w.swY, w.holdY ? LocText("SC_ReactionWheel_HoldYawOn", "Yaw: HELD where it is") : LocText("SC_ReactionWheel_HoldYawOff", "Yaw: follows its input")); }
        }

        /// <summary>The torque on one axis that keeps the flywheel (h, which takes -torque x dt) within +-cap.</summary>
        static float Limit(float t, float h, float cap, float dt)
        {
            float next = h - t * dt;
            if (next > cap) return (h - cap) / dt;     // (h - cap) <= 0: pushing that way is cut to what is left
            if (next < -cap) return (h + cap) / dt;
            return t;
        }
    }
}
