using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;

namespace CrapMechanics
{
    /// <summary>0.31.41 (Andre, 06/12: "the weight of what is on the joint has to be added to the total weight"; Saff's video: the Massmeter
    /// showed 15.1 t on a ship the garage weighs at 16.6 t). The game's Massmeter writes 1/InverseMass of its OWN physics part to its port 0
    /// [SCTick_Massmeter.ActiveJob.Execute, EPC_SCMassmeter.cs:65-68]. A ship in one piece is one part, so that is the whole ship; a ship with the
    /// mod's joints is several parts, and everything on the other side of a bearing, piston or turret was missing — an auto-hover built on
    /// "massmeter × gravitymeter" then lifts too little. Here, after the tick groups, every Massmeter on a vehicle linked by the mod's joints gets
    /// the REAL mass of the whole vehicle on its port (the mod's made-up solver masses never count). Same clamp and same "0 when the part has
    /// no mass" as the game. A Massmeter on a part with no mod joint is left alone.</summary>
    internal static class Massmeter
    {
        public static bool WholeVehicle = true;   // [Physics] massmeter_whole_vehicle
        static TypeIndex tiMM; static bool ok, failed; static EntityQuery q;
        static readonly List<Entity> list = new List<Entity>();
        static readonly Dictionary<long, long> par = new Dictionary<long, long>();
        static readonly Dictionary<long, Entity> ents = new Dictionary<long, Entity>();
        static readonly Dictionary<long, double> total = new Dictionary<long, double>();
        static int errors, logged;

        static bool Prepare(EntityManager em)
        {
            if (ok) return true; if (failed) return false;
            try
            {
                tiMM = TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeMassmeter>());
                var a = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ComponentType>(2);
                a[0] = ComponentType.ReadOnly(tiMM); a[1] = ComponentType.ReadOnly(Ecs.tiPortRef);
                q = em.CreateEntityQuery(a); ok = true; return true;
            }
            catch (Exception ex) { failed = true; ModLog.Warn("massmeter (whole vehicle): off (" + ex.Message + ")"); return false; }
        }

        static long Find(long x) { while (par.TryGetValue(x, out var p) && p != x) x = p; return x; }

        /// <summary>Postfix of the TickPre and TickPost groups: the game's Massmeter job has written its part's mass by then (whichever of the two
        /// groups it runs in), and the next copy to the cables (SpaceshipElectricGetInputs, TickPost OrderFirst) reads what is written here.</summary>
        internal static unsafe void Step(EntityManager em)
        {
            if (!WholeVehicle) return;
            try
            {
                if (!Prepare(em)) return;
                Ecs.QueryInto(q, list); if (list.Count == 0) return;
                par.Clear(); ents.Clear(); total.Clear();
                foreach (var (a, b) in JointSystem.MassLinks())
                {
                    if (Ecs.IsNull(a) || Ecs.IsNull(b) || a.Index == b.Index) continue;
                    long ka = Ecs.K(a), kb = Ecs.K(b);
                    if (!par.ContainsKey(ka)) { par[ka] = ka; ents[ka] = a; } if (!par.ContainsKey(kb)) { par[kb] = kb; ents[kb] = b; }
                    long ra = Find(ka), rb = Find(kb); if (ra != rb) par[ra] = rb;
                }
                if (par.Count == 0) return;
                bool sums = false;
                foreach (var mm in list)
                {
                    var part = Ecs.Parent(em, mm); if (Ecs.IsNull(part)) continue;
                    long k = Ecs.K(part); if (!par.ContainsKey(k)) continue;
                    if (!(JointSystem.RealMassOf(em, part) > 0)) continue;   // the game writes 0 there: left as it is
                    if (!sums) { foreach (var kv in ents) { long r = Find(kv.Key); total.TryGetValue(r, out var t); total[r] = t + JointSystem.RealMassOf(em, kv.Value); } sums = true; }
                    if (!total.TryGetValue(Find(k), out var m) || !(m > 0)) continue;
                    var ports = Ecs.BufferEntities(em, mm, Ecs.tiPortRef); if (ports.Length == 0) continue;
                    var p = ports[0]; if (!Ecs.Alive(em, p) || !Ecs.Has(em, p, Ecs.tiPort)) continue;
                    var port = (byte*)em.GetComponentDataRawRW(p, Ecs.tiPort); if (port == null) continue;
                    float v = (float)System.Math.Min(m, 1e20);
                    if (logged < 3 && System.Math.Abs(*(float*)(port + 8) - v) > 1f) { logged++; ModLog.Info("massmeter " + mm.Index + ": " + (*(float*)(port + 8)).ToString("F0") + " kg (its own part) -> " + v.ToString("F0") + " kg (the whole vehicle on the mod's joints)"); }
                    *(float*)(port + 8) = v;
                }
            }
            catch (Exception ex) { if (errors++ < 3) ModLog.Warn("massmeter (whole vehicle): " + ex.Message); }
        }
        internal static void Forget() { par.Clear(); ents.Clear(); total.Clear(); logged = 0; }
    }
}
