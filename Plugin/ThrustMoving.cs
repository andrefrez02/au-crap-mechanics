using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace CrapMechanics
{
    // 0.31.41 (Andre, 06/12, after Saff's video: "the weight of what is on the joint has to be added to the total weight so the speed doesn't bug").
    // A vehicle built with the mod's joints is several physics parts, and the game runs its thrust rule per part
    // [recon/SpaceshipPartsApplyForces.cs:49-152]. Plain impulses are fine that way: the solver passes them through the joints and the momentum
    // adds up. The two pieces of the rule that are NOT impulses use the mass and inertia of the part the thruster sits on:
    //  - the angular stabilisation pulls that part's spin toward the pilot's target with a budget of Σ impulse·15·(1/Ix+1/Iy+1/Iz) [:83-113] —
    //    an engine on a small gimbal/rotor piece gets a huge budget and freezes its own piece every tick, fighting the bearing and the hull;
    //  - the linear gimbal turns that part's velocity onto the thrust axis with a budget of |impulse|/m [:122-146] — a light engine piece turns
    //    its own velocity freely and the joint then drags the hull sideways, while a heavy hull with light pieces turns as if it were lighter.
    // ThrustAsOne (0.31.26) already ran the rule once for a group of LOCKED joints. Here the same is done for a vehicle with any joint that
    // moves (gimbal, rotor, piston in motion), without treating it as rigid: the thrusters keep their plain push and torque on their own part
    // (so a thruster-driven rotor still spins only the rotor), only the stabilising parts are taken out of the parts' buffers
    // (_gimbalLinear01 and _gimbalAngularPerForceUnit set to 0) and run ONCE for the vehicle: mass M, centre C, full inertia J, the hull's
    // (heaviest part's) spin as the spin being stabilised, the vehicle's centre-of-mass velocity as the velocity being turned. What the rule
    // changes on top of the plain pushes goes to every part as the same rigid change (dV + dW × r), so the joints' relative motion is untouched.
    // Nothing is added that the game's rule would not add to the same ship built in one piece.
    internal static partial class JointSystem
    {
        public static bool ThrustMoving = true;   // [Physics] thrust_moving_as_one
        static readonly List<(Joint j, bool locked)> jointLocked = new List<(Joint, bool)>();
        static readonly Dictionary<long, long> vParent = new Dictionary<long, long>();
        static readonly HashSet<long> movingVehicles = new HashSet<long>();
        static int wMoveTicks, wMoveGroups;

        static bool Intact(Joint j) => j.state == 2 && !Ecs.IsNull(j.partA) && !Ecs.IsNull(j.partB) && j.partA.Index != j.partB.Index && !Ecs.IsNull(j.joint) && !j.letGo;

        static long VFind(long x) { while (vParent.TryGetValue(x, out var q) && q != x) x = q; return x; }
        static void VUnion(long a, long b)
        {
            if (!vParent.ContainsKey(a)) vParent[a] = a; if (!vParent.ContainsKey(b)) vParent[b] = b;
            long ra = VFind(a), rb = VFind(b); if (ra != rb) vParent[ra] = rb;
        }

        /// <summary>Fills jointLocked (every joint, Locked() asked once), vParent (vehicles over the intact joints) and movingVehicles.</summary>
        static void VehiclesForThrust()
        {
            jointLocked.Clear(); vParent.Clear(); movingVehicles.Clear();
            foreach (var j in allJoints.Values)
            {
                bool lk = Locked(j); jointLocked.Add((j, lk));
                if (Intact(j)) VUnion(Ecs.K(j.partA), Ecs.K(j.partB));
            }
            foreach (var (j, lk) in jointLocked) if (!lk && Intact(j)) movingVehicles.Add(VFind(Ecs.K(j.partA)));
        }

        static unsafe void ThrustMovingPass(EntityManager em)
        {
            if (movingVehicles.Count == 0) return;
            try
            {
                wb.Clear(); wbIndex.Clear(); D3 origin = default; bool hasOrigin = false;
                foreach (var (j, _) in jointLocked)
                {
                    if (!Intact(j) || !movingVehicles.Contains(VFind(Ecs.K(j.partA)))) continue;
                    int ia = Index(em, j.partA, ref origin, ref hasOrigin), ib = Index(em, j.partB, ref origin, ref hasOrigin);
                    if (ia < 0 || ib < 0) continue; int ra = Root(ia), rb = Root(ib); if (ra != rb) { var x = wb[ra]; x.root = rb; wb[ra] = x; }
                }
                if (wb.Count == 0) return;
                members.Clear(); memberUsed = 0;
                for (int i = 0; i < wb.Count; i++)
                {
                    int r = Root(i);
                    if (!members.TryGetValue(r, out var l))
                    {
                        if (memberUsed == memberPool.Count) memberPool.Add(new List<int>());
                        l = memberPool[memberUsed++]; l.Clear(); members[r] = l;
                    }
                    l.Add(wb[i].skip ? -1 : i);
                }
                if (forceHdr.Length < wb.Count) forceHdr = new IntPtr[wb.Count * 2];
                int groups = 0;
                foreach (var g in members.Values)
                {
                    if (g.Count < 2 || g.Contains(-1)) continue;   // a part the physics can't move: the game's per-part rule
                    double M = 0; D3 C = default; int heavy = g[0];
                    foreach (int i in g) { M += wb[i].m; C += wb[i].com * wb[i].m; if (wb[i].m > wb[heavy].m) heavy = i; }
                    if (!(M > 0)) continue;
                    C = C * (1.0 / M);
                    D3 P = default; M3 J = default;
                    foreach (int i in g) P += wb[i].v * wb[i].m;
                    var V0 = P * (1.0 / M);
                    foreach (int i in g) { var b = wb[i]; b.R.AddInertia(b.I, ref J); J.AddPoint(b.m, b.com - C); }
                    var Wh0 = wb[heavy].R.Mul(wb[heavy].wl);   // the hull's spin (world): what the pilot feels and the stabilisation holds
                    // ---- the forces, as ThrustAsOne reads them
                    D3 Jlin = default, Jstab = default, Tmain = default, Tman = default, Sv = default; bool any = false, stab = false;
                    foreach (int i in g)
                    {
                        var h = Couplers.Header(em, wb[i].p, tiPF); forceHdr[i] = (IntPtr)h;
                        if (h == null || h->Length <= 0) continue;
                        var lt = Ecs.LT(em, wb[i].p); float s = lt.Scale == 0f ? 1f : lt.Scale; byte* e0 = Couplers.Elems(h);
                        for (int n = 0; n < h->Length; n++)
                        {
                            byte* e = e0 + 36 * n;
                            var Jw = D3.Of(Ecs.Rot(lt.Rotation, Ecs.Mul(*(float3*)(e + 0), 1f / 60f)));
                            var pw = (D3.Of(lt.Position) - origin) + D3.Of(Ecs.Rot(lt.Rotation, Ecs.Mul(*(float3*)(e + 12), s)));
                            double gl = *(float*)(e + 24), ka = *(float*)(e + 28);
                            var tau = D3.Cross(pw - C, Jw); if (e[32] == 1) Tman += tau; else Tmain += tau;
                            Jlin += Jw * (1 - gl); Jstab += Jw * gl;
                            if (ka > 0) { Sv += Jw * (15.0 * ka); stab = true; }
                            if (gl > 0) stab = true; any = true;
                        }
                    }
                    if (!any || !stab) continue;   // only plain pushes: the per-part rule is already right
                    if (!J.Solve(Tmain, out var dWm) || !J.Solve(Tman, out var dWn)) continue;
                    // ---- angular: the pushes (left on the parts) turn the vehicle by J⁻¹T; the rule then pulls the hull's spin toward the target
                    var W1 = Wh0 + dWm + dWn; var W2 = W1;
                    double budget = Sv.Len * TraceInvDiag(J, wb[heavy].R);
                    if (budget > 1e-9) { var target = dWn * 60.0; var rem = target - W1; double rl = rem.Len; W2 = budget >= rl ? target : W1 + rem * (budget / rl); }
                    // ---- linear: the pushes (now ALL plain, gimballed share included) add (Jlin + Jstab)/M; the rule wants the gimballed share
                    // spent first on turning the vehicle's velocity onto the thrust axis
                    var Vpush = V0 + (Jlin + Jstab) * (1.0 / M);
                    var V1 = V0 + Jlin * (1.0 / M); var sv = Jstab * (1.0 / M); double sl = sv.Len;
                    if (sl > 1e-10)
                    {
                        var dir = sv * (1.0 / sl); var want = dir * V1.Len; if (dir.x * V1.x + dir.y * V1.y + dir.z * V1.z < 0) want = want * -1.0;
                        var diff = want - V1; double dl = diff.Len; double use = dl > 1e-12 ? System.Math.Min(dl, sl) : 0;
                        if (use > 0) V1 += diff * (use / dl);
                        V1 += dir * (sl - use);
                    }
                    var dV = V1 - Vpush; var dW = W2 - W1; if (dV.Bad || dW.Bad) continue;
                    // ---- the parts' buffers keep only plain pushes; the rule's extra goes to every part as one rigid change
                    foreach (int i in g)
                    {
                        var h = (Couplers.Hdr*)forceHdr[i];
                        if (h != null && h->Length > 0) { byte* e0 = Couplers.Elems(h); for (int n = 0; n < h->Length; n++) { byte* e = e0 + 36 * n; *(float*)(e + 24) = 0f; *(float*)(e + 28) = 0f; } }
                        var b = wb[i]; if (!Ecs.HasC(em, b.p, Ecs.tiVel)) continue;
                        var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(b.p, Ecs.tiVel);
                        pv->Linear = Ecs.Add(pv->Linear, (dV + D3.Cross(dW, b.com - C)).F);
                        pv->Angular = Ecs.Add(pv->Angular, b.R.TMul(dW).F);
                    }
                    groups++;
                }
                if (groups > 0) { wMoveTicks++; wMoveGroups = System.Math.Max(wMoveGroups, groups); }
            }
            catch (Exception ex) { if (weldWarnings++ < 3) ModLog.Warn("thrust as one vehicle: " + ex.Message); }
            finally { wb.Clear(); wbIndex.Clear(); }
        }
    }
}
