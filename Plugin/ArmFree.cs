using System;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.39.0 — the Arm Bearings' FREE stem (2Cent on Discord: "I wanted the bearing to rotate freely on ALL of its available axes
    /// when there is no signal, rather than just on a single axis ... if there is no signal, it should just fall under the influence of
    /// gravity"; "I would also like to be able to lock rotation along any of the axes"; Andre: "pode fazer tudo").
    ///
    /// Until 0.38 the stem's lean was kinematic: the arm's command turned joint frame A and the physics joint held the head there, so with
    /// nothing on the arm's input the stem stood still at 0 like a servo. Now each lean axis has a mode (Wrench, Advanced; kept in knobs.txt
    /// as "{guid}|arm1mode" / "arm2mode"): AUTO (default: a signal = servo as before, NO signal for 0.3 s = free), SERVO (always the old
    /// behaviour: no signal holds 0), FREE (always free, the input only shows up on the output), LOCKED (rigid at the lock angle,
    /// "arm1lock" / "arm2lock" in degrees, whatever the input says). The head's own turn can be locked too ("spinlock": no signal = held,
    /// like a constant 0), for every bearing.
    ///
    /// A free axis is a REAL degree of freedom of the physics joint about the pivot (the block's centre), with the MAX / MIN knobs as hard
    /// limits. Unity Physics gives at most 3 constraints per joint and every angular constraint pairs axis i of frame A with axis i of
    /// frame B, so the joint is spread over the bearing's own three joint entities (the main one and the two "extra support" points, which
    /// would otherwise hold the stem on its axis):
    ///   main  : ball-and-socket at the pivot + cone (angle between the range's centre direction, in A, and the stem, in B, at most the
    ///           half range) + the head's turn: free / twist locked / twist with the SPRING;
    ///   joint2: only one lean free — the stem stays on its path: one lean free with the other fixed at its command is a great circle (lean
    ///           forward: the stem stays perpendicular to the leaned X axis) or a small circle about Z (lean sideways: fixed angle to Z);
    ///   joint3: SPRING knob on — a soft cone pulling the stem back to its rest (0 on a free axis, the command on a fixed one), at the knob's
    ///           frequency (load corrected like every spring of the mod).
    /// Both leans free (3-Axis): one cone around the centre of both ranges, wide enough to reach every knob limit along the two axes.
    /// The stem's measured angles drive its drawing and its outputs; the command follows them, so when a signal comes back the servo starts
    /// from where the stem is and the old kinematic joint is rebuilt (frames from the command) with no jump. Only with the head free,
    /// locked or on its spring: a head driven by a shaft or a servo signal takes the stem back to the servo behaviour (logged).</summary>
    internal partial class Joint
    {
        public bool armFree, spinLock, spinRigid, startOn, startReleased; public float startRad, startDeg;   // 0.42.2: start angle (Wrench)
        public int armFreeAxes, armFreeSpin = -9, armMode1, armMode2; public float armLock1, armLock2, tBearingCfg = 9f;
        public float armNoSig1, armNoSig2, armFreeKey = float.NaN; public bool armSigNow1, armSigNow2, armFreeLogged, armFreeRefused;
        public float3 armStemB; public bool armOwnJ2, armOwnJ3;
    }

    internal static partial class JointSystem
    {
        public const int AxisAuto = 0, AxisServo = 1, AxisFree = 2, AxisLocked = 3;
        /// <summary>[Bearing] arm_free_delay: seconds with nothing on a lean input before an AUTO axis goes free.</summary>
        public static float ArmFreeDelay = 0.3f;

        /// <summary>Once a second per bearing: its stored advanced settings (Wrench).</summary>
        static void BearingCfg(EntityManager em, Joint j, float dt)
        {
            j.tBearingCfg += dt; if (j.tBearingCfg < 1f) return; j.tBearingCfg = 0f;
            try
            {
                j.spinLock = Knobs.StoredValue(em, j.block, "spinlock", out var v) && v >= 0.5f;
                j.spinRigid = j.spinLock && v >= 1.5f;   // 0.42.4 (2Cent: "disabled COMPLETELY rather than just having its rotation locked"): Rigid = a fixed joint, no servo
                // 0.42.2 (2Cent: "set an initial angle so that at startup the bearing rotates to this position and holds it until a signal is sent")
                j.startOn = !j.spin && Knobs.StoredValue(em, j.block, "starton", out v) && v >= 0.5f;
                j.startDeg = Knobs.StoredOr(em, j.block, "startdeg", 0f);
                // 0.40.0: the input switch left the model: the Wrench's "inp" picks the bottom / side input
                if (Ecs.IsNull(Knobs.FindInSwitch(em, j.block))) JointInputs.Apply(em, j.block, j.name, Knobs.StoredOr(em, j.block, "inp", 0f) >= 0.5f);
                if (!j.arm) return;
                j.armMode1 = Knobs.StoredValue(em, j.block, "arm1mode", out v) ? (int)Math.Round(v) : AxisAuto;
                j.armMode2 = Knobs.StoredValue(em, j.block, "arm2mode", out v) ? (int)Math.Round(v) : AxisAuto;
                j.armLock1 = Knobs.StoredValue(em, j.block, "arm1lock", out v) ? v * 0.017453292f : 0f;
                j.armLock2 = Knobs.StoredValue(em, j.block, "arm2lock", out v) ? v * 0.017453292f : 0f;
            }
            catch (Exception) { }
        }

        /// <summary>ArmFrame, per lean axis: true = this axis is free now. `has` = the input reads a signal this frame. Locked/servo goals are
        /// set by the caller through `goal` (NaN = keep the caller's).</summary>
        static bool ArmAxisFree(Joint j, int mode, bool has, ref float noSig, float dt)
        {
            if (has) noSig = 0f; else noSig += dt;
            if (mode == AxisFree) return true;
            if (mode != AxisAuto) return false;
            return !has && noSig >= ArmFreeDelay;
        }

        /// <summary>The head's turn as the free joint sees it (from the bearing's mode of the last frame): 0 free, 1 locked, 2 spring, -1 driven.</summary>
        static int ArmSpinKind(Joint j, int mode, string origin)
        {
            if (mode == 0 || mode == -1) return 0;
            if (mode == 2 && origin != null && origin.StartsWith("spin locked", StringComparison.Ordinal)) return 1;
            if (mode == 3 && origin != null && origin.StartsWith("spin rigid", StringComparison.Ordinal)) return 1;   // 0.42.4: the free stem holds the head with a hard twist
            if (mode == 2 && origin != null && origin.StartsWith("spring:", StringComparison.Ordinal)) return 2;
            return -1;
        }

        /// <summary>ArmFrame, after the goals: enters / updates / leaves the free stem.</summary>
        static void ArmFreeUpdate(EntityManager em, Joint j, int axes, float dt)
        {
            bool can = axes != 0 && j.state == 2 && j.tStart <= 0f && j.tPullT < 0f && !j.rail && !Ecs.IsNull(j.joint) && Ecs.Alive(em, j.joint) && Ecs.Has(em, j.joint, Ecs.tiJoint);
            int spin = j.armFree ? j.armFreeSpin : ArmSpinKind(j, j.mode, j.modeOrigin);
            if (can && spin < 0)
            {
                if (!j.armFreeRefused) { j.armFreeRefused = true; ModLog.Info(j.name + " " + j.block.Index + ": the stem stays a servo — the head is driven (" + j.modeOrigin + "); free lean needs the head free, locked or on its spring"); }
                can = false;
            }
            else if (spin >= 0) j.armFreeRefused = false;
            if (!can) { if (j.armFree) ArmFreeExit(em, j, axes == 0 ? "a signal on the lean input" : "the head is driven"); return; }
            if (!j.armFree)
            {
                j.armFree = true; j.armFreeSpin = spin; j.armFreeKey = float.NaN;
                j.armStemB = Ecs.Norm(j.fb.Axis);
            }
            j.armFreeAxes = axes;
            ArmMeasure(em, j, out float m1, out float m2);
            if ((axes & 1) != 0) { j.armCmd = j.armGoal = m1; j.armVel = 0f; }
            if ((axes & 2) != 0) { j.arm2Cmd = j.arm2Goal = m2; j.arm2Vel = 0f; }
            ArmLimits(j, out float max1, out float min1); Arm2Limits(j, out float max2, out float min2);
            float key = axes * 1000f + j.armFreeSpin * 100f + max1 * 7f + min1 * 11f + (j.arm3 ? max2 * 13f + min2 * 17f : 0f) + j.springHz * 3f
                        + ((axes & 1) == 0 ? (float)Math.Round(j.armCmd * 573f) * 0.37f : 0f) + ((axes & 2) == 0 && j.arm3 ? (float)Math.Round(j.arm2Cmd * 573f) * 0.53f : 0f);
            if (key != j.armFreeKey) { j.armFreeKey = key; ArmFreeWrite(em, j); }
        }

        /// <summary>The stem's angles now, from the two parts' poses (block space: a1 = asin(z), a2 = atan2(x, y), ClientView's rule).</summary>
        static void ArmMeasure(EntityManager em, Joint j, out float a1, out float a2)
        {
            a1 = j.armCmd; a2 = j.arm2Cmd;
            try
            {
                Ecs.Pose(em, j.block, out _, out var qb);
                var s = Ecs.Rot(Ecs.Inv(qb), Ecs.Rot(Ecs.LT(em, j.partB).Rotation, j.armStemB));
                float l = Ecs.Len(s); if (l < 1e-6f) return; s = Ecs.Div(s, l);
                a1 = (float)Math.Asin(Math.Max(-1f, Math.Min(1f, s.z)));
                a2 = j.arm3 ? (float)Math.Atan2(s.x, s.y) : 0f;
            }
            catch (Exception) { }
        }

        /// <summary>v turned by the smallest rotation that takes a to b (all unit vectors).</summary>
        static float3 Swing(float3 a, float3 b, float3 v)
        {
            var k = Ecs.Cross(a, b); float s = Ecs.Len(k), c = Ecs.Dot(a, b);
            if (s < 1e-6f) return v;
            k = Ecs.Div(k, s);
            var kv = Ecs.Cross(k, v);
            return Ecs.Add(Ecs.Add(Ecs.Mul(v, c), Ecs.Mul(kv, s)), Ecs.Mul(k, Ecs.Dot(k, v) * (1f - c)));
        }
        static float3 AnyPerp(float3 a) { var t = Math.Abs(a.y) < 0.9f ? Ecs.UY : Ecs.UX; return Ecs.Norm(Ecs.Cross(a, t)); }
        static float AngleOf(float3 a, float3 b) => (float)Math.Acos(Math.Max(-1f, Math.Min(1f, Ecs.Dot(Ecs.Norm(a), Ecs.Norm(b)))));

        /// <summary>Frames for an angular constraint between direction `aW` (fixed in part A) and the stem (fixed in part B), both at the pivot.
        /// Frame B's perpendicular is frame A's carried by the swing from aW to the stem now, so a twist about axis 0 reads 0 at this moment.</summary>
        static void PairFrames(EntityManager em, Joint j, float3 pivW, float3 aW, float3 sW, out BodyFrame fa, out BodyFrame fb)
        {
            aW = Ecs.Norm(aW); sW = Ecs.Norm(sW);
            var pa = AnyPerp(aW);
            var pb = Swing(aW, sW, pa); pb = Ecs.Norm(Ecs.Sub(pb, Ecs.Mul(sW, Ecs.Dot(pb, sW))));
            fa = Ecs.Frame(em, j.partA, pivW, aW, pa);
            fb = Ecs.Frame(em, j.partB, pivW, sW, pb);
        }

        static Constraint hardBall; static bool hardOk;
        static void Hard()
        {
            if (hardOk) return;
            var bs = PhysicsJoint.CreateBallAndSocket(new float3(), new float3());
            hardBall = bs.m_Constraints.A; hardOk = true;
        }
        static Constraint ConeC(float min, float max, float hz = 0f)
        {
            Hard();
            float f = hz > 0f ? hz : hardBall.SpringFrequency, d = hz > 0f ? SpringDamping : hardBall.DampingRatio;
            return Constraint.Cone(0, new Unity.Physics.Math.FloatRange { Min = min, Max = max }, f, d);
        }
        static Constraint TwistC(float hz = 0f)
        {
            Hard();
            float f = hz > 0f ? hz : hardBall.SpringFrequency, d = hz > 0f ? SpringDamping : hardBall.DampingRatio;
            return Constraint.Twist(0, new Unity.Physics.Math.FloatRange { Min = 0f, Max = 0f }, f, d);
        }

        /// <summary>Writes the free stem's three joints (see the summary) from the poses now.</summary>
        static unsafe void ArmFreeWrite(EntityManager em, Joint j)
        {
            try
            {
                Ecs.Pose(em, j.block, out var posBlk, out var qb);
                float pivY = (j.arm3 ? Arm3PivotY : ArmPivotY) * j.scale;
                var pivW = Ecs.Add(posBlk, Ecs.Mul(Ecs.Rot(qb, Ecs.UY), pivY));
                var sW = Ecs.Norm(Ecs.Rot(Ecs.LT(em, j.partB).Rotation, j.armStemB));
                ArmLimits(j, out float max1, out float min1); Arm2Limits(j, out float max2, out float min2);
                if (!j.arm3) { max2 = min2 = 0f; }
                bool f1 = (j.armFreeAxes & 1) != 0, f2 = j.arm3 && (j.armFreeAxes & 2) != 0;
                float mid1 = (max1 - min1) * 0.5f, h1 = (max1 + min1) * 0.5f, mid2 = (max2 - min2) * 0.5f, h2 = (max2 + min2) * 0.5f;
                float a1 = j.armCmd, a2 = j.arm3 ? j.arm2Cmd : 0f;
                float3 Dir(float x1, float x2) => Ecs.Rot(qb, Ecs.Rot(ArmLean(x1, x2), Ecs.UY));
                float3 c; float hw; float3 n = new float3(); float theta = 0f; bool path = false;
                if (f1 && f2)
                {
                    c = Dir(mid1, mid2);
                    hw = Math.Max(Math.Max(AngleOf(c, Dir(max1, mid2)), AngleOf(c, Dir(-min1, mid2))), Math.Max(AngleOf(c, Dir(mid1, max2)), AngleOf(c, Dir(mid1, -min2))));
                }
                else if (f1)
                {
                    c = Dir(mid1, a2); hw = h1;
                    n = Ecs.Rot(qb, Ecs.Rot(ArmLean(0f, a2), Ecs.UX)); theta = 1.5707964f; path = true;
                }
                else
                {
                    c = Dir(a1, mid2); hw = AngleOf(c, Dir(a1, mid2 + h2));
                    n = Ecs.Rot(qb, Ecs.UZ); theta = AngleOf(n, Dir(a1, 0f)); path = true;
                }
                // main: ball at the pivot + the range's cone + the head's turn
                PairFrames(em, j, pivW, c, sW, out var fa, out var fb);
                var main = PhysicsJoint.CreateBallAndSocket(fa.Position, fb.Position);
                main.m_BodyAFromJoint = fa; main.m_BodyBFromJoint = fb;
                var cs = main.m_Constraints;
                cs.B = ConeC(0f, Math.Max(0.001f, hw));
                if (j.armFreeSpin == 1) { cs.C = TwistC(); cs.Length = 3; }
                else if (j.armFreeSpin == 2) { cs.C = TwistC(EffHz(j)); cs.Length = 3; }
                else cs.Length = 2;
                main.m_Constraints = cs;
                PutJoint(em, j.joint, main);
                // joint2: the stem's path when only one lean is free
                PhysicsJoint p2;
                if (path)
                {
                    PairFrames(em, j, pivW, n, sW, out var fa2, out var fb2);
                    p2 = PhysicsJoint.CreateBallAndSocket(fa2.Position, fb2.Position);
                    p2.m_BodyAFromJoint = fa2; p2.m_BodyBFromJoint = fb2;
                    var c2 = p2.m_Constraints; c2.A = ConeC(theta, theta); c2.Length = 1; p2.m_Constraints = c2;
                }
                else p2 = EmptyJoint();
                j.joint2 = PutOrMake(em, j, j.joint2, p2, ref j.armOwnJ2);
                // joint3: the SPRING back to the rest
                PhysicsJoint p3;
                if (j.springHz > 0f)
                {
                    float r1 = f1 ? Math.Max(-min1, Math.Min(max1, 0f)) : a1, r2 = f2 ? Math.Max(-min2, Math.Min(max2, 0f)) : a2;
                    PairFrames(em, j, pivW, Dir(r1, r2), sW, out var fa3, out var fb3);
                    p3 = PhysicsJoint.CreateBallAndSocket(fa3.Position, fb3.Position);
                    p3.m_BodyAFromJoint = fa3; p3.m_BodyBFromJoint = fb3;
                    var c3 = p3.m_Constraints; c3.A = ConeC(0f, 0f, EffHz(j)); c3.Length = 1; p3.m_Constraints = c3;
                }
                else p3 = EmptyJoint();
                j.joint3 = PutOrMake(em, j, j.joint3, p3, ref j.armOwnJ3);
                if (!j.armFreeLogged || DetailedLog)
                {
                    j.armFreeLogged = true;
                    ModLog.Info(j.name + " " + j.block.Index + ": stem FREE — " + (f1 && f2 ? "both leans" : f1 ? (j.arm3 ? "forward/back lean (sideways held at " + (a2 * 57.29578f).ToString("F0") + ")" : "lean") : "sideways lean (forward held at " + (a1 * 57.29578f).ToString("F0") + ")")
                        + " within +" + (max1 * 57.29578f).ToString("F0") + "/-" + (min1 * 57.29578f).ToString("F0") + (j.arm3 ? ", +" + (max2 * 57.29578f).ToString("F0") + "/-" + (min2 * 57.29578f).ToString("F0") : "") + " degrees (cone "
                        + (hw * 57.29578f).ToString("F0") + "), head " + (j.armFreeSpin == 1 ? "locked" : j.armFreeSpin == 2 ? "on its spring" : "free") + (j.springHz > 0f ? ", spring " + j.springHz.ToString("F1") + " Hz to the rest" : ""));
                }
            }
            catch (Exception ex) { if (j.warnings++ < 5) ModLog.Warn(j.name + " " + j.block.Index + ": free stem: " + ex.Message); }
        }

        static PhysicsJoint EmptyJoint()
        {
            var e = PhysicsJoint.CreateBallAndSocket(new float3(), new float3());
            var c = e.m_Constraints; c.Length = 0; e.m_Constraints = c;
            return e;
        }
        static unsafe void PutJoint(EntityManager em, Entity e, PhysicsJoint v)
        {
            if (Ecs.IsNull(e) || !Ecs.Alive(em, e) || !Ecs.HasC(em, e, Ecs.tiJoint)) return;
            var pj = (PhysicsJoint*)em.GetComponentDataRawRW(e, Ecs.tiJoint); if (pj == null) return;
            int ver = pj->m_Version; v.m_Version = (byte)(ver + 1); *pj = v;
        }
        /// <summary>Writes into the bearing's extra joint, or makes one (no extra support configured) — kept in joint2/joint3 so every
        /// clean-up of the bearing removes it.</summary>
        static unsafe Entity PutOrMake(EntityManager em, Joint j, Entity e, PhysicsJoint v, ref bool own)
        {
            if (!Ecs.IsNull(e) && Ecs.Alive(em, e) && Ecs.HasC(em, e, Ecs.tiJoint)) { PutJoint(em, e, v); return e; }
            var pair = new PhysicsConstrainedBodyPair(); pair.Entities = new EntityPair { EntityA = j.partA, EntityB = j.partB }; pair.EnableCollision = 0;
            var kinds = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ComponentType>(3);
            kinds[0] = ComponentType.ReadWrite(Ecs.tiPar); kinds[1] = ComponentType.ReadWrite(Ecs.tiJoint); kinds[2] = ComponentType.ReadWrite(Ecs.tiPWI);
            var n = Ecs.Create(em, kinds);
            *(PhysicsConstrainedBodyPair*)em.GetComponentDataRawRW(n, Ecs.tiPar) = pair;
            *(PhysicsJoint*)em.GetComponentDataRawRW(n, Ecs.tiJoint) = v;
            own = true;
            return n;
        }

        /// <summary>Back to the kinematic stem: the command starts where the stem is, the supports go back on its axis, and the bearing's
        /// joint is rebuilt in its own mode on this same frame.</summary>
        static void ArmFreeExit(EntityManager em, Joint j, string why)
        {
            if (!j.armFree) return;
            try
            {
                ArmMeasure(em, j, out float m1, out float m2);
                ArmLimits(j, out float max1, out float min1); Arm2Limits(j, out float max2, out float min2);
                j.armCmd = Math.Max(-min1, Math.Min(max1, m1)); j.armVel = 0f;
                if (j.arm3) { j.arm2Cmd = Math.Max(-min2, Math.Min(max2, m2)); j.arm2Vel = 0f; }
                j.armFree = false; j.armFreeKey = float.NaN; j.armFreeSpin = -9;
                if (j.apB != null && BearingSupport > 0f && !j.armOwnJ2 && !j.armOwnJ3) ArmWriteFrame(em, j);
                else
                {
                    ArmWriteFrame(em, j);
                    var none = EmptyJoint();
                    if (j.armOwnJ2) PutJoint(em, j.joint2, none);
                    if (j.armOwnJ3) PutJoint(em, j.joint3, none);
                }
                j.mode = -1; j.impulseMode = -1f;
                ModLog.Info(j.name + " " + j.block.Index + ": stem back to the servo (" + why + ") at " + (j.armCmd * 57.29578f).ToString("F0") + (j.arm3 ? " / " + (j.arm2Cmd * 57.29578f).ToString("F0") : "") + " degrees");
            }
            catch (Exception ex) { j.armFree = false; j.mode = -1; if (j.warnings++ < 5) ModLog.Warn(j.name + " " + j.block.Index + ": leaving the free stem: " + ex.Message); }
        }

        /// <summary>ActiveBearing, after the head's mode is decided: while the stem is free the free joint stays (the head's turn only changes
        /// its third constraint). true = handled, the caller stops here.</summary>
        static bool ArmFreeHold(EntityManager em, Joint j, int mode, float impulse, string origin)
        {
            if (!j.armFree) return false;
            int spin = ArmSpinKind(j, mode, origin);
            if (spin < 0) { ArmFreeExit(em, j, "the head is driven: " + origin); return false; }
            if (spin != j.armFreeSpin) { j.armFreeSpin = spin; j.armFreeKey = float.NaN; ArmFreeWrite(em, j); }
            if (mode != j.mode || origin != j.modeOrigin) ModLog.Info(j.name + " " + j.block.Index + ": head " + (spin == 1 ? "locked" : spin == 2 ? "on its spring" : "free") + " with the stem free (" + origin + ")");
            j.mode = mode; j.impulseMode = impulse; j.modeOrigin = origin; j.target = 0f; j.currentTarget = 0f;
            return true;
        }
    }
}
