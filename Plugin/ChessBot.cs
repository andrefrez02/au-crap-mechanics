using System;
using System.Collections.Generic;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre: "can you make an AI with 3 difficulties so I can play chess alone?"; 2Cent: "it would be nice if you could play
    /// with a bot"). A small alpha-beta search over the rules of ChessRules.cs, on a COPY of the game and on a thread of its own (nothing of
    /// the game's is touched there):
    ///  - what a position is worth: the pieces (pawn 100, knight 320, bishop 330, rook 500, queen 900) plus where each stands (tables), from
    ///    the side to move;
    ///  - the search: negamax with alpha-beta, captures first (the most valuable victim by the cheapest attacker), then a quiet search of the
    ///    captures only at the leaves, so it does not stop in the middle of an exchange; one more ply for a position in check;
    ///  - level 1 (easy): looks one move ahead and adds a lot of noise to what it sees (it hangs pieces, and takes what is hanging);
    ///    level 2 (medium): three plies and a little noise; level 3 (hard): deepens one ply at a time for as long as it is given (1.5 s),
    ///    no noise.</summary>
    internal sealed partial class ChessGame
    {
        const int Mate = 100000, Inf = 1000000;
        static readonly int[] Val = { 0, 100, 320, 330, 500, 900, 0 };
        // from White's side, a1 = index 0 (rank 1 first)
        static readonly int[] PstP = {
              0,  0,  0,  0,  0,  0,  0,  0,     5, 10, 10,-20,-20, 10, 10,  5,     5, -5,-10,  0,  0,-10, -5,  5,     0,  0,  0, 20, 20,  0,  0,  0,
              5,  5, 10, 25, 25, 10,  5,  5,    10, 10, 20, 30, 30, 20, 10, 10,    50, 50, 50, 50, 50, 50, 50, 50,     0,  0,  0,  0,  0,  0,  0,  0 };
        static readonly int[] PstN = {
            -50,-40,-30,-30,-30,-30,-40,-50,   -40,-20,  0,  5,  5,  0,-20,-40,   -30,  5, 10, 15, 15, 10,  5,-30,   -30,  0, 15, 20, 20, 15,  0,-30,
            -30,  5, 15, 20, 20, 15,  5,-30,   -30,  0, 10, 15, 15, 10,  0,-30,   -40,-20,  0,  0,  0,  0,-20,-40,   -50,-40,-30,-30,-30,-30,-40,-50 };
        static readonly int[] PstB = {
            -20,-10,-10,-10,-10,-10,-10,-20,   -10,  5,  0,  0,  0,  0,  5,-10,   -10, 10, 10, 10, 10, 10, 10,-10,   -10,  0, 10, 10, 10, 10,  0,-10,
            -10,  5,  5, 10, 10,  5,  5,-10,   -10,  0,  5, 10, 10,  5,  0,-10,   -10,  0,  0,  0,  0,  0,  0,-10,   -20,-10,-10,-10,-10,-10,-10,-20 };
        static readonly int[] PstR = {
              0,  0,  0,  5,  5,  0,  0,  0,    -5,  0,  0,  0,  0,  0,  0, -5,    -5,  0,  0,  0,  0,  0,  0, -5,    -5,  0,  0,  0,  0,  0,  0, -5,
             -5,  0,  0,  0,  0,  0,  0, -5,    -5,  0,  0,  0,  0,  0,  0, -5,     5, 10, 10, 10, 10, 10, 10,  5,     0,  0,  0,  0,  0,  0,  0,  0 };
        static readonly int[] PstQ = {
            -20,-10,-10, -5, -5,-10,-10,-20,   -10,  0,  5,  0,  0,  0,  0,-10,   -10,  5,  5,  5,  5,  5,  0,-10,     0,  0,  5,  5,  5,  5,  0, -5,
             -5,  0,  5,  5,  5,  5,  0, -5,   -10,  0,  5,  5,  5,  5,  0,-10,   -10,  0,  0,  0,  0,  0,  0,-10,   -20,-10,-10, -5, -5,-10,-10,-20 };
        static readonly int[] PstK = {
             20, 30, 10,  0,  0, 10, 30, 20,    20, 20,  0,  0,  0,  0, 20, 20,   -10,-20,-20,-20,-20,-20,-20,-10,   -20,-30,-30,-40,-40,-30,-30,-20,
            -30,-40,-40,-50,-50,-40,-40,-30,   -30,-40,-40,-50,-50,-40,-40,-30,   -30,-40,-40,-50,-50,-40,-40,-30,   -30,-40,-40,-50,-50,-40,-40,-30 };
        static readonly int[] PstKEnd = {
            -50,-30,-30,-30,-30,-30,-30,-50,   -30,-30,  0,  0,  0,  0,-30,-30,   -30,-10, 20, 30, 30, 20,-10,-30,   -30,-10, 30, 40, 40, 30,-10,-30,
            -30,-10, 30, 40, 40, 30,-10,-30,   -30,-10, 20, 30, 30, 20,-10,-30,   -30,-20,-10,  0,  0,-10,-20,-30,   -50,-40,-30,-20,-20,-30,-40,-50 };
        static readonly int[][] Pst = { null, PstP, PstN, PstB, PstR, PstQ, PstK };

        public ChessGame Copy()
        {
            var g = new ChessGame(); Array.Copy(sq, g.sq, 64); g.white = white; g.castle = castle; g.ep = ep; g.half = half; g.full = full; return g;
        }

        /// <summary>What the position is worth for the side to move, in hundredths of a pawn.</summary>
        int Eval()
        {
            int s = 0, heavy = 0;
            for (int i = 0; i < 64; i++) { int k = Kind(sq[i]); if (k == N || k == B || k == R || k == Q) heavy += Val[k]; }
            bool end = heavy <= 2600;                                              // few pieces left: the king goes to the middle
            for (int i = 0; i < 64; i++)
            {
                int p = sq[i]; if (p == 0) continue; int k = Kind(p); bool w = IsWhite(p);
                int at = w ? i : (i ^ 56);                                         // a black piece reads the table upside down
                int v = Val[k] + (k == K && end ? PstKEnd[at] : Pst[k][at]);
                s += w ? v : -v;
            }
            return white ? s : -s;
        }

        // ---- the search (all of it on this object: the copy the bot was given)
        long nodes, nodeStop; bool stop; System.Diagnostics.Stopwatch clock; long msStop;
        readonly List<Move>[] lists = new List<Move>[64];
        List<Move> ListAt(int ply) { var l = lists[ply] ?? (lists[ply] = new List<Move>(48)); l.Clear(); return l; }
        static int Order(Move m, sbyte[] sq) => m.capture ? 10000 + 10 * Val[Kind(m.taken)] - Val[Kind(sq[m.from])] : m.promo ? 9000 : m.castleK || m.castleQ ? 50 : 0;
        void Sort(List<Move> l)
        {
            // (a few dozen moves: an insertion sort by the order value, highest first)
            for (int i = 1; i < l.Count; i++)
            {
                var m = l[i]; int v = Order(m, sq), j = i - 1;
                while (j >= 0 && Order(l[j], sq) < v) { l[j + 1] = l[j]; j--; }
                l[j + 1] = m;
            }
        }
        bool Out()
        {
            if (stop) return true;
            if ((nodes & 1023) == 0 && ((nodeStop > 0 && nodes >= nodeStop) || (clock != null && clock.ElapsedMilliseconds >= msStop))) stop = true;
            return stop;
        }
        int Quiet(int a, int b, int ply)
        {
            nodes++; if (Out()) return 0;
            int stand = Eval(); if (stand >= b) return b; if (stand > a) a = stand;
            if (ply >= 60) return a;
            var l = ListAt(ply); Pseudo(l);
            for (int i = l.Count - 1; i >= 0; i--) if (!l[i].capture && !l[i].promo) l.RemoveAt(i);
            Sort(l);
            foreach (var m in l)
            {
                bool w = white; var u = Do(m);
                if (InCheck(w)) { Undoo(m, u); continue; }
                int v = -Quiet(-b, -a, ply + 1); Undoo(m, u);
                if (stop) return 0;
                if (v >= b) return b; if (v > a) a = v;
            }
            return a;
        }
        int Search(int depth, int a, int b, int ply)
        {
            nodes++; if (Out()) return 0;
            if (half >= 100) return 0;
            bool check = InCheck(white);
            if (check && ply < 40) depth++;                                        // out of a check first
            if (depth <= 0) return Quiet(a, b, ply);
            var l = ListAt(ply); Pseudo(l); Sort(l);
            int legal = 0;
            foreach (var m in l)
            {
                bool w = white; var u = Do(m);
                if (InCheck(w)) { Undoo(m, u); continue; }
                legal++;
                int v = -Search(depth - 1, -b, -a, ply + 1); Undoo(m, u);
                if (stop) return 0;
                if (v >= b) return b; if (v > a) a = v;
            }
            if (legal == 0) return check ? -Mate + ply : 0;                       // mated (sooner is worse) or stalemate
            return a;
        }

        /// <summary>The move the bot makes for the side to move (false: it has none). level 1 easy, 2 medium, 3 hard; ms = the time the hard
        /// level may take. depth / nodesOut say how far it looked (for the log).</summary>
        public bool BestMove(int level, int ms, int seed, out Move best, out int depthOut, out long nodesOut, out int scoreOut)
        {
            best = default; depthOut = 0; nodesOut = 0; scoreOut = 0;
            var root = Legal(); if (root.Count == 0) return false;
            var rnd = new Random(seed);
            int noise = level <= 1 ? 260 : level == 2 ? 30 : 4;
            int maxDepth = level <= 1 ? 1 : level == 2 ? 3 : 7;
            nodes = 0; stop = false; nodeStop = level >= 3 ? 0 : 400000; clock = System.Diagnostics.Stopwatch.StartNew(); msStop = level >= 3 ? Math.Max(200, ms) : 4000;
            Sort(root);
            var scores = new int[root.Count]; int bestI = 0;
            for (int depth = 1; depth <= maxDepth; depth++)
            {
                var now = new int[root.Count]; int a = -Inf; bool whole = true;
                for (int i = 0; i < root.Count; i++)
                {
                    var m = root[i]; var u = Do(m);
                    // every root move gets its own true score at the easy and medium levels (the noise picks among them); the hard level
                    // prunes with the best so far less 12: a move that fails low comes back as "best - 12" at most, under the noise of 4
                    int v = level >= 3 && a > -Inf ? -Search(depth - 1, -Inf, -(a - 12), 1) : -Search(depth - 1, -Inf, Inf, 1);
                    Undoo(m, u);
                    if (stop) { whole = false; break; }
                    now[i] = v; if (v > a) a = v;
                }
                if (!whole) break;                                                 // (out of time in the middle of a depth: the last whole one stands)
                Array.Copy(now, scores, root.Count); depthOut = depth;
                // the best first for the next depth
                int bi = 0; for (int i = 1; i < root.Count; i++) if (scores[i] > scores[bi]) bi = i;
                if (bi != 0) { var mb = root[bi]; int sb = scores[bi]; root.RemoveAt(bi); root.Insert(0, mb); for (int i = bi; i > 0; i--) scores[i] = scores[i - 1]; scores[0] = sb; }
                if (scores[0] >= Mate - 100) break;                                // a mate found: no need to look further
            }
            if (depthOut == 0) { for (int i = 0; i < root.Count; i++) scores[i] = 0; }   // (not even one ply in the time given: any legal move)
            // the pick: the best score once the level's noise is added (a mate in sight is never passed over, at any level above easy)
            int pick = -Inf;
            for (int i = 0; i < root.Count; i++)
            {
                int v = scores[i]; if (v < Mate - 100 || level <= 1) v += rnd.Next(-noise, noise + 1);
                if (v > pick) { pick = v; bestI = i; }
            }
            best = root[bestI]; nodesOut = nodes; scoreOut = scores[bestI];
            return true;
        }
    }
}
