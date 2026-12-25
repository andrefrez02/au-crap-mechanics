using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre, first test with a second player: "for the host it is perfect, for the other player things keep falling" — the
    /// ball he holds, the balls on the table, "the mod's other things too, the pistons, the bearings").
    /// How the game shows a part on a client [recon/NetcoreSpaceshipPartPosVelSyncSystem.cs]: the server sends a part's pose and speed only
    /// while it MOVES; the client snaps the part to each sample and, between samples, lets its OWN physics move it. The game's own joints
    /// exist on the client, so that works for the game's parts. The mod's do not: a piston's or a bearing's top, a ball in the field of a
    /// Gravity Generator or in a player's hand is held on the host by something the client's physics knows nothing about — there it is a
    /// loose body under gravity, and it falls until the next sample, which for a part at rest on the host is seconds away.
    /// So on a client the parts the mod holds follow the server and nothing else: every physics tick their speed is set to the speed of
    /// the last sample (to zero once that sample is half a second old: the server stopped sending because the part stopped) and the tick's
    /// gravity is taken out. They stay where the server put them and move as it said. The mod's balls also stop colliding there (their
    /// collider's "collides with" is emptied): the client's physics would kick them at every seam between blocks, which the host undoes.
    /// Only the client's own copy changes; nothing is sent. [Multiplayer] client_follow.
    ///
    /// 0.43.0u (Andre, second test: "the balls got worse", "piston and bearing worked, but ... still falling a little"). The game's samples
    /// are too coarse for that [recon/NetcoreSyncSpaceshipPartsTransform.cs]: a part is sent only after it moved 0.2 m or turned 12.6
    /// degrees, or on a refresh every tenth slot. A ball at rest still gets the refresh with whatever speed it had in that tick (the
    /// floor's push-out, a third of a metre a second), and following that speed for half a second lifted it off the table or sank it; a
    /// ball rolling slowly went on straight while the host's one slowed down.
    /// So the HOST now tells, over the mod's own channel, where the parts the mod holds are (PoseSend, 20 times a second, only the ones
    /// that moved, each one again once a second): a loose ball as a place in the universe, a part behind a piston or a bearing as its pose
    /// RELATIVE to the part on the other side of that joint (towards the heaviest part of the vehicle, which the game itself syncs).
    /// A client puts each of them there every physics tick and every frame, sliding from the pose it shows to the newest one over the
    /// time between two messages, and the game's own coarse samples for those parts are dropped. A part the host says nothing about
    /// (an older host) is still held by the samples as before.</summary>
    internal struct PoseItem { public uint key, parent; public float3 p; public quaternion r; }
    internal static partial class JointSystem
    {
        public static bool ClientFollow = true;
        static TypeIndex tiSyncC, tiPcC; static bool syncCOk, syncCFailed, pcCOk, pcCFailed, followSaid;
        static readonly List<Entity> followParts = new List<Entity>(); static readonly List<bool> followBall = new List<bool>(); static readonly HashSet<long> followSet = new HashSet<long>();
        static int followAge = 999, followHeld, followMoving;
        static void ForgetClientDrive() { followParts.Clear(); followBall.Clear(); followSet.Clear(); followAge = 999; poseOut.Clear(); poseIn.Clear(); poseInList.Clear(); poseParts.Clear(); poseCtl.Clear(); tPoseBuild = 9f; groupPtr.Clear(); poseOutSaid = -1; poseInSaid = -1; }

        // ---------------------------------------------------------------- 0.43.0u: the host's poses
        sealed class PoseOut { public uint key, parentKey; public Entity part, parent; public float3 p; public quaternion r; public bool sent; }
        sealed class PoseIn { public uint key, parentKey; public bool abs; public double u0x, u0y, u0z, u1x, u1y, u1z; public float3 p0, p1; public quaternion r0, r1; public float t1, span = 0.05f, tRecv; }
        static readonly List<PoseOut> poseOut = new List<PoseOut>(); static readonly List<PoseItem> poseBatch = new List<PoseItem>();
        static readonly Dictionary<uint, PoseIn> poseIn = new Dictionary<uint, PoseIn>(); static readonly List<PoseIn> poseInList = new List<PoseIn>();
        static readonly Dictionary<uint, Entity> poseParts = new Dictionary<uint, Entity>(); static readonly HashSet<long> poseCtl = new HashSet<long>();
        static float tPoseBuild = 9f, tPoseSend; static int poseTick, poseOutSaid = -1, poseInSaid = -1, poseInSays, poseLost;

        /// <summary>A part's name on both machines: from the SCGuid of a block that is in it (a ball) or that joins it (a piston / bearing:
        /// side 0 = the part the block is in, side 1 = the part on its other side). Never 0 (0 = "no parent": a place in the universe).</summary>
        static uint PoseKey(string guid, uint side)
        {
            if (guid == null || guid.Length != 32) return 0;
            uint h = 2166136261u; for (int i = 0; i < guid.Length; i++) { h ^= guid[i]; h *= 16777619u; }
            h = (h & ~1u) | side; if (h < 2u) h += 2u;
            return h;
        }
        /// <summary>Where the world's origin is in the universe on this machine (UniverseCoreSingleton._centerEntityUniversePosition, +8): a
        /// part's LocalTransform position is its universe position minus this [recon/NetcoreSpaceshipPartPosVelSyncSystem.cs].</summary>
        static unsafe bool UnivCentre(EntityManager em, out double x, out double y, out double z)
        {
            x = y = z = 0;
            if (univFailed || !univOk) return false;
            var l = Ecs.QueryList(qUniv); if (l.Count == 0 || !Ecs.HasC(em, l[0], tiUniv)) return false;
            var u = (byte*)Ecs.RO(em, l[0], tiUniv); if (u == null) return false;
            x = *(double*)(u + 8); y = *(double*)(u + 16); z = *(double*)(u + 24);
            return !(double.IsNaN(x + y + z) || double.IsInfinity(x + y + z));
        }
        static quaternion QNorm(quaternion q)
        {
            float l = (float)Math.Sqrt(q.value.x * q.value.x + q.value.y * q.value.y + q.value.z * q.value.z + q.value.w * q.value.w);
            if (!(l > 1e-6f)) { q.value.x = 0f; q.value.y = 0f; q.value.z = 0f; q.value.w = 1f; return q; }
            q.value.x /= l; q.value.y /= l; q.value.z /= l; q.value.w /= l; return q;
        }
        static float QDot(quaternion a, quaternion b) => a.value.x * b.value.x + a.value.y * b.value.y + a.value.z * b.value.z + a.value.w * b.value.w;

        /// <summary>Once a frame (the mod's cycle, after the mod channel): the host tells, a client puts the parts where it was told.</summary>
        internal static void PoseStep(EntityManager em, float dt)
        {
            if (!ClientFollow) return;
            if (Multi.Authoritative(em))
            {
                if (!ModNet.HasPeers || !Signal.Launched) { if (poseOut.Count > 0) poseOut.Clear(); tPoseBuild = 9f; return; }
                try { PoseSend(em, dt); } catch (Exception ex) { WarnLimited("multiplayer: poses to the clients: " + ex.Message); }
            }
            else
            {
                try { ClientPoseApply(em, false); } catch (Exception ex) { WarnLimited("multiplayer: the host's poses (frame): " + ex.Message); }
            }
        }

        // ---------------------------------------------------------------- host
        static unsafe void PoseBuild(EntityManager em)
        {
            var was = new Dictionary<uint, PoseOut>(); foreach (var o in poseOut) was[o.key] = o;
            poseOut.Clear();
            void AddOut(uint key, uint parentKey, Entity part, Entity parent)
            {
                if (key == 0) return;
                if (was.TryGetValue(key, out var o) && Ecs.K(o.part) == Ecs.K(part) && o.parentKey == parentKey) { o.parent = parent; poseOut.Add(o); }
                else poseOut.Add(new PoseOut { key = key, parentKey = parentKey, part = part, parent = parent });
            }
            int nb = 0, nj = 0;
            // the vehicles: the parts joined by the mod's active joints, each one a tree from its heaviest part
            var adj = new Dictionary<long, List<(long other, uint keyHere, uint keyThere)>>(); var ent = new Dictionary<long, Entity>();
            foreach (var j in allJoints.Values)
            {
                if (j.state != 2 || Ecs.IsNull(j.partA) || Ecs.IsNull(j.partB) || !Ecs.Alive(em, j.partA) || !Ecs.Alive(em, j.partB) || !Ecs.Alive(em, j.block)) continue;
                long ka = Ecs.K(j.partA), kb = Ecs.K(j.partB); if (ka == kb) continue;
                long kh = Ecs.K(Ecs.Parent(em, j.block)); if (kh != ka && kh != kb) continue;
                long ko = kh == ka ? kb : ka;
                if (j.cGuid == null) { try { j.cGuid = Ecs.Guid(em, j.block); } catch (Exception) { continue; } }
                uint k0 = PoseKey(j.cGuid, 0u), k1 = PoseKey(j.cGuid, 1u); if (k0 == 0) continue;
                ent[ka] = j.partA; ent[kb] = j.partB;
                if (!adj.TryGetValue(kh, out var lh)) adj[kh] = lh = new List<(long, uint, uint)>(); lh.Add((ko, k0, k1));
                if (!adj.TryGetValue(ko, out var lo)) adj[ko] = lo = new List<(long, uint, uint)>(); lo.Add((kh, k1, k0));
            }
            var seen = new HashSet<long>(); var comp = new List<long>(); var queue = new Queue<long>();
            foreach (var start in adj.Keys)
            {
                if (seen.Contains(start)) continue;
                comp.Clear(); queue.Clear(); queue.Enqueue(start); seen.Add(start);
                while (queue.Count > 0) { long c = queue.Dequeue(); comp.Add(c); foreach (var e in adj[c]) if (seen.Add(e.other)) queue.Enqueue(e.other); }
                long root = comp[0]; float best = float.MaxValue;
                foreach (long c in comp)
                {
                    float inv = 1f; var pe = ent[c];
                    if (Ecs.HasC(em, pe, Ecs.tiMass)) inv = ((PhysicsMass*)Ecs.RO(em, pe, Ecs.tiMass))->InverseMass;
                    if (inv < best) { best = inv; root = c; }
                }
                var done = new HashSet<long> { root }; queue.Clear(); queue.Enqueue(root);
                while (queue.Count > 0)
                {
                    long c = queue.Dequeue();
                    foreach (var e in adj[c]) { if (!done.Add(e.other)) continue; AddOut(e.keyThere, e.keyHere, ent[e.other], ent[c]); nj++; queue.Enqueue(e.other); }
                }
            }
            // the loose balls: a place in the universe
            foreach (var b in balls.Values)
            {
                if (b.alone == 0 || !Ecs.Alive(em, b.block)) continue;
                var p = Ecs.Parent(em, b.block); if (!Ecs.IsPart(em, p) || Ecs.K(p) != b.alone) continue;
                AddOut(PoseKey(BallGuid(em, b), 0u), 0u, p, Entity.Null); nb++;
            }
            if (poseOut.Count != poseOutSaid) { poseOutSaid = poseOut.Count; ModLog.Info("multiplayer: telling the clients where " + poseOut.Count + " part(s) held by the mod are, 20 times a second while they move (" + nb + " loose ball(s), " + nj + " part(s) behind a piston / bearing) — [Multiplayer] client_follow"); }
        }
        static unsafe void PoseSend(EntityManager em, float dt)
        {
            tPoseBuild += dt; tPoseSend += dt;
            if (tPoseBuild >= 0.5f) { tPoseBuild = 0f; PoseBuild(em); }
            if (tPoseSend < 0.05f || poseOut.Count == 0) return;
            tPoseSend = 0f; poseTick++;
            if (!UnivCentre(em, out double cx, out double cy, out double cz)) return;
            poseBatch.Clear();
            for (int i = 0; i < poseOut.Count; i++)
            {
                var o = poseOut[i];
                if (!Ecs.Alive(em, o.part) || !Ecs.HasC(em, o.part, Ecs.tiLT)) continue;
                var lt = (LocalTransform*)Ecs.RO(em, o.part, Ecs.tiLT); float3 p; quaternion q;
                if (o.parentKey == 0u) { p = lt->Position; q = lt->Rotation; }
                else
                {
                    if (!Ecs.Alive(em, o.parent) || !Ecs.HasC(em, o.parent, Ecs.tiLT)) continue;
                    var pl = (LocalTransform*)Ecs.RO(em, o.parent, Ecs.tiLT); var inv = Ecs.Inv(pl->Rotation);
                    p = Ecs.Rot(inv, Ecs.Sub(lt->Position, pl->Position)); q = Ecs.QMul(inv, lt->Rotation);
                }
                if (float.IsNaN(p.x + p.y + p.z)) continue;
                bool again = !o.sent || (poseTick + i) % 20 == 0;
                bool moved = Ecs.Dist(p, o.p) > 0.0005f || Math.Abs(QDot(q, o.r)) < 0.9999995f;
                if (!again && !moved) continue;
                o.p = p; o.r = q; o.sent = true;
                poseBatch.Add(new PoseItem { key = o.key, parent = o.parentKey, p = p, r = q });
            }
            if (poseBatch.Count > 0) ModNet.SendPoses(cx, cy, cz, poseBatch);
        }

        // ---------------------------------------------------------------- client
        /// <summary>The host's message: where these parts are now.</summary>
        internal static void NetPoses(EntityManager em, double cx, double cy, double cz, List<PoseItem> items)
        {
            if (Multi.Authoritative(em) || !ClientFollow || items == null) return;
            float now = UnityEngine.Time.unscaledTime;
            foreach (var it in items)
            {
                if (it.key == 0u || float.IsNaN(it.p.x + it.p.y + it.p.z)) continue;
                bool fresh = false;
                if (!poseIn.TryGetValue(it.key, out var t)) { if (poseInList.Count >= 2000) continue; poseIn[it.key] = t = new PoseIn { key = it.key }; poseInList.Add(t); fresh = true; }
                bool abs = it.parent == 0u; double ux = cx + it.p.x, uy = cy + it.p.y, uz = cz + it.p.z; var q = QNorm(it.r);
                bool jump = false;
                if (!fresh && t.abs == abs && t.parentKey == it.parent)
                {
                    PoseEval(t, now, out var pd, out double dx, out double dy, out double dz, out var rd, out _);
                    double far = abs ? Math.Sqrt((ux - dx) * (ux - dx) + (uy - dy) * (uy - dy) + (uz - dz) * (uz - dz)) : Ecs.Dist(it.p, pd);
                    if (far > 1.5) jump = true;                                    // put somewhere else at once (the triangle, a new ship): no slide
                    else
                    {
                        t.p0 = pd; t.u0x = dx; t.u0y = dy; t.u0z = dz; t.r0 = rd;
                        float gap = now - t.tRecv; t.span = gap < 0.3f ? Math.Max(0.04f, Math.Min(0.15f, gap)) : 0.06f; t.t1 = now;
                    }
                }
                if (fresh || jump || t.abs != abs || t.parentKey != it.parent) { t.p0 = it.p; t.u0x = ux; t.u0y = uy; t.u0z = uz; t.r0 = q; t.span = 0.05f; t.t1 = now - 1f; }
                t.p1 = it.p; t.u1x = ux; t.u1y = uy; t.u1z = uz; t.r1 = q; t.abs = abs; t.parentKey = it.parent; t.tRecv = now;
            }
        }
        /// <summary>Between the pose shown when the newest one came (0) and the newest one (1), over the time between two messages.</summary>
        static void PoseEval(PoseIn t, float now, out float3 p, out double ux, out double uy, out double uz, out quaternion r, out float a)
        {
            a = t.span <= 1e-4f ? 1f : (now - t.t1) / t.span; if (a < 0f) a = 0f; if (a > 1f) a = 1f;
            p = Ecs.Add(t.p0, Ecs.Mul(Ecs.Sub(t.p1, t.p0), a));
            ux = t.u0x + (t.u1x - t.u0x) * a; uy = t.u0y + (t.u1y - t.u0y) * a; uz = t.u0z + (t.u1z - t.u0z) * a;
            var q1 = t.r1; if (QDot(t.r0, q1) < 0f) { q1.value.x = -q1.value.x; q1.value.y = -q1.value.y; q1.value.z = -q1.value.z; q1.value.w = -q1.value.w; }
            var q = t.r0; q.value.x += (q1.value.x - q.value.x) * a; q.value.y += (q1.value.y - q.value.y) * a; q.value.z += (q1.value.z - q.value.z) * a; q.value.w += (q1.value.w - q.value.w) * a;
            r = QNorm(q);
        }
        /// <summary>Which part of THIS machine each name stands for (every half second): the loose balls, the two sides of every joint.</summary>
        static void ClientPoseMap(EntityManager em)
        {
            poseParts.Clear();
            foreach (var b in balls.Values)
            {
                if (b.alone == 0 || !Ecs.Alive(em, b.block)) continue;
                var p = Ecs.Parent(em, b.block); if (!Ecs.IsPart(em, p)) continue;
                uint k = PoseKey(BallGuid(em, b), 0u); if (k != 0u) poseParts[k] = p;
            }
            foreach (var j in allJoints.Values)
            {
                if (!j.cReady || !Ecs.Alive(em, j.block) || !Ecs.Alive(em, j.cNbr)) continue;
                if (j.cGuid == null) { try { j.cGuid = Ecs.Guid(em, j.block); } catch (Exception) { continue; } }
                var pa = Ecs.Parent(em, j.block); var pb = Ecs.Parent(em, j.cNbr);
                if (!Ecs.IsPart(em, pa) || !Ecs.IsPart(em, pb) || Ecs.K(pa) == Ecs.K(pb)) continue;
                uint k0 = PoseKey(j.cGuid, 0u); if (k0 == 0u) continue;
                poseParts[k0] = pa; poseParts[PoseKey(j.cGuid, 1u)] = pb;
                GroupOff(em, pa); GroupOff(em, pb);
            }
            if (groupNew > 0) { ModLog.Info("multiplayer: " + groupNew + " part(s) joined by the mod's pistons / bearings no longer collide with EACH OTHER on this client (the host decides where they are; here they pushed the ship about)" + (groupOther > 0 ? "; " + groupOther + " left alone (the game already groups them)" : "")); groupNew = 0; }
        }
        /// <summary>On the host a piston's or a bearing's two parts do not collide: its joint says so. A client has no such joint, the two
        /// parts overlap where they meet and its physics pushes them apart every tick, the ship included. Here the parts of the mod's joints
        /// get one negative collision group (CollisionFilter.GroupIndex, +16 in a collider's header, and in every child of the part's
        /// compound): bodies of the same negative group never collide; everything else (players, the ground, other ships) is as before.</summary>
        const int ClientGroup = -7741;
        static readonly Dictionary<long, IntPtr> groupPtr = new Dictionary<long, IntPtr>(); static int groupNew, groupOther;
        static unsafe void GroupOff(EntityManager em, Entity part)
        {
            try
            {
                if (!pcCOk) { if (pcCFailed) return; try { tiPcC = TypeManager.GetTypeIndex(Il2CppType.Of<PhysicsCollider>()); pcCOk = true; } catch (Exception) { pcCFailed = true; return; } }
                if (!Ecs.HasC(em, part, tiPcC)) return;
                var c = (byte*)*(IntPtr*)Ecs.RO(em, part, tiPcC); if (c == null) return;
                long k = Ecs.K(part);
                if (groupPtr.TryGetValue(k, out var was) && was == (IntPtr)c && *(int*)(c + 16) == ClientGroup) return;
                if (groupPtr.Count > 4000) groupPtr.Clear();
                groupPtr[k] = (IntPtr)c;
                int g0 = *(int*)(c + 16);
                if (g0 != 0 && g0 != ClientGroup) { groupOther++; return; }
                GroupSet(c, 0); groupNew++;
            }
            catch (Exception ex) { WarnLimited("multiplayer: parts of a joint on a client (collision group): " + ex.Message); }
        }
        static unsafe void GroupSet(byte* col, int depth)
        {
            if (col == null || depth > 3) return;
            if (col[0] == 8)
            {
                int off = *(int*)(col + 24), n = *(int*)(col + 28);
                if (n > 0 && n <= 200000 && off > 0)
                {
                    byte* kids = col + 24 + off;
                    for (int i = 0; i < n; i++) { byte* ch = kids + 40 * i; int o2 = *(int*)(ch + 28); if (o2 != 0) GroupSet(ch + 28 + o2, depth + 1); }
                }
            }
            if (*(int*)(col + 16) == 0) *(int*)(col + 16) = ClientGroup;
        }
        /// <summary>The parts the host's poses rule on this client right now (told in the last 5 s, and both ends are here).</summary>
        static void ClientPoseCtl(EntityManager em)
        {
            poseCtl.Clear(); poseLost = 0;
            if (poseInList.Count == 0) return;
            float now = UnityEngine.Time.unscaledTime;
            foreach (var t in poseInList)
            {
                if (now - t.tRecv > 5f) continue;
                if (!poseParts.TryGetValue(t.key, out var part) || !Ecs.Alive(em, part)) { poseLost++; continue; }
                if (!t.abs && (!poseParts.TryGetValue(t.parentKey, out var par) || !Ecs.Alive(em, par))) { poseLost++; continue; }
                poseCtl.Add(Ecs.K(part));
            }
        }
        /// <summary>Puts every part the host told about where it is now. tick = inside the physics tick (the speed is set too, and the
        /// game's own coarse sample for the part is dropped); otherwise once a frame, so what is drawn is exactly the told pose.</summary>
        static unsafe void ClientPoseApply(EntityManager em, bool tick)
        {
            if (poseInList.Count == 0 || poseCtl.Count == 0) return;
            float now = UnityEngine.Time.unscaledTime; const float dt = 1f / 60f;
            bool cOk = UnivCentre(em, out double cx, out double cy, out double cz);
            float3 gdt = default; if (tick) { if (Gravity(em, dt, out var g)) gdt = Ecs.Mul(g, dt); }
            foreach (var t in poseInList)
            {
                if (now - t.tRecv > 5f) continue;
                if (!poseParts.TryGetValue(t.key, out var part) || !poseCtl.Contains(Ecs.K(part)) || !Ecs.HasC(em, part, Ecs.tiLT)) continue;
                PoseEval(t, now, out var p, out double ux, out double uy, out double uz, out var r, out float a);
                float3 wp, v = default; quaternion wr;
                if (t.abs)
                {
                    if (!cOk) continue;
                    wp = new float3 { x = (float)(ux - cx), y = (float)(uy - cy), z = (float)(uz - cz) }; wr = r;
                    if (a < 1f && t.span > 1e-4f) v = new float3 { x = (float)((t.u1x - t.u0x) / t.span), y = (float)((t.u1y - t.u0y) / t.span), z = (float)((t.u1z - t.u0z) / t.span) };
                    v = Ecs.Sub(v, gdt);
                }
                else
                {
                    if (!poseParts.TryGetValue(t.parentKey, out var par) || !Ecs.Alive(em, par) || !Ecs.HasC(em, par, Ecs.tiLT)) continue;
                    var pl = (LocalTransform*)Ecs.RO(em, par, Ecs.tiLT);
                    wp = Ecs.Add(pl->Position, Ecs.Rot(pl->Rotation, p)); wr = QNorm(Ecs.QMul(pl->Rotation, r));
                    if (tick && Ecs.HasC(em, par, Ecs.tiVel)) v = ((PhysicsVelocity*)Ecs.RO(em, par, Ecs.tiVel))->Linear;
                }
                if (float.IsNaN(wp.x + wp.y + wp.z)) continue;
                var lt = (LocalTransform*)em.GetComponentDataRawRW(part, Ecs.tiLT); if (lt == null) continue;
                lt->Position = wp; lt->Rotation = wr;
                if (!tick) continue;
                if (Ecs.HasC(em, part, Ecs.tiVel)) { var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel); if (pv != null) { pv->Linear = v; pv->Angular = new float3(); } }
                if (syncCOk && Ecs.HasC(em, part, tiSyncC)) { var s = (byte*)em.GetComponentDataRawRW(part, tiSyncC); if (s != null && s[0] != 0) s[0] = 0; }
            }
        }

        static void FollowAdd(EntityManager em, Entity block, bool ball)
        {
            if (Ecs.IsNull(block) || !Ecs.Alive(em, block)) return;
            var p = Ecs.Parent(em, block); if (!Ecs.IsPart(em, p) || !followSet.Add(Ecs.K(p))) return;
            followParts.Add(p); followBall.Add(ball);
        }
        /// <summary>The physics tick on a client (GravTick's place: before the solver, after the game applied a fresh sample).</summary>
        static unsafe void ClientFollowTick(EntityManager em)
        {
            if (!ClientFollow) return;
            if (!syncCOk)
            {
                if (syncCFailed) return;
                try { tiSyncC = TypeManager.GetTypeIndex(Il2CppType.Of<SpaceshipPartNetcorePosSynchronizerOnClient>()); syncCOk = true; }
                catch (Exception ex) { syncCFailed = true; ModLog.Warn("multiplayer: the parts' sync component was not found (" + ex.Message + ") — on this client the mod's parts are left to the local physics"); return; }
            }
            if (++followAge >= 30)
            {
                followAge = 0; followParts.Clear(); followBall.Clear(); followSet.Clear();
                foreach (var b in balls.Values) if (b.alone != 0) FollowAdd(em, b.block, true);
                foreach (var j in allJoints.Values) { if (!j.cReady) continue; FollowAdd(em, j.block, false); FollowAdd(em, j.cNbr, false); }
                ClientPoseMap(em);
                if (!followSaid && followParts.Count > 0) { followSaid = true; ModLog.Info("multiplayer: on this client " + followParts.Count + " part(s) held by the mod (joints' two sides, loose balls) follow the server's samples only — no local gravity on them ([Multiplayer] client_follow)"); }
                else if (DetailedLog && followParts.Count > 0) ModLog.Info("multiplayer: client follow — " + followParts.Count + " part(s), " + poseCtl.Count + " put where the host says, " + followMoving + " moving with a fresh sample of the game, " + followHeld + " held still");
            }
            if (followParts.Count == 0) return;
            ClientPoseCtl(em);
            if (poseCtl.Count != poseInSaid && (followAge == 0 || poseInSaid < 0) && poseInSays < 12)
            {
                poseInSaid = poseCtl.Count; poseInSays++;
                ModLog.Info("multiplayer: the host tells where " + poseInList.Count + " part(s) of the mod are; " + poseCtl.Count + " of them are put there on this client (between two poses, every tick and every frame)" + (poseLost > 0 ? "; " + poseLost + " have no part here (yet)" : ""));
            }
            const float dt = 1f / 60f;
            if (!Gravity(em, dt, out var g)) g = default;
            var gdt = Ecs.Mul(g, dt);
            bool clockOk = Multi.Clock(em, out int clock);
            followHeld = 0; followMoving = 0;
            for (int i = 0; i < followParts.Count; i++)
            {
                var p = followParts[i];
                if (!Ecs.Alive(em, p)) continue;
                if (followBall[i] && followAge == 0) BallGhost(em, p);
                if (poseCtl.Contains(Ecs.K(p))) continue;                             // the host's own poses rule this one (below)
                if (!Ecs.HasC(em, p, tiSyncC) || !Ecs.HasC(em, p, Ecs.tiVel)) continue;
                var s = (byte*)Ecs.RO(em, p, tiSyncC); if (s == null) continue;
                if (s[0] != 0) continue;                                              // a sample is waiting: the game applies it this tick
                float age = clockOk ? (clock - *(int*)(s + 72)) * dt : 99f;
                var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(p, Ecs.tiVel); if (pv == null) continue;
                if (age >= -0.5f && age < 0.5f) { pv->Linear = Ecs.Sub(*(float3*)(s + 48), gdt); pv->Angular = *(float3*)(s + 60); followMoving++; }
                else { pv->Linear = Ecs.Mul(gdt, -1f); pv->Angular = new float3(); followHeld++; }
            }
            ClientPoseApply(em, true);
        }
        /// <summary>A ball's part collides with nothing on a client (its copy only): CollisionFilter.CollidesWith (+12 in the collider's header;
        /// the same in each child of the part's compound: SealWatch.PartOf's layout).</summary>
        static unsafe void BallGhost(EntityManager em, Entity part)
        {
            try
            {
                if (!pcCOk) { if (pcCFailed) return; try { tiPcC = TypeManager.GetTypeIndex(Il2CppType.Of<PhysicsCollider>()); pcCOk = true; } catch (Exception) { pcCFailed = true; return; } }
                if (!Ecs.HasC(em, part, tiPcC)) return;
                var c = (byte*)*(IntPtr*)Ecs.RO(em, part, tiPcC); if (c == null) return;
                if (c[0] == 8)
                {
                    int off = *(int*)(c + 24), n = *(int*)(c + 28); if (n <= 0 || n > 8 || off <= 0) return;   // (a ball alone in its part: one child)
                    byte* kids = c + 24 + off;
                    for (int i = 0; i < n; i++) { byte* ch = kids + 40 * i; byte* col = ch + 28 + *(int*)(ch + 28); if (*(uint*)(col + 12) != 0u) *(uint*)(col + 12) = 0u; }
                }
                if (*(uint*)(c + 12) != 0u) *(uint*)(c + 12) = 0u;
            }
            catch (Exception ex) { WarnLimited("multiplayer: ball on a client (collisions off): " + ex.Message); }
        }
    }
}
