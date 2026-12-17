using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.36.0 — ARM BEARING, SC_BearingArm (Andre: "a new bearing, with the 'head' coming out to the sides, like a T, with one or two
    /// knobs so it comes out the way I want and changes during the simulation ... it is basically two bearings in one, only with a moving
    /// stem at a set angle ... and a data input to walk between the limits of this second angle, without mixing with the ports there
    /// already are"). His form: the stem stands upright in the garage (signal 0), +1 leans it to its MAX knob and -1 to its MIN knob
    /// (0..90 degrees each), towards the block's front (+Z) and back; 4x4x4; the bearing's pass-through ports; everything a bearing
    /// accepts on the head (free, motor, servo); normal + mirrored.
    ///
    /// It IS a Bearing for the whole mod (Kind.Bearing, name "SC_Bearing…": same base, ports, knobs, shaft, pass-through, LED), with one
    /// thing more: the point and the axis its head turns about — side A of the joint, which for a bearing is the top face and +Y — are
    /// turned by the arm's angle about the pivot (the block's X axis at y ArmPivotY). Fits() gives the turned side A, so everything that
    /// reads it (the joint's frame, the measured angle, the alignment, the lock) follows. When the arm's command moves (in the physics tick,
    /// with the servo's speed and the same gentle start and stop) the joint's frame A is recomputed and written into the physics joint
    /// that is there, whatever it is at that moment — weld at the servo's angle, hinge, motor or lock — and the part on the head is carried
    /// along. Nothing else of the joint is rebuilt.
    /// Ports: the arm's two are the FIRST of the prefab's list (0 input, 1 angle output); the Bearing's own keep their places counted from
    /// the end. Knobs: the arm's MAX and MIN on the +X cheek, found by position. Drawing: the two extras at the pivot ("Arm", "ArmPaint")
    /// turn about X by the commanded angle on the host, and on a client by what the top block's pose says (ClientView).</summary>
    internal partial class Joint
    {
        public bool arm;
        public float armCmd, armVel, armGoal; public int armLogs;
        public Entity armIn, armOut, armA, armB; public bool armPortsOk;
        public float tArmFind = 9f, armDrawn = float.NaN, armLastOut = float.NaN, armRadius, cArm; public long armRadiusPart = -1; public bool cArmOk;
    }

    internal static partial class JointSystem
    {
        public const float ArmPivotY = 0f;   // models_v2.ARM_PIVOT_Y (0.37.1: the block's centre; was 0.06 and the load cut 6 cm into the base's column at 90 degrees)
        const float ArmVisY = 0.004f;   // models_v2.ARM_VIS_Y: where the two arm renderers sit (how they are told from the body)
        /// <summary>The arm's two ports come first in the prefab's list.</summary>
        public static int ArmPorts(string name) => name != null && name.StartsWith("SC_BearingArm") ? 2 : 0;
        static bool armHashOk; static ulong hashArm, hashArmM;
        public static bool IsArmBlock(EntityManager em, Entity block)
        {
            try
            {
                if (!armHashOk) { hashArm = Ecs.HashPrefab("SC_BearingArm"); hashArmM = Ecs.HashPrefab("SC_BearingArm M"); armHashOk = true; }
                ulong h = Ecs.Prefab(em, block); return h == hashArm || h == hashArmM;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Fits(): side A of an Arm Bearing — the head's face and the axis it turns about, leaned by the arm's command.</summary>
        static void ArmSideA(Joint j, float3 posA, quaternion rotA, ref float3 pA, ref float3 eA)
        {
            float c = (float)Math.Cos(j.armCmd), s = (float)Math.Sin(j.armCmd);
            var up = Ecs.Rot(rotA, Ecs.UY); var fw = Ecs.Rot(rotA, Ecs.UZ);
            var piv = Ecs.Add(posA, Ecs.Mul(up, ArmPivotY * j.scale));
            eA = Ecs.Add(Ecs.Mul(up, c), Ecs.Mul(fw, s));
            pA = Ecs.Add(piv, Ecs.Mul(eA, j.middle - ArmPivotY * j.scale));
        }

        // ---------------------------------------------------------------- knobs (garage and flight), by block
        sealed class ArmKnobs { public Entity block, kMax, kMin; public float tKnobs = 9f, maxDeg = 45f, minDeg = 45f; public int hMax = int.MinValue, hMin = int.MinValue; public Entity visA, visB; public float tFind = 9f; }
        static readonly Dictionary<long, ArmKnobs> armBlocks = new Dictionary<long, ArmKnobs>();
        static readonly float3[] ArmKnobActs = { new float3 { x = 0.244f, y = 0.0625f, z = 0.0625f }, new float3 { x = 0.244f, y = 0.0625f, z = -0.0625f } };   // models_v2: KnobArmMax, KnobArmMin
        internal static void ArmTrack(Entity block)
        {
            long k = Ecs.K(block);
            if (armBlocks.TryGetValue(k, out var a) && a.block.Version == block.Version) return;
            if (armBlocks.Count > 4096) armBlocks.Clear();
            armBlocks[k] = new ArmKnobs { block = block };
        }
        static void ArmForget() { armBlocks.Clear(); }
        static float ArmDegOf(float v) => (float)Math.Round(90f * Math.Max(0f, Math.Min(1f, v)));

        /// <summary>Every frame: the arm knobs of every Arm Bearing seen (their values, kept by block id, and their hints), and in the garage
        /// the arm drawn upright.</summary>
        static void ArmStep(EntityManager em, float dt)
        {
            if (armBlocks.Count == 0 || !PrepareActs()) return;
            List<long> dead = null;
            foreach (var kv in armBlocks)
            {
                var a = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, a.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                    a.tKnobs += dt;
                    if (a.tKnobs >= 3f || (Ecs.IsNull(a.kMax) && a.tKnobs >= 0.5f) || (a.tKnobs >= 0.1f && Knobs.FocusUnknownOn(a.block, a.kMax, a.kMin)))
                    { a.tKnobs = 0f; var f = FindActs(em, a.block, ArmKnobActs); a.kMax = f[0]; a.kMin = f[1]; }
                    float v = ActValue(em, a.kMax); if (!float.IsNaN(v)) a.maxDeg = ArmDegOf(Knobs.Persist(em, a.kMax, a.block, v, "armmax"));
                    v = ActValue(em, a.kMin); if (!float.IsNaN(v)) a.minDeg = ArmDegOf(Knobs.Persist(em, a.kMin, a.block, v, "armmin"));
                    if ((int)a.maxDeg != a.hMax && !Ecs.IsNull(a.kMax)) { a.hMax = (int)a.maxDeg; Knobs.Hint(em, a.kMax, LocText("SC_BearingArm_KnobArmMax", "Arm max: +{0}°").Replace("{0}", a.hMax.ToString())); }
                    if ((int)a.minDeg != a.hMin && !Ecs.IsNull(a.kMin)) { a.hMin = (int)a.minDeg; Knobs.Hint(em, a.kMin, LocText("SC_BearingArm_KnobArmMin", "Arm min: -{0}°").Replace("{0}", a.hMin.ToString())); }
                    // garage: the arm at rest (a rewind or a recall leaves it where the flight had it)
                    if (!Ecs.IsPart(em, Ecs.Parent(em, a.block)))
                    {
                        a.tFind += dt;
                        if ((Ecs.IsNull(a.visA) || !Ecs.Alive(em, a.visA)) && a.tFind >= 1f) { a.tFind = 0f; ArmFindVisual(em, a.block, out a.visA, out a.visB); }
                        ArmPut(em, a.visA, 0f); ArmPut(em, a.visB, 0f);
                    }
                }
                catch (Exception ex) { WarnLimited("arm bearing " + a.block.Index + ": knobs: " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) armBlocks.Remove(k);
        }
        static bool ArmLimits(Joint j, out float maxRad, out float minRad)
        {
            maxRad = minRad = 45f * 0.017453292f;
            if (!armBlocks.TryGetValue(Ecs.K(j.block), out var a)) { ArmTrack(j.block); return false; }
            maxRad = a.maxDeg * 0.017453292f; minRad = a.minDeg * 0.017453292f; return true;
        }

        // ---------------------------------------------------------------- drawing
        static void ArmFindVisual(EntityManager em, Entity block, out Entity a, out Entity b)
        {
            a = Entity.Null; b = Entity.Null;
            foreach (var f in Ecs.Children(em, block))
            {
                if (!Ecs.HasC(em, f, Ecs.tiLT) || Ecs.HasC(em, f, Ecs.tiPort)) continue;
                var p = Ecs.LT(em, f).Position;
                if (Math.Abs(p.x) > 1.5e-3f || Math.Abs(p.z) > 1.5e-3f || Math.Abs(p.y - (ArmPivotY + ArmVisY)) > 1.5e-3f) continue;
                if (Ecs.IsNull(a)) a = f; else if (Ecs.IsNull(b)) b = f;
            }
        }
        static unsafe void ArmPut(EntityManager em, Entity e, float ang)
        {
            if (Ecs.IsNull(e) || !Ecs.Alive(em, e) || !Ecs.HasC(em, e, Ecs.tiLT)) return;
            var lt = (LocalTransform*)Ecs.RO(em, e, Ecs.tiLT); if (lt == null) return;
            var q = new quaternion { value = new float4 { x = (float)Math.Sin(ang * 0.5f), y = 0f, z = 0f, w = (float)Math.Cos(ang * 0.5f) } };
            var cur = lt->Rotation.value;
            if (Math.Abs(cur.x - q.value.x) < 1e-5f && Math.Abs(cur.w - q.value.w) < 1e-5f && Math.Abs(cur.y) < 1e-5f && Math.Abs(cur.z) < 1e-5f) return;
            var w = (LocalTransform*)em.GetComponentDataRawRW(e, Ecs.tiLT);
            if (w != null) { w->Rotation = q; w->Position = new float3 { x = 0f, y = ArmPivotY + ArmVisY, z = 0f }; }
        }
        /// <summary>Every frame of a launched Arm Bearing (host: the command; client: what the top block's pose says).</summary>
        static void ArmVisual(EntityManager em, Joint j, float dt, float ang)
        {
            j.tArmFind += dt;
            if ((Ecs.IsNull(j.armA) || !Ecs.Alive(em, j.armA)) && j.tArmFind >= 1f)
            {
                j.tArmFind = 0f; ArmFindVisual(em, j.block, out j.armA, out j.armB); j.armDrawn = float.NaN;
                if (j.armLogs++ < 2) ModLog.Info(j.name + " " + j.block.Index + ": arm renderers " + (Ecs.IsNull(j.armA) || Ecs.IsNull(j.armB) ? "NOT found (old bundle?)" : "found"));
            }
            if (!float.IsNaN(j.armDrawn) && Math.Abs(ang - j.armDrawn) < 0.002f) return;
            j.armDrawn = ang; ArmPut(em, j.armA, ang); ArmPut(em, j.armB, ang);
        }

        // ---------------------------------------------------------------- the arm's own input and output (every frame, host)
        /// <summary>ActiveBearing: reads the arm's input into its goal and writes its angle output. The command itself moves in the tick.</summary>
        static void ArmFrame(EntityManager em, Joint j, float dt)
        {
            if (!j.armPortsOk)
            {
                var ps = Ecs.Ports(em, j.block);
                if (ps != null && ps.Length >= 2)
                {
                    j.armPortsOk = true; j.armIn = ps[0]; j.armOut = ps[1];
                    if (!Ecs.Port(em, j.armOut, out var ko, out _, out _) || ko != Ecs.PortOutput) { j.armOut = Entity.Null; ModLog.Warn(j.name + " " + j.block.Index + ": the arm's ports are not the first two of this bundle's prefab — rebuild the bundle in the Modkit"); }
                }
            }
            ArmLimits(j, out float maxR, out float minR);
            float sig = 0f; string from = "";
            if (!Ecs.IsNull(j.armIn) && Ecs.ReadInput(em, j.armIn, out var v, out _, out var trail)) { sig = Math.Max(-1f, Math.Min(1f, v)); from = trail; }
            float goal = sig >= 0f ? sig * maxR : sig * minR;
            if (Math.Abs(goal - j.armGoal) > 1e-4f)
            {
                if (DetailedLog && j.armLogs < 12 && Math.Abs(goal - j.armGoal) > 0.05f) { j.armLogs++; ModLog.Info(j.name + " " + j.block.Index + ": arm signal " + sig.ToString("F2") + " -> " + (goal * 57.29578f).ToString("F0") + " degrees (max +" + (maxR * 57.29578f).ToString("F0") + ", min -" + (minR * 57.29578f).ToString("F0") + ")" + from); }
                j.armGoal = goal;
            }
            // output: degrees with the angle switch on, else -1..1 over the knob of the side it is on
            if (!Ecs.IsNull(j.armOut))
            {
                bool degrees = Knobs.SwitchOn(em, j.swAng);
                float o = degrees ? j.armCmd * 57.29578f : (j.armCmd >= 0f ? (maxR > 1e-3f ? j.armCmd / maxR : 0f) : (minR > 1e-3f ? j.armCmd / minR : 0f));
                if (!degrees) o = Math.Max(-1f, Math.Min(1f, o));
                if (float.IsNaN(j.armLastOut) || Math.Abs(o - j.armLastOut) >= 1e-4f) { j.armLastOut = o; Ecs.WritePort(em, j.armOut, o); }
            }
            ArmVisual(em, j, dt, j.armCmd);
        }
        static bool ArmMoving(Joint j) => j.arm && (j.armVel != 0f || Math.Abs(j.armGoal - j.armCmd) > 1e-5f);

        /// <summary>Largest distance from the pivot to a block of the part on the head (for the tip speed limit).</summary>
        static float ArmRadius(EntityManager em, Joint j)
        {
            long kp = Ecs.K(j.partB);
            if (j.armRadiusPart == kp) return j.armRadius;
            j.armRadiusPart = kp; j.armRadius = 0f;
            try
            {
                Ecs.Pose(em, j.block, out var pos, out var rot);
                var piv = Ecs.Add(pos, Ecs.Mul(Ecs.Rot(rot, Ecs.UY), ArmPivotY * j.scale));
                foreach (var b in Ecs.Children(em, j.partB)) { float d = Ecs.Len(Ecs.Sub(Ecs.Position(em, b), piv)); if (d > j.armRadius) j.armRadius = d; }
            }
            catch (Exception) { }
            return j.armRadius;
        }

        /// <summary>Physics tick (host), before the servo's own step: the arm's command walks to its goal — the servo's speed, limited at the
        /// tip like the servo's, starting and stopping with limited acceleration — and frame A of the physics joint follows it.</summary>
        internal static unsafe void ArmInTick(EntityManager em)
        {
            if (allJoints.Count == 0) return;
            const float dt = 1f / 60f;
            foreach (var j in allJoints.Values)
            {
                if (!j.arm || j.state != 2 || j.tStart > 0f || !ArmMoving(j)) continue;
                try
                {
                    if (Ecs.IsNull(j.joint) || !Ecs.Alive(em, j.joint) || !Ecs.Has(em, j.joint, Ecs.tiJoint) || j.rail) continue;
                    float vMax = SpeedOf(j), accel = vMax * 4f; float radius = ArmRadius(em, j);
                    if (ServoTipSpeed > 0f && radius > 0.5f) { vMax = Math.Min(vMax, ServoTipSpeed / radius); accel = Math.Min(accel, 2f * ServoTipSpeed / radius); }
                    float missing = j.armGoal - j.armCmd, dvMax = accel * dt;
                    float vProfile = Math.Sign(missing) * Math.Min(vMax, accel * ((float)Math.Sqrt(dt * dt + 2f * Math.Abs(missing) / accel) - dt));
                    if (j.armVel * vProfile > 0f && Math.Abs(vProfile) < Math.Abs(j.armVel)) j.armVel = vProfile;
                    else { float dv = vProfile - j.armVel; j.armVel += dv > dvMax ? dvMax : dv < -dvMax ? -dvMax : dv; }
                    float cmd = j.armCmd + j.armVel * dt;
                    if (missing != 0f && (j.armGoal - cmd) * missing <= 0f) { cmd = j.armGoal; j.armVel = 0f; }
                    if (Math.Abs(cmd - j.armCmd) < 1e-6f) { if (Math.Abs(missing) < 1e-5f) { j.armCmd = j.armGoal; j.armVel = 0f; } continue; }
                    j.armCmd = cmd;
                    ArmWriteFrame(em, j);
                }
                catch (Exception ex) { if (j.warnings++ < 5) ModLog.Warn(j.name + " " + j.block.Index + ": arm in the tick: " + ex.Message); }
            }
        }
        /// <summary>The arm moved: frame A again (from Fits, which leans it), into j.fa and into the physics joint as it is now.</summary>
        static unsafe void ArmWriteFrame(EntityManager em, Joint j)
        {
            Fits(em, j, out var pA, out var eA, out var qA, out _, out _, out _);
            j.fa = Ecs.Frame(em, j.partA, pA, eA, qA);
            var pj = (PhysicsJoint*)em.GetComponentDataRawRW(j.joint, Ecs.tiJoint); if (pj == null) return;
            var fr = j.fa;
            // the rigid servo's weld carries the servo's angle in frame A (ServoAdvance): keep it
            if (j.mode == 2 && Rigid && j.angCmdOk) fr = new BodyFrame { Axis = j.fa.Axis, Position = j.fa.Position, PerpendicularAxis = Ecs.Rot(quaternion.AxisAngle(j.fa.Axis, j.angCmd), j.fa.PerpendicularAxis) };
            pj->m_BodyAFromJoint = fr; pj->m_Version++;
            // 0.36.1 (Andre's first flight: "the block on the tip of the joint is not in the right place" — the head leaned and what was glued
            // on it stayed upright): a bearing also has two support points on its axis, one metre each side of the face ([Bearing]
            // extra_support, joint2 / joint3), and those were still on the upright axis, holding the piece there. They go with the arm.
            if (j.apB != null && BearingSupport > 0f)
            {
                var ex = new[] { j.joint2, j.joint3 }; int i = 0;
                foreach (var sd in new[] { 1f, -1f })
                {
                    if (i >= j.apB.Length) break;
                    var a2 = Ecs.Frame(em, j.partA, Ecs.Add(pA, Ecs.Mul(eA, sd * BearingSupport * j.scale)), eA, qA).Position;
                    if (j.apA1 != null && i < j.apA1.Length) j.apA1[i] = a2;
                    var e2 = ex[i];
                    if (!Ecs.IsNull(e2) && Ecs.Alive(em, e2) && Ecs.Has(em, e2, Ecs.tiJoint))
                    {
                        var pb = (PhysicsJoint*)em.GetComponentDataRawRW(e2, Ecs.tiJoint);
                        if (pb != null) { int vb = pb->m_Version; var bs = PhysicsJoint.CreateBallAndSocket(a2, j.apB[i]); bs.m_Version = (byte)(vb + 1); *pb = bs; }
                    }
                    i++;
                }
            }
        }
    }
}
