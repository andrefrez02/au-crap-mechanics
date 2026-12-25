using System;
using System.Collections.Generic;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre: "add a chess board ... with rules"): the rules of chess, nothing of the game in it (so it is tested on its own:
    /// the move counts from the start position are the known ones — 20, 400, 8902, 197281 — and the usual test positions).
    /// Squares: file + 8 * rank, a1 = 0, h8 = 63. Pieces: 0 empty, 1..6 white pawn, knight, bishop, rook, queen, king; 9..14 the black ones.
    /// A pawn that reaches the last rank becomes a queen.</summary>
    internal sealed partial class ChessGame
    {
        public const int P = 1, N = 2, B = 3, R = 4, Q = 5, K = 6, Black = 8;
        public readonly sbyte[] sq = new sbyte[64];
        public bool white = true; public int castle = 15, ep = -1, half, full = 1;   // castle: 1 white king side, 2 white queen side, 4 black king side, 8 black queen side
        public struct Move { public int from, to; public bool capture, enPassant, castleK, castleQ, promo, two; public int taken; }

        public ChessGame() { Reset(); }
        public void Reset() { FromFen("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1"); }
        static bool IsWhite(int p) => p != 0 && p < Black;
        static int Kind(int p) => p & 7;

        public string ToFen()
        {
            var sb = new System.Text.StringBuilder(80);
            for (int r = 7; r >= 0; r--)
            {
                int run = 0;
                for (int f = 0; f < 8; f++)
                {
                    int p = sq[f + 8 * r];
                    if (p == 0) { run++; continue; }
                    if (run > 0) { sb.Append(run); run = 0; }
                    char c = " pnbrqk"[Kind(p)]; sb.Append(IsWhite(p) ? char.ToUpperInvariant(c) : c);
                }
                if (run > 0) sb.Append(run);
                if (r > 0) sb.Append('/');
            }
            sb.Append(white ? " w " : " b ");
            if (castle == 0) sb.Append('-'); else { if ((castle & 1) != 0) sb.Append('K'); if ((castle & 2) != 0) sb.Append('Q'); if ((castle & 4) != 0) sb.Append('k'); if ((castle & 8) != 0) sb.Append('q'); }
            sb.Append(' ');
            if (ep < 0) sb.Append('-'); else sb.Append((char)('a' + (ep & 7))).Append((char)('1' + (ep >> 3)));
            sb.Append(' ').Append(half).Append(' ').Append(full);
            return sb.ToString();
        }

        /// <summary>False (and the start position) when the text is not a position with one king a side.</summary>
        public bool FromFen(string fen)
        {
            try
            {
                var t = (fen ?? "").Trim().Split(' '); if (t.Length < 4) throw new FormatException();
                var b = new sbyte[64]; int r = 7, f = 0, wk = 0, bk = 0;
                foreach (char c in t[0])
                {
                    if (c == '/') { if (f != 8) throw new FormatException(); r--; f = 0; continue; }
                    if (c >= '1' && c <= '8') { f += c - '0'; continue; }
                    int k = "pnbrqk".IndexOf(char.ToLowerInvariant(c)); if (k < 0 || f > 7 || r < 0) throw new FormatException();
                    bool w = char.IsUpper(c); b[f + 8 * r] = (sbyte)(k + 1 + (w ? 0 : Black)); f++;
                    if (k == 5) { if (w) wk++; else bk++; }
                }
                if (r != 0 || f != 8 || wk != 1 || bk != 1) throw new FormatException();
                Array.Copy(b, sq, 64);
                white = t[1] == "w"; castle = 0;
                foreach (char c in t[2]) castle |= c == 'K' ? 1 : c == 'Q' ? 2 : c == 'k' ? 4 : c == 'q' ? 8 : 0;
                ep = t[3].Length == 2 && t[3][0] >= 'a' && t[3][0] <= 'h' && (t[3][1] == '3' || t[3][1] == '6') ? (t[3][0] - 'a') + 8 * (t[3][1] - '1') : -1;
                half = t.Length > 4 && int.TryParse(t[4], out int h) ? h : 0; full = t.Length > 5 && int.TryParse(t[5], out int fm) ? fm : 1;
                return true;
            }
            catch (Exception) { if (fen != "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1") Reset(); return false; }
        }

        static readonly int[] KnightDf = { 1, 2, 2, 1, -1, -2, -2, -1 }, KnightDr = { 2, 1, -1, -2, -2, -1, 1, 2 };
        static readonly int[] DirF = { 1, -1, 0, 0, 1, 1, -1, -1 }, DirR = { 0, 0, 1, -1, 1, -1, 1, -1 };   // 0..3 rook lines, 4..7 bishop lines

        /// <summary>Is this square attacked by the given side?</summary>
        public bool Attacked(int s, bool byWhite)
        {
            int f = s & 7, r = s >> 3, own = byWhite ? 0 : Black;
            int pr = r + (byWhite ? -1 : 1);   // a pawn of that side stands one rank behind the square it attacks
            if (pr >= 0 && pr < 8) { if (f > 0 && sq[f - 1 + 8 * pr] == own + P) return true; if (f < 7 && sq[f + 1 + 8 * pr] == own + P) return true; }
            for (int i = 0; i < 8; i++)
            {
                int nf = f + KnightDf[i], nr = r + KnightDr[i];
                if (nf >= 0 && nf < 8 && nr >= 0 && nr < 8 && sq[nf + 8 * nr] == own + N) return true;
                int kf = f + DirF[i], kr = r + DirR[i];
                if (kf >= 0 && kf < 8 && kr >= 0 && kr < 8 && sq[kf + 8 * kr] == own + K) return true;
            }
            for (int d = 0; d < 8; d++)
            {
                int cf = f + DirF[d], cr = r + DirR[d];
                while (cf >= 0 && cf < 8 && cr >= 0 && cr < 8)
                {
                    int p = sq[cf + 8 * cr];
                    if (p != 0) { if (p == own + Q || p == own + (d < 4 ? R : B)) return true; break; }
                    cf += DirF[d]; cr += DirR[d];
                }
            }
            return false;
        }
        public int KingOf(bool w) { int k = (w ? 0 : Black) + K; for (int i = 0; i < 64; i++) if (sq[i] == k) return i; return -1; }
        public bool InCheck(bool w) { int k = KingOf(w); return k >= 0 && Attacked(k, !w); }

        void Pseudo(List<Move> l)
        {
            int own = white ? 0 : Black;
            for (int s = 0; s < 64; s++)
            {
                int p = sq[s]; if (p == 0 || IsWhite(p) != white) continue;
                int f = s & 7, r = s >> 3, k = Kind(p);
                if (k == P)
                {
                    int dr = white ? 1 : -1, nr = r + dr; if (nr < 0 || nr > 7) continue;
                    bool last = nr == (white ? 7 : 0);
                    if (sq[f + 8 * nr] == 0)
                    {
                        l.Add(new Move { from = s, to = f + 8 * nr, promo = last });
                        if (r == (white ? 1 : 6) && sq[f + 8 * (r + 2 * dr)] == 0) l.Add(new Move { from = s, to = f + 8 * (r + 2 * dr), two = true });
                    }
                    for (int df = -1; df <= 1; df += 2)
                    {
                        int nf = f + df; if (nf < 0 || nf > 7) continue; int t = nf + 8 * nr, q = sq[t];
                        if (q != 0 && IsWhite(q) != white) l.Add(new Move { from = s, to = t, capture = true, taken = q, promo = last });
                        else if (q == 0 && t == ep) l.Add(new Move { from = s, to = t, capture = true, enPassant = true, taken = (white ? Black : 0) + P });
                    }
                    continue;
                }
                if (k == N || k == K)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        int nf = f + (k == N ? KnightDf[i] : DirF[i]), nr = r + (k == N ? KnightDr[i] : DirR[i]);
                        if (nf < 0 || nf > 7 || nr < 0 || nr > 7) continue; int t = nf + 8 * nr, q = sq[t];
                        if (q == 0) l.Add(new Move { from = s, to = t }); else if (IsWhite(q) != white) l.Add(new Move { from = s, to = t, capture = true, taken = q });
                    }
                    if (k == K)
                    {
                        int home = white ? 4 : 60;
                        if (s == home && !Attacked(home, !white))
                        {
                            if ((castle & (white ? 1 : 4)) != 0 && sq[home + 1] == 0 && sq[home + 2] == 0 && sq[home + 3] == own + R && !Attacked(home + 1, !white) && !Attacked(home + 2, !white))
                                l.Add(new Move { from = s, to = home + 2, castleK = true });
                            if ((castle & (white ? 2 : 8)) != 0 && sq[home - 1] == 0 && sq[home - 2] == 0 && sq[home - 3] == 0 && sq[home - 4] == own + R && !Attacked(home - 1, !white) && !Attacked(home - 2, !white))
                                l.Add(new Move { from = s, to = home - 2, castleQ = true });
                        }
                    }
                    continue;
                }
                int d0 = k == B ? 4 : 0, d1 = k == R ? 4 : 8;
                for (int d = d0; d < d1; d++)
                {
                    int cf = f + DirF[d], cr = r + DirR[d];
                    while (cf >= 0 && cf < 8 && cr >= 0 && cr < 8)
                    {
                        int t = cf + 8 * cr, q = sq[t];
                        if (q == 0) l.Add(new Move { from = s, to = t });
                        else { if (IsWhite(q) != white) l.Add(new Move { from = s, to = t, capture = true, taken = q }); break; }
                        cf += DirF[d]; cr += DirR[d];
                    }
                }
            }
        }

        struct Undo { public int castle, ep, half, full; public sbyte moved; }
        Undo Do(Move m)
        {
            var u = new Undo { castle = castle, ep = ep, half = half, full = full, moved = sq[m.from] };
            int p = sq[m.from], own = white ? 0 : Black;
            sq[m.from] = 0; sq[m.to] = (sbyte)(m.promo ? own + Q : p);
            if (m.enPassant) sq[m.to + (white ? -8 : 8)] = 0;
            if (m.castleK) { sq[m.to + 1] = 0; sq[m.to - 1] = (sbyte)(own + R); }
            if (m.castleQ) { sq[m.to - 2] = 0; sq[m.to + 1] = (sbyte)(own + R); }
            ep = m.two ? (m.from + m.to) / 2 : -1;
            if (Kind(p) == K) castle &= white ? ~3 : ~12;
            if (m.from == 0 || m.to == 0) castle &= ~2; if (m.from == 7 || m.to == 7) castle &= ~1;
            if (m.from == 56 || m.to == 56) castle &= ~8; if (m.from == 63 || m.to == 63) castle &= ~4;
            half = Kind(p) == P || m.capture ? 0 : half + 1; if (!white) full++;
            white = !white;
            return u;
        }
        void Undoo(Move m, Undo u)
        {
            white = !white; int own = white ? 0 : Black;
            sq[m.from] = u.moved; sq[m.to] = (sbyte)(m.capture && !m.enPassant ? m.taken : 0);
            if (m.enPassant) sq[m.to + (white ? -8 : 8)] = (sbyte)m.taken;
            if (m.castleK) { sq[m.to - 1] = 0; sq[m.to + 1] = (sbyte)(own + R); }
            if (m.castleQ) { sq[m.to + 1] = 0; sq[m.to - 2] = (sbyte)(own + R); }
            castle = u.castle; ep = u.ep; half = u.half; full = u.full;
        }

        /// <summary>Every move the side to move may make (its king is not left in check).</summary>
        public List<Move> Legal()
        {
            var all = new List<Move>(48); Pseudo(all); var ok = new List<Move>(all.Count);
            foreach (var m in all) { bool w = white; var u = Do(m); if (!InCheck(w)) ok.Add(m); Undoo(m, u); }
            return ok;
        }
        /// <summary>Makes the move from one square to another, if it is legal.</summary>
        public bool Play(int from, int to, out Move made)
        {
            foreach (var m in Legal()) if (m.from == from && m.to == to) { Do(m); made = m; return true; }
            made = default; return false;
        }
        /// <summary>0 playing, 1 check, 2 checkmate, 3 draw (stalemate, 50 moves, or only kings and at most one minor piece left).</summary>
        public int State()
        {
            bool check = InCheck(white);
            if (Legal().Count == 0) return check ? 2 : 3;
            if (half >= 100) return 3;
            int minor = 0; bool other = false;
            for (int i = 0; i < 64; i++) { int k = Kind(sq[i]); if (k == N || k == B) minor++; else if (k != 0 && k != K) other = true; }
            if (!other && minor <= 1) return 3;
            return check ? 1 : 0;
        }
        public long Perft(int depth)
        {
            if (depth == 0) return 1; long n = 0;
            foreach (var m in Legal()) { var u = Do(m); n += Perft(depth - 1); Undoo(m, u); }
            return n;
        }
    }
}
