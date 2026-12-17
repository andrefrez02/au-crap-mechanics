using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace CrapMechanics
{
    /// <summary>0.32.0 (Andre: "the sensor would be nice if it had the angle that is missing from the game's Gyro-Line" — the yaw; his camera
    /// autopilot summed Rotometers in Accumulators for it, and that drifts). SC_Gyroscope reads its own orientation straight from the physics
    /// (nothing is summed, nothing drifts), in its own axes: +Z forward, +Y up, +X right — whatever face it is glued to.
    /// Outputs (degrees): 0 pitch (nose up +), 1 roll (right side down +), 2 yaw (turning right +, -180..180); 4 / 5 / 6 the same three as
    /// speeds (degrees per second). Port 3 = RESET input (a rising signal takes the current pose as the reference; the launch does too),
    /// 7 = MODE input (below 0.5 or nothing = gravity: pitch and roll against "down", like the Gyro-Line, yaw against the reference's heading,
    /// falling back to free with no gravity; 0.5 or more = free: all three against the reference pose, works in space), 8 = power (0.5 P/s;
    /// without power every output is 0). 0.32.1 (Andre: "instead of the switch it could be an input too ... the static drawing is too ugly,
    /// it could draw the ship's angle in real time like the Gyro-Line"): the switch and the ZERO button are gone, and the display on top is
    /// live — the "Horizon" disc turns with the roll and slides with the pitch, the "Heading" mark turns with the yaw (GyroVisual).
    /// The math: free = the reference's inverse times the pose, read as yaw (Y), then pitch (X), then roll (Z), Unity's order; the speeds are the
    /// part's PhysicsVelocity.Angular brought to the block's axes.</summary>
    internal sealed class GyroBlock
    {
        public Entity block, horizon, heading; public float tFind = 9f;
        public Entity kMount, kYaw, kPitch, kRoll; public float tKnobs = 9f; public int mount, offP, offR, offY, hM = int.MinValue, hP = int.MinValue, hR = int.MinValue, hY = int.MinValue;   // 0.32.4
        public bool flip, hFlip;   // 0.33.2: a panel mount with the arrow pointing DOWN (the knobs' row on top)
        public bool gravity = true; public quaternion refRot; public bool refOk, inWas, noGravLog, inPart, modeLogged;
        public byte pState = 255; public float tDiag; public int nDiag; public float drawnRoll = float.NaN, drawnSlide = float.NaN, drawnHdg = float.NaN; public bool visLogged;
        public readonly float[] outs = new float[8] { float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN }; public float tOut;
    }

    internal static partial class JointSystem
    {
        public static float GyroPower = 0.5f;   // [Gyroscope] power (P/s)
        static readonly Dictionary<long, GyroBlock> gyros = new Dictionary<long, GyroBlock>();
        // models_v2: GYRO_HORIZON_Y / GYRO_HEADING_Y (the two moving renderers, on the block's vertical axis), GYRO_PITCH_SLIDE
        const float GyroHorizonY = 0.109f, GyroHeadingY = 0.1236f, GyroSlide = 0.022f, GyroSlideDeg = 45f;

        internal static void GyroTrack(Entity e)
        {
            long k = Ecs.K(e);
            if (gyros.TryGetValue(k, out var g) && g.block.Version == e.Version) return;
            gyros[k] = new GyroBlock { block = e };
        }

        static float Deg(double rad) => (float)(rad * 57.29577951308232);
        static float ClampF(float v, float a, float b) => v < a ? a : v > b ? b : v;

        static void GyroStep(EntityManager em, float dt)
        {
            if (gyros.Count == 0 || !PrepareActs()) return;
            List<long> dead = null;
            foreach (var kv in gyros)
            {
                var g = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, g.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                    g.tFind += dt;
                    if ((Ecs.IsNull(g.horizon) || Ecs.IsNull(g.heading)) && g.tFind >= 1f) { g.tFind = 0f; FindGyroDisplay(em, g); }
                    GyroKnobs(em, g, dt);   // 0.32.4: mount + offsets (garage and flight)
                    var part = Ecs.Parent(em, g.block);
                    if (!Ecs.IsPart(em, part)) { g.refOk = false; g.inPart = false; GyroVisual(em, g, false, 0f, 0f, 0f); continue; }   // garage: the reference is taken again at launch; the display at rest
                    g.inPart = true;
                    var ps = Ecs.Ports(em, g.block); if (ps == null || ps.Length < 9) continue;
                    g.gravity = !(Ecs.ReadInput(em, ps[7], out var mv, out _, out _) && mv >= 0.5f);
                    if (!g.modeLogged) { g.modeLogged = true; ModLog.Info("SC_Gyroscope " + g.block.Index + ": mode " + (g.gravity ? "gravity" : "free") + " (MODE input), display " + (Ecs.IsNull(g.horizon) ? "NOT found yet" : "found")); }
                    g.tOut += dt; bool force = g.tOut >= 0.5f; if (force) g.tOut = 0f;
                    Ecs.SetConsumption(em, g.block, GyroPower);
                    // 0.32.1: "insufficient" (the circuit gives part of what is asked) still runs the gyroscope — it asks for very little
                    bool power = Ecs.HasPower(em, g.block, out var st) || st == 1 || GyroPower <= 0f;
                    if (st != g.pState) { g.pState = st; ModLog.Info("SC_Gyroscope " + g.block.Index + ": power " + StateName(st)); }
                    if (!power) { for (int i = 0; i < 7; i++) if (i != 3) WriteOut(em, ps, i, 0f, g.outs, force); GyroVisual(em, g, false, 0f, 0f, 0f); continue; }
                    Ecs.Pose(em, g.block, out _, out var rotBlock);
                    g.flip = GyroFlip(em, g);
                    var rot = Ecs.QMul(rotBlock, GyroMountRot(g));   // 0.32.4: the sensor's frame = the block's turned by the mount and the offsets
                    // RESET: a rising input (> 0.5)
                    bool zi = Ecs.ReadInput(em, ps[3], out var zv, out _, out _) && zv >= 0.5f;
                    if (!g.refOk || (zi && !g.inWas)) { g.refRot = rot; g.refOk = true; }
                    g.inWas = zi;
                    float pitch, roll, yaw;
                    float3 gv = default; bool grav = g.gravity && Gravity(em, dt, out gv);
                    if (g.gravity && !grav && !g.noGravLog) { g.noGravLog = true; ModLog.Info("SC_Gyroscope " + g.block.Index + ": no gravity here — reading against the reference pose (free) until there is"); }
                    if (grav) g.noGravLog = false;
                    if (grav)
                    {
                        var up = Ecs.Norm(Ecs.Mul(gv, -1f));
                        var f = Ecs.Rot(rot, Ecs.UZ); var r = Ecs.Rot(rot, Ecs.UX); var u = Ecs.Rot(rot, Ecs.UY);
                        pitch = Deg(System.Math.Asin(ClampF(Ecs.Dot(f, up), -1f, 1f)));
                        roll = Deg(System.Math.Atan2(-Ecs.Dot(r, up), Ecs.Dot(u, up)));
                        var fr = Ecs.Rot(g.refRot, Ecs.UZ);
                        var fh = Ecs.Sub(f, Ecs.Mul(up, Ecs.Dot(f, up))); var frh = Ecs.Sub(fr, Ecs.Mul(up, Ecs.Dot(fr, up)));
                        yaw = Ecs.Len(fh) < 1e-4f || Ecs.Len(frh) < 1e-4f ? (float.IsNaN(g.outs[2]) ? 0f : g.outs[2]) : Deg(System.Math.Atan2(Ecs.Dot(Ecs.Cross(frh, fh), up), Ecs.Dot(frh, fh)));
                    }
                    else
                    {
                        var rel = Ecs.QMul(Ecs.Inv(g.refRot), rot);
                        var f = Ecs.Rot(rel, Ecs.UZ); var r = Ecs.Rot(rel, Ecs.UX); var u = Ecs.Rot(rel, Ecs.UY);
                        yaw = Deg(System.Math.Atan2(f.x, f.z));
                        pitch = Deg(System.Math.Asin(ClampF(f.y, -1f, 1f)));
                        roll = Deg(System.Math.Atan2(-r.y, u.y));
                    }
                    // speeds: the part's spin (inertia frame) -> world -> the block's axes
                    float3 w = default;
                    if (Ecs.HasC(em, part, Ecs.tiVel) && Ecs.HasC(em, part, Ecs.tiMass) && Ecs.HasC(em, part, Ecs.tiLT))
                    {
                        unsafe
                        {
                            var pv = (PhysicsVelocity*)Ecs.RO(em, part, Ecs.tiVel); var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var lt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT);
                            var ww = Ecs.Rot(Ecs.QMul(lt->Rotation, pm->InertiaOrientation), pv->Angular);
                            w = Ecs.Rot(Ecs.Inv(rot), ww);
                        }
                    }
                    WriteOut(em, ps, 0, pitch, g.outs, force); WriteOut(em, ps, 1, roll, g.outs, force); WriteOut(em, ps, 2, yaw, g.outs, force);
                    WriteOut(em, ps, 4, Deg(-w.x), g.outs, force); WriteOut(em, ps, 5, Deg(-w.z), g.outs, force); WriteOut(em, ps, 6, Deg(w.y), g.outs, force);
                    GyroVisual(em, g, true, pitch, roll, yaw);
                    // 0.32.1 (Andre: "the gyroscope's drawing never updates"): what it measures and what the display got, every 2 s, 6 times per flight
                    g.tDiag += dt;
                    if (g.nDiag < 6 && g.tDiag >= 2f) { g.tDiag = 0f; g.nDiag++; GyroDiag(em, g, pitch, roll, yaw); }
                }
                catch (Exception ex) { WarnLimited("gyroscope " + g.block.Index + ": " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) gyros.Remove(k);
        }

        // ---------------------------------------------------------------- 0.32.4: mount + offsets
        static readonly float3[] GyroKnobActs = {
            new float3 { x = -0.18f, y = 0.1024f, z = -0.215f }, new float3 { x = -0.06f, y = 0.1024f, z = -0.215f },
            new float3 { x = 0.06f, y = 0.1024f, z = -0.215f }, new float3 { x = 0.18f, y = 0.1024f, z = -0.215f } };   // models_v2 GYRO_KNOBS (0.32.5: one row at the back): mount, yaw, pitch, roll
        // the sensor's axes (X right, Y up, Z forward) in the block's axes, per mount preset
        static readonly float3[][] GyroMounts = {
            new[] { F(1, 0, 0), F(0, 1, 0), F(0, 0, 1) },     // 0 flat, the arrow forward
            new[] { F(1, 0, 0), F(0, 0, 1), F(0, -1, 0) },    // 1 on a panel facing back (at you), the arrow up
            new[] { F(-1, 0, 0), F(0, 0, 1), F(0, 1, 0) },    // 2 on a panel facing forward, the arrow up
            new[] { F(-1, 0, 0), F(0, -1, 0), F(0, 0, 1) },   // 3 upside down, the arrow forward
            new[] { F(0, -1, 0), F(1, 0, 0), F(0, 0, 1) },    // 4 on a right-hand wall (display facing left), the arrow forward
            new[] { F(0, 1, 0), F(-1, 0, 0), F(0, 0, 1) } };  // 5 on a left-hand wall (display facing right), the arrow forward
        static readonly string[] GyroMountKeys = { "Flat", "PanelBack", "PanelFront", "Upside", "WallRight", "WallLeft" };
        static readonly string[] GyroMountText = { "Mount: flat, arrow forward", "Mount: panel facing back, arrow up", "Mount: panel facing front, arrow up",
                                                   "Mount: upside down, arrow forward", "Mount: right wall, arrow forward", "Mount: left wall, arrow forward" };
        static float3 F(float x, float y, float z) => new float3 { x = x, y = y, z = z };
        static int GyroOffset(float v) => (int)(System.Math.Round((ClampF(v, 0f, 1f) - 0.5f) * 72f) * 5);   // -180..180 in 5-degree steps, 0.5 = 0

        static void GyroKnobs(EntityManager em, GyroBlock g, float dt)
        {
            g.tKnobs += dt;
            if (g.tKnobs >= 3f || (Ecs.IsNull(g.kMount) && g.tKnobs >= 0.5f) || (g.tKnobs >= 0.1f && Knobs.FocusUnknownOn(g.block, g.kMount, g.kYaw, g.kPitch, g.kRoll)))
            { g.tKnobs = 0f; var a = FindActs(em, g.block, GyroKnobActs); g.kMount = a[0]; g.kYaw = a[1]; g.kPitch = a[2]; g.kRoll = a[3]; }
            float v = ActValue(em, g.kMount);
            if (!float.IsNaN(v)) { v = Knobs.Persist(em, g.kMount, g.block, v, "mount"); g.mount = System.Math.Max(0, System.Math.Min(5, (int)System.Math.Round(ClampF(v, 0f, 1f) * 5f))); }
            v = ActValue(em, g.kYaw); if (!float.IsNaN(v)) g.offY = GyroOffset(Knobs.Persist(em, g.kYaw, g.block, v, "yaw"));
            v = ActValue(em, g.kPitch); if (!float.IsNaN(v)) g.offP = GyroOffset(Knobs.Persist(em, g.kPitch, g.block, v, "pitch"));
            v = ActValue(em, g.kRoll); if (!float.IsNaN(v)) g.offR = GyroOffset(Knobs.Persist(em, g.kRoll, g.block, v, "roll"));
            g.flip = GyroFlip(em, g);
            if ((g.mount != g.hM || g.flip != g.hFlip) && !Ecs.IsNull(g.kMount))
            {
                g.hM = g.mount; g.hFlip = g.flip;
                Knobs.Hint(em, g.kMount, g.flip ? LocText("SC_Gyroscope_Mount" + GyroMountKeys[g.mount] + "Down", GyroMountText[g.mount].Replace("arrow up", "arrow down"))
                                                : LocText("SC_Gyroscope_Mount" + GyroMountKeys[g.mount], GyroMountText[g.mount]));
            }
            if (g.offY != g.hY && !Ecs.IsNull(g.kYaw)) { g.hY = g.offY; Knobs.Hint(em, g.kYaw, LocText("SC_Gyroscope_OffsetYaw", "Yaw offset: {0}°").Replace("{0}", Signed(g.offY))); }
            if (g.offP != g.hP && !Ecs.IsNull(g.kPitch)) { g.hP = g.offP; Knobs.Hint(em, g.kPitch, LocText("SC_Gyroscope_OffsetPitch", "Pitch offset: {0}°").Replace("{0}", Signed(g.offP))); }
            if (g.offR != g.hR && !Ecs.IsNull(g.kRoll)) { g.hR = g.offR; Knobs.Hint(em, g.kRoll, LocText("SC_Gyroscope_OffsetRoll", "Roll offset: {0}°").Replace("{0}", Signed(g.offR))); }
        }
        static string Signed(int d) => d > 0 ? "+" + d : d.ToString();

        /// <summary>The sensor's frame in the block's: the mount preset, then the offsets — yaw (turn right +), pitch (nose up +), roll (right side
        /// down +), so each offset is added to what that output reads (Unity: +X tips the nose down, +Z lifts the right side).</summary>
        static quaternion GyroMountRot(GyroBlock g)
        {
            var m = GyroMounts[g.mount];
            // 0.33.2: on a panel with the arrow down, the same frame turned half a turn about "forward" (right and up change sign)
            var q = g.flip ? FromBasis(Ecs.Mul(m[0], -1f), Ecs.Mul(m[1], -1f), m[2]) : FromBasis(m[0], m[1], m[2]);
            if (g.offY != 0 || g.offP != 0 || g.offR != 0)
            {
                const float k = 0.017453292f;
                var off = Ecs.QMul(Ecs.QMul(AboutAxis(F(0, 1, 0), g.offY * k), AboutAxis(F(1, 0, 0), -g.offP * k)), AboutAxis(F(0, 0, 1), -g.offR * k));
                q = Ecs.QMul(q, off);
            }
            return q;
        }
        /// <summary>0.33.2 (Andre's ship: the Gyroscope on the console in front of the pilot with the knobs' row on top, so the arrow points
        /// DOWN; no preset fitted that — the two panel presets assumed the arrow up — and with any of them the reading sat at pitch -90 or
        /// upside down, where roll and yaw have no meaning and wander). For the two panel presets the arrow's direction is read from how the
        /// block sits in its part (the part's +Y is up, as built in the garage): arrow down = this returns true.</summary>
        static bool GyroFlip(EntityManager em, GyroBlock g)
        {
            if (g.mount != 1 && g.mount != 2) return false;
            try { return Ecs.Rot(Ecs.LT(em, g.block).Rotation, Ecs.UZ).y < -0.5f; } catch (Exception) { return g.flip; }
        }
        static quaternion AboutAxis(float3 a, float ang)
        {
            float s = (float)System.Math.Sin(ang * 0.5f);
            return new quaternion { value = new float4 { x = a.x * s, y = a.y * s, z = a.z * s, w = (float)System.Math.Cos(ang * 0.5f) } };
        }
        /// <summary>Rotation whose columns are the given orthonormal axes (where X, Y and Z of the rotated frame end up).</summary>
        static quaternion FromBasis(float3 x, float3 y, float3 z)
        {
            float m00 = x.x, m10 = x.y, m20 = x.z, m01 = y.x, m11 = y.y, m21 = y.z, m02 = z.x, m12 = z.y, m22 = z.z;
            float t = m00 + m11 + m22; float qx, qy, qz, qw;
            if (t > 0f) { float s = (float)System.Math.Sqrt(t + 1f) * 2f; qw = 0.25f * s; qx = (m21 - m12) / s; qy = (m02 - m20) / s; qz = (m10 - m01) / s; }
            else if (m00 > m11 && m00 > m22) { float s = (float)System.Math.Sqrt(1f + m00 - m11 - m22) * 2f; qw = (m21 - m12) / s; qx = 0.25f * s; qy = (m01 + m10) / s; qz = (m02 + m20) / s; }
            else if (m11 > m22) { float s = (float)System.Math.Sqrt(1f + m11 - m00 - m22) * 2f; qw = (m02 - m20) / s; qx = (m01 + m10) / s; qy = 0.25f * s; qz = (m12 + m21) / s; }
            else { float s = (float)System.Math.Sqrt(1f + m22 - m00 - m11) * 2f; qw = (m10 - m01) / s; qx = (m02 + m20) / s; qy = (m12 + m21) / s; qz = 0.25f * s; }
            return new quaternion { value = new float4 { x = qx, y = qy, z = qz, w = qw } };
        }

        /// <summary>0.32.1: the two moving renderers of the display, children of the block on its vertical axis (x = z = 0), told apart by height.</summary>
        static void FindGyroDisplay(EntityManager em, GyroBlock g)
        {
            foreach (var f in Ecs.Children(em, g.block))
            {
                if (!Ecs.HasC(em, f, Ecs.tiLT)) continue;
                var p = Ecs.LT(em, f).Position;
                if (System.Math.Abs(p.x) > 0.06f || System.Math.Abs(p.z) > 0.06f) continue;   // the horizon may be slid (a flight that ended)
                if (System.Math.Abs(p.y - GyroHorizonY) < 0.002f) g.horizon = f;
                else if (System.Math.Abs(p.y - GyroHeadingY) < 0.002f) g.heading = f;
            }
            if (!g.visLogged && !Ecs.IsNull(g.horizon) && !Ecs.IsNull(g.heading)) { g.visLogged = true; ModLog.Info("SC_Gyroscope " + g.block.Index + ": display found (horizon " + g.horizon.Index + ", heading " + g.heading.Index + ")"); }
        }

        /// <summary>0.32.1: draws the attitude: the horizon disc turned by -roll around the block's +Y (a right roll lifts the line's right end, as a
        /// pilot sees it) and slid toward -Z by the pitch (nose up = more sky), the heading mark turned by -yaw (the reference falls behind to the
        /// left when turning right). on = false: everything back at rest (garage, no power). Redrawn only when it moves 0.2 degree / 0.5 mm.</summary>
        static unsafe void GyroVisual(EntityManager em, GyroBlock g, bool on, float pitch, float roll, float yaw)
        {
            float half = g.flip ? 3.14159265f : 0f;   // 0.33.2: arrow down = the block is upside down for the pilot, so the drawing turns half a turn
            float r = (on ? -roll * 0.017453292f : 0f) + half;
            float sl = on ? -GyroSlide * ClampF(pitch / GyroSlideDeg, -1f, 1f) : 0f;
            float h = (on ? -yaw * 0.017453292f : 0f) + half;
            if (!Ecs.IsNull(g.horizon) && (float.IsNaN(g.drawnRoll) || System.Math.Abs(r - g.drawnRoll) > 0.0035f || System.Math.Abs(sl - g.drawnSlide) > 0.0005f)
                && Ecs.Alive(em, g.horizon) && Ecs.HasC(em, g.horizon, Ecs.tiLT))
            {
                var q = AboutY(r);
                var lt = (LocalTransform*)em.GetComponentDataRawRW(g.horizon, Ecs.tiLT);
                if (lt != null) { lt->Rotation = q; lt->Position = Ecs.Add(new float3 { x = 0f, y = GyroHorizonY, z = 0f }, Ecs.Rot(q, new float3 { x = 0f, y = 0f, z = sl })); g.drawnRoll = r; g.drawnSlide = sl; }
            }
            if (!Ecs.IsNull(g.heading) && (float.IsNaN(g.drawnHdg) || System.Math.Abs(h - g.drawnHdg) > 0.0035f) && Ecs.Alive(em, g.heading) && Ecs.HasC(em, g.heading, Ecs.tiLT))
            {
                var lt = (LocalTransform*)em.GetComponentDataRawRW(g.heading, Ecs.tiLT);
                if (lt != null) { lt->Rotation = AboutY(h); lt->Position = new float3 { x = 0f, y = GyroHeadingY, z = 0f }; g.drawnHdg = h; }
            }
        }
        static void GyroDiag(EntityManager em, GyroBlock g, float pitch, float roll, float yaw)
        {
            var sb = new System.Text.StringBuilder("SC_Gyroscope " + g.block.Index + ": pitch " + pitch.ToString("F1") + ", roll " + roll.ToString("F1") + ", yaw " + yaw.ToString("F1")
                + " (" + (g.gravity ? "gravity" : "free") + "); display ");
            if (Ecs.IsNull(g.horizon)) sb.Append("NOT found");
            else
            {
                try
                {
                    var lt = Ecs.LT(em, g.horizon); var q = lt.Rotation.value;
                    float a = 2f * (float)System.Math.Atan2(q.y, q.w) * 57.29578f;
                    sb.Append("horizon at y " + lt.Position.y.ToString("F3") + " z " + lt.Position.z.ToString("F3") + " turned " + a.ToString("F1") + " deg");
                    Ecs.Axes(em, g.block, out var bx, out _, out var bz); Ecs.Axes(em, g.horizon, out var hx, out _, out _);
                    float seen = (float)System.Math.Atan2(-Ecs.Dot(hx, bz), Ecs.Dot(hx, bx)) * 57.29578f;
                    sb.Append(" (on screen " + seen.ToString("F1") + " deg)");
                }
                catch (Exception ex) { sb.Append("? " + ex.Message); }
            }
            ModLog.Info(sb.ToString());
        }
        static quaternion AboutY(float a) => new quaternion { value = new float4 { x = 0f, y = (float)System.Math.Sin(a * 0.5f), z = 0f, w = (float)System.Math.Cos(a * 0.5f) } };
    }
}
