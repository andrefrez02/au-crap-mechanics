using System;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace CrapMechanics
{
    /// <summary>0.33.1 (a player, via Andre: "add something like a spring, for shock absorption"; Andre: "our block will be a suspension, with
    /// two attachments, one at each end ... very much like Scrap Mechanic's"). SC_Suspension: a 0.5 m block whose base glues at the bottom and
    /// whose top face is loose, like the piston — what is glued on top rides on a coil spring with a damper.
    ///
    /// It is the piston's machinery (Kind.Piston, separated and joined the same way) with its own joint: a prismatic slide (no turn, no
    /// sideways, travel from SuspTravel down to SuspUp up) plus a position motor at the garage pose whose constraint is SOFT — Unity Physics'
    /// own spring (SpringFrequency, DampingRatio). That spring is mass-normalised: a frequency f sags g / (2·pi·f)² under its own load,
    /// whatever the load weighs, so the knob reads in sag, not in N/m. Both pieces get equal and opposite pushes: nothing is made up.
    /// It is kept out of what makes a piston a weld: no weld_before_solver, no stay-whole-until-moved.
    /// 0.33.1g (Andre's mech, 4.6 t standing on two of them with 8 kg feet: the log showed them 10-40 cm / 10-40 degrees off their fit, and
    /// the mech "hopping for joy"): the single slide gave way sideways. It now has what the soft piston has for the same reason — four rails
    /// around the axis (4 more slides, 20 cm out), the light side counted heavier for the solver (the mass balance), and the raised solver
    /// iterations while it is active.
    /// Knob = stiffness (SuspMinHz..SuspMaxHz); [Suspension] damping = the damping ratio.</summary>
    internal static partial class JointSystem
    {
        public static float SuspDamping = 0.7f;          // [Suspension] damping (damping ratio: 1 = no bounce)
        const float SuspTravel = 0.30f, SuspUp = 0.03f;   // m, at block scale 1
        const float SuspMinHz = 0.8f, SuspMaxHz = 6f;
        const float SuspHeadY = 0.475f, SuspCoilY = -0.308f, SuspCoilRest = 0.746f;   // 0.33.1c: 4x8x4 (0.5 x 1 x 0.5)
        public const float SuspHalf = 0.5f;   // half the block's height: its top face (Joint.middle)   // models_v2: SUSP_HEAD_Y, SUSP_COIL_Y, SUSP_COIL_REST

        public static bool IsSusp(string name) => name != null && name.StartsWith("SC_Suspension");
        /// <summary>The knob (0..1) as a spring frequency, Hz.</summary>
        public static float SuspFreqOf(float v) => (float)System.Math.Round((SuspMinHz + (SuspMaxHz - SuspMinHz) * System.Math.Max(0f, System.Math.Min(1f, v))) * 10f) / 10f;
        /// <summary>How far the spring sinks under its own load at that frequency (cm), the same for any weight.</summary>
        public static float SuspSagCm(float hz) { float w = 6.2831853f * hz; return 981f / (w * w); }
        internal static bool IsSuspBlock(EntityManager em, Entity block)
        {
            try { return KindFromHash(Ecs.Prefab(em, block), out _, out _, out var n) && IsSusp(n); } catch (Exception) { return false; }
        }

        /// <summary>The slide (the joint the piston machinery keeps in j.joint).</summary>
        static PhysicsJoint SuspSlide(Joint j)
        {
            j.idxMotor = -1; j.currentTarget = 0f; j.target = 0f; j.strokeBase = 0f;
            return PhysicsJoint.CreatePrismatic(j.fa, j.fb, new Unity.Physics.Math.FloatRange { Min = -SuspTravel * j.scale, Max = SuspUp * j.scale });
        }

        /// <summary>The spring: a second joint (kept in j.rails, so it goes away with the slide) on the same two frames.</summary>
        internal static unsafe void SuspSpringCreate(EntityManager em, Joint j, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ComponentType> kinds, PhysicsConstrainedBodyPair pair)
        {
            float hz = j.suspHz > 0f ? j.suspHz : SuspFreqOf(0.33f);
            var mj = PhysicsJoint.CreatePositionMotor(j.fa, j.fb, 0f, float.PositiveInfinity);
            int im = FindMotor(mj, ConstraintType.PositionMotor);
            if (im >= 0) { var c = ConstraintAt(&mj, im); c->SpringFrequency = hz; c->DampingRatio = SuspDamping; }
            var eg = Ecs.Create(em, kinds);
            *(Ecs.HasC(em, eg, Ecs.tiPar) ? (PhysicsConstrainedBodyPair*)em.GetComponentDataRawRW(eg, Ecs.tiPar) : null) = pair;
            *(Ecs.HasC(em, eg, Ecs.tiJoint) ? (PhysicsJoint*)em.GetComponentDataRawRW(eg, Ecs.tiJoint) : null) = mj;
            j.rails.Add(eg); j.suspMotor = eg; j.suspIdx = im; j.suspApplied = hz; j.suspDampApplied = SuspDamping;
            ModLog.Info(j.name + " " + j.block.Index + ": suspension joined — spring " + hz.ToString("F1") + " Hz (sags about " + SuspSagCm(hz).ToString("F0") + " cm under its load), damping "
                + SuspDamping.ToString("F2") + ", travel " + (SuspTravel * j.scale * 100f).ToString("F0") + " cm down / " + (SuspUp * j.scale * 100f).ToString("F0") + " cm up"
                + (im < 0 ? " — the game's position motor came WITHOUT its motor constraint: no spring (only the slide)" : ""));
        }

        /// <summary>Every frame for an active suspension (instead of the piston's input, power and command): the knob's stiffness into the spring,
        /// the drawing, and one line per flight on how far it sank.</summary>
        static unsafe void SuspStep(EntityManager em, Joint j, float dt)
        {
            float hz = j.suspHz > 0f ? j.suspHz : SuspFreqOf(0.33f);
            if ((System.Math.Abs(hz - j.suspApplied) > 0.01f || System.Math.Abs(SuspDamping - j.suspDampApplied) > 0.001f) && j.suspIdx >= 0
                && Ecs.Alive(em, j.suspMotor) && Ecs.Has(em, j.suspMotor, Ecs.tiJoint))
            {
                var pj = (PhysicsJoint*)em.GetComponentDataRawRW(j.suspMotor, Ecs.tiJoint);
                if (pj != null) { var c = ConstraintAt(pj, j.suspIdx); c->SpringFrequency = hz; c->DampingRatio = SuspDamping; pj->m_Version++; j.suspApplied = hz; j.suspDampApplied = SuspDamping; }
            }
            Ecs.SetConsumption(em, j.block, 0f);
            float ext = 0f;
            try { Fits(em, j, out var pA, out var eA, out _, out var pB, out _, out _); ext = Ecs.Dot(Ecs.Sub(pB, pA), eA); } catch (Exception) { }
            j.measuredStroke = ext; j.measuredStrokeOk = true;
            SuspVisual(em, j, ext);
            j.tSuspLog += dt;
            if (j.tSuspLog >= 3f && !j.suspLogged) { j.suspLogged = true; ModLog.Info(j.name + " " + j.block.Index + ": settled " + (-ext * 100f).ToString("F1") + " cm down (spring " + hz.ToString("F1") + " Hz)"); }
            if (ext < -SuspTravel * j.scale + 0.005f && j.tSuspBottom <= 0f) { j.tSuspBottom = 10f; ModLog.Info(j.name + " " + j.block.Index + ": hit the bottom of its travel — a stiffer spring (knob) holds this load higher"); }
            if (j.tSuspBottom > 0f) j.tSuspBottom -= dt;
        }

        /// <summary>Head plate at its rest height + ext, coil stretched to its rest length + ext (ext &lt; 0 = compressed).</summary>
        internal static unsafe void SuspVisual(EntityManager em, Joint j, float ext)
        {
            float s = j.scale;
            if (Ecs.IsNull(j.head) || !Ecs.Alive(em, j.head) || Ecs.IsNull(j.rod) || !Ecs.Alive(em, j.rod))
            {
                if (j.visualAttempts >= 5) return;
                j.visualAttempts++;
                SuspParts(em, j.block, s, out j.rod, out j.head);
                if (Ecs.IsNull(j.head) || Ecs.IsNull(j.rod)) { if (j.visualAttempts == 1) ModLog.Warn(j.name + " " + j.block.Index + ": head/coil renderers not found — the spring is not drawn moving"); return; }
                j.visualExt = 99f;
            }
            float e = System.Math.Max(-SuspTravel * s, System.Math.Min(SuspUp * s, ext));
            if (System.Math.Abs(e - j.visualExt) < 0.001f) return;
            j.visualExt = e;
            var lt = (Ecs.HasC(em, j.head, Ecs.tiLT) ? (LocalTransform*)em.GetComponentDataRawRW(j.head, Ecs.tiLT) : null);
            if (lt != null) lt->Position = new float3 { x = 0f, y = SuspHeadY * s + e, z = 0f };
            if (Ecs.HasPTM(em, j.rod)) Ecs.ScaleY(em, j.rod, SuspCoilRest * s + e);
        }
        /// <summary>Back at rest (garage).</summary>
        internal static void SuspRest(EntityManager em, Joint j)
        {
            j.suspLogged = false; j.tSuspLog = 0f;
            try { SuspVisual(em, j, 0f); } catch (Exception) { }
        }
        /// <summary>The coil (on the axis at SUSP_COIL_Y, stretched with a PostTransformMatrix) and the head plate (on the axis, near SUSP_HEAD_Y).</summary>
        static void SuspParts(EntityManager em, Entity block, float s, out Entity coil, out Entity head)
        {
            coil = Entity.Null; head = Entity.Null;
            foreach (var f in Ecs.Children(em, block))
            {
                if (!Ecs.HasC(em, f, Ecs.tiLT)) continue;
                var p = Ecs.LT(em, f).Position;
                if (System.Math.Abs(p.x) > 1e-3f || System.Math.Abs(p.z) > 1e-3f) continue;
                if (System.Math.Abs(p.y - SuspCoilY * s) < 1e-3f) coil = f;
                else if (p.y > (SuspHeadY - SuspTravel) * s - 0.01f && p.y < (SuspHeadY + SuspUp) * s + 0.01f) head = f;
            }
        }
    }
}
