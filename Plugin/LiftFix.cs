using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace CrapMechanics
{
    /// <summary>0.31.38 (Andre, 24/11: a 123 t ship on a 3.9 m/s2 planet with 2318 kN of lift pushing straight up stayed at
    /// "speed 0,0 m/s" for minutes; once it was moving at all it climbed at 12.7 m/s2 and reached 320 m/s).
    ///
    /// The game's own rule, read from its code [recon/SpaceshipPartsApplyForces.cs:116-149]. The share of a thruster's push that
    /// its Linear stabilization owns (_gimbalLinear01) does NOT accelerate the part: the game spends it TURNING the velocity the
    /// part already has onto the thrust axis, and only what is left of that budget is ordinary acceleration:
    ///     target  = thrustDir * |v|           (the same speed, along the thrust axis; the nearer sense of the two)
    ///     velDiff = target - v
    ///     v += velDiff / |velDiff| * min(|velDiff|, budget)      <-- 0/0 when velDiff is exactly zero
    ///     v += thrustDir * (budget - used)
    /// That is the design and the mod does not touch it: with the ship drifting, the lift really is spent steering.
    ///
    /// The bug is the division. When the part's velocity is EXACTLY zero -- a ship standing on the ground, where the solver's
    /// contacts leave exactly (0,0,0) -- velDiff is exactly zero, |velDiff| is zero, and the game computes velDiff/0 = NaN and then
    /// NaN * 0 = NaN. The whole push is lost (and the velocity it writes is not a number). The ship sits still with several times
    /// its weight pushing up, and nothing in the game ever gets it out of that state: it needs a velocity to turn, and it cannot
    /// get one. A nudge from anywhere (the launch settling, a maneuvering thruster) is enough and from then on it flies.
    ///
    /// The fix, for that tick and that part only: there is nothing to turn, so the limit of the game's own formula is
    /// "the whole budget accelerates". The mod does not write the velocity itself -- it sets _gimbalLinear01 to 0 on that part's
    /// force entries, which makes the game's own code take its plain path and add exactly the same vector (the sum of the
    /// stabilised impulses) as acceleration. Nothing is added, nothing is removed, the angular stabilisation is untouched, and
    /// every part whose velocity is not degenerate is left to the game, exactly as before.
    /// [Physics] thrust_zero_divide_fix = false turns it off.</summary>
    internal static class LiftFix
    {
        public static bool On = true;        // [Physics] thrust_zero_divide_fix
        const double dt = 1.0 / 60.0;

        static TypeIndex tiPF; static bool tried, ok; static int warns;
        static readonly HashSet<long> seen = new HashSet<long>();
        // what the log line says (the part with the biggest stabilised budget this stretch)
        static int ticks, fixedTicks, fixedParts; static Entity shown;
        static double sSpeed, sPlain, sStab, sTurn, sAcc, sDiff; static bool has;

        internal static void Forget() { ticks = 0; fixedTicks = 0; fixedParts = 0; has = false; shown = Entity.Null; }

        /// <summary>Right after the thrusters filled their buffers and before the game's ApplyForces (end of the TickPre group).</summary>
        internal static unsafe void Step(EntityManager em)
        {
            if (!On && !FlightTrace.Enabled) return;
            if (!Thrusters.Ready || !Multi.Authoritative(em)) return;
            if (!tried)
            {
                tried = true;
                try { tiPF = TypeManager.GetTypeIndex(Il2CppType.Of<SpaceshipPartForce>()); ok = true; }
                catch (Exception ex) { ModLog.Warn("thrust 0/0 fix: off (" + ex.Message + ")"); }
            }
            if (!ok) return;
            try
            {
                ticks++; seen.Clear(); bool fixedHere = false;
                foreach (var t in Thrusters.Entities)
                {
                    if (!Ecs.Alive(em, t)) continue;
                    var part = Ecs.Parent(em, t);
                    if (Ecs.IsNull(part) || !seen.Add(Ecs.K(part))) continue;
                    if (!Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) continue;
                    var h = Couplers.Header(em, part, tiPF); if (h == null || h->Length <= 0) continue;   // empty: nothing to push with (or ThrustAsOne already took it)
                    var lt = *(LocalTransform*)Ecs.RO(em, part, Ecs.tiLT);
                    var pm = *(PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); if (!(pm.InverseMass > 0f)) continue;
                    var v = (PhysicsVelocity*)Ecs.RO(em, part, Ecs.tiVel);

                    byte* e0 = Couplers.Elems(h);
                    double3 plain = default, stab = default;
                    for (int n = 0; n < h->Length; n++)
                    {
                        byte* e = e0 + 36 * n;                                   // SpaceshipPartForce, 36 bytes [types_layout.txt:30484-30490]
                        var li = (double3)(float3)Ecs.Mul(*(float3*)(e + 0), (float)dt);
                        double gl = *(float*)(e + 24);                           // _gimbalLinear01
                        plain += li * (1.0 - gl); stab += li * gl;
                    }
                    // the game: TransformDirection = the part's rotation only, no scale [:119-122]
                    double3 stabW = (double3)Ecs.Rot(lt.Rotation, new float3 { x = (float)stab.x, y = (float)stab.y, z = (float)stab.z }) * pm.InverseMass;
                    double3 plainW = (double3)Ecs.Rot(lt.Rotation, new float3 { x = (float)plain.x, y = (float)plain.y, z = (float)plain.z }) * pm.InverseMass;
                    double budget = math.length(stabW);
                    double3 v1 = (double3)v->Linear + plainW;
                    double turn = 0, acc = math.length(plainW), diff = 0;
                    bool degenerate = false;
                    if (budget > 1e-10)
                    {
                        double3 dir = stabW / budget; double len = math.length(v1);
                        double3 target = dir * len; if (math.dot(dir, v1) < 0.0) target = -target;
                        diff = math.length(target - v1);
                        degenerate = !(diff > 1e-9);                             // the game divides by this [:138]
                        turn = degenerate ? 0 : math.min(diff, budget);
                        acc += budget - turn;
                        if (degenerate && On)
                        {
                            for (int n = 0; n < h->Length; n++) *(float*)(e0 + 36 * n + 24) = 0f;   // the game's plain path: same vector, as acceleration
                            fixedParts++; fixedHere = true;
                        }
                    }
                    if (FlightTrace.Enabled && (!has || budget > sStab))
                    { has = true; shown = part; sSpeed = math.length((double3)v->Linear); sPlain = math.length(plainW); sStab = budget; sTurn = turn; sAcc = acc; sDiff = degenerate ? -1 : diff; }
                }
                if (fixedHere) fixedTicks++;
            }
            catch (Exception ex) { if (warns++ < 3) ModLog.Warn("thrust 0/0 fix: " + ex.Message); }
        }

        /// <summary>One piece of the trace line; resets the numbers.</summary>
        internal static string Summary()
        {
            if (!has) { string none = ticks > 0 ? " | lift: no thruster buffer seen in " + ticks + " tick(s)" : ""; ticks = 0; fixedTicks = 0; fixedParts = 0; return none; }
            string s = " | lift (part " + shown.Index + ", per tick): speed " + sSpeed.ToString("F3") + " m/s, the thrusters give "
                     + sPlain.ToString("F4") + " m/s plain + " + sStab.ToString("F4") + " m/s stabilised; the game turns "
                     + sTurn.ToString("F4") + " and accelerates " + sAcc.ToString("F4") + " m/s"
                     + (sDiff < 0 ? " (nothing to turn: the game would divide 0/0 here" + (On ? ", the mod gave the budget to the acceleration)" : ", NOT fixed: thrust_zero_divide_fix is off)")
                                  : " (|velDiff| " + sDiff.ToString("F4") + " m/s)")
                     + "; 0/0 in " + fixedTicks + " of " + ticks + " tick(s), " + fixedParts + " part-tick(s)";
            ticks = 0; fixedTicks = 0; fixedParts = 0; has = false;
            return s;
        }
    }
}
