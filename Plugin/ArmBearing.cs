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
        public bool arm, arm3;   // 0.38.20: arm3 = the Arm Bearing 3-Axis (a ball: the stem also leans to the sides)
        public float armCmd, armVel, armGoal; public int armLogs;
        public float arm2Cmd, arm2Vel, arm2Goal, arm2LastOut = float.NaN, cArm2, tBallLog, ballLogged; public int ballLogs; public Entity armIn2, armOut2;
        public Entity armIn, armOut, armA, armB; public bool armPortsOk;
        public float tArmFind = 9f, armDrawn = float.NaN, armLastOut = float.NaN, armRadius, cArm; public long armRadiusPart = -1; public bool cArmOk;
    }

    internal static partial class JointSystem
    {
        public const float ArmPivotY = 0f;   // models_v2.ARM_PIVOT_Y (0.37.1: the block's centre; was 0.06 and the load cut 6 cm into the base's column at 90 degrees)
        const float ArmVisY = 0.004f;   // models_v2.ARM_VIS_Y: where the two arm renderers sit (how they are told from the body)
        /// <summary>The arm's two ports come first in the prefab's list.</summary>
        public static int ArmPorts(string name) => name == null ? 0 : name.StartsWith("SC_BearingArm3") ? 4 : name.StartsWith("SC_BearingArm") ? 2 : 0;   // 0.38.20: the 3-Axis has 4
        static bool armHashOk; static ulong hashArm, hashArmM, hashArm3, hashArm3M, hashArmR, hashArmRM, hashArm3R, hashArm3RM;
        static void ArmHashes()
        {
            if (armHashOk) return;
            hashArm = Ecs.HashPrefab("SC_BearingArm"); hashArmM = Ecs.HashPrefab("SC_BearingArm M"); hashArm3 = Ecs.HashPrefab("SC_BearingArm3"); hashArm3M = Ecs.HashPrefab("SC_BearingArm3 M");
            hashArmR = Ecs.HashPrefab("SC_BearingArmRing"); hashArmRM = Ecs.HashPrefab("SC_BearingArmRing M"); hashArm3R = Ecs.HashPrefab("SC_BearingArm3Ring"); hashArm3RM = Ecs.HashPrefab("SC_BearingArm3Ring M");   // 0.42.4
            armHashOk = true;
        }
        public static bool IsArmBlock(EntityManager em, Entity block)
        {
            try { ArmHashes(); ulong h = Ecs.Prefab(em, block); return h == hashArm || h == hashArmM || h == hashArm3 || h == hashArm3M || h == hashArmR || h == hashArmRM || h == hashArm3R || h == hashArm3RM; }
            catch (Exception) { return false; }
        }
        public static bool IsArm3Block(EntityManager em, Entity block)
        {
            try { ArmHashes(); ulong h = Ecs.Prefab(em, block); return h == hashArm3 || h == hashArm3M || h == hashArm3R || h == hashArm3RM; }
            catch (Exception) { return false; }
        }
        /// <summary>0.38.20: the lean of the 3-Axis's stem as a rotation in the block's space: about X by a1 (towards +Z), then about Z by
        /// -a2 (towards +X). For the 2-way a2 = 0.</summary>
        internal static quaternion ArmLean(float a1, float a2)
        {
            var qx = new quaternion { value = new float4 { x = (float)Math.Sin(a1 * 0.5f), y = 0f, z = 0f, w = (float)Math.Cos(a1 * 0.5f) } };
            if (a2 == 0f) return qx;
            var qz = new quaternion { value = new float4 { x = 0f, y = 0f, z = (float)Math.Sin(-a2 * 0.5f), w = (float)Math.Cos(-a2 * 0.5f) } };
            return Ecs.QMul(qz, qx);
        }

        /// <summary>Fits(): side A of an Arm Bearing — the head's face and the axis it turns about, leaned by the arm's command.</summary>
        static void ArmSideA(Joint j, float3 posA, quaternion rotA, ref float3 pA, ref float3 eA, ref float3 qA)
        {
            var up = Ecs.Rot(rotA, Ecs.UY);
            float piv0 = j.arm3 ? Arm3PivotY : ArmPivotY;
            var piv = Ecs.Add(posA, Ecs.Mul(up, piv0 * j.scale));
            var lean = Ecs.QMul(rotA, ArmLean(j.armCmd, j.arm3 ? j.arm2Cmd : 0f));
            eA = Ecs.Rot(lean, Ecs.UY); qA = Ecs.Rot(lean, Ecs.UX);
            pA = Ecs.Add(piv, Ecs.Mul(eA, j.middle - piv0 * j.scale));
        }
        public const float Arm3PivotY = 0f;   // models_v2.ARM3_PIVOT_Y: the ball's centre

        // ---------------------------------------------------------------- knobs (garage and flight), by block
        sealed class ArmKnobs { public Entity block, kMax, kMin, k2Max, k2Min; public bool three; public float tKnobs = 9f, maxDeg = 45f, minDeg = 45f, max2Deg = 30f, min2Deg = 30f; public int hMax = int.MinValue, hMin = int.MinValue, h2Max = int.MinValue, h2Min = int.MinValue; public Entity visA, visB; public float tFind = 9f; }
        // 0.38.20: the 3-Axis — forward/back knobs on the +X face, sideways knobs on the +Z face, both in the base's upper row (models_v2.arm3_bearing)
        static readonly float3[] Arm3KnobActs = { new float3 { x = 0.244f, y = -0.0625f, z = 0.0625f }, new float3 { x = 0.244f, y = -0.0625f, z = -0.0625f },
                                                  new float3 { x = 0.0625f, y = -0.0625f, z = 0.244f }, new float3 { x = -0.0625f, y = -0.0625f, z = 0.244f } };
        public const float Arm3MaxDeg = 60f;
        static readonly Dictionary<long, ArmKnobs> armBlocks = new Dictionary<long, ArmKnobs>();
        static readonly float3[] ArmKnobActs = { new float3 { x = 0.244f, y = 0.0625f, z = 0.0625f }, new float3 { x = 0.244f, y = 0.0625f, z = -0.0625f } };   // models_v2: KnobArmMax, KnobArmMin
        internal static void ArmTrack(Entity block)
        {
            long k = Ecs.K(block);
            if (armBlocks.TryGetValue(k, out var a) && a.block.Version == block.Version) return;
            if (armBlocks.Count > 4096) armBlocks.Clear();
            var a2 = new ArmKnobs { block = block };
            try { var w = World.DefaultGameObjectInjectionWorld; if (w != null && w.IsCreated) a2.three = IsArm3Block(w.EntityManager, block); } catch (Exception) { }
            armBlocks[k] = a2;
        }
        static void ArmForget() { armBlocks.Clear(); }
        static float ArmDegOf(float v, bool three = false) => (float)Math.Round((three ? Arm3MaxDeg : 90f) * Math.Max(0f, Math.Min(1f, v)));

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
                    { a.tKnobs = 0f; var f = FindActs(em, a.block, a.three ? Arm3KnobActs : ArmKnobActs); a.kMax = f[0]; a.kMin = f[1]; if (a.three) { a.k2Max = f[2]; a.k2Min = f[3]; } }
                    // 0.40.0: a knob that left the model = the Wrench's value (same key), default 0.5 like the knob had
                    float v = ActValue(em, a.kMax); a.maxDeg = ArmDegOf(float.IsNaN(v) ? Knobs.StoredOr(em, a.block, "armmax", 0.5f) : Knobs.Persist(em, a.kMax, a.block, v, "armmax"), a.three);
                    v = ActValue(em, a.kMin); a.minDeg = ArmDegOf(float.IsNaN(v) ? Knobs.StoredOr(em, a.block, "armmin", 0.5f) : Knobs.Persist(em, a.kMin, a.block, v, "armmin"), a.three);
                    string tMax = a.three ? LocText("SC_BearingArm3_KnobArmMax", "Lean forward max: +{0}°") : LocText("SC_BearingArm_KnobArmMax", "Arm max: +{0}°");
                    string tMin = a.three ? LocText("SC_BearingArm3_KnobArmMin", "Lean back max: -{0}°") : LocText("SC_BearingArm_KnobArmMin", "Arm min: -{0}°");
                    if ((int)a.maxDeg != a.hMax && !Ecs.IsNull(a.kMax)) { a.hMax = (int)a.maxDeg; Knobs.Hint(em, a.kMax, tMax.Replace("{0}", a.hMax.ToString())); }
                    if ((int)a.minDeg != a.hMin && !Ecs.IsNull(a.kMin)) { a.hMin = (int)a.minDeg; Knobs.Hint(em, a.kMin, tMin.Replace("{0}", a.hMin.ToString())); }
                    if (a.three)
                    {
                        v = ActValue(em, a.k2Max); a.max2Deg = ArmDegOf(float.IsNaN(v) ? Knobs.StoredOr(em, a.block, "arm2max", 0.5f) : Knobs.Persist(em, a.k2Max, a.block, v, "arm2max"), true);
                        v = ActValue(em, a.k2Min); a.min2Deg = ArmDegOf(float.IsNaN(v) ? Knobs.StoredOr(em, a.block, "arm2min", 0.5f) : Knobs.Persist(em, a.k2Min, a.block, v, "arm2min"), true);
                        if ((int)a.max2Deg != a.h2Max && !Ecs.IsNull(a.k2Max)) { a.h2Max = (int)a.max2Deg; Knobs.Hint(em, a.k2Max, LocText("SC_BearingArm3_KnobArm2Max", "Lean right max: +{0}°").Replace("{0}", a.h2Max.ToString())); }
                        if ((int)a.min2Deg != a.h2Min && !Ecs.IsNull(a.k2Min)) { a.h2Min = (int)a.min2Deg; Knobs.Hint(em, a.k2Min, LocText("SC_BearingArm3_KnobArm2Min", "Lean left max: -{0}°").Replace("{0}", a.h2Min.ToString())); }
                    }
                    // garage: the arm at rest (a rewind or a recall leaves it where the flight had it)
                    if (!Ecs.IsPart(em, Ecs.Parent(em, a.block)))
                    {
                        a.tFind += dt;
                        if ((Ecs.IsNull(a.visA) || !Ecs.Alive(em, a.visA)) && a.tFind >= 1f) { a.tFind = 0f; ArmFindVisual(em, a.block, out a.visA, out a.visB); }
                        ArmPut(em, a.visA, 0f, 0f, a.three); ArmPut(em, a.visB, 0f, 0f, a.three);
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
        static bool Arm2Limits(Joint j, out float maxRad, out float minRad)
        {
            maxRad = minRad = 30f * 0.017453292f;
            if (!armBlocks.TryGetValue(Ecs.K(j.block), out var a)) { ArmTrack(j.block); return false; }
            maxRad = a.max2Deg * 0.017453292f; minRad = a.min2Deg * 0.017453292f; return true;
        }

        // ---------------------------------------------------------------- drawing
        static void ArmFindVisual(EntityManager em, Entity block, out Entity a, out Entity b)
        {
            a = Entity.Null; b = Entity.Null;
            foreach (var f in Ecs.Children(em, block))
            {
                if (!Ecs.HasC(em, f, Ecs.tiLT) || Ecs.HasC(em, f, Ecs.tiPort)) continue;
                var p = Ecs.LT(em, f).Position;
                if (Math.Abs(p.x) > 1.5e-3f || Math.Abs(p.z) > 1.5e-3f || (Math.Abs(p.y - (ArmPivotY + ArmVisY)) > 1.5e-3f && Math.Abs(p.y - (Arm3PivotY + ArmVisY)) > 1.5e-3f)) continue;
                if (Ecs.IsNull(a)) a = f; else if (Ecs.IsNull(b)) b = f;
            }
        }
        static unsafe void ArmPut(EntityManager em, Entity e, float ang, float ang2 = 0f, bool three = false)
        {
            if (Ecs.IsNull(e) || !Ecs.Alive(em, e) || !Ecs.HasC(em, e, Ecs.tiLT)) return;
            var lt = (LocalTransform*)Ecs.RO(em, e, Ecs.tiLT); if (lt == null) return;
            var q = ArmLean(ang, ang2);
            var cur = lt->Rotation.value;
            if (Math.Abs(cur.x - q.value.x) < 1e-5f && Math.Abs(cur.w - q.value.w) < 1e-5f && Math.Abs(cur.y - q.value.y) < 1e-5f && Math.Abs(cur.z - q.value.z) < 1e-5f) return;
            var w = (LocalTransform*)em.GetComponentDataRawRW(e, Ecs.tiLT);
            if (w != null) { w->Rotation = q; w->Position = new float3 { x = 0f, y = (three ? Arm3PivotY : ArmPivotY) + ArmVisY, z = 0f }; }
        }
        /// <summary>Every frame of a launched Arm Bearing (host: the command; client: what the top block's pose says).</summary>
        static void ArmVisual(EntityManager em, Joint j, float dt, float ang, float ang2 = 0f)
        {
            j.tArmFind += dt;
            if ((Ecs.IsNull(j.armA) || !Ecs.Alive(em, j.armA)) && j.tArmFind >= 1f)
            {
                j.tArmFind = 0f; ArmFindVisual(em, j.block, out j.armA, out j.armB); j.armDrawn = float.NaN;
                if (j.armLogs++ < 2) ModLog.Info(j.name + " " + j.block.Index + ": arm renderers " + (Ecs.IsNull(j.armA) || Ecs.IsNull(j.armB) ? "NOT found (old bundle?)" : "found"));
            }
            float key = ang + ang2 * 7.3f;
            if (!float.IsNaN(j.armDrawn) && Math.Abs(key - j.armDrawn) < 0.002f) return;
            j.armDrawn = key; ArmPut(em, j.armA, ang, ang2, j.arm3); ArmPut(em, j.armB, ang, ang2, j.arm3);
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
                    if (j.arm3 && ps.Length >= 4)
                    {
                        j.armIn2 = ps[2]; j.armOut2 = ps[3];
                        if (!Ecs.Port(em, j.armOut2, out var k2, out _, out _) || k2 != Ecs.PortOutput) { j.armOut2 = Entity.Null; ModLog.Warn(j.name + " " + j.block.Index + ": the sideways ports are not ports 3-4 of this bundle's prefab — rebuild the bundle in the Modkit"); }
                    }
                }
            }
            ArmLimits(j, out float maxR, out float minR);
            float sig = 0f; string from = ""; bool has1 = false;
            if (!Ecs.IsNull(j.armIn) && Ecs.ReadInput(em, j.armIn, out var v, out _, out var trail)) { sig = Math.Max(-1f, Math.Min(1f, v)); from = trail; has1 = true; }
            float goal = sig >= 0f ? sig * maxR : sig * minR;
            // 0.39.0: the lean's mode (Wrench, Advanced): LOCKED holds the lock angle, FREE / AUTO without a signal = free stem (ArmFree.cs)
            int freeAxes = 0;
            if (j.armMode1 == AxisLocked) { goal = Math.Max(-minR, Math.Min(maxR, j.armLock1)); from = " (locked)"; j.armNoSig1 = 0f; }
            else if (ArmStart(j, j.armMode1, j.armStart1, has1, sig, maxR, minR, ref j.armStartRel1, ref j.armStartRelTick1, ref j.armNoSig1, ref goal)) from += " (start angle " + j.armStart1.ToString("0") + ")";   // 0.42.6
            else if (ArmAxisFree(j, j.armMode1, has1, ref j.armNoSig1, dt)) freeAxes |= 1;
            if (Math.Abs(goal - j.armGoal) > 1e-4f)
            {
                if (DetailedLog && j.armLogs < 12 && Math.Abs(goal - j.armGoal) > 0.05f) { j.armLogs++; ModLog.Info(j.name + " " + j.block.Index + ": arm signal " + sig.ToString("F2") + " -> " + (goal * 57.29578f).ToString("F0") + " degrees (max +" + (maxR * 57.29578f).ToString("F0") + ", min -" + (minR * 57.29578f).ToString("F0") + ")" + from); }
                j.armGoal = goal;
            }
            if (j.arm3)
            {
                // 0.38.20: the sideways lean, same rules (its own input, knobs and output)
                Arm2Limits(j, out float max2, out float min2);
                float sig2 = 0f; bool has2 = false;
                if (!Ecs.IsNull(j.armIn2) && Ecs.ReadInput(em, j.armIn2, out var v2, out _, out _)) { sig2 = Math.Max(-1f, Math.Min(1f, v2)); has2 = true; }
                float goal2 = sig2 >= 0f ? sig2 * max2 : sig2 * min2;
                if (j.armMode2 == AxisLocked) { goal2 = Math.Max(-min2, Math.Min(max2, j.armLock2)); j.armNoSig2 = 0f; }
                else if (ArmStart(j, j.armMode2, j.armStart2, has2, sig2, max2, min2, ref j.armStartRel2, ref j.armStartRelTick2, ref j.armNoSig2, ref goal2)) { }   // 0.42.6
                else if (ArmAxisFree(j, j.armMode2, has2, ref j.armNoSig2, dt)) freeAxes |= 2;
                if (Math.Abs(goal2 - j.arm2Goal) > 1e-4f) j.arm2Goal = goal2;
            }
            ArmFreeUpdate(em, j, freeAxes, dt);   // 0.39.0
            if (!Ecs.IsNull(j.armOut)) WriteArmOut(em, j, maxR, minR);
            if (j.arm3)
            {
                Arm2Limits(j, out float max2, out float min2);
                if (!Ecs.IsNull(j.armOut2))
                {
                    bool degrees = Knobs.AngleDegrees(em, j.block, j.swAng);
                    float o2 = degrees ? j.arm2Cmd * 57.29578f : ArmSignalOf(j.arm2Cmd, ArmZero(j, j.armMode2, j.armStart2, max2, min2), max2, min2);
                    if (!degrees) o2 = Math.Max(-1f, Math.Min(1f, o2));
                    if (float.IsNaN(j.arm2LastOut) || Math.Abs(o2 - j.arm2LastOut) >= 1e-4f) { j.arm2LastOut = o2; Ecs.WritePort(em, j.armOut2, o2); }
                }
            }
            ArmVisual(em, j, dt, j.armCmd, j.arm3 ? j.arm2Cmd : 0f);
            if (j.arm3 && !j.armFree) ArmBallLog(em, j, dt);
        }
        /// <summary>The arm's angle output: degrees with the angle switch on, else -1..1 over the knob of the side it is on.</summary>
        static void WriteArmOut(EntityManager em, Joint j, float maxR, float minR)
        {
            bool degrees = Knobs.AngleDegrees(em, j.block, j.swAng);
            float o = degrees ? j.armCmd * 57.29578f : ArmSignalOf(j.armCmd, ArmZero(j, j.armMode1, j.armStart1, maxR, minR), maxR, minR);
            if (!degrees) o = Math.Max(-1f, Math.Min(1f, o));
            if (float.IsNaN(j.armLastOut) || Math.Abs(o - j.armLastOut) >= 1e-4f) { j.armLastOut = o; Ecs.WritePort(em, j.armOut, o); }
        }
        /// <summary>0.38.20: once a second, how far the head's axis is from where the stem's command puts it (the ball spring's give, or a
        /// load the joint can't hold) — logged when it changes by 1 degree or more.</summary>
        static void ArmBallLog(EntityManager em, Joint j, float dt)
        {
            j.tBallLog += dt; if (j.tBallLog < 1f) return; j.tBallLog = 0f;
            try
            {
                if (!Ecs.Alive(em, j.partA) || !Ecs.Alive(em, j.partB)) return;
                var wa = Ecs.Rot(Ecs.LT(em, j.partA).Rotation, j.fa.Axis); var wb = Ecs.Rot(Ecs.LT(em, j.partB).Rotation, j.fb.Axis);
                float la = Ecs.Len(wa), lb = Ecs.Len(wb); if (la < 1e-6f || lb < 1e-6f) return;
                float c = Math.Max(-1f, Math.Min(1f, Ecs.Dot(wa, wb) / (la * lb)));
                float dev = (float)Math.Acos(c) * 57.29578f;
                if (j.ballLogs < 3 || Math.Abs(dev - j.ballLogged) >= 1f)
                {
                    j.ballLogs++; j.ballLogged = dev;
                    ModLog.Info(j.name + " " + j.block.Index + ": stem forward " + (j.armCmd * 57.29578f).ToString("F0") + ", sideways " + (j.arm2Cmd * 57.29578f).ToString("F0")
                        + " degrees (commanded); the head is " + dev.ToString("F1") + " degrees off that" + (j.springHz > 0f ? " (spring " + j.springHz.ToString("F1") + " Hz)" : ""));
                }
            }
            catch (Exception) { }
        }
        static bool ArmMoving(Joint j) => j.arm && (j.armVel != 0f || Math.Abs(j.armGoal - j.armCmd) > 1e-5f || (j.arm3 && (j.arm2Vel != 0f || Math.Abs(j.arm2Goal - j.arm2Cmd) > 1e-5f)));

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
                    bool moved = ArmStepCmd(ref j.armCmd, ref j.armVel, j.armGoal, vMax, accel, dt);
                    if (j.arm3) moved |= ArmStepCmd(ref j.arm2Cmd, ref j.arm2Vel, j.arm2Goal, vMax, accel, dt);   // 0.38.20
                    if (!moved) continue;
                    ArmWriteFrame(em, j);
                }
                catch (Exception ex) { if (j.warnings++ < 5) ModLog.Warn(j.name + " " + j.block.Index + ": arm in the tick: " + ex.Message); }
            }
        }
        /// <summary>One step of an arm command towards its goal (the servo's profile). false = it did not move.</summary>
        static bool ArmStepCmd(ref float cmdRef, ref float vel, float goal, float vMax, float accel, float dt)
        {
            float missing = goal - cmdRef, dvMax = accel * dt;
            float vProfile = Math.Sign(missing) * Math.Min(vMax, accel * ((float)Math.Sqrt(dt * dt + 2f * Math.Abs(missing) / accel) - dt));
            if (vel * vProfile > 0f && Math.Abs(vProfile) < Math.Abs(vel)) vel = vProfile;
            else { float dv = vProfile - vel; vel += dv > dvMax ? dvMax : dv < -dvMax ? -dvMax : dv; }
            float cmd = cmdRef + vel * dt;
            if (missing != 0f && (goal - cmd) * missing <= 0f) { cmd = goal; vel = 0f; }
            if (Math.Abs(cmd - cmdRef) < 1e-6f) { if (Math.Abs(missing) < 1e-5f) { cmdRef = goal; vel = 0f; } return false; }
            cmdRef = cmd; return true;
        }
        /// <summary>The arm moved: frame A again (from Fits, which leans it), into j.fa and into the physics joint as it is now.</summary>
        static unsafe void ArmWriteFrame(EntityManager em, Joint j)
        {
            if (j.armFree) { ArmFreeWrite(em, j); return; }   // 0.39.0: the free stem's joints follow the held axis' command
            Fits(em, j, out var pA, out var eA, out var qA, out _, out _, out _);
            j.fa = Ecs.Frame(em, j.partA, pA, eA, qA);
            var pj = (PhysicsJoint*)em.GetComponentDataRawRW(j.joint, Ecs.tiJoint); if (pj == null) return;
            var fr = j.fa;
            // the rigid servo's weld carries the servo's angle in frame A (ServoAdvance): keep it
            if (j.mode == 2 && Rigid && j.angCmdOk) fr = new BodyFrame { Axis = j.fa.Axis, Position = j.fa.Position, PerpendicularAxis = Ecs.Rot(quaternion.AxisAngle(j.fa.Axis, j.angCmd), j.fa.PerpendicularAxis) };
            else if (j.mode == 3 && j.lockAngOk) fr = Turned(j.fa, j.lockAng);   // 0.42.6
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
