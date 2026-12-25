using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre: "a block like the wind shield generator, only a gravity generator: inside its area it makes a different gravity ... so
    /// people can build a claw machine, billiards, basketball"). SC_GravityGenerator: a box of space, fixed to the block, where LOOSE pieces feel the
    /// gravity it makes instead of the planet's.
    /// Ports: 0 AREA (the box's longest side in metres, the other two keep their proportion; nothing connected = the size set with the Wrench),
    /// 1 GRAVITY (m/s2; nothing connected = the Wrench's), 2 field output (the gravity it is making now), 3 power: [Gravity Generator]
    /// power_per_m3 x volume x gravity / 9.81 (the larger of its own and the planet's it holds back). Both ramp up and down, like the game's shields.
    /// Wrench: X, Y, Z of the box, where it is (offset from the block), the gravity, its direction (the block's down or up, to the box's centre,
    /// away from it), whether the planet's gravity is taken out inside the box, and when the box is drawn.
    ///
    /// Which pieces: every part whose centre of mass is inside the box and that is not of the same vehicle as the generator (parts linked by the
    /// mod's joints, locked recouplers and turrets count as one vehicle: JointSystem.RefreshGroups) — so a claw on pistons does not get heavier, the
    /// balls it holds do. The game has ONE gravity vector for the whole world (PhysicsStep.Gravity, UniverseGravitySystem) and gives every body
    /// v += g·dt; this adds (wanted - g)·dt to the bodies inside, in the physics tick, before the solver.
    /// Not a cheat drive: what it pushes pushes back. The opposite impulse goes to the generator's own part, at the piece's position, so a ball
    /// resting on the ship's floor adds up to nothing. Players are not affected (their gravity is the game's own system).
    /// Host / solo only, like every force of the mod; clients see the parts move and the block's drawing.</summary>
    internal sealed class GravGen
    {
        public Entity block; public float tRead = 9f;
        public float sx = 4f, sy = 3f, sz = 4f, ox, oy, oz, g = 9.81f; public int dir, show; public bool cancel = true;   // Wrench
        public float k, gNow; public byte pState = 255; public float lastOut = float.NaN; public bool logged, on;              // k = the size now over the Wrench's
        public Entity core, ra, rb, field; public float tFind = 9f, angle; public int level = -1, fLevel = -1; public bool visLogged, shown; public float3 dSize, dOff;
    }
    internal sealed class Ball
    {
        public Entity block; public float r = 0.125f, mass, bounce, fric, roll, drag, grav = 1f, hold = 2f, floor = 1f; public float tRead = 9f; public bool logged;
        public string guid; public float3 gField, vPrev, wPrev, gDir, kickDir; public bool hasField, vPrevOk, held, gOk, smoothSaid; public int gndTicks, airT, kickN, rampT; public float kickLen; public bool nearBall;   // for the rolling friction: the fields' pull this tick, the speed the tick before
        public long alone, aloneTry; public int aloneWait;   // the part this ball is alone in (only then is the part's mass the ball's)
        public readonly Entity[] looks = new Entity[3]; public int look = -1, lookShown = -1; public float tLook = 9f; public bool lookLogged;
    }

    internal static partial class JointSystem
    {
        public static float GravPower = 0.25f, GravMaxSize = 30f, GravMax = 50f, GravMaxPower = 150f;   // [Gravity Generator]
        static readonly Dictionary<long, GravGen> gravs = new Dictionary<long, GravGen>();
        static readonly Dictionary<long, Ball> balls = new Dictionary<long, Ball>();
        static bool gravHashOk; static ulong hashGrav; static readonly ulong[] hashBall = new ulong[4];
        internal static readonly string[] BallNames = { "SC_BallSmall", "SC_BallMedium", "SC_BallLarge", "SC_BallTiny" };   // 0.43.0: + the 12.5 cm one (pool, mini golf)
        internal static readonly float[] BallRadius = { 0.125f, 0.25f, 0.5f, 0.0625f }, BallMass = { 2f, 10f, 40f, 0.3f };
        internal static readonly int[] BallLookDef = { 0, 1, 2, 0 };
        public static bool BallSmooth = true; static int ballSmoothed; static float ballDt = 1f / 60f;
        static Ball traceBall; static int traceN; static readonly System.Text.StringBuilder traceSb = new System.Text.StringBuilder();
        // 0.43.0 (Andre: "I could not make the little ball hit the others and have them bounce without raising the vertical bounce too, which
        // throws them off the table"): the bounce is the collider's (walls, other balls); the bounce off the floor is cut down to its own setting
        internal static readonly float[] BallBounceDef = { 0.6f, 0.6f, 0.6f, 0.85f }, BallFloorDef = { 0.6f, 0.6f, 0.6f, 0.2f }, BallRollDef = { 0.4f, 0.4f, 0.4f, 0.2f };
        internal static int BallIdx(float r) => r < 0.1f ? 3 : r < 0.2f ? 0 : r < 0.4f ? 1 : 2;
        const float GravCoreY = 0.10f;   // models_v2.GRAV_CORE_Y

        static void ForgetGrav() { BlockFriction.Forget(); ForgetBallPlay(); ForgetChess(); ForgetRings(); ToolReset(); toolNow = -1; strikes.Clear(); rackAsk = null; ForgetGameNet(); ForgetClientDrive(); gravs.Clear(); balls.Clear(); ballBroken.Clear(); gravList.Clear(); gravListAge = 99; }

        // ---------------------------------------------------------------- every frame, every machine: which blocks there are, their settings, the drawing
        static void GravStep(EntityManager em, float dt)
        {
            if (!gravHashOk)
            {
                hashGrav = Ecs.HashPrefab("SC_GravityGenerator"); for (int i = 0; i < BallNames.Length; i++) hashBall[i] = Ecs.HashPrefab(BallNames[i]);
                gravHashOk = hashGrav != 0; if (!gravHashOk) return;
            }
            var ga = Garage.Set(em); var fl = Ecs.Launched(em);
            foreach (var set in new[] { ga, fl })
            {
                foreach (var e in set.Of(hashGrav)) { long k = Ecs.K(e); if (!gravs.TryGetValue(k, out var s) || s.block.Version != e.Version) gravs[k] = new GravGen { block = e }; }
                for (int i = 0; i < BallNames.Length; i++)
                    foreach (var e in set.Of(hashBall[i])) { long k = Ecs.K(e); if (!balls.TryGetValue(k, out var b) || b.block.Version != e.Version) balls[k] = new Ball { block = e, r = BallRadius[i], mass = BallMass[i] }; }
            }
            if (gravs.Count == 0 && balls.Count == 0) { try { ToolsFrame(em, dt); } catch (Exception ex) { WarnLimited("game tools (keys): " + ex.Message); } return; }   // (the tools are drawn in the hand, and the view lock is taken back, with no ball around too)
            List<long> dead = null; bool hand = Wrench.IsInHand;
            foreach (var kv in gravs)
            {
                var s = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, s.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                    s.tRead += dt; if (s.tRead >= 0.25f) { s.tRead = 0f; GravRead(em, s); }
                    GravVisual(em, s, dt, hand);
                }
                catch (Exception ex) { WarnLimited("gravity generator (drawing) " + s.block.Index + ": " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) gravs.Remove(k);
            dead = null;
            foreach (var kv in balls)
            {
                var b = kv.Value;
                if (!Ecs.Alive(em, b.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                try
                {
                    b.tRead += dt;
                    if (b.tRead >= 0.5f)
                    {
                        b.tRead = 0f; BallRead(em, b);
                        // 0.43.0: a client has no physics tick of the mod (GravTick, where the host finds this out): which balls are loose,
                        // for its own aiming with the cue, the triangle and the hand
                        if (!Multi.Authoritative(em)) { var cp = Ecs.Parent(em, b.block); b.alone = Ecs.IsPart(em, cp) && Ecs.Children(em, cp).Count == 1 ? Ecs.K(cp) : 0; }
                    }
                    BallLook(em, b, dt);
                }
                catch (Exception ex) { WarnLimited("ball " + b.block.Index + ": " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) balls.Remove(k);
            try { BallsRelease(em, dt); } catch (Exception ex) { WarnLimited("balls: releasing: " + ex.Message); }
            try { BallPlayFrame(em); } catch (Exception ex) { WarnLimited("balls and players (keys): " + ex.Message); }
            try { ToolsFrame(em, dt); } catch (Exception ex) { WarnLimited("game tools (keys): " + ex.Message); }
        }

        /// <summary>0.43.0b: a ball has one small glue square under it (without any, the game's H display crashed: GaragebotSystem walks every block's
        /// glue points). In flight the mod releases whatever that square glued, the way the bearings release their top face (BreakInTick), and the
        /// game makes the ball a part of its own. Looked at 4 times a second for the whole flight: a time rewind puts the joints back.</summary>
        static readonly List<(int idx, Entity a, Entity b, float breakForce)> ballBroken = new List<(int, Entity, Entity, float)>();
        static readonly HashSet<long> ballKeys = new HashSet<long>(); static float tBallFree = 9f;
        static unsafe void BallsRelease(EntityManager em, float dt)
        {
            tBallFree += dt; if (tBallFree < 0.25f) return; tBallFree = 0f;
            if (balls.Count == 0 || !Signal.Launched) { ballBroken.Clear(); return; }
            if (!Multi.Authoritative(em) || !JointsCanBreak(em)) return;
            ballKeys.Clear();
            foreach (var b in balls.Values) if (Ecs.Alive(em, b.block) && Ecs.IsPart(em, Ecs.Parent(em, b.block))) ballKeys.Add(Ecs.K(b.block));
            if (ballKeys.Count == 0 || Ecs.QueryList(Ecs.QSing).Count == 0) return;
            var joints = Ecs.Joints(em, out int n); if (joints == null) return;
            var live = LiveSet(em, n); if (live == null) return;
            int c = 0;
            for (int k = 0; k < n; k++)
            {
                if (!live[k] || pendingBreak.Contains(k)) continue;
                var sj = &joints[k];
                if (!ballKeys.Contains(Ecs.K(sj->_a)) && !ballKeys.Contains(Ecs.K(sj->_b))) continue;
                BreakInto(ballBroken, sj, k); c++;
            }
            if (c > 0) ModLog.Info("balls: " + c + " glue joint(s) of " + ballKeys.Count + " ball(s) released — they are loose now");
        }
        internal static void GravChanged() { foreach (var s in gravs.Values) s.tRead = 9f; foreach (var b in balls.Values) b.tRead = 9f; }

        static void GravRead(EntityManager em, GravGen s)
        {
            float R(string k, float d) => Knobs.StoredOr(em, s.block, k, d);
            s.sx = ClampF(R("gvx", 4f), 0.5f, GravMaxSize); s.sy = ClampF(R("gvy", 3f), 0.5f, GravMaxSize); s.sz = ClampF(R("gvz", 4f), 0.5f, GravMaxSize);
            s.ox = R("gvox", 0f); s.oy = R("gvoy", 0f); s.oz = R("gvoz", 0f);
            s.g = ClampF(R("gvg", 9.8f), 0f, GravMax); s.dir = (int)Math.Round(R("gvdir", 0f)); s.cancel = R("gvcancel", 1f) >= 0.5f; s.show = (int)Math.Round(R("gvshow", 0f));
        }
        /// <summary>The power it asks for with the Wrench's size and gravity (the panel's row).</summary>
        internal static float GravAsks(EntityManager em, Entity block)
        {
            var s = new GravGen { block = block }; try { GravRead(em, s); } catch (Exception) { return 0f; }
            return Math.Min(GravMaxPower, GravPower * s.sx * s.sy * s.sz * s.g / 9.81f);
        }
        /// <summary>The box: centre in the block's own axes (it stands on the block's bottom face, plus the offset) and half sizes, at scale k.</summary>
        static void GravBox(GravGen s, float k, out float3 c, out float3 h)
        {
            h = new float3 { x = s.sx * 0.5f * k, y = s.sy * 0.5f * k, z = s.sz * 0.5f * k };
            c = new float3 { x = s.ox, y = -0.375f + h.y + s.oy, z = s.oz };
        }

        // ---------------------------------------------------------------- physics tick (host / solo)
        static bool gwOk; static float3 gwNow;   // the planet's gravity in this tick
        struct GravAct { public GravGen s; public Entity part; public long root; public float3 o, h, up; public quaternion inv; public float g; }
        static readonly List<GravAct> gravActs = new List<GravAct>(); static List<Entity> gravList = new List<Entity>(); static int gravListAge = 99;
        static readonly Dictionary<long, Ball> ballOfPart = new Dictionary<long, Ball>(); static readonly Dictionary<long, Entity> ballRef = new Dictionary<long, Entity>();

        /// <summary>Once per physics tick, after the stabilizers.</summary>
        internal static unsafe void GravTick(EntityManager em)
        {
            if (!Multi.Authoritative(em)) { try { ClientFollowTick(em); } catch (Exception ex) { WarnLimited("multiplayer: client follow: " + ex.Message); } return; }   // 0.43.0 (ClientDrive.cs)
            if (gravs.Count == 0 && balls.Count == 0) return;
            const float dt = 1f / 60f;
            gravActs.Clear(); ballOfPart.Clear(); ballRef.Clear();
            gwOk = Gravity(em, dt, out gwNow); if (!gwOk) gwNow = default;
            foreach (var b in balls.Values)
            {
                if (!Ecs.Alive(em, b.block)) continue; var p = Ecs.Parent(em, b.block);
                if (!Ecs.IsPart(em, p)) { b.alone = 0; continue; }
                // only a ball that is ALONE in its part: until its glue is released it is a block of the ship's part, whose mass is not the ball's
                long kp = Ecs.K(p);
                if (b.alone != kp)
                {
                    if (b.aloneTry == kp && b.aloneWait-- > 0) continue;
                    b.aloneTry = kp; b.aloneWait = 10;
                    if (Ecs.Children(em, p).Count != 1) continue;
                    b.alone = kp;
                }
                ballOfPart[kp] = b;
            }
            foreach (var s in gravs.Values)
            {
                try { GravOne(em, s, dt); }
                catch (Exception ex) { s.on = false; WarnLimited("gravity generator " + s.block.Index + ": " + ex.Message); }
            }
            if (gravActs.Count > 0)
            {
                RefreshGroups(em);
                for (int i = 0; i < gravActs.Count; i++) { var a = gravActs[i]; a.root = Root(Ecs.K(a.part)); gravActs[i] = a; }
                if (++gravListAge > 6) { gravListAge = 0; gravList = Ecs.Parts(em); }
                foreach (var p in gravList)
                {
                    try { GravPart(em, p, gwNow, dt); }
                    catch (Exception ex) { WarnLimited("gravity generator, part " + p.Index + ": " + ex.Message); }
                }
            }
            foreach (var kv in ballOfPart)
            {
                try { BallTick(em, kv.Value, Ecs.Parent(em, kv.Value.block), ballRef.TryGetValue(kv.Key, out var rf) ? rf : Entity.Null, dt); }
                catch (Exception ex) { WarnLimited("ball " + kv.Value.block.Index + ": " + ex.Message); }
            }
            try { BallPlayTick(em, dt); } catch (Exception ex) { WarnLimited("balls and players: " + ex.Message); }   // 0.43.0 (BallPlay.cs), after the gravity
            try { RingTick(em, dt); } catch (Exception ex) { WarnLimited("ball rings: " + ex.Message); }   // 0.43.0 (Rings.cs)
            try { ToolsTick(em, dt); } catch (Exception ex) { WarnLimited("game tools: " + ex.Message); }   // 0.43.0 (GameTools.cs)
            try { BallPairs(em); } catch (Exception ex) { WarnLimited("balls (ball against ball): " + ex.Message); }
            // the speed every ball goes into the physics step with (BallTick compares the next tick's with it)
            try
            {
                foreach (var kv in ballOfPart)
                {
                    var b0 = kv.Value; var pt0 = Ecs.Parent(em, b0.block);
                    if (Ecs.IsPart(em, pt0) && Ecs.HasC(em, pt0, Ecs.tiVel) && Ecs.HasC(em, pt0, Ecs.tiMass) && Ecs.HasC(em, pt0, Ecs.tiLT))
                    {
                        var pv0 = (PhysicsVelocity*)Ecs.RO(em, pt0, Ecs.tiVel); b0.vPrev = pv0->Linear; b0.vPrevOk = true;
                        b0.wPrev = Ecs.Rot(Ecs.QMul(((LocalTransform*)Ecs.RO(em, pt0, Ecs.tiLT))->Rotation, ((PhysicsMass*)Ecs.RO(em, pt0, Ecs.tiMass))->InertiaOrientation), pv0->Angular);
                    }
                    else b0.vPrevOk = false;
                }
            }
            catch (Exception ex) { WarnLimited("balls (speed kept): " + ex.Message); }
        }

        static void GravOne(EntityManager em, GravGen s, float dt)
        {
            if (!Ecs.Alive(em, s.block)) return;
            var part = Ecs.Parent(em, s.block);
            if (!Ecs.IsPart(em, part)) { s.k = 0f; s.gNow = 0f; s.on = false; s.logged = false; return; }
            var ps = Ecs.Ports(em, s.block); if (ps == null || ps.Length < 4) return;
            if (s.tRead > 1f) GravRead(em, s);
            float big = Math.Max(s.sx, Math.Max(s.sy, s.sz)), wantK = 1f, wantG = s.g;
            if (Ecs.ReadInput(em, ps[0], out var va, out _, out _)) wantK = ClampF(va, 0f, GravMaxSize) / big;
            if (Ecs.ReadInput(em, ps[1], out var vg, out _, out _)) wantG = ClampF(vg, -GravMax, GravMax);
            if (float.IsNaN(wantK)) wantK = 0f; if (float.IsNaN(wantG)) wantG = 0f;
            if (wantK <= 0.001f) wantG = 0f;
            // power for what is asked for (volume x gravity), not for what the ramp has reached; holding back the planet's gravity costs too (a
            // weightless room on a planet is not free), so it is the larger of the two
            float vol = s.sx * s.sy * s.sz * wantK * wantK * wantK, power = GravPower * vol * Math.Max(Math.Abs(wantG), s.cancel ? Ecs.Len(gwNow) : 0f) / 9.81f;
            if (power > GravMaxPower) power = GravMaxPower;   // 0.43.0 (Andre: "do not let the generator go over 150 P/s, so the cable does not burst")
            Ecs.SetConsumption(em, s.block, power);
            bool has = Ecs.HasPower(em, s.block, out var st) || power <= 0f;
            if (st != s.pState) { s.pState = st; ModLog.Info("SC_GravityGenerator " + s.block.Index + ": power " + StateName(st) + " (asks for " + power.ToString("F1") + " P/s)"); }
            if (!has) wantG = 0f;
            s.k = Toward(s.k, wantK, 1.5f * dt); s.gNow = Toward(s.gNow, wantG, 15f * dt);
            s.on = has && s.k > 0.001f && (s.gNow != 0f || (s.cancel && wantK > 0.001f && gwOk));
            if (float.IsNaN(s.lastOut) || Math.Abs(s.gNow - s.lastOut) > 0.005f) { s.lastOut = s.gNow; Ecs.WritePort(em, ps[2], s.gNow); }
            if (!s.on || !Multi.MyPart(em, part)) return;
            Ecs.Pose(em, s.block, out var pos, out var rot); GravBox(s, s.k, out var c, out var h);
            gravActs.Add(new GravAct { s = s, part = part, o = Ecs.Add(pos, Ecs.Rot(rot, c)), h = h, up = Ecs.Rot(rot, Ecs.UY), inv = Ecs.Inv(rot), g = s.gNow });
            if (!s.logged)
            {
                s.logged = true;
                ModLog.Info("SC_GravityGenerator " + s.block.Index + ": area " + (s.sx * wantK).ToString("0.0") + " x " + (s.sy * wantK).ToString("0.0") + " x " + (s.sz * wantK).ToString("0.0") + " m, gravity " + wantG.ToString("0.0")
                    + " m/s2 " + (s.dir == 1 ? "up" : s.dir == 2 ? "to the centre" : s.dir == 3 ? "from the centre" : "down") + ", the planet's gravity " + (s.cancel ? "taken out" : "kept") + " inside, " + power.ToString("F1") + " P/s");
            }
        }
        static float Toward(float v, float goal, float step) => Math.Abs(goal - v) <= step ? goal : v + Math.Sign(goal - v) * step;

        /// <summary>One loose part: the sum of the fields it is in, minus the planet's gravity once, and the reaction on each generator's part.</summary>
        static unsafe void GravPart(EntityManager em, Entity p, float3 gw, float dt)
        {
            if (!Ecs.Alive(em, p) || !Ecs.IsPart(em, p) || !Ecs.HasC(em, p, Ecs.tiVel) || !Ecs.HasC(em, p, Ecs.tiMass) || !Ecs.HasC(em, p, Ecs.tiLT)) return;
            var pm = (PhysicsMass*)Ecs.RO(em, p, Ecs.tiMass); if (!(pm->InverseMass > 0f)) return;
            var lt = (LocalTransform*)Ecs.RO(em, p, Ecs.tiLT);
            var com = Ecs.Add(lt->Position, Ecs.Rot(lt->Rotation, pm->Transform.pos));
            long k = Ecs.K(p), root = 0; bool rootOk = false; int n = 0, nCancel = 0;
            for (int i = 0; i < gravActs.Count; i++)
            {
                if (!GravIn(gravActs[i], com)) continue;
                if (!rootOk) { root = Root(k); rootOk = true; }
                if (root == gravActs[i].root) continue;
                n++; if (gravActs[i].s.cancel) nCancel++;
            }
            if (n == 0) return;
            ballOfPart.TryGetValue(k, out var ball); float gain = ball != null ? ball.grav : 1f;
            float m = 1f / pm->InverseMass; var total = new float3();
            for (int i = 0; i < gravActs.Count; i++)
            {
                var a = gravActs[i]; if (root == a.root || !GravIn(a, com)) continue;
                float3 d;
                if (a.s.dir >= 2) { d = Ecs.Sub(a.o, com); float l = Ecs.Len(d); d = l > 0.1f ? Ecs.Mul(d, 1f / l) : Ecs.Mul(d, 10f); if (a.s.dir == 3) d = Ecs.Mul(d, -1f); }   // near the centre it fades to 0
                else d = a.s.dir == 1 ? a.up : Ecs.Mul(a.up, -1f);
                var acc = Ecs.Mul(d, a.g * gain);
                if (a.s.cancel) acc = Ecs.Sub(acc, Ecs.Mul(gw, 1f / nCancel));
                if (float.IsNaN(acc.x + acc.y + acc.z)) continue;
                total = Ecs.Add(total, acc);
                Push(em, a.part, com, Ecs.Mul(acc, -m * dt));   // what it pushes pushes back
                if (ball != null) ballRef[k] = a.part;
            }
            if (ball != null) { ball.gField = total; ball.hasField = true; }
            var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(p, Ecs.tiVel); if (pv != null) pv->Linear = Ecs.Add(pv->Linear, Ecs.Mul(total, dt));
        }
        static bool GravIn(in GravAct a, float3 p)
        {
            var l = Ecs.Rot(a.inv, Ecs.Sub(p, a.o));
            return Math.Abs(l.x) <= a.h.x && Math.Abs(l.y) <= a.h.y && Math.Abs(l.z) <= a.h.z;
        }
        /// <summary>An impulse (world, N·s) on a part at a world point.</summary>
        static unsafe void Push(EntityManager em, Entity part, float3 at, float3 j)
        {
            if (!Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) return;
            var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); if (!(pm->InverseMass > 0f)) return;
            var lt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT); var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel); if (pv == null) return;
            var com = Ecs.Add(lt->Position, Ecs.Rot(lt->Rotation, pm->Transform.pos));
            pv->Linear = Ecs.Add(pv->Linear, Ecs.Mul(j, pm->InverseMass));
            var t = Ecs.Rot(Ecs.Inv(Ecs.QMul(lt->Rotation, pm->InertiaOrientation)), Ecs.Cross(Ecs.Sub(at, com), j));
            pv->Angular = Ecs.Add(pv->Angular, new float3 { x = t.x * pm->InverseInertia.x, y = t.y * pm->InverseInertia.y, z = t.z * pm->InverseInertia.z });
        }

        // ---------------------------------------------------------------- the balls
        /// <summary>0.43.0 (Andre: "balls of 3 sizes ... make them super configurable with the Wrench"). A ball's only glue is released at the launch
        /// (BallsRelease): it is a loose part of its own with a sphere collider. Wrench: mass, bounce, grip, rolling resistance, drag, how strongly it feels a Gravity Generator.
        /// Mass, rolling, drag and gravity count right away; bounce and grip are in the collider the game builds at the launch.</summary>
        static void BallRead(EntityManager em, Ball b)
        {
            float def = BallMass[BallIdx(b.r)];
            float R(string k, float d) => Knobs.StoredOr(em, b.block, k, d);
            b.mass = ClampF(R("blmass", def), 0.02f, 5000f); b.bounce = ClampF(R("blbounce", BallBounceDef[BallIdx(b.r)]), 0f, 1f); b.fric = ClampF(R("blfric", 0.6f), 0f, 3f);
            b.roll = ClampF(R("blroll", BallRollDef[BallIdx(b.r)]), 0f, 10f); b.drag = ClampF(R("bldrag", 0.05f), 0f, 10f); b.grav = ClampF(R("blgrav", 1f), -5f, 5f); b.hold = ClampF(R("blhold", 2f), 0f, 30f); b.floor = ClampF(R("blfloor", BallFloorDef[BallIdx(b.r)]), 0f, 1f);
            b.look = Math.Max(0, Math.Min(2, (int)Math.Round(R("bllook", BallLookDef[BallIdx(b.r)]))));
            BallCollision.Fix(em, b);
        }

        /// <summary>0.43.0b (Andre: "one of each by default, and the Wrench changes it to the other looks whatever the size"): the ball is one
        /// paintable sphere, and each look (0 pool ball, 1 football, 2 basketball) is an extra renderer over it — look k sits (k + 1) mm above the
        /// ball's centre (models_v2.BALL_LOOK_Y), which is how they are told apart here. The one asked for is at full size, the others shrunk
        /// to nothing (models_v2.BALL_HIDDEN, what the two that are not the size's own are born with). Garage and flight, every machine.</summary>
        const float BallLookY = 0.001f, BallHidden = 0.001f;
        static unsafe void BallLook(EntityManager em, Ball b, float dt)
        {
            if (b.look < 0) return;
            if (Ecs.IsNull(b.looks[0]) || Ecs.IsNull(b.looks[1]) || Ecs.IsNull(b.looks[2]) || !Ecs.Alive(em, b.looks[0]) || !Ecs.Alive(em, b.looks[1]) || !Ecs.Alive(em, b.looks[2]))
            {
                b.tLook += dt; if (b.tLook < 1f) return; b.tLook = 0f; b.lookShown = -1;
                for (int i = 0; i < 3; i++) b.looks[i] = default;
                foreach (var f in Ecs.Children(em, b.block))
                {
                    if (!Ecs.HasC(em, f, Ecs.tiLT) || Ecs.HasC(em, f, Ecs.tiPort)) continue;
                    var p = Ecs.LT(em, f).Position; if (Math.Abs(p.x) > 1e-4f || Math.Abs(p.z) > 1e-4f) continue;
                    for (int i = 0; i < 3; i++) if (Math.Abs(p.y - BallLookY * (i + 1)) < 0.0003f) b.looks[i] = f;
                }
                bool all = !Ecs.IsNull(b.looks[0]) && !Ecs.IsNull(b.looks[1]) && !Ecs.IsNull(b.looks[2]);
                if (!b.lookLogged) { b.lookLogged = true; if (!all || DetailedLog) ModLog.Info("ball " + b.block.Index + ": looks " + (all ? "found (pool ball, football, basketball)" : "NOT all found (" + (Ecs.IsNull(b.looks[0]) ? "-" : "pool") + " " + (Ecs.IsNull(b.looks[1]) ? "-" : "football") + " " + (Ecs.IsNull(b.looks[2]) ? "-" : "basketball") + ") — is the bundle the new one?")); }
                if (!all) return;
            }
            if (b.look == b.lookShown) return;
            for (int i = 0; i < 3; i++)
            {
                float sc = i == b.look ? 1f : BallHidden; var e = b.looks[i];
                bool ptm = Ecs.HasPTM(em, e);   // (a renderer born with a matrix keeps its size there)
                if (ptm) Ecs.ScaleAll(em, e, new float3 { x = sc, y = sc, z = sc });
                var lt = (LocalTransform*)em.GetComponentDataRawRW(e, Ecs.tiLT); if (lt != null) lt->Scale = ptm ? 1f : sc;
            }
            if (b.lookShown >= 0 || DetailedLog) ModLog.Info("ball " + b.block.Index + ": look " + (b.look == 0 ? "pool ball" : b.look == 1 ? "football" : "basketball"));
            b.lookShown = b.look;
        }
        /// <summary>The ball's real mass and a solid sphere's inertia, its rolling resistance and its drag — against the part whose field it is in, so
        /// on a ship that flies they do not pull the ball back; outside a field only the rolling resistance counts, and only where there is gravity.</summary>
        static unsafe void BallTick(EntityManager em, Ball b, Entity part, Entity rf, float dt)
        {
            if (!Ecs.IsPart(em, part) || !Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) return;
            var ro = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); if (!(ro->InverseMass > 0f)) return;
            float im = 1f / b.mass, ii = 1f / (0.4f * b.mass * b.r * b.r);
            if (Math.Abs(ro->InverseMass - im) > im * 1e-3f || Math.Abs(ro->InverseInertia.x - ii) > ii * 1e-3f)
            {
                var w = (PhysicsMass*)em.GetComponentDataRawRW(part, Ecs.tiMass); w->InverseMass = im; w->InverseInertia = new float3 { x = ii, y = ii, z = ii };
                if (!b.logged) { b.logged = true; ModLog.Info("ball " + b.block.Index + ": " + (b.r * 2f).ToString("0.00") + " m, " + b.mass.ToString("0.0") + " kg, bounce " + b.bounce.ToString("0.00") + ", grip " + b.fric.ToString("0.00") + ", rolling " + b.roll.ToString("0.00") + ", drag " + b.drag.ToString("0.00")); }
            }
            bool inField = !Ecs.IsNull(rf) && Ecs.Alive(em, rf) && Ecs.HasC(em, rf, Ecs.tiVel) && Ecs.HasC(em, rf, Ecs.tiMass) && Ecs.HasC(em, rf, Ecs.tiLT);
            var gNet = b.hasField ? b.gField : new float3(); b.hasField = false; if (gwOk) gNet = Ecs.Add(gNet, gwNow);
            if (b.roll <= 0f && b.hold <= 0f && b.floor >= 1f && !BallSmooth && (b.drag <= 0f || !inField)) return;
            if (!inField && !gwOk) return;
            var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var lt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT); var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel);
            var q0 = Ecs.QMul(lt->Rotation, pm->InertiaOrientation); var w0 = Ecs.Rot(q0, pv->Angular); var v0 = pv->Linear;   // as the physics step left it
            float3 wRef = new float3(), vRef = new float3();
            if (inField)
            {
                var rm = (PhysicsMass*)Ecs.RO(em, rf, Ecs.tiMass); var rl = (LocalTransform*)Ecs.RO(em, rf, Ecs.tiLT); var rv = (PhysicsVelocity*)Ecs.RO(em, rf, Ecs.tiVel);
                wRef = Ecs.Rot(Ecs.QMul(rl->Rotation, rm->InertiaOrientation), rv->Angular);
                var rc = Ecs.Add(rl->Position, Ecs.Rot(rl->Rotation, rm->Transform.pos));
                vRef = Ecs.Add(rv->Linear, Ecs.Cross(wRef, Ecs.Sub(lt->Position, rc)));
            }
            if (b.roll > 0f)
            {
                var q = Ecs.QMul(lt->Rotation, pm->InertiaOrientation); var ww = Ecs.Rot(q, pv->Angular); float f = 1f - (float)Math.Exp(-b.roll * dt);
                pv->Angular = Ecs.Rot(Ecs.Inv(q), Ecs.Sub(ww, Ecs.Mul(Ecs.Sub(ww, wRef), f)));
            }
            if (b.drag > 0f && inField) { float f = 1f - (float)Math.Exp(-b.drag * dt); pv->Linear = Ecs.Sub(pv->Linear, Ecs.Mul(Ecs.Sub(pv->Linear, vRef), f)); }
            // 0.43.0 (Andre: on a floor that is not dead level "the balls fall that way"): the resistance above only slows a ball in proportion
            // to its speed, so on any slope it crept for ever. Real rolling friction: a constant deceleration g·sin(hold angle), against the
            // speed across the gravity and against the spin, only while something carries the ball (its speed along the gravity did not grow
            // by g·dt since the tick before) — so a ball at rest stays at rest on a slope below the hold angle, and a ball in the air is left alone.
            float gm = Ecs.Len(gNet);
            if (!(gm > 0.5f) || float.IsNaN(gm) || !b.vPrevOk || b == held || (remoteHolds.Count > 0 && HoldOf(b) != null)) { b.gndTicks = 0; b.airT = 0; b.kickN = 0; b.gOk = false; return; }
            var gd = Ecs.Mul(gNet, 1f / gm); b.gDir = gd; b.gOk = true;
            // what the physics step did to the ball since the end of the tick before (GravTick's last lines keep vPrev / wPrev)
            var dv = Ecs.Sub(v0, b.vPrev); float dg = Ecs.Dot(dv, gd), fell = Ecs.Dot(Ecs.Sub(b.vPrev, vRef), gd);
            bool sup = dg < 0.5f * gm * ballDt, undone = false;   // something carries it: its speed along the gravity did not grow by g·dt
            if (!sup && dg > 0.6f * gm / 60f && dg < 2.5f * gm / 60f) ballDt = ballDt * 0.9f + 0.1f * dg / gm;   // the physics' own step, measured on a ball in the air (this tick's dt is nominal)
            int airWas = b.airT; b.airT = sup ? 0 : b.airT + 1; if (sup) b.gndTicks = Math.Min(b.gndTicks + 1, 1000); else if (b.airT >= 3) b.gndTicks = 0;
            // 0.43.0 (Andre: "the balls jump when I hit them with the cue ... between one block and the next it 'falls' and jumps, on a rubber
            // table too"): a sphere that rolls over the seam between two blocks is kicked by the next block's edge — the physics keeps the ball
            // out of the plane through that edge although it would never touch it (and the blocks' rounded edges leave a real groove) — up and
            // backwards, at a cue's speed by metres a second (his log: 4.7 up and 8.4 back at 6.7 m/s). A ball that was rolling level on
            // something and in one step is pushed UP (more than a landing explains) and not forward gets that push undone: its speed, its spin
            // and the way it moved in the step. A real slope or step pushes the same way again the next tick (a seam's push turns as the ball
            // goes over it), or many times in a row: then it is left alone for a while.
            var k = fell > 0f ? Ecs.Add(dv, Ecs.Mul(gd, fell)) : dv;   // the push without what stopping its own fall takes
            bool vOnly = false, hBack = false;
            if (BallSmooth && b.gndTicks >= 2 && b.rampT <= 0 && fell <= 0.45f && fell >= -0.05f)
            {
                float du = -Ecs.Dot(k, gd), dl = Ecs.Len(k);
                var vh = Ecs.Sub(Ecs.Sub(b.vPrev, vRef), Ecs.Mul(gd, fell)); float sh = Ecs.Len(vh), back = sh > 1e-3f ? -Ecs.Dot(k, vh) / sh : 0f;
                // (his third log) not a kick: a small push straight up is the floor carrying the ball or pushing it out of itself — undoing
                // it put the ball back INTO the floor, the floor pushed again, and six of those in a row switched this off just before the
                // next real kick; and the tick after one in the air is a landing
                bool carried = du < 0.3f && (back < 0.25f * du || b.kickN >= 1), landing = airWas >= 1 && du < 0.6f;   // (right after a kick was undone a small push up is the floor again)
                if (du > 0.04f && sh > 0.2f && (carried || landing))
                {
                    // (his fourth log) the floor's push is not always straight up: a ball that sank a few millimetres (it does, every so
                    // often: a tick with nothing under it, then the floor pushes it out) meets the next block's edge, and that took 0.3 to
                    // 0.45 m/s from a ball at 2 m/s, now and then — "inconsistent". What such a push takes from the ball's speed is given back.
                    b.kickN = 0;
                    if (back > 0.03f) { pv->Linear = Ecs.Sub(pv->Linear, Ecs.Sub(k, Ecs.Mul(gd, Ecs.Dot(k, gd)))); hBack = true; ballSmoothed++; }
                }
                else if (du > 0.04f && sh > 0.2f)
                {
                    var kd = Ecs.Mul(k, 1f / dl);
                    // (his second log: on a floor of small tiles a fast ball meets a seam every tick, each kick much like the one before — so
                    // "the same push twice" is not a slope. A real slope, once its push was undone, has the ball inside it and pushes it out
                    // as well: the same way and about twice as hard. Six in a row are left alone whatever they look like. And the slope is
                    // only let through for two ticks: a ball that really climbs is no longer "rolling level", which keeps this off by itself.)
                    float ratio = dl / Math.Max(1e-4f, b.kickLen);
                    if (b.kickN >= 1 && ((Ecs.Dot(kd, b.kickDir) > 0.9962f && ratio >= 1.4f && ratio <= 3f) || b.kickN >= 6))
                    {
                        b.rampT = 2; b.kickN = 0;
                        if (DetailedLog) ModLog.Info("ball " + b.block.Index + ": a slope or a step (the same push again) — left to the physics");
                    }
                    else
                    {
                        b.kickDir = kd; b.kickLen = dl; b.kickN++; ballSmoothed++;
                        // a seam's kick: up, back by a part of the ball's speed, not sideways — all of it is undone. Anything else that also
                        // throws the ball up (a wall or another ball met on a seam; his log: "a ball went through the wall" — the whole
                        // push was undone there, wall and all) loses only the part that throws it up.
                        // (his fourth log: a seam met a tick's travel ahead takes up to two thirds of the speed — 4.0 of 6.0 m/s, 3.2 up —
                        // so how much it slows the ball does not tell a seam from a wall; that the push points well UP does: a wall pushes level)
                        bool seam = du > 0.3f * dl && Ecs.Dot(k, vh) <= 0.02f * sh;
                        // the ball goes back down by what the kick lifted it (not forward by what it slowed it: that is where the wall may be)
                        var lw = (LocalTransform*)em.GetComponentDataRawRW(part, Ecs.tiLT); if (lw != null) lw->Position = Ecs.Add(lw->Position, Ecs.Mul(gd, du * ballDt));
                        if (seam) { undone = true; pv->Linear = Ecs.Sub(v0, k); pv->Angular = Ecs.Rot(Ecs.Inv(q0), b.wPrev); }
                        else { vOnly = true; pv->Linear = Ecs.Add(pv->Linear, Ecs.Mul(gd, du)); }
                        if (!b.smoothSaid || DetailedLog) { b.smoothSaid = true; ModLog.Info("ball " + b.block.Index + ": kicked " + du.ToString("0.00") + " m/s up and " + back.ToString("0.00") + " m/s back at " + sh.ToString("0.0") + " m/s " + (seam ? "by a seam between blocks — undone" : "by something on a seam — only the lift undone") + " ([Balls] smooth_seams)"); }
                    }
                }
                else b.kickN = 0;
            }
            else b.kickN = 0;
            if (b.rampT > 0) b.rampT--;
            // the trace of the ball a tool has just hit: what each of the next physics steps did to it (one log line, to tune this by)
            if (b == traceBall && traceN > 0)
            {
                var th = Ecs.Sub(Ecs.Sub(b.vPrev, vRef), Ecs.Mul(gd, fell));
                traceSb.Append(" | ").Append(Ecs.Len(th).ToString("0.0")).Append(" up").Append((-dg).ToString("+0.00;-0.00")).Append(" fw").Append((Ecs.Len(th) > 0.01f ? Ecs.Dot(dv, th) / Ecs.Len(th) : 0f).ToString("+0.00;-0.00")).Append(undone ? " U" : vOnly ? " V" : hBack ? " H" : b.rampT > 0 ? " R" : sup ? "" : " air").Append(b.nearBall ? "b" : "");
                if (--traceN == 0) { ModLog.Info("ball " + b.block.Index + " after the shot, per physics step (speed, pushed up, pushed forward; U = undone, V = only the lift undone, H = its speed given back, R = slope, air = nothing under it, b = another ball beside it; gravity " + gm.ToString("0.00") + ", step " + (ballDt * 1000f).ToString("0.0") + " ms):" + traceSb); traceBall = null; }
            }
            // 0.43.0: the bounce is the mod's, not the collider's (its restitution is 0 now). With the bounce in the collider a ball at rest
            // never rested — it fell a tick and bounced the next (his log: 0.17 down, 0.32 up, over and over), which hid it from everything
            // that needs "it lies on something" — and the seams threw it 1.85 times as hard.
            if (!undone)
            {
                // off the floor: it was falling and the step stopped it — it comes back with `floor` of that speed (nothing below 0.2 m/s: it lies)
                float now = Ecs.Dot(Ecs.Sub(pv->Linear, vRef), gd);
                if (!vOnly && fell > 0.05f && now < 0.3f * fell)
                {
                    float upv = Math.Min(b.floor, b.bounce) * fell; if (upv < 0.2f) upv = 0f;
                    if (upv > 0f || now < 0f) pv->Linear = Ecs.Sub(pv->Linear, Ecs.Mul(gd, now + upv));
                }
                // off walls and anything else that pushed it sideways (not other balls: BallPairs settles those before the step, and next to
                // another ball this is left alone): what the step took from it across the gravity, without what the floor's friction took
                // (friction spins the ball as it slows it: 2.5 r of spin for each 1 of speed; a push through the middle does not), is given
                // again `bounce` times
                if (b.bounce > 0f && !b.nearBall && !hBack)
                {
                    var dvh = Ecs.Sub(k, Ecs.Mul(gd, Ecs.Dot(k, gd)));
                    var fr = Ecs.Mul(Ecs.Cross(Ecs.Sub(w0, b.wPrev), gd), b.r / 2.5f);
                    var dc = sup ? Ecs.Sub(dvh, fr) : dvh; float dcl = Ecs.Len(dc);
                    if (dcl > 0.08f && (vOnly || -Ecs.Dot(k, gd) < 0.6f * dcl) && dcl < 60f) pv->Linear = Ecs.Add(pv->Linear, Ecs.Mul(dc, b.bounce));
                }
            }
            if (b.hold > 0f && sup)
            {
                float aH = gm * (float)Math.Sin(b.hold * Math.PI / 180.0) * dt;
                var vr = Ecs.Sub(pv->Linear, vRef); var vt = Ecs.Sub(vr, Ecs.Mul(gd, Ecs.Dot(vr, gd))); float sp = Ecs.Len(vt);
                if (sp > 1e-6f) pv->Linear = Ecs.Sub(pv->Linear, Ecs.Mul(vt, sp <= aH ? 1f : aH / sp));
                var q2 = Ecs.QMul(lt->Rotation, pm->InertiaOrientation); var wr = Ecs.Sub(Ecs.Rot(q2, pv->Angular), wRef); float ws = Ecs.Len(wr), aW = aH / Math.Max(b.r, 0.01f);
                if (ws > 1e-6f) pv->Angular = Ecs.Rot(Ecs.Inv(q2), Ecs.Add(wRef, Ecs.Mul(wr, ws <= aW ? 0f : 1f - aW / ws)));
            }
        }

        // ---------------------------------------------------------------- ball against ball
        /// <summary>0.43.0 (Andre: "the ball bounced back off the other one and left the table — which is fine, but it happens too much").
        /// With the bounce given AFTER the step, a ball that ran into a pack of touching balls was stopped by the whole pack as one heavy
        /// thing and then thrown back by nine tenths of that; and any small difference in height between two balls lifted one of them.
        /// So two balls that will meet in this step are settled here, before the physics, pair by pair (a few sweeps, so a hit runs
        /// through a pack like through a row of marbles): each takes the other's share along the line between their middles — kept
        /// across the gravity when they lie on the same floor, so no ball is lifted or pressed down by another — with the bounce of the
        /// two. They are put where they touch first (or the one that hits would stop a tick's travel short). The physics then sees two
        /// balls that move apart and adds nothing.</summary>
        struct BallNow { public Ball b; public IntPtr pv, lt; public float3 c; public float im; }
        static BallNow[] bnow = new BallNow[64]; public static bool BallPairsOn = true; static bool pairsSaid;
        static unsafe void BallPairs(EntityManager em)
        {
            int n = 0;
            foreach (var kv in ballOfPart)
            {
                var b = kv.Value; b.nearBall = false; if (b == held || !b.gOk || (remoteHolds.Count > 0 && HoldOf(b) != null)) continue; var part = Ecs.Parent(em, b.block);
                if (!Ecs.IsPart(em, part) || !Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) continue;
                var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); if (!(pm->InverseMass > 0f)) continue;
                var lt = (LocalTransform*)em.GetComponentDataRawRW(part, Ecs.tiLT); var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel); if (lt == null || pv == null) continue;
                if (n == bnow.Length) Array.Resize(ref bnow, n * 2);
                bnow[n++] = new BallNow { b = b, pv = (IntPtr)pv, lt = (IntPtr)lt, c = Ecs.Add(lt->Position, Ecs.Rot(lt->Rotation, pm->Transform.pos)), im = pm->InverseMass };
            }
            if (n < 2) return;
            float dt = ballDt; int hits = 0; float hardest = 0f;
            for (int it = 0; it < 8; it++)
            {
                bool any = false;
                for (int i = 0; i < n; i++)
                    for (int j = i + 1; j < n; j++)
                    {
                        var d = Ecs.Sub(bnow[j].c, bnow[i].c); float rs = bnow[i].b.r + bnow[j].b.r, reach = rs + 0.5f;
                        if (Math.Abs(d.x) > reach || Math.Abs(d.y) > reach || Math.Abs(d.z) > reach) continue;
                        float dist = Ecs.Len(d); if (dist < 1e-4f) continue;
                        float gap = dist - rs;
                        if (it == 0 && gap < 0.02f) { bnow[i].b.nearBall = true; bnow[j].b.nearBall = true; }
                        if (!BallPairsOn) continue;
                        var nrm = Ecs.Mul(d, 1f / dist); var g0 = bnow[i].b.gDir; float nv = Ecs.Dot(nrm, g0);
                        if (Math.Abs(nv) < 0.35f) nrm = Ecs.Norm(Ecs.Sub(nrm, Ecs.Mul(g0, nv)));
                        var pi = (PhysicsVelocity*)bnow[i].pv; var pj = (PhysicsVelocity*)bnow[j].pv;
                        float vrel = Ecs.Dot(Ecs.Sub(pj->Linear, pi->Linear), nrm); if (vrel > -0.03f) continue;
                        if (gap > -vrel * dt + 0.003f) continue;                                   // they do not meet in this step
                        if (it == 0 && gap > 0.002f)
                        {
                            float t = Math.Min(dt, gap / -vrel);
                            var li = (LocalTransform*)bnow[i].lt; var lj = (LocalTransform*)bnow[j].lt; var mi = Ecs.Mul(pi->Linear, t); var mj = Ecs.Mul(pj->Linear, t);
                            li->Position = Ecs.Add(li->Position, mi); lj->Position = Ecs.Add(lj->Position, mj); bnow[i].c = Ecs.Add(bnow[i].c, mi); bnow[j].c = Ecs.Add(bnow[j].c, mj);
                        }
                        float e = 0.5f * (bnow[i].b.bounce + bnow[j].b.bounce), J = -(1f + e) * vrel / (bnow[i].im + bnow[j].im);
                        pi->Linear = Ecs.Sub(pi->Linear, Ecs.Mul(nrm, J * bnow[i].im)); pj->Linear = Ecs.Add(pj->Linear, Ecs.Mul(nrm, J * bnow[j].im));
                        bnow[i].b.nearBall = true; bnow[j].b.nearBall = true; any = true; hits++; if (-vrel > hardest) hardest = -vrel;
                    }
                if (!any) break;
            }
            for (int i = 0; i < n; i++) bnow[i].b = null;
            if (hits > 0 && (!pairsSaid || (DetailedLog && hardest > 1f))) { pairsSaid = true; ModLog.Info("balls: " + hits + " hit(s) of ball against ball settled before the physics step (the hardest at " + hardest.ToString("0.0") + " m/s) — [Balls] ball_hits"); }
        }

        // ---------------------------------------------------------------- drawing
        /// <summary>The core glows and the two rings turn against each other with the field (the output port, so clients see the same); the box's edges
        /// are drawn while the Wrench is in the hand (or always / never: Wrench).</summary>
        static unsafe void GravVisual(EntityManager em, GravGen s, float dt, bool hand)
        {
            s.tFind += dt;
            if ((Ecs.IsNull(s.core) || Ecs.IsNull(s.ra) || Ecs.IsNull(s.rb) || Ecs.IsNull(s.field) || !Ecs.Alive(em, s.core)) && s.tFind >= 1f)
            {
                s.tFind = 0f; s.level = s.fLevel = -1; s.shown = true;
                foreach (var f in Ecs.Children(em, s.block))
                {
                    if (!Ecs.HasC(em, f, Ecs.tiLT) || Ecs.HasC(em, f, Ecs.tiPort)) continue;
                    if (Ecs.HasPTM(em, f)) { s.field = f; continue; }   // the only renderer of the block with a matrix (its scale is uneven)
                    var p = Ecs.LT(em, f).Position; if (Math.Abs(p.x) > 1e-3f || Math.Abs(p.z) > 1e-3f) continue;
                    if (Math.Abs(p.y - GravCoreY) < 0.0015f) s.core = f; else if (Math.Abs(p.y - GravCoreY - 0.004f) < 0.0015f) s.ra = f; else if (Math.Abs(p.y - GravCoreY - 0.008f) < 0.0015f) s.rb = f;
                }
                if (!s.visLogged) { s.visLogged = true; Led.Ready(); ModLog.Info("SC_GravityGenerator " + s.block.Index + ": core " + (Ecs.IsNull(s.core) ? "NOT found" : "found") + ", rings " + (Ecs.IsNull(s.ra) || Ecs.IsNull(s.rb) ? "NOT found" : "found") + ", area edges " + (Ecs.IsNull(s.field) ? "NOT found" : "found")); }
            }
            bool flying = Ecs.IsPart(em, Ecs.Parent(em, s.block)); float g = 0f;
            if (flying) { var ps = Ecs.Ports(em, s.block); if (ps != null && ps.Length >= 4 && Ecs.Port(em, ps[2], out _, out var v, out _) && !float.IsNaN(v)) g = v; }
            float v01 = 1f - (float)Math.Exp(-0.12f * Math.Abs(g));
            s.angle += (g < 0f ? -1f : 1f) * v01 * 7f * dt; if (s.angle > 6.2831853f) s.angle -= 6.2831853f; else if (s.angle < -6.2831853f) s.angle += 6.2831853f;
            if (!flying) s.angle = 0f;
            Put(em, s.ra, AboutY(s.angle), GravCoreY + 0.004f); Put(em, s.rb, AboutY(-1.4f * s.angle), GravCoreY + 0.008f);
            int lv = (int)Math.Round(v01 * 24f);
            if (lv != s.level && !Ecs.IsNull(s.core))
            {
                float b = 0.3f + 1.4f * lv / 24f /* 0.43.0b: the core is the well's grid now: it has to be seen at rest too */; var col = g < 0f ? new float4(1.5f * b, 0.45f * b, 0.25f * b, 1f) : new float4(0.4f * b, 0.6f * b, 1.7f * b, 1f);
                if (Led.PaintColor(em, s.core, col)) s.level = lv;
            }
            // the box
            if (Ecs.IsNull(s.field) || !Ecs.Alive(em, s.field)) return;
            bool show = s.show == 1 || (s.show == 0 && hand);
            GravBox(s, 1f, out var c, out var h);
            if (flying && s.k > 0.001f && Multi.Authoritative(em)) GravBox(s, s.k, out c, out h);   // in flight: the size it has now (the AREA input)
            if (show != s.shown || (show && (Ecs.Dist(c, s.dOff) > 1e-3f || Ecs.Dist(h, s.dSize) > 1e-3f)))
            {
                s.shown = show; s.dOff = c; s.dSize = h;
                var lt = (LocalTransform*)em.GetComponentDataRawRW(s.field, Ecs.tiLT); if (lt != null) lt->Position = show ? c : new float3 { y = GravCoreY + 0.012f };
                Ecs.ScaleAll(em, s.field, show ? Ecs.Mul(h, 2f) : new float3 { x = 0.002f, y = 0.0015f, z = 0.002f });
            }
            int fl = !show ? 0 : !flying ? 1 : g == 0f ? 2 : 3;
            if (fl != s.fLevel) { if (Led.PaintColor(em, s.field, fl == 2 ? new float4(1.2f, 0.35f, 0.15f, 1f) : fl == 3 ? new float4(0.35f, 0.7f, 1.8f, 1f) : new float4(0.5f, 0.7f, 1.1f, 1f))) s.fLevel = fl; }
        }
    }

    /// <summary>0.43.0: a ball's bounce and grip live in the physics material of its collider, and the game builds a part's collider from each block's
    /// SCColliderBlobInstances buffer — so the buffer is pointed to a sphere with the wanted material from the game's own collider cache, the way the
    /// Circuit Chip's collision box is (ChipCollision.cs). Counts from the next launch.</summary>
    internal static class BallCollision
    {
        const int ElemSize = 48, ElemCollider = 32;
        static readonly EPC_SpaceshipComponent[] epcs = new EPC_SpaceshipComponent[4];
        static readonly Dictionary<string, IntPtr> made = new Dictionary<string, IntPtr>();
        static TypeIndex tiBlob; static bool ok, failed, matSaid; static int warns;
        public static void Connect(IReadOnlyList<EPC_SpaceshipComponent> regs)
        {
            try { if (regs != null) foreach (var e in regs) if (e != null) { int i = Array.IndexOf(JointSystem.BallNames, e.name); if (i >= 0) epcs[i] = e; } } catch (Exception) { }
        }
        public static void Forget() { made.Clear(); }
        public static unsafe void Fix(EntityManager em, Ball b)
        {
            if (failed || Unloading.Active || !Multi.Authoritative(em)) return;
            try
            {
                if (!ok) { tiBlob = TypeManager.GetTypeIndex(Il2CppInterop.Runtime.Il2CppType.Of<SCColliderBlobInstances>()); ok = true; }
                if (!Ecs.HasC(em, b.block, tiBlob)) return;
                int n = em.GetBufferLength(b.block, tiBlob); if (n < 1 || n > 4) return;
                var want = Want(JointSystem.BallIdx(b.r), 0f, b.fric); if (want == IntPtr.Zero) return;   // 0.43.0: no bounce in the collider (JointSystem.BallTick and BallPairs give it)
                var ro = (byte*)em.GetBufferRawRO(b.block, tiBlob); if (ro == null) return;
                bool same = true; for (int k = 0; k < n; k++) if (*(IntPtr*)(ro + ElemSize * k + ElemCollider) != want) same = false;
                if (same) return;
                var buf = (byte*)em.GetBufferRawRW(b.block, tiBlob); if (buf == null) return;
                for (int k = 0; k < n; k++) *(IntPtr*)(buf + ElemSize * k + ElemCollider) = want;
            }
            catch (Exception ex) { if (warns++ < 3) ModLog.Warn("balls: bounce and grip: " + ex.Message); if (warns >= 3) failed = true; }
        }
        static IntPtr Want(int i, float bounce, float grip)
        {
            string key = i + "|" + bounce.ToString("0.00") + "|" + grip.ToString("0.00");
            if (made.TryGetValue(key, out var p)) return p;
            var epc = epcs[i]; var core = Core._singleton; if (epc == null || core == null) return IntPtr.Zero;
            var cols = epc._colliders; if (cols == null || cols.Length < 1 || cols[0] == null) return IntPtr.Zero;
            var filter = epc.GetCollisionFilter(); var mat = epc.GetPhysicsMaterial();
            if (!matSaid) { matSaid = true; ModLog.Info("balls: the game's own material of a block: bounce " + mat.Restitution.ToString("0.00") + " (" + mat.RestitutionCombinePolicy + "), friction " + mat.Friction.ToString("0.00") + " (" + mat.FrictionCombinePolicy + ")"); }
            mat.Restitution = bounce; mat.RestitutionCombinePolicy = Unity.Physics.Material.CombinePolicy.ArithmeticMean;   // 0.43.0: none (bounce is 0 here: the mod gives the bounce); the mean halves what a floor of its own may have
            mat.Friction = grip; mat.FrictionCombinePolicy = Unity.Physics.Material.CombinePolicy.ArithmeticMean;    // half its own, half what it touches (this policy beats the ground's Maximum)
            DOTSCollider d = cols[0];
            var bar = core.getOrCreateCollider(ref d, filter, mat);
            p = !ReferenceEquals(bar, null) ? bar.m_data.m_Ptr : IntPtr.Zero;
            if (p != IntPtr.Zero) made[key] = p;
            return p;
        }
    }
}
