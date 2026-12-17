using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace CrapMechanics
{
    /// <summary>0.33.3 — the Suspension's FREE TIP (a player, via Andre: "he put the suspension on the floor and a pile of blocks above it,
    /// ran the simulation, the pile falls on the suspension and it does not move ... no spring effect on impact"; Andre: "both ends have to be
    /// physical on their own").
    ///
    /// Every joint of this mod lives BETWEEN BLOCKS: the game splits a ship into parts where the glue between two blocks is released, so a
    /// Suspension with nothing glued on its top face had no second body and was a plain box. A block cannot be split in two, so the free tip
    /// is a swept spring (what a vehicle's "raycast suspension" is):
    ///  - the block's collider now stops at the top of its solid part (SuspSolidTop; gen_prefabs) — the last 30 cm, where the plate travels,
    ///    are empty for the physics;
    ///  - every physics tick, with nothing glued on top, five rays go from the solid part to the plate's rest height. The nearest thing they
    ///    find (the ground, a loose block, another ship) is what the plate rests on: the plate is drawn there and the spring pushes that body
    ///    along the axis and this block's part the other way with the same impulse — nothing is made up; against the ground (a static
    ///    body) only this part is pushed, as with any contact;
    ///  - the spring is the block's knob (the same frequency as the glued one) and [Suspension] damping. It is sized for the heavier of the
    ///    two loads it can meet: this block's whole vehicle (every part joined to it by the mod's joints) or the body on the plate. A load of
    ///    that mass sinks g / (2·pi·f)², the same reading as the glued spring; a lighter one sinks less. The impulse is the implicit one (the
    ///    spring's force at the END of the tick), so no stiffness or mass ratio can make it blow up;
    ///  - past its travel the load sits on the solid part, as before.
    /// With something glued on top nothing here runs: that is still the joint of Suspension.cs.
    /// The rays read the game's own physics world (PhysicsWorldSingleton.CollisionWorld, the one its Distance Meter casts into, with the same
    /// collision filter). The world is the one built at the start of this tick, so what it shows of a moving body is one tick old: the
    /// distance is corrected with that body's speed. Runs with the stabilizers, on the machine that runs the physics.</summary>
    internal static partial class JointSystem
    {
        public static bool SuspFreeTip = true;                 // [Suspension] free_tip
        const float SuspSolidTop = 0.2f;                       // block-local y where the collider ends (gen_prefabs: SUSP_SOLID_TOP), at scale 1
        const float TipRayR = 0.15f;                           // the four outer rays, this far from the axis
        static CollisionWorld tipWorld; static EntityQuery qPhysWorld; static TypeIndex tiPhysWorld; static int tipWorldSize, tipWorldState;   // 0 not tried, 1 ok, -1 failed
        static int tipErrors;

        /// <summary>This tick's copy of the game's collision world in a boxed CollisionWorld the interop can call (the interop gives the
        /// struct as a class, so the component's bytes are copied into one object kept for that).</summary>
        static unsafe bool TipWorld(EntityManager em)
        {
            if (tipWorldState < 0) return false;
            try
            {
                if (tipWorldState == 0)
                {
                    tiPhysWorld = TypeManager.GetTypeIndex(Il2CppType.Of<PhysicsWorldSingleton>());
                    var d = new EntityQueryDesc();
                    var all = new Il2CppStructArray<ComponentType>(1); all[0] = ComponentType.ReadOnly(tiPhysWorld);
                    d.All = all; d.Options = EntityQueryOptions.IncludeSystems;   // the singleton sits on a system's entity
                    var arr = new Il2CppReferenceArray<EntityQueryDesc>(1); arr[0] = d;
                    qPhysWorld = em.CreateEntityQuery(arr);
                    uint al = 0; tipWorldSize = IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<CollisionWorld>.NativeClassPtr, ref al);
                    if (tipWorldSize < 64 || tipWorldSize > 4096) throw new Exception("odd CollisionWorld size " + tipWorldSize);
                    tipWorld = new CollisionWorld();
                    tipWorldState = 1;
                    ModLog.Info("suspension free tip: the game's physics world is readable (CollisionWorld " + tipWorldSize + " B)");
                }
                var es = Ecs.QueryList(qPhysWorld); if (es.Count == 0) return false;
                byte* src = (byte*)Ecs.RO(em, es[0], tiPhysWorld); if (src == null) return false;
                byte* dst = (byte*)IL2CPP.il2cpp_object_unbox(tipWorld.Pointer);
                Buffer.MemoryCopy(src, dst, tipWorldSize, tipWorldSize);   // PhysicsWorldSingleton starts with PhysicsWorld, which starts with CollisionWorld
                return true;
            }
            catch (Exception ex) { tipWorldState = -1; ModLog.Warn("suspension free tip: the game's physics world could not be read (" + ex.Message + ") — a Suspension with nothing glued on top stays a plain block"); return false; }
        }

        /// <summary>The parts joined to this one by the mod's active joints, itself included: their mass together.</summary>
        static unsafe float TipVehicleMass(EntityManager em, Entity part)
        {
            var seen = new HashSet<long> { Ecs.K(part) }; var list = new List<Entity> { part };
            bool grew = true; int guard = 0;
            while (grew && guard++ < 64)
            {
                grew = false;
                foreach (var j in allJoints.Values)
                {
                    if (j.state != 2 || Ecs.IsNull(j.partA) || Ecs.IsNull(j.partB)) continue;
                    bool a = seen.Contains(Ecs.K(j.partA)), b = seen.Contains(Ecs.K(j.partB));
                    if (a == b) continue;
                    var other = a ? j.partB : j.partA; seen.Add(Ecs.K(other)); list.Add(other); grew = true;
                }
            }
            float m = 0f;
            foreach (var p in list)
            {
                if (!Ecs.Alive(em, p) || !Ecs.HasC(em, p, Ecs.tiMass)) continue;
                var pm = (PhysicsMass*)Ecs.RO(em, p, Ecs.tiMass); if (pm->InverseMass > 0f) m += 1f / pm->InverseMass;
            }
            return m;
        }

        struct TipBody { public bool dyn; public float invM; public float3 invI, com, lin, angW; public quaternion qi; }
        static unsafe TipBody TipRead(EntityManager em, Entity part)
        {
            var b = new TipBody();
            if (Ecs.IsNull(part) || !Ecs.Alive(em, part) || !Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) return b;
            var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); if (!(pm->InverseMass > 0f)) return b;
            var lt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT); var pv = (PhysicsVelocity*)Ecs.RO(em, part, Ecs.tiVel);
            b.dyn = true; b.invM = pm->InverseMass; b.invI = pm->InverseInertia; b.qi = Ecs.QMul(lt->Rotation, pm->InertiaOrientation);
            b.com = Ecs.CenterOfMass(em, part); b.lin = pv->Linear; b.angW = Ecs.Rot(b.qi, pv->Angular);
            return b;
        }
        static float3 TipVelAt(in TipBody b, float3 p) => b.dyn ? Ecs.Add(b.lin, Ecs.Cross(b.angW, Ecs.Sub(p, b.com))) : default;
        /// <summary>1 / (the mass this body shows to a push along n at p).</summary>
        static float TipInvMassAt(in TipBody b, float3 p, float3 n)
        {
            if (!b.dyn) return 0f;
            var a = Ecs.Rot(Ecs.Inv(b.qi), Ecs.Cross(Ecs.Sub(p, b.com), n));
            return b.invM + a.x * a.x * b.invI.x + a.y * a.y * b.invI.y + a.z * a.z * b.invI.z;
        }
        static unsafe void TipImpulse(EntityManager em, Entity part, in TipBody b, float3 p, float3 imp)
        {
            if (!b.dyn) return;
            var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel); if (pv == null) return;
            var t = Ecs.Rot(Ecs.Inv(b.qi), Ecs.Cross(Ecs.Sub(p, b.com), imp));
            var dl = Ecs.Mul(imp, b.invM); var da = new float3 { x = t.x * b.invI.x, y = t.y * b.invI.y, z = t.z * b.invI.z };
            float chk = dl.x + dl.y + dl.z + da.x + da.y + da.z; if (float.IsNaN(chk) || float.IsInfinity(chk)) return;
            pv->Linear = Ecs.Add(pv->Linear, dl); pv->Angular = Ecs.Add(pv->Angular, da);
        }

        /// <summary>Once per physics tick (after the stabilizers).</summary>
        internal static unsafe void SuspTipTick(EntityManager em)
        {
            if (!SuspFreeTip || allJoints.Count == 0 || !Multi.Authoritative(em)) return;
            const float dt = 1f / 60f;
            bool world = false, worldTried = false;
            foreach (var j in allJoints.Values)
            {
                if (!j.susp) continue;
                try
                {
                    if (j.state == 2 || !Ecs.Alive(em, j.block)) { j.tipOn = false; continue; }
                    var part = Ecs.Parent(em, j.block);
                    if (!Ecs.IsPart(em, part)) { j.tipOn = false; j.tipLogged = false; j.tipTouch = 0; j.tipX = 0f; continue; }
                    if (!worldTried) { worldTried = true; world = TipWorld(em); }
                    if (!world) { j.tipOn = false; continue; }
                    if (!Multi.MyPart(em, part)) continue;
                    float s = j.scale > 0f ? j.scale : 1f, L = SuspTravel * s;
                    Ecs.Pose(em, j.block, out var pos, out var rot);
                    var n = Ecs.Rot(rot, Ecs.UY); var ux = Ecs.Rot(rot, Ecs.UX); var uz = Ecs.Rot(rot, Ecs.UZ);
                    var baseP = Ecs.Add(pos, Ecs.Mul(n, (SuspSolidTop * s) + 0.002f));
                    // the nearest thing above the solid part, within the travel
                    float best = 2f; RaycastHit bh = default; bool own = false;
                    for (int r = 0; r < 5; r++)
                    {
                        var o = baseP;
                        if (r > 0) { float rr = TipRayR * s; o = Ecs.Add(o, Ecs.Add(Ecs.Mul(ux, r == 1 ? rr : r == 2 ? -rr : 0f), Ecs.Mul(uz, r == 3 ? rr : r == 4 ? -rr : 0f))); }
                        var input = new RaycastInput { Start = o, End = Ecs.Add(o, Ecs.Mul(n, L)), Filter = new CollisionFilter { BelongsTo = 0xFFFFFFFFu, CollidesWith = 0x0002B41Fu, GroupIndex = 0 } };
                        if (!tipWorld.CastRay(input, out var h)) continue;
                        if (h.Entity.Index == part.Index && h.Entity.Version == part.Version) { if (r == 0 && h.Fraction < 0.1f) own = true; continue; }
                        if (h.Fraction < best) { best = h.Fraction; bh = h; }
                    }
                    if (!j.tipLogged)
                    {
                        j.tipLogged = true;
                        ModLog.Info(j.name + " " + j.block.Index + ": nothing glued on its top face — free tip: the plate rests on whatever comes within " + (L * 100f).ToString("F0") + " cm of the solid part ("
                            + tipWorld.NumBodies + " bodies in the physics world)" + (own ? " — BUT the block's own collider still fills that space: this is the old prefab, run Build + Deploy for the new one" : ""));
                    }
                    j.tipOn = true;
                    if (best > 1f)
                    {
                        if (j.tipTouch != 0) { j.tipTouch = 0; ModLog.Info(j.name + " " + j.block.Index + ": free tip is clear again"); }
                        j.tipX = 0f; SuspVisual(em, j, 0f); continue;
                    }
                    var B = bh.Entity; var A = TipRead(em, part); var Bb = TipRead(em, B);
                    if (!A.dyn && !Bb.dyn) { SuspVisual(em, j, -(L - best * L)); continue; }
                    var p = bh.Position;
                    float vA = Ecs.Dot(n, TipVelAt(A, p)), vB = Ecs.Dot(n, TipVelAt(Bb, p));
                    float vrel = vB - vA;                                             // + = the body moves away from the solid part
                    float d = ClampF(best * L + vB * dt, 0f, L), x = L - d;           // the world is one tick old for the other body
                    float hz = j.suspHz > 0f ? j.suspHz : SuspFreqOf(0.33f), w = 6.2831853f * hz;
                    float mVeh = TipVehicleMass(em, part), mB = Bb.dyn ? 1f / Bb.invM : 0f;
                    // 0.33.3b (Andre's first run: a 100 kg body on the plate of a 2.9 t vehicle was thrown off again and again — the spring was
                    // sized for the vehicle): a loose body on the plate is the load, so the spring is sized for IT; against a fixed body
                    // (the ground) the load is this block's own vehicle
                    float mRef = Bb.dyn ? mB : mVeh;
                    if (!(mRef > 0f)) continue;
                    float k = mRef * w * w, c = 2f * SuspDamping * mRef * w;
                    float K = TipInvMassAt(A, p, n) + TipInvMassAt(Bb, p, n); if (!(K > 0f)) continue;
                    float lam = dt * (k * x - (c + dt * k) * vrel) / (1f + dt * (c + dt * k) * K);
                    if (float.IsNaN(lam) || float.IsInfinity(lam)) continue;
                    if (lam > 0f)
                    {
                        var imp = Ecs.Mul(n, lam);
                        TipImpulse(em, part, A, p, Ecs.Mul(imp, -1f));
                        if (Bb.dyn) TipImpulse(em, B, Bb, p, imp);
                    }
                    j.tipX = x; SuspVisual(em, j, -x);
                    int touch = Bb.dyn ? B.Index + 1 : -1;
                    j.tTipLog += dt;
                    if (touch != j.tipTouch || (j.tTipLog >= 3f && j.nTipLog < 8))
                    {
                        if (touch != j.tipTouch) j.nTipLog = System.Math.Min(j.nTipLog, 4);
                        j.tipTouch = touch; j.tTipLog = 0f; j.nTipLog++;
                        ModLog.Info(j.name + " " + j.block.Index + ": free tip on " + (Bb.dyn ? "part " + B.Index + " (" + mB.ToString("F0") + " kg)" : "a fixed body (ground)") + ", pressed " + (x * 100f).ToString("F1") + " of "
                            + (L * 100f).ToString("F0") + " cm, closing at " + (-vrel).ToString("F2") + " m/s; spring " + hz.ToString("F1") + " Hz sized for " + mRef.ToString("F0") + " kg (this vehicle " + mVeh.ToString("F0")
                            + " kg), push this tick " + (lam > 0f ? (lam / dt).ToString("F0") : "0") + " N");
                    }
                }
                catch (Exception ex)
                {
                    if (tipErrors++ < 5) ModLog.Warn(j.name + " free tip: " + ex.Message);
                    if (tipErrors == 20) { tipWorldState = -1; ModLog.Warn("suspension free tip: switched off for this run after 20 errors — a Suspension with nothing glued on top is a plain block again"); }
                }
            }
        }
    }
}
