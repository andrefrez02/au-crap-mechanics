using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine.InputSystem;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre: "add a chess board ... with rules ... the three sizes"). One block is the whole set (models_v2.chess_board): the
    /// board, 32 pieces, 4 spare queens a side for promotions and the marks, all extra renderers of the block that are put on their squares
    /// here. The rules are ChessRules.cs. White plays from the block's -Z side; a1 is the -X, -Z corner; the ports are on the +X side.
    ///  - In flight, aiming at a square (the camera's ray against the top of the board) and clicking the left button picks a piece of the side to
    ///    move, shows where it may go, and a click on one of those squares makes the move; holding the game's action key for a second starts a
    ///    new game. A line under the crosshair says whose turn it is.
    ///  - Ports (0.43.0, the second layout: outputs on the +X side, inputs on the -X side, none towards a player):
    ///      0 RESET in (a signal starts a new game); 1 TURN out (0 white, 1 black); 2 STATE out (0 playing, 1 check, 2 checkmate, 3 draw);
    ///      3..6 out: the last move's FROM column, FROM row, TO column, TO row (1..8; 0 = no move yet); 7 MOVES out (moves made in this
    ///      game: it changes with every move, even one to and from the same squares); 8 REFUSED out (1 for half a second after a MOVE
    ///      request that was not a legal move);
    ///      9..12 in: FROM column, FROM row, TO column, TO row (1..8); 13 MOVE in (a signal makes that move for the side to move);
    ///      14 BOT in (connected: 0 = no computer, 1 easy, 2 medium, 3 hard — it rules over the Wrench's setting).
    ///    A board of the first layout (3 ports) still works with what it has.
    ///  - The computer (ChessBot.cs): Wrench "Computer" (nobody / easy / medium / hard) and "Computer plays" (Black / White), or the BOT
    ///    input. It thinks on a thread of its own, on a copy of the game, and moves 0.7 s after the player at the soonest.
    ///  - The position is kept with the block (Knobs' store, 13 numbers of 5 squares each + 2), so it goes on after a launch, a save, a Ship
    ///    Share. Garage: the position is shown, nothing is played.
    ///  - Host / solo only for now: the moves are made and kept on the machine that owns the values; a client sees the start position.</summary>
    internal sealed class ChessBoard
    {
        public Entity block; public int size; public bool flightSeen;
        public readonly ChessGame game = new ChessGame(); public bool loaded;
        public readonly Entity[] pieces = new Entity[40], marks = new Entity[4], dots = new Entity[JointSystem.ChessDots];
        public bool found, foundLogged; public float tFind = 9f; public int findTries; public readonly int[] want = new int[40];
        public readonly int[] slotAt = new int[64];                                  // which piece renderer stands on each square (-1 none)
        public readonly float3[] cur = new float3[40]; public readonly float[] curScale = new float[40]; public bool curOk;
        public int cursor = -1, selected = -1, lastFrom = -1, lastTo = -1, state; public List<ChessGame.Move> targets = new List<ChessGame.Move>();
        public float tHold; public bool holdDone, resetWas; public float outTurn = float.NaN, outState = float.NaN, tOut;
        public readonly int[] markSq = { -9, -9, -9, -9 }; public readonly bool[] markPainted = new bool[4]; public int dotsSig = -1; public readonly int[] dotPaint = new int[JointSystem.ChessDots];
        public float aimT = float.MaxValue;
        // 0.43.0: the move counter, the logic ports and the computer
        public int moves; public float tRefused = 9f; public bool moveWas; public readonly float[] outs = { float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN };
        public int botLevel, botPort = -1; public bool botWhite; public float tBot, tCfg = 9f; public string botFen;
        public System.Threading.Tasks.Task<(bool ok, int from, int to, int depth, long nodes, int score)> bot;
    }

    internal static partial class JointSystem
    {
        internal const int ChessDots = 27, ChessSpare = 4;
        internal static readonly string[] ChessNames = { "SC_ChessBoard" };   // (one size: Andre — "the smallest board is the ideal size, take the others out")
        static readonly float[] ChessSide = { 1f, 2f, 4f }, ChessThick = { 0.125f, 0.125f, 0.25f };
        const float ChessSquare = 0.1125f, ChessHidden = 0.001f, ChessHiddenDx = 0.0002f;   // models_v2.CHESS_*
        // the 16 pieces of a side in the prefab's order: 8 pawns (files a..h), knights b g, bishops c f, rooks a h, queen, king
        static readonly int[] ChessKind = { 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 6 }, ChessFile = { 0, 1, 2, 3, 4, 5, 6, 7, 1, 6, 2, 5, 0, 7, 3, 4 };
        static readonly Dictionary<long, ChessBoard> chess = new Dictionary<long, ChessBoard>(); static readonly ulong[] hashChess = new ulong[1]; static bool chessHashOk;
        static string chessHint; static bool chessActWas;
        // 0.43.0 (Andre: "the chess is kept with the bp and the game can't go on"): the block is the SAME entity in the garage and in flight, and
        // its renderers stay where the last game left them. A board made anew after a launch / a return to the garage looked for its pieces
        // on their home squares, did not find the ones that had moved ("38 of 40 pieces") and was dead. The boards of before are kept here:
        // the new one takes its renderers from the old one when they are still this block's children.
        static readonly Dictionary<long, ChessBoard> chessKept = new Dictionary<long, ChessBoard>();
        static void ForgetChess()
        {
            if (chessKept.Count > 64) chessKept.Clear();
            foreach (var kv in chess) if (kv.Value.found) chessKept[kv.Key] = kv.Value;
            chess.Clear(); chessHint = null;
        }
        static bool ChessTakeKept(EntityManager em, ChessBoard b)
        {
            long k = Ecs.K(b.block);
            if (!chessKept.TryGetValue(k, out var old) || old == b) return false;
            chessKept.Remove(k);
            var kids = new HashSet<long>(); foreach (var f in Ecs.Children(em, b.block)) kids.Add(Ecs.K(f));
            for (int i = 0; i < 40; i++) if (Ecs.IsNull(old.pieces[i]) || !kids.Contains(Ecs.K(old.pieces[i]))) return false;
            for (int i = 0; i < 4; i++) if (Ecs.IsNull(old.marks[i]) || !kids.Contains(Ecs.K(old.marks[i]))) return false;
            for (int i = 0; i < ChessDots; i++) if (Ecs.IsNull(old.dots[i]) || !kids.Contains(Ecs.K(old.dots[i]))) return false;
            Array.Copy(old.pieces, b.pieces, 40); Array.Copy(old.marks, b.marks, 4); Array.Copy(old.dots, b.dots, ChessDots);
            b.curOk = false; b.dotsSig = -3; for (int m = 0; m < 4; m++) { b.markSq[m] = -9; b.markPainted[m] = false; } for (int i = 0; i < ChessDots; i++) b.dotPaint[i] = 0;
            b.found = true; Led.Ready();
            ModLog.Info(ChessNames[b.size] + " " + b.block.Index + ": the same board as before the launch / the garage — its pieces are taken from where the game left them, the game goes on");
            return true;
        }

        /// <summary>Slots: 0..15 white, 16..31 black (ChessKind order), 32..35 white spare queens, 36..39 black spare queens.</summary>
        static int SlotKind(int slot) => slot < 32 ? ChessKind[slot & 15] : 5;
        static bool SlotWhite(int slot) => slot < 16 || (slot >= 32 && slot < 36);
        static int SlotHome(int slot) { if (slot >= 32) return -1; bool w = slot < 16; int i = slot & 15; int rank = i < 8 ? (w ? 1 : 6) : (w ? 0 : 7); return ChessFile[i] + 8 * rank; }

        // ---------------------------------------------------------------- every frame
        static void ChessStep(EntityManager em, float dt)
        {
            chessHint = null;
            if (!chessHashOk) { for (int i = 0; i < ChessNames.Length; i++) hashChess[i] = Ecs.HashPrefab(ChessNames[i]); chessHashOk = hashChess[0] != 0; if (!chessHashOk) return; }
            var ga = Garage.Set(em); var fl = Ecs.Launched(em);
            for (int s = 0; s < 2; s++)
                for (int i = 0; i < ChessNames.Length; i++)
                    foreach (var e in (s == 0 ? ga : fl).Of(hashChess[i])) { long k = Ecs.K(e); if (!chess.TryGetValue(k, out var b) || b.block.Version != e.Version) chess[k] = new ChessBoard { block = e, size = i }; }
            if (chess.Count == 0) return;
            bool host = Multi.Authoritative(em);
            // where the local player looks (flight, standing, no menu): the board whose top the ray meets first is the one aimed at
            float3 eye = default, fwd = default;
            bool view = Signal.Launched && Wrench.View(em, out eye, out fwd, out _, out _) && !Wrench.AnyOverlay(em) && !Hotbar.SeatedNow(em) && !Phone.Dead(em) && !FreeCursor;
            ChessBoard aimed = null; List<long> dead = null;
            foreach (var kv in chess)
            {
                var b = kv.Value; b.cursor = -1; b.aimT = float.MaxValue;
                if (!Ecs.Alive(em, b.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                try
                {
                    if (!b.found) { b.tFind += dt; if (b.tFind >= 0.5f) { b.tFind = 0f; ChessFind(em, b); } if (!b.found) continue; }
                    if (!b.loaded) { ChessLoad(em, b); if (host) ChessTell(em, b); }
                    if (view && Ecs.IsPart(em, Ecs.Parent(em, b.block))) ChessAim(em, b, eye, fwd);
                    if (b.cursor >= 0 && (aimed == null || b.aimT < aimed.aimT)) aimed = b;
                }
                catch (Exception ex) { WarnLimited("chess board " + b.block.Index + ": " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) chess.Remove(k);
            if (host) ChessTellAll(em, dt);   // 0.43.0: the clients show what the host has
            bool act = InputKeys.Holding(Phone.ActionKey), click = false;
            if (aimed != null && held == null) { try { var m = Mouse.current; click = m != null && m.leftButton.wasPressedThisFrame; } catch (Exception) { } }
            foreach (var b in chess.Values)
            {
                if (!b.found) continue;
                try
                {
                    if (b != aimed) { b.cursor = -1; b.tHold = 0f; b.holdDone = false; }
                    else
                    {
                        if (click) ChessClick(em, b);
                        if (act) { b.tHold += dt; if (b.tHold >= 1f && !b.holdDone) { b.holdDone = true; ChessNew(em, b, "the action key held"); } } else { b.tHold = 0f; b.holdDone = false; }
                        chessHint = ChessHintOf(b);
                    }
                    bool flying = Ecs.IsPart(em, Ecs.Parent(em, b.block));
                    b.tCfg += dt; if (b.tCfg >= 0.5f) { b.tCfg = 0f; ChessCfg(em, b); }
                    if (flying && host) { ChessPorts(em, b, dt); ChessBotStep(em, b, dt); }
                    ChessDraw(em, b, dt);
                }
                catch (Exception ex) { WarnLimited("chess board " + b.block.Index + ": " + ex.Message); }
            }
            chessActWas = act;
        }

        // ---------------------------------------------------------------- the block's renderers
        static unsafe void ChessFind(EntityManager em, ChessBoard b)
        {
            float S = ChessSide[b.size], s = S * ChessSquare; int n = 0, nm = 0, nd = 0;
            try { if (ChessTakeKept(em, b)) return; } catch (Exception ex) { WarnLimited("chess board " + b.block.Index + " (the board of before): " + ex.Message); }
            for (int i = 0; i < 40; i++) b.pieces[i] = default; for (int i = 0; i < 4; i++) b.marks[i] = default; for (int i = 0; i < ChessDots; i++) b.dots[i] = default;
            foreach (var f in Ecs.Children(em, b.block))
            {
                if (!Ecs.HasC(em, f, Ecs.tiLT) || Ecs.HasC(em, f, Ecs.tiPort)) continue;
                var p = Ecs.LT(em, f).Position;
                if (Math.Abs(p.z) < 2e-5f && p.x > ChessHiddenDx * 0.5f && p.x < ChessHiddenDx * 40.5f)
                {
                    // hidden at rest: j = 1..8 the spare queens (white, then black), 9..12 the square marks, 13..39 the dots
                    int j = (int)Math.Round(p.x / ChessHiddenDx); if (Math.Abs(p.x - j * ChessHiddenDx) > ChessHiddenDx * 0.25f) continue;
                    if (j >= 1 && j <= 8) { b.pieces[32 + j - 1] = f; n++; } else if (j >= 9 && j <= 12) { b.marks[j - 9] = f; nm++; } else if (j >= 13 && j < 13 + ChessDots) { b.dots[j - 13] = f; nd++; }
                    continue;
                }
                int file = (int)Math.Round(p.x / s + 3.5f), rank = (int)Math.Round(p.z / s + 3.5f);
                if (file < 0 || file > 7 || (rank != 0 && rank != 1 && rank != 6 && rank != 7)) continue;
                if (Math.Abs(p.x - (file - 3.5f) * s) > 0.02f * s || Math.Abs(p.z - (rank - 3.5f) * s) > 0.02f * s) continue;
                bool w = rank < 2; int sq = file + 8 * rank;
                for (int i = 0; i < 16; i++) { int slot = i + (w ? 0 : 16); if (SlotHome(slot) == sq) { b.pieces[slot] = f; n++; break; } }
            }
            b.found = n == 40 && nm == 4 && nd == ChessDots;
            if (b.found) Led.Ready();
            b.findTries++;
            if (!b.foundLogged && (b.found || b.findTries == 8)) { b.foundLogged = true; ModLog.Info(ChessNames[b.size] + " " + b.block.Index + ": " + n + " of 40 pieces, " + nm + " of 4 marks, " + nd + " of " + ChessDots + " dots found" + (b.found ? "" : " — is the bundle the new one?")); }
        }
        static unsafe void ChessPut(EntityManager em, Entity e, float3 pos, float scale)
        {
            if (!Ecs.Alive(em, e)) return;
            var lt = (LocalTransform*)em.GetComponentDataRawRW(e, Ecs.tiLT); if (lt == null) return;
            bool ptm = Ecs.HasPTM(em, e);
            if (ptm) Ecs.ScaleAll(em, e, new float3 { x = scale, y = scale, z = scale });
            lt->Position = pos; lt->Scale = ptm ? 1f : scale;
        }

        // ---------------------------------------------------------------- the position: kept with the block
        static void ChessLoad(EntityManager em, ChessBoard b)
        {
            b.loaded = true; b.selected = -1; b.targets.Clear(); b.lastFrom = b.lastTo = -1; b.moves = 0;
            bool ok = false;
            try
            {
                if (Knobs.StoredValue(em, b.block, "chsm", out var meta))
                {
                    var g = b.game; int m = (int)Math.Round(meta); var sq = new sbyte[64]; int wk = 0, bk = 0; bool all = true;
                    for (int i = 0; i < 13 && all; i++)
                    {
                        if (!Knobs.StoredValue(em, b.block, "chs" + i, out var v)) { all = false; break; }
                        int x = (int)Math.Round(v);
                        for (int j = 0; j < 5 && i * 5 + j < 64; j++) { int p = (x >> (4 * j)) & 15; if (p == 7 || p == 8 || p == 15) all = false; sq[i * 5 + j] = (sbyte)p; if (p == 6) wk++; if (p == 14) bk++; }
                    }
                    if (all && wk == 1 && bk == 1)
                    {
                        Array.Copy(sq, g.sq, 64); g.white = (m & 1) != 0; g.castle = (m >> 1) & 15; int ep = (m >> 5) & 127; g.ep = ep >= 64 ? -1 : ep; g.half = (m >> 12) & 127; g.full = 1;
                        if (Knobs.StoredValue(em, b.block, "chsl", out var lm)) { int l = (int)Math.Round(lm); b.lastFrom = (l & 127) >= 64 ? -1 : l & 127; b.lastTo = ((l >> 7) & 127) >= 64 ? -1 : (l >> 7) & 127; b.moves = (l >> 14) & 1023; }
                        ok = true;
                    }
                }
            }
            catch (Exception) { }
            if (!ok) b.game.Reset();
            b.state = b.game.State(); ChessAssign(b);
        }
        static void ChessSave(EntityManager em, ChessBoard b)
        {
            var g = b.game;
            for (int i = 0; i < 13; i++) { int x = 0; for (int j = 0; j < 5 && i * 5 + j < 64; j++) x |= (g.sq[i * 5 + j] & 15) << (4 * j); Knobs.StoreValue(em, b.block, "chs" + i, x); }
            Knobs.StoreValue(em, b.block, "chsm", (g.white ? 1 : 0) | (g.castle << 1) | ((g.ep < 0 ? 127 : g.ep) << 5) | (Math.Min(127, g.half) << 12));
            Knobs.StoreValue(em, b.block, "chsl", (b.lastFrom < 0 ? 127 : b.lastFrom) | ((b.lastTo < 0 ? 127 : b.lastTo) << 7) | (Math.Min(1023, b.moves) << 14));
        }
        /// <summary>Which renderer stands where, from nothing: first the pieces that are on their own home squares, then any free one of the
        /// right kind and colour (a second queen takes a spare).</summary>
        static void ChessAssign(ChessBoard b)
        {
            var used = new bool[40]; for (int i = 0; i < 64; i++) b.slotAt[i] = -1;
            for (int slot = 0; slot < 32; slot++) { int h = SlotHome(slot); int p = b.game.sq[h]; if (p != 0 && (p & 7) == SlotKind(slot) && (p < 8) == SlotWhite(slot)) { b.slotAt[h] = slot; used[slot] = true; } }
            for (int q = 0; q < 64; q++)
            {
                int p = b.game.sq[q]; if (p == 0 || b.slotAt[q] >= 0) continue;
                for (int slot = 0; slot < 40; slot++) if (!used[slot] && SlotKind(slot) == (p & 7) && SlotWhite(slot) == (p < 8)) { b.slotAt[q] = slot; used[slot] = true; break; }
            }
            b.curOk = false;
        }
        static void ChessNew(EntityManager em, ChessBoard b, string why)
        {
            if (!Multi.Authoritative(em)) { try { ModNet.SendChessMove(Ecs.Guid(em, b.block), 0, 255); } catch (Exception) { } return; }   // 0.43.0: a client asks the host
            b.game.Reset(); b.selected = -1; b.targets.Clear(); b.lastFrom = b.lastTo = -1; b.state = 0; b.moves = 0; b.bot = null; b.tBot = 0f; ChessAssign(b); b.curOk = true;   // (the pieces slide back home)
            ChessSave(em, b); ChessSound(); ChessTell(em, b);
            ModLog.Info(ChessNames[b.size] + " " + b.block.Index + ": new game (" + why + ")");
        }
        static void ChessSound() { try { UIManager.PlaySoundUIClick(); } catch (Exception) { } }

        // ---------------------------------------------------------------- aiming and playing
        static void ChessAim(EntityManager em, ChessBoard b, float3 eye, float3 fwd)
        {
            float S = ChessSide[b.size], s = S * ChessSquare, top = ChessThick[b.size] * 0.5f;
            Ecs.Pose(em, b.block, out var pos, out var rot); var inv = Ecs.Inv(rot);
            var o = Ecs.Rot(inv, Ecs.Sub(eye, pos)); var d = Ecs.Rot(inv, fwd);
            if (d.y > -1e-4f || o.y <= top) return;                               // looking away from the top, or from under it
            float t = (top - o.y) / d.y; if (t <= 0f || t > 3f + S) return;
            float x = o.x + d.x * t, z = o.z + d.z * t;
            int file = (int)Math.Floor(x / s + 4f), rank = (int)Math.Floor(z / s + 4f);
            if (file < 0 || file > 7 || rank < 0 || rank > 7) return;
            b.cursor = file + 8 * rank; b.aimT = t;
        }
        static void ChessClick(EntityManager em, ChessBoard b)
        {
            int q = b.cursor; if (q < 0) return; var g = b.game;
            if (b.state >= 2) return;                                             // over: only a new game
            if (ChessBotTurn(b)) return;                                          // the computer's move
            int p = g.sq[q]; bool mine = p != 0 && (p < 8) == g.white;
            if (b.selected >= 0 && q != b.selected)
            {
                foreach (var m in b.targets)
                    if (m.to == q)
                    {
                        // 0.43.0: on a client the move is the host's to make (it answers with the position)
                        if (!Multi.Authoritative(em)) { ModNet.SendChessMove(Ecs.Guid(em, b.block), b.selected, q); b.selected = -1; b.targets.Clear(); ChessSound(); return; }
                        ChessDo(em, b, b.selected, q, null);
                        return;
                    }
            }
            if (mine && q != b.selected)
            {
                b.selected = q; b.targets.Clear(); foreach (var m in g.Legal()) if (m.from == q) b.targets.Add(m);
                ChessSound(); return;
            }
            if (b.selected >= 0) { b.selected = -1; b.targets.Clear(); }
        }
        static string ChessSq(int q) => "" + (char)('a' + (q & 7)) + (char)('1' + (q >> 3));
        /// <summary>Makes a move on the machine that keeps the game (a click, a client, the MOVE port, the computer): the rules, the
        /// renderers, the store, the sound, the clients. False = not a legal move.</summary>
        static bool ChessDo(EntityManager em, ChessBoard b, int from, int to, string who)
        {
            if (from < 0 || from > 63 || to < 0 || to > 63 || b.state >= 2) return false;
            if (!b.game.Play(from, to, out var made)) return false;
            ChessMoved(b, made); b.lastFrom = made.from; b.lastTo = made.to; b.selected = -1; b.targets.Clear(); b.moves = Math.Min(1023, b.moves + 1);
            b.state = b.game.State(); b.tBot = 0f; ChessSave(em, b); ChessSound(); ChessTell(em, b);
            ModLog.Info(ChessNames[b.size] + " " + b.block.Index + ": " + ChessSq(made.from) + "-" + ChessSq(made.to) + (made.capture ? " takes" : "") + (made.promo ? " (queen)" : "") + (b.state == 1 ? " check" : b.state == 2 ? " CHECKMATE" : b.state == 3 ? " draw" : "") + (who != null ? " — " + who : ""));
            return true;
        }

        // ---------------------------------------------------------------- the computer (ChessBot.cs)
        public static int ChessBotMs = 1500;
        static readonly string[] BotNames = { "", "easy", "medium", "hard" };
        static bool ChessBotTurn(ChessBoard b) => b.botLevel > 0 && b.state < 2 && b.game.white == b.botWhite;
        /// <summary>Every half second, on every machine: who the computer is on this board (the Wrench's values; on the host the BOT input
        /// rules when something is connected to it).</summary>
        static void ChessCfg(EntityManager em, ChessBoard b)
        {
            int lv = b.botPort >= 0 ? b.botPort : (int)Math.Round(Knobs.StoredOr(em, b.block, "chbot", 0f));
            b.botLevel = Math.Max(0, Math.Min(3, lv)); b.botWhite = Knobs.StoredOr(em, b.block, "chbotw", 0f) >= 0.5f;
        }
        static void ChessBotStep(EntityManager em, ChessBoard b, float dt)
        {
            if (!ChessBotTurn(b)) { b.bot = null; b.tBot = 0f; return; }           // (a thought still running is left to end and dropped)
            if (b.bot == null)
            {
                b.tBot += dt; if (b.tBot < 0.7f) return;                           // the player's piece gets to its square first
                var copy = b.game.Copy(); int lv = b.botLevel, ms = ChessBotMs, seed = Environment.TickCount ^ (b.block.Index * 7919) ^ (b.moves * 104729);
                b.botFen = copy.ToFen();
                b.bot = System.Threading.Tasks.Task.Run(() => { bool ok = copy.BestMove(lv, ms, seed, out var m, out int d, out long n, out int sc); return (ok, m.from, m.to, d, n, sc); });
                return;
            }
            if (!b.bot.IsCompleted) return;
            var t = b.bot; b.bot = null; b.tBot = 0f;
            if (t.IsFaulted || t.IsCanceled) { WarnLimited("chess board " + b.block.Index + ": the computer's thought failed: " + (t.Exception?.InnerException?.Message ?? "cancelled")); b.tBot = -3f; return; }
            var r = t.Result;
            if (b.botFen != b.game.ToFen()) return;                                // a new game meanwhile: it thinks again
            if (!r.ok || !ChessDo(em, b, r.from, r.to, "the computer (" + BotNames[b.botLevel] + ": " + r.depth + " plies, " + r.nodes + " positions, " + (r.score / 100f).ToString("+0.00;-0.00", System.Globalization.CultureInfo.InvariantCulture) + ")"))
            { WarnLimited("chess board " + b.block.Index + ": the computer found no legal move in " + b.botFen); b.tBot = -3f; }
        }
        /// <summary>The renderers follow the move that was just made.</summary>
        static void ChessMoved(ChessBoard b, ChessGame.Move m)
        {
            bool w = !b.game.white;                                               // the side that moved
            int slot = b.slotAt[m.from]; b.slotAt[m.from] = -1;
            if (m.enPassant) b.slotAt[m.to + (w ? -8 : 8)] = -1;
            if (m.castleK) { b.slotAt[m.to - 1] = b.slotAt[m.to + 1]; b.slotAt[m.to + 1] = -1; }
            if (m.castleQ) { b.slotAt[m.to + 1] = b.slotAt[m.to - 2]; b.slotAt[m.to - 2] = -1; }
            if (m.promo)
            {
                var used = new bool[40]; for (int i = 0; i < 64; i++) if (b.slotAt[i] >= 0) used[b.slotAt[i]] = true;
                int queen = -1; for (int k = 0; k < 40; k++) if (!used[k] && k != slot && SlotKind(k) == 5 && SlotWhite(k) == w) { queen = k; break; }
                if (queen >= 0) { if (b.curOk && slot >= 0) b.cur[queen] = b.cur[slot]; slot = queen; }   // (none left: the pawn's renderer stays, and it moves as a queen)
            }
            b.slotAt[m.to] = slot;
        }
        static string ChessHintOf(ChessBoard b)
        {
            string key = Phone.ActionKey.ToString(), again = LocText("SC_Chess_HintNew", "hold [{0}]: new game").Replace("{0}", key);
            bool w = b.game.white;
            if (b.state == 2) return (w ? LocText("SC_Chess_MateBlack", "Checkmate — Black wins") : LocText("SC_Chess_MateWhite", "Checkmate — White wins")) + "     " + again;
            if (b.state == 3) return LocText("SC_Chess_Draw", "Draw") + "     " + again;
            string bot = b.botLevel > 0 ? LocText("SC_Chess_Bot", "Computer") + " (" + LocText("SC_Chess_Bot" + b.botLevel, BotNames[b.botLevel]) + ")" : null;
            string turn = (w ? LocText("SC_Chess_White", "White to move") : LocText("SC_Chess_Black", "Black to move")) + (b.state == 1 ? " — " + LocText("SC_Chess_Check", "check") : "");
            if (ChessBotTurn(b)) return turn + "     " + LocText("SC_Chess_BotThinks", "{0} is thinking…").Replace("{0}", bot) + "     " + again;
            return turn + "     " + (b.selected >= 0 ? LocText("SC_Chess_HintTo", "click: where it goes") : LocText("SC_Chess_HintPick", "click: pick a piece"))
                + (bot != null ? "     " + LocText("SC_Chess_Vs", "against {0}").Replace("{0}", bot) : "") + "     " + again;
        }

        // ---------------------------------------------------------------- ports (flight, the machine that owns the values)
        static void ChessPorts(EntityManager em, ChessBoard b, float dt)
        {
            var ps = Ecs.Ports(em, b.block); if (ps == null || ps.Length < 3) return;
            bool full = ps.Length >= 15;                                          // (a board of the first layout has RESET, TURN, STATE only)
            bool reset = Ecs.ReadInput(em, ps[0], out var v, out _, out _) && !float.IsNaN(v) && v >= 0.5f;
            if (reset && !b.resetWas && b.flightSeen) ChessNew(em, b, "RESET input");
            b.resetWas = reset;
            b.tRefused += dt;
            if (full)
            {
                // BOT: something connected rules over the Wrench
                int bp = -1; if (Ecs.ReadInput(em, ps[14], out var bv, out _, out _) && !float.IsNaN(bv)) bp = Math.Max(0, Math.Min(3, (int)Math.Round(bv)));
                if (bp != b.botPort) { b.botPort = bp; ChessCfg(em, b); }
                // MOVE: a rising signal makes the move the four coordinate inputs say, for the side to move (not the computer's)
                bool mv = Ecs.ReadInput(em, ps[13], out var mvv, out _, out _) && !float.IsNaN(mvv) && mvv >= 0.5f;
                if (mv && !b.moveWas && b.flightSeen)
                {
                    int C(int i) { return Ecs.ReadInput(em, ps[i], out var x, out _, out _) && !float.IsNaN(x) ? (int)Math.Round(x) : 0; }
                    int fc = C(9), fr = C(10), tc = C(11), tr = C(12);
                    bool inside = fc >= 1 && fc <= 8 && fr >= 1 && fr <= 8 && tc >= 1 && tc <= 8 && tr >= 1 && tr <= 8;
                    if (!inside || ChessBotTurn(b) || !ChessDo(em, b, (fc - 1) + 8 * (fr - 1), (tc - 1) + 8 * (tr - 1), "the MOVE input"))
                    {
                        b.tRefused = 0f;
                        if (DetailedLog) ModLog.Info(ChessNames[b.size] + " " + b.block.Index + ": MOVE input " + fc + "," + fr + " -> " + tc + "," + tr + " refused (" + (!inside ? "a coordinate is not 1..8" : ChessBotTurn(b) ? "it is the computer's move" : b.state >= 2 ? "the game is over" : "not a legal move") + ")");
                    }
                }
                b.moveWas = mv;
            }
            b.flightSeen = true;
            b.tOut += dt; bool force = b.tOut >= 0.5f; if (force) b.tOut = 0f;
            float turn = b.game.white ? 0f : 1f, st = b.state;
            if (force || turn != b.outTurn) { b.outTurn = turn; Ecs.WritePort(em, ps[1], turn); }
            if (force || st != b.outState) { b.outState = st; Ecs.WritePort(em, ps[2], st); }
            if (!full) return;
            for (int i = 0; i < 6; i++)
            {
                float o = i == 0 ? (b.lastFrom < 0 ? 0 : (b.lastFrom & 7) + 1) : i == 1 ? (b.lastFrom < 0 ? 0 : (b.lastFrom >> 3) + 1) : i == 2 ? (b.lastTo < 0 ? 0 : (b.lastTo & 7) + 1)
                    : i == 3 ? (b.lastTo < 0 ? 0 : (b.lastTo >> 3) + 1) : i == 4 ? b.moves : (b.tRefused < 0.5f ? 1f : 0f);
                if (force || o != b.outs[i]) { b.outs[i] = o; Ecs.WritePort(em, ps[3 + i], o); }
            }
        }

        // ---------------------------------------------------------------- drawing
        static readonly float4 ChessColCursor = new float4(0.85f, 0.85f, 0.85f, 1f), ChessColSel = new float4(1.7f, 1.3f, 0.15f, 1f), ChessColLast = new float4(0.25f, 0.65f, 1.7f, 1f),
            ChessColGo = new float4(0.25f, 1.5f, 0.35f, 1f), ChessColTake = new float4(1.7f, 0.25f, 0.2f, 1f);
        static void ChessDraw(EntityManager em, ChessBoard b, float dt)
        {
            float S = ChessSide[b.size], s = S * ChessSquare, y = ChessThick[b.size] * 0.5f - 0.002f;
            float3 At(int q) => new float3 { x = ((q & 7) - 3.5f) * s, y = y, z = ((q >> 3) - 3.5f) * s };
            // pieces: each one slides to its square; the ones off the board are shrunk to nothing where they were
            var want = b.want; for (int i = 0; i < 40; i++) want[i] = -1; for (int q = 0; q < 64; q++) if (b.slotAt[q] >= 0) want[b.slotAt[q]] = q;
            float k = 1f - (float)Math.Exp(-14f * dt);
            for (int i = 0; i < 40; i++)
            {
                bool on = want[i] >= 0; float sc = on ? 1f : ChessHidden; var tgt = on ? At(want[i]) : (b.curOk ? b.cur[i] : new float3 { x = (i >= 32 ? i - 31 : 0) * ChessHiddenDx, y = y });
                var now = b.curOk ? b.cur[i] : tgt;
                if (on && Ecs.Dist(now, tgt) > 1e-5f) now = Ecs.Dist(now, tgt) < 0.002f * S ? tgt : Ecs.Add(now, Ecs.Mul(Ecs.Sub(tgt, now), k));
                if (b.curOk && Ecs.Dist(now, b.cur[i]) < 1e-7f && sc == b.curScale[i]) continue;
                b.cur[i] = now; b.curScale[i] = sc; ChessPut(em, b.pieces[i], now, sc);
            }
            b.curOk = true;
            // the square marks: the one aimed at, the selected one (smaller, inside it), the last move's two (smaller still)
            for (int m = 0; m < 4; m++)
            {
                int q = m == 0 ? b.cursor : m == 1 ? b.selected : m == 2 ? b.lastFrom : b.lastTo;
                if (!b.markPainted[m]) b.markPainted[m] = Led.PaintColor(em, b.marks[m], m == 0 ? ChessColCursor : m == 1 ? ChessColSel : ChessColLast);
                if (q == b.markSq[m]) continue; b.markSq[m] = q;
                ChessPut(em, b.marks[m], q >= 0 ? At(q) : new float3 { x = (9 + m) * ChessHiddenDx, y = y }, q >= 0 ? (m == 0 ? 1f : m == 1 ? 0.84f : 0.7f) : ChessHidden);
            }
            // the dots: where the selected piece may go (a wide red one round a piece it would take)
            int sig = b.selected < 0 ? -1 : b.selected * 1000003 + b.targets.Count * 7919 + (b.game.white ? 1 : 0) + b.game.half * 31;
            if (sig != b.dotsSig)
            {
                b.dotsSig = sig;
                for (int i = 0; i < ChessDots; i++)
                {
                    bool on = b.selected >= 0 && i < b.targets.Count; bool take = on && b.targets[i].capture && !b.targets[i].enPassant;
                    ChessPut(em, b.dots[i], on ? At(b.targets[i].to) : new float3 { x = (13 + i) * ChessHiddenDx, y = y }, on ? (take ? 2.7f : 1f) : ChessHidden);
                    int paint = !on ? 0 : take ? 2 : 1;
                    if (on && paint != b.dotPaint[i] && Led.PaintColor(em, b.dots[i], take ? ChessColTake : ChessColGo)) b.dotPaint[i] = paint;
                    else if (on && paint != b.dotPaint[i]) b.dotsSig = -2;   // could not be coloured yet: again next frame
                }
            }
        }
    }
}
