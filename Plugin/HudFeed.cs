using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;

namespace CrapMechanics
{
    /// <summary>0.42.4 (Andre: "a 3rd overlay for the data of logic blocks, like distance; maybe we reuse the Crap Mechanics computer and
    /// everything we put in it goes to the overlay"). Read by 3P View 0.5.0+ (by reflection, like 3P reads the turret seat): while it asks
    /// (sets Wanted every frame), the Remote Computer whose channel name has the tag [3p view] (Andre: "instead of the closest, I name the
    /// computer [3p view], with the brackets, and the mod looks for that one"; any case; the closest one if several; in flight, with power) is turned into
    /// lines — every INPUT row ("name: value", the value the phone shows), and the OUTPUT rows too when ShowOutputs is on ("name: ON/OFF"
    /// or its x/y value). Host / solo only, like the computer's inputs. Ten times a second; nothing at all while nobody asks.</summary>
    public static class HudFeed
    {
        /// <summary>Set by 3P View every frame it wants the lines; cleared here after each look.</summary>
        public static bool Wanted;
        public static float Range = 3f;   // (not used since the [3p view] tag)
        public const string Tag = "[3p view]";
        public static bool ShowOutputs;
        /// <summary>The computer's channel name (or "Computer"), empty when there is nothing to show.</summary>
        public static string Title = "";
        public static string[] Lines = new string[0];
        /// <summary>Goes up every time Title/Lines change.</summary>
        public static int Version;

        static float t = 9f; static bool typesOk, typesFailed; static TypeIndex tiMine, tiPCD; static EntityQuery qMine;
        internal static void Step(EntityManager em, float dt)
        {
            if (!Wanted) { Clear(); return; }
            Wanted = false;
            t += dt; if (t < 0.1f) return; t = 0f;
            try
            {
                if (!RemoteComputer.Host || !Types(em)) { Clear(); return; }
                var pl = Ecs.QueryList(qMine); if (pl.Count == 0) { Clear(); return; }
                float3 me = Ecs.Position(em, pl[0]);
                RemoteComputer.Comp best = null; float bd = float.MaxValue;
                foreach (var c in RemoteComputer.All)
                {
                    if (c == null || !c.inFlight || !c.powered || !c.controlsOk || !Ecs.Alive(em, c.block)) continue;
                    if (c.chName == null || c.chName.IndexOf(Tag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    float3 d = c.pos - me; float dd = math.dot(d, d);
                    if (dd <= bd) { bd = dd; best = c; }
                }
                if (best == null) { Clear(); return; }
                RemoteComputer.RefreshInputs(em, best);
                var lines = new List<string>();
                foreach (var r in best.rows)
                {
                    if (r == null) continue;
                    string name = RemoteComputer.NameOf(best, r.n); if (string.IsNullOrEmpty(name)) name = "Row " + r.n;
                    if (r.input) lines.Add(name + ": " + (r.inFrom == 0 ? "-" : Num(r.inValue)));
                    else if (ShowOutputs) lines.Add(name + ": " + (r.valXY ? Num(r.Out(best.powered)) : r.on ? "ON" : "OFF"));
                }
                string title = RemoteComputer.NameOf(best, 0) ?? "";
                int ti = title.IndexOf(Tag, StringComparison.OrdinalIgnoreCase); if (ti >= 0) title = (title.Substring(0, ti) + title.Substring(ti + Tag.Length)).Trim();
                if (title.Length == 0) title = "Computer" + (best.mainCh > 0 ? " " + best.mainCh : "");
                Set(title, lines.ToArray());
            }
            catch (Exception ex) { Clear(); if (errors++ < 3) ModLog.Warn("HUD feed: " + ex.Message); }
        }
        static int errors;
        /// <summary>Like the game's labels (Andre: "100M instead of 1000000, 100k instead of 100000"): from 1000 up, 4 significant digits and
        /// K / M / G / T (155K, 1.235M); below that, at most 5 decimals; a value that rounds to 0 shows 0.</summary>
        internal static string Num(float v)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            if (float.IsNaN(v) || float.IsInfinity(v)) return v.ToString(ci);
            double a = Math.Abs((double)v);
            if (a < 0.000005) return "0";
            if (a < 1000.0) return ((double)v).ToString("0.#####", ci);
            string[] suf = { "K", "M", "G", "T", "P" }; int k = -1; double x = v;
            while (Math.Abs(x) >= 1000.0 && k < suf.Length - 1) { x /= 1000.0; k++; }
            double ax = Math.Abs(x);
            string f = ax >= 100.0 ? "0" : ax >= 10.0 ? "0.#" : ax >= 1.0 ? "0.##" : "0.###";
            string t = x.ToString(f, ci);
            if (t.TrimStart('-') == "1000" && k < suf.Length - 1) { x /= 1000.0; k++; t = x.ToString("0.##", ci); }   // 999.96K -> 1M
            return t + suf[k];
        }
        static bool Types(EntityManager em)
        {
            if (typesOk) return true; if (typesFailed) return false;
            try
            {
                tiMine = TypeManager.GetTypeIndex(Il2CppType.Of<MyPlayerController>()); tiPCD = TypeManager.GetTypeIndex(Il2CppType.Of<PlayerControllerData>());
                var a = new Il2CppStructArray<ComponentType>(2); a[0] = ComponentType.ReadOnly(tiMine); a[1] = ComponentType.ReadOnly(tiPCD);
                qMine = em.CreateEntityQuery(a); typesOk = true; return true;
            }
            catch (Exception ex) { typesFailed = true; ModLog.Warn("HUD feed: off (" + ex.Message + ")"); return false; }
        }
        public static void Forget() { typesOk = false; typesFailed = false; Clear(); }
        static void Clear() { if (Lines.Length == 0 && Title.Length == 0) return; Lines = new string[0]; Title = ""; Version++; }
        static void Set(string title, string[] lines)
        {
            bool same = title == Title && lines.Length == Lines.Length;
            if (same) for (int i = 0; i < lines.Length; i++) if (lines[i] != Lines[i]) { same = false; break; }
            if (same) return;
            Title = title; Lines = lines; Version++;
        }
    }
}
