using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre: "make it work in multiplayer" — the tools, picking up and throwing balls, chess). The physics and the chess game
    /// stay on the host; what a player on a CLIENT does goes to the host over the mod's own channel (ModNet, message type 4), and the host
    /// does it:
    ///  - SHOT: the ball (its SCGuid), the direction, the speed, the tool — the same strike the host's own cue makes.
    ///  - RACK: the balls and where each goes, as an offset from one of them (the two machines need not agree on where the world's origin is).
    ///  - HOLD: 20 times a second while a client holds a ball, where it should go from where that client sees it; a throw; a let go.
    ///  - CHESS MOVE / NEW GAME: the board and the squares; the host checks the move by the rules.
    /// And the host tells the clients the position of every chess board (when it changes, and every few seconds for who came late).
    /// Everything a client sends is checked and clamped here: the ball must exist and be loose, the speed is at most what this machine's
    /// own settings allow, a held ball is at most [Balls] pick_up_max_kg.</summary>
    internal static partial class JointSystem
    {
        sealed class RemoteHold { public Ball b; public float3 delta; public float t; public ulong from; }
        static readonly Dictionary<ulong, RemoteHold> remoteHolds = new Dictionary<ulong, RemoteHold>();
        static readonly List<ulong> remoteGone = new List<ulong>();
        static bool netShotSaid, netRackSaid, netHoldSaid, netChessSaid, netStateSaid;
        static void ForgetGameNet() { remoteHolds.Clear(); }
        internal static string BallGuid(EntityManager em, Ball b) { if (b.guid == null || b.guid.Length != 32) { try { b.guid = Ecs.Guid(em, b.block); } catch (Exception) { b.guid = ""; } } return b.guid; }
        static Ball BallByGuid(EntityManager em, string guid)
        {
            if (guid == null || guid.Length != 32) return null;
            foreach (var b in balls.Values) if (Ecs.Alive(em, b.block) && BallGuid(em, b) == guid) return b;
            return null;
        }
        static bool Finite(float3 v) => !(float.IsNaN(v.x + v.y + v.z) || float.IsInfinity(v.x + v.y + v.z));
        static RemoteHold HoldOf(Ball b) { foreach (var h in remoteHolds.Values) if (h.b == b) return h; return null; }

        // ---------------------------------------------------------------- the host: what a client asked for
        internal static void NetShot(EntityManager em, ulong from, string guid, float3 dir, float speed, byte tool)
        {
            var b = BallByGuid(em, guid); if (b == null || b.alone == 0 || !Finite(dir) || Ecs.Len(dir) < 0.5f || float.IsNaN(speed) || (tool != 2 && tool != 3)) return;
            speed = ClampF(speed, 0f, (tool == 3 ? PutterSpeed : CueSpeed) * 1.02f);
            strikes.Add(new Strike { b = b, dir = Ecs.Norm(dir), speed = speed, tool = tool });
            if (!netShotSaid || DetailedLog) { netShotSaid = true; ModLog.Info("multiplayer: a client's " + (tool == 3 ? "putter" : "pool cue") + " shot (" + speed.ToString("0.0") + " m/s at ball " + b.block.Index + ") is made here"); }
        }
        internal static void NetRack(EntityManager em, ulong from, string refGuid, List<KeyValuePair<string, float3>> items)
        {
            var rb = BallByGuid(em, refGuid); if (rb == null || items == null || items.Count == 0 || items.Count > 32) return;
            var rc = Ecs.Position(em, rb.block); var ask = rackAsk ?? new List<KeyValuePair<Ball, float3>>();
            int n = 0;
            foreach (var it in items)
            {
                var b = BallByGuid(em, it.Key); if (b == null || b.alone == 0 || b == held || !Finite(it.Value) || Ecs.Len(it.Value) > RackRadius + 3f) continue;
                ask.Add(new KeyValuePair<Ball, float3>(b, Ecs.Add(rc, it.Value))); n++;
            }
            if (n > 0) rackAsk = ask;
            if (!netRackSaid || DetailedLog) { netRackSaid = true; ModLog.Info("multiplayer: a client's ball triangle racks " + n + " ball(s) here"); }
        }
        /// <summary>mode 1 = holding (v = where the ball should go from where the client sees it), 0 = let go, 2 = thrown (v = its speed).</summary>
        internal static void NetHold(EntityManager em, ulong from, string guid, float3 v, byte mode)
        {
            var b = BallByGuid(em, guid);
            if (b == null || b.alone == 0 || !Finite(v) || !BallHold) { remoteHolds.Remove(from); return; }
            if (mode == 1)
            {
                if (b == held || b.mass > BallHoldMaxKg) return;
                var other = HoldOf(b); if (other != null && other.from != from) return;                // somebody else has it
                if (!remoteHolds.TryGetValue(from, out var h) || h.b != b) { remoteHolds[from] = h = new RemoteHold { b = b, from = from }; if (!netHoldSaid || DetailedLog) { netHoldSaid = true; ModLog.Info("multiplayer: a client picked up ball " + b.block.Index + " (it is moved here)"); } }
                h.delta = v; h.t = UnityEngine.Time.unscaledTime;
                return;
            }
            if (!remoteHolds.TryGetValue(from, out var mine) || mine.b != b) return;
            remoteHolds.Remove(from);
            if (mode == 2)
            {
                float sp = Ecs.Len(v), max = BallThrowSpeed * 1.02f;
                if (sp > 0.05f) strikes.Add(new Strike { b = b, dir = Ecs.Mul(v, 1f / sp), speed = Math.Min(sp, max), tool = 0 });
            }
        }
        /// <summary>The physics tick (BallPlayTick): the balls clients hold go where they are asked to, a little softer than the host's own
        /// (the client answers what it SAW a moment ago). A hold that stopped being heard of is let go.</summary>
        static unsafe bool RemoteHoldTick(EntityManager em, Ball b, Entity part)
        {
            if (remoteHolds.Count == 0) return false;
            var h = HoldOf(b); if (h == null) return false;
            if (UnityEngine.Time.unscaledTime - h.t > 0.6f) { remoteHolds.Remove(h.from); return false; }
            var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel);
            var pull = Ecs.Mul(h.delta, 7f); float pl = Ecs.Len(pull); if (pl > 9f) pull = Ecs.Mul(pull, 9f / pl);
            pv->Linear = pull; pv->Angular = Ecs.Mul(pv->Angular, 0.8f);
            return true;
        }
        internal static void NetChessMove(EntityManager em, ulong from, string guid, int fromSq, int toSq)
        {
            ChessBoard b = null; foreach (var c in chess.Values) if (Ecs.Alive(em, c.block) && Ecs.Guid(em, c.block) == guid) { b = c; break; }
            if (b == null || !b.found) return;
            if (!b.loaded) ChessLoad(em, b);
            if (toSq == 255) { ChessNew(em, b, "a client held the action key"); return; }
            if (fromSq < 0 || fromSq > 63 || toSq < 0 || toSq > 63 || b.state >= 2) { ChessTell(em, b); return; }
            if (ChessBotTurn(b) || !ChessDo(em, b, fromSq, toSq, "a client")) { ChessTell(em, b); return; }   // not a legal move here (or the computer's turn): the client is told the real position
            if (!netChessSaid || DetailedLog) { netChessSaid = true; ModLog.Info("multiplayer: a client's chess move " + ChessSq(fromSq) + "-" + ChessSq(toSq) + " on board " + b.block.Index + " is made here"); }
        }

        // ---------------------------------------------------------------- chess: the host tells, the clients show
        static float tChessTell;
        static uint[] ChessPack(ChessBoard b)
        {
            var g = b.game; var st = new uint[15];
            for (int i = 0; i < 13; i++) { uint x = 0; for (int j = 0; j < 5 && i * 5 + j < 64; j++) x |= (uint)(g.sq[i * 5 + j] & 15) << (4 * j); st[i] = x; }
            st[13] = (uint)((g.white ? 1 : 0) | (g.castle << 1) | ((g.ep < 0 ? 127 : g.ep) << 5) | (Math.Min(127, g.half) << 12));
            st[14] = (uint)((b.lastFrom < 0 ? 127 : b.lastFrom) | ((b.lastTo < 0 ? 127 : b.lastTo) << 7));
            return st;
        }
        /// <summary>Host: this board's position to every client (after a move, a new game, and every few seconds).</summary>
        static void ChessTell(EntityManager em, ChessBoard b)
        {
            try { if (Multi.Authoritative(em) && ModNet.HasPeers && Ecs.Alive(em, b.block)) ModNet.SendChessState(Ecs.Guid(em, b.block), ChessPack(b)); }
            catch (Exception ex) { WarnLimited("chess (to the clients): " + ex.Message); }
        }
        static void ChessTellAll(EntityManager em, float dt)
        {
            tChessTell += dt; if (tChessTell < 4f) return; tChessTell = 0f;
            if (!ModNet.HasPeers) return;
            foreach (var b in chess.Values) if (b.found && b.loaded && Ecs.Alive(em, b.block) && Ecs.IsPart(em, Ecs.Parent(em, b.block))) ChessTell(em, b);
        }
        /// <summary>Client: the position the host says this board has.</summary>
        internal static void NetChessState(EntityManager em, string guid, uint[] st)
        {
            if (Multi.Authoritative(em) || st == null || st.Length < 15) return;
            ChessBoard b = null; foreach (var c in chess.Values) if (Ecs.Alive(em, c.block) && Ecs.Guid(em, c.block) == guid) { b = c; break; }
            if (b == null) return;
            var sq = new sbyte[64]; int wk = 0, bk = 0;
            for (int i = 0; i < 13; i++) for (int j = 0; j < 5 && i * 5 + j < 64; j++) { int p = (int)((st[i] >> (4 * j)) & 15); if (p == 7 || p == 8 || p == 15) return; sq[i * 5 + j] = (sbyte)p; if (p == 6) wk++; if (p == 14) bk++; }
            if (wk != 1 || bk != 1) return;
            var g = b.game; int m = (int)st[13], ep = (m >> 5) & 127, l = (int)st[14];
            bool same = g.white == ((m & 1) != 0); for (int i = 0; i < 64 && same; i++) if (g.sq[i] != sq[i]) same = false;
            int lf = (l & 127) >= 64 ? -1 : l & 127, lt2 = ((l >> 7) & 127) >= 64 ? -1 : (l >> 7) & 127;
            if (same && b.lastFrom == lf && b.lastTo == lt2 && b.loaded) return;                         // nothing new
            Array.Copy(sq, g.sq, 64); g.white = (m & 1) != 0; g.castle = (m >> 1) & 15; g.ep = ep >= 64 ? -1 : ep; g.half = (m >> 12) & 127; g.full = 1;
            b.lastFrom = lf; b.lastTo = lt2; b.loaded = true; b.selected = -1; b.targets.Clear(); b.state = g.State(); ChessAssign(b); b.curOk = true;   // (the pieces slide to their squares)
            if (!same) ChessSound();
            if (!netStateSaid || DetailedLog) { netStateSaid = true; ModLog.Info("multiplayer: chess board " + b.block.Index + " shows the host's position"); }
        }
    }
}
