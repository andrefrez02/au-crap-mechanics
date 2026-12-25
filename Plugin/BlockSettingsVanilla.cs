using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;
using Unity.Mathematics;

namespace CrapMechanics
{
    /// <summary>0.41.0 — the Wrench on the GAME's own logic / math / electronics blocks (Andre: "make the wrench work on the vanilla
    /// logic/math/electronics blocks").
    ///
    /// Which blocks: every block of the game's catalogue (BlockIndex) on the Math or Electronics inventory tab that has at least one
    /// control the panel understands. Nothing of the mod runs on them: the panel only reads and writes the game's own controls, exactly
    /// what the player's hand would change, so the game keeps doing everything else (its systems read the same values every tick, its
    /// blueprint saves them, its network sends them):
    ///   switch (ActionableToggle)  — ON / OFF (Memory / Accumulator: Level / Edge; Data Hub: one choice for its five radio buttons);
    ///   knob   (ActionableKnob)    — a knob with N positions (_roundingIntervals) is a choice of N; the value written is the centre of the
    ///                                position, (k + 0.5) / N, as the game's own RoundValueToInterval does, so GetValueInterval reads k back;
    ///                                a free knob is 0..100 %;
    ///   lever  (ActionableLever, one axis only; joysticks are left alone — they spring back);
    ///   number label (ActionableLabelAsFloat: Constant, Simple Threshold, Remapper ...) — typed in the panel; written like the game's own
    ///                                confirm does: the float, the label's 16 characters (the game's own formatter when it can be called),
    ///                                and the 3D text buffer. The game sends a typed label to the others with a network event the mod
    ///                                does not build, so in multiplayer the number labels are read only (typed on the block instead).
    /// Names of the rows: known blocks get their own words (Condition: the operator; Delay: ticks; Round: floor / round / ceil ...), the
    /// others "Switch 1", "Knob 1" ... in the model's order.</summary>
    internal static partial class BlockSettings
    {
        static readonly Dictionary<ulong, string> vanilla = new Dictionary<ulong, string>();
        static readonly HashSet<ulong> frictionOnly = new HashSet<ulong>();   // 0.43.0: the game's other blocks (frames, glass ...): the Wrench's Friction row and nothing else
        static TypeIndex tiLabelF, tiLabelS, tiLabel, tiLever, tiText, tiRemap, tiHub, tiConst, tiThresh; static bool vOk, vFailed;
        public static int VanillaCount => vanilla.Count;

        /// <summary>BlockIndex read the catalogue: remember the game's blocks of the Math and Electronics tabs (and their mirrored twins).</summary>
        public static void AddVanilla(string prefab, string tabs, float3 size)
        {
            if (string.IsNullOrEmpty(prefab) || tabs == null) return;
            bool thr = Thrusters.PerBlock.ContainsKey(prefab);   // 0.43.0
            bool only = !thr && tabs.IndexOf("Math", StringComparison.Ordinal) < 0 && tabs.IndexOf("Electronics", StringComparison.Ordinal) < 0 && tabs.IndexOf("Logic", StringComparison.Ordinal) < 0;
            if (prefab.StartsWith("SC_Joystick", StringComparison.Ordinal)) only = true;
            if (only && (prefab.IndexOf("Cable", StringComparison.Ordinal) >= 0 || prefab.IndexOf("Pipe", StringComparison.Ordinal) >= 0)) return;
            foreach (var n in new[] { prefab, prefab + " M" })
            {
                ulong h = Ecs.HashPrefab(n); if (h == 0 || names.ContainsKey(h) || vanilla.ContainsKey(h)) continue;
                vanilla[h] = n; sizes[h] = size; if (only) frictionOnly.Add(h);
            }
        }
        public static bool IsVanilla(ulong h) => vanilla.ContainsKey(h);
        /// <summary>A block the Wrench works on: the mod's or one of the game's logic / electronics blocks.</summary>
        public static bool Wrenchable(ulong h) => names.ContainsKey(h) || vanilla.ContainsKey(h);

        static bool PrepareVanilla()
        {
            if (vOk) return true; if (vFailed) return false;
            try
            {
                tiLabelF = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableLabelAsFloat>());
                tiLabelS = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableLabelString>());
                tiLabel = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableLabel>());
                tiLever = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableLever>());
                tiText = TypeManager.GetTypeIndex(Il2CppType.Of<CRPText3DString>());
                tiRemap = TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeRemapper>());
                tiHub = TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeDataHub>());
                tiConst = TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeConstant>());
                tiThresh = TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeSimpleThreshold>());
                vOk = true; return true;
            }
            catch (Exception ex) { vFailed = true; ModLog.Warn("wrench: the game's label types were not found, its blocks are off for the Wrench: " + ex.Message); return false; }
        }

        // ------------------------------------------------------------------ the rows of a game block
        enum VK { Toggle, Knob, Lever, Label, Hub }
        static readonly string[] CondOps = { "=  (equal)", "≠  (not equal)", "<  (less)", "≤  (less or equal)", ">  (greater)", "≥  (greater or equal)" };
        static readonly int[] DiffTicks = { 1, 2, 3, 4, 5, 6, 10, 12, 15, 20, 30, 60 };

        static unsafe List<Entry> VanillaOf(EntityManager em, Entity block, string bn, bool host)
        {
            var list = new List<Entry>();
            if (!PrepareVanilla()) return list;
            bool networked = false; try { networked = Multi.Networked(em); } catch (Exception) { }
            bool ro = !host && Signal.Launched;
            Ecs.Pose(em, block, out var bp, out var br); var bi = Ecs.Inv(br);
            var seen = new HashSet<long>(); var acts = new List<(Entity e, float3 l)>();
            void Add(Entity f)
            {
                if (Ecs.IsNull(f) || !Ecs.Alive(em, f) || !seen.Add(Ecs.K(f))) return;
                if (!Ecs.HasC(em, f, tiData) && !Ecs.HasC(em, f, tiLabelF)) return;
                float3 l; try { l = Ecs.Rot(bi, Ecs.Sub(Ecs.Position(em, f), bp)); } catch (Exception) { l = new float3(); }
                acts.Add((f, l));
            }
            // the labels a block's own component points at (they can sit deeper than one level under the block)
            var named = new Dictionary<long, string>();
            void Ref(TypeIndex ti, int off, string key, string def)
            {
                if (!Ecs.HasC(em, block, ti)) return;
                var p = (byte*)Ecs.RO(em, block, ti); if (p == null) return;
                var e = *(Entity*)(p + off); if (Ecs.IsNull(e)) return;
                named[Ecs.K(e)] = T(key, def); Add(e);
            }
            ThrusterRows(em, block, bn, host, list);   // 0.43.0
            Entity[] hub = null;
            try
            {
                Ref(tiConst, 0, "SC_Wrench_V_Value", "Value");
                Ref(tiThresh, 0, "SC_Wrench_V_Threshold", "Threshold (output 1 when the input ≥ this)");
                Ref(tiRemap, 0, "SC_Wrench_V_InFrom", "Input from"); Ref(tiRemap, 8, "SC_Wrench_V_InTo", "Input to");
                Ref(tiRemap, 16, "SC_Wrench_V_OutFrom", "Output from"); Ref(tiRemap, 24, "SC_Wrench_V_OutTo", "Output to");
                if (Ecs.HasC(em, block, tiHub))
                {
                    var p = (byte*)Ecs.RO(em, block, tiHub);
                    if (p != null) { hub = new Entity[5]; for (int i = 0; i < 5; i++) { hub[i] = *(Entity*)(p + 8 * i); if (!Ecs.IsNull(hub[i])) seen.Add(Ecs.K(hub[i])); } }
                }
            }
            catch (Exception) { }
            try { foreach (var f in BeaconIcon.ActionablesOf(em, block)) Add(f); } catch (Exception) { }
            try { foreach (var f in Ecs.Children(em, block)) Add(f); } catch (Exception) { }
            acts.Sort((a, b) =>
            {
                int c = -Math.Round(a.l.y, 2).CompareTo(Math.Round(b.l.y, 2)); if (c != 0) return c;
                c = Math.Round(a.l.x, 2).CompareTo(Math.Round(b.l.x, 2)); if (c != 0) return c;
                return Math.Round(a.l.z, 2).CompareTo(Math.Round(b.l.z, 2));
            });
            if (hub != null)
            {
                var opts = new string[5]; for (int i = 0; i < 5; i++) opts[i] = T("SC_Wrench_V_HubInput", "Input {0}").Replace("{0}", (i + 1).ToString());
                var en = new Entry { id = "vhub", kind = K.Choice, options = opts, vk = (int)VK.Hub, acts = hub, readOnly = ro, label = T("SC_Wrench_V_HubChannel", "Input sent to the output"), tip = "" };
                en.value = VRead(em, en, Entity.Null); list.Add(en);
            }
            int nT = 0, nK = 0, nL = 0, nN = 0;
            foreach (var (f, l) in acts)
            {
                var en = new Entry { act = f, readOnly = ro, tip = "" };
                bool label = Ecs.HasC(em, f, tiLabelF);
                if (label)
                {
                    en.vk = (int)VK.Label; en.kind = K.Typed; nN++; en.id = "vn" + nN;
                    en.label = named.TryGetValue(Ecs.K(f), out var nm) ? nm : T("SC_Wrench_V_Number", "Number {0}").Replace("{0}", nN.ToString());
                    en.tip = T("SC_Wrench_V_LabelTip", "Click it, type the number (K, M and B work, like on the block) and press Enter.");
                    if (networked) { en.readOnly = true; en.tip = T("SC_Wrench_V_LabelNet", "In multiplayer the numbers are typed on the block itself (the game sends them to the others)."); }
                }
                else if (Ecs.HasC(em, f, tiToggle))
                {
                    nT++; en.vk = (int)VK.Toggle; en.kind = K.Toggle; en.id = "vt" + nT;
                    en.label = T("SC_Wrench_V_Switch", "Switch {0}").Replace("{0}", nT.ToString());
                    if (bn == "SC_Memory" || bn == "SC_Accumulator")
                    {
                        en.kind = K.Choice; en.options = new[] { T("SC_Wrench_V_Level", "Level (follows SET while it is on)"), T("SC_Wrench_V_Edge", "Edge (once, when SET turns on)") };
                        en.label = T("SC_Wrench_V_Mode", "Mode");
                    }
                }
                else if (Ecs.HasC(em, f, tiKnob))
                {
                    nK++; en.vk = (int)VK.Knob; en.id = "vk" + nK;
                    var d = (byte*)Ecs.RO(em, f, tiData); int n = d == null ? 0 : *(int*)(d + 32); en.steps = n;
                    en.label = T("SC_Wrench_V_Knob", "Knob {0}").Replace("{0}", nK.ToString());
                    if (n > 0)
                    {
                        if (bn == "SC_Condition" && n == 6) { en.kind = K.Choice; en.options = CondOps; en.label = T("SC_Wrench_V_Operator", "Comparison"); }
                        else if (bn == "SC_Round" && n == 3) { en.kind = K.Choice; en.options = new[] { T("SC_Wrench_V_Floor", "Down (floor)"), T("SC_Wrench_V_Nearest", "Nearest"), T("SC_Wrench_V_Ceil", "Up (ceiling)") }; en.label = T("SC_Wrench_V_Rounding", "Rounding"); }
                        else if (bn == "SC_Differentiator" && n == DiffTicks.Length) { en.kind = K.Choice; en.options = new string[n]; for (int i = 0; i < n; i++) en.options[i] = Ticks(DiffTicks[i]); en.label = T("SC_Wrench_V_Sample", "Sample every"); }
                        else if (n <= 8) { en.kind = K.Choice; en.options = new string[n]; for (int i = 0; i < n; i++) en.options[i] = (i + 1).ToString() + " / " + n; }
                        else
                        {
                            en.kind = K.Number; en.min = 0f; en.max = n - 1; en.step = 1f;
                            if (bn == "SC_Delay") { en.label = T("SC_Wrench_V_Delay", "Delay"); en.valText = v => Ticks((int)Math.Round(v)); }
                            else if (bn == "SC_Initializer") { en.label = T("SC_Wrench_V_Start", "Output 0 for the first"); en.valText = v => Ticks((int)Math.Round(v)); }
                            else en.valText = v => ((int)Math.Round(v) + 1).ToString() + " / " + n;
                        }
                    }
                    else en.kind = K.Slider;
                }
                else if (Ecs.HasC(em, f, tiLever))
                {
                    var lv = (byte*)Ecs.RO(em, f, tiLever); int axes = 0; if (lv != null) for (int i = 0; i < 3; i++) if (lv[148 + i] != 0) axes++;
                    if (axes != 1) continue;
                    nL++; en.vk = (int)VK.Lever; en.id = "vl" + nL;
                    var d = (byte*)Ecs.RO(em, f, tiData); int n = d == null ? 0 : *(int*)(d + 32); en.steps = n;
                    en.label = bn == "SC_WirelessTransmitter" ? T("SC_Wrench_V_Channel", "Channel") : T("SC_Wrench_V_Lever", "Lever {0}").Replace("{0}", nL.ToString());
                    if (n > 1) { en.kind = K.Number; en.min = 0f; en.max = n - 1; en.step = 1f; en.valText = v => ((int)Math.Round(v)).ToString(); }
                    else en.kind = K.Slider;
                }
                else continue;
                en.value = VRead(em, en, f);
                list.Add(en);
            }
            return list;
        }
        /// <summary>0.43.0: a thruster, fan or RCS block of [Thrusters]: its force.</summary>
        static void ThrusterRows(EntityManager em, Entity block, string bn, bool host, List<Entry> list)
        {
            if (Thrusters.PerBlock.TryGetValue(bn, out var cfT))
            {
                // 0.43.0: the force of this one / of every one of its type / of all of them
                Entry F(string id, string label, string tip) => new Entry { id = id, kind = K.Typed, min = Thrusters.Min, max = Thrusters.Max, step = 0.1f, def = 1f, readOnly = !host, label = label, tip = tip, valText = v => "x" + v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) };
                var own = F("thr1", T("SC_Wrench_ThrOne", "Force: this one"), T("SC_Wrench_ThrOneTip", "Multiplies the force of this block only (click and type, or the wheel: 0.1 a step, Shift 1, Ctrl 0.01). 1 = the game's own force. It multiplies the two below. Saved with the blueprint.")); own.suffix = "thrust"; own.value = Knobs.StoredOr(em, block, "thrust", 1f); list.Add(own);
                var ty = F("thr2", T("SC_Wrench_ThrType", "Force: every {0}").Replace("{0}", Title(bn)), T("SC_Wrench_ThrTypeTip", "Multiplies the force of every block of this type, on every ship ([Thrusters] in the mod's settings: the same value).")); ty.cfgF = cfT; ty.value = CrapMechanicsPlugin.V(cfT); list.Add(ty);
                var al = F("thr3", T("SC_Wrench_ThrAll", "Force: every thruster"), T("SC_Wrench_ThrAllTip", "Multiplies the force of every thruster, fan and RCS block ([Thrusters] force_multiplier: the same value).")); al.cfgF = CrapMechanicsPlugin.ThrusterForce; al.value = CrapMechanicsPlugin.V(CrapMechanicsPlugin.ThrusterForce); list.Add(al);
                list.Add(new Entry { id = "thr4", kind = K.Toggle, advanced = true, readOnly = !host, cfgB = CrapMechanicsPlugin.ThrusterJoints, value = CrapMechanicsPlugin.V(CrapMechanicsPlugin.ThrusterJoints) ? 1f : 0f, label = T("SC_Wrench_ThrJoints", "Stronger joints with more force"), tip = T("SC_Wrench_ThrJointsTip", "While a thruster has a multiplier above 1, the joints between blocks hold that much more too ([Thrusters] reinforce_joints: the same value).") });
            }
        }
        static string Ticks(int t) => T("SC_Wrench_V_Ticks", "{0} tick(s) ({1} s)").Replace("{0}", t.ToString()).Replace("{1}", (t / 60f).ToString(t % 6 == 0 ? "0.0" : "0.00"));

        /// <summary>The row's value, in the row's own units (a choice / numbered knob = the position index; a label = its number).</summary>
        static unsafe float VRead(EntityManager em, Entry en, Entity f)
        {
            try
            {
                if (en.vk == (int)VK.Hub)
                {
                    for (int i = 0; i < 5; i++) { var t = en.acts[i]; if (Ecs.HasC(em, t, tiData)) { var d = (float*)Ecs.RO(em, t, tiData); if (d != null && d[0] >= 0.5f) return i; } }
                    return 4f;
                }
                if (Ecs.IsNull(f)) f = en.act;
                if (en.vk == (int)VK.Label) { if (!Ecs.HasC(em, f, tiLabelF)) return 0f; var p = (float*)Ecs.RO(em, f, tiLabelF); return p == null ? 0f : p[0]; }
                if (!Ecs.HasC(em, f, tiData)) return 0f;
                var dd = (float*)Ecs.RO(em, f, tiData); if (dd == null) return 0f;
                float raw = dd[0];
                if (en.kind == K.Toggle) return raw >= 0.5f ? 1f : 0f;
                if (en.vk == (int)VK.Toggle) return raw >= 0.5f ? 1f : 0f;   // Memory / Accumulator choice
                if (en.steps > 0 && (en.kind == K.Choice || en.kind == K.Number)) return Math.Max(0, Math.Min(en.steps - 1, (int)(raw * en.steps)));
                return Math.Max(0f, Math.Min(1f, raw));
            }
            catch (Exception) { return 0f; }
        }

        /// <summary>Writes a game block's row (value already clamped by Set).</summary>
        static unsafe void VWrite(EntityManager em, Entry en, float v)
        {
            if (en.vk == (int)VK.Hub)
            {
                int k = (int)Math.Round(v);
                for (int i = 0; i < 5; i++) { var t = en.acts[i]; if (!Ecs.Alive(em, t) || !Ecs.HasC(em, t, tiData)) continue; var d = (float*)em.GetComponentDataRawRW(t, tiData); if (d != null) d[0] = i == k ? 1f : 0f; }
                return;
            }
            var f = en.act; if (Ecs.IsNull(f) || !Ecs.Alive(em, f)) return;
            if (en.vk == (int)VK.Label) { WriteLabel(em, f, v); return; }
            if (!Ecs.HasC(em, f, tiData)) return;
            float raw = v;
            if (en.steps > 0 && (en.kind == K.Choice || en.kind == K.Number)) raw = (Math.Max(0, Math.Min(en.steps - 1, (int)Math.Round(v))) + 0.5f) / en.steps;
            else if (en.vk == (int)VK.Toggle) raw = v >= 0.5f ? 1f : 0f;
            var dd = (float*)em.GetComponentDataRawRW(f, tiData); if (dd != null) dd[0] = raw;
            Pose(em, en, f);
        }
        static bool tickKnobFailed, tickLeverFailed, tickToggleFailed;
        /// <summary>The model follows the new value (the game poses knobs and levers only when a hand turns them).</summary>
        static void Pose(EntityManager em, Entry en, Entity f)
        {
            try
            {
                if (en.vk == (int)VK.Knob && !tickKnobFailed) ActionableKnob.Tick(em, f);
                else if (en.vk == (int)VK.Lever && !tickLeverFailed) ActionableLever.Tick(em, f);
                else if (en.vk == (int)VK.Toggle && !tickToggleFailed) ActionableToggle.Tick(em, f);
            }
            catch (Exception ex)
            {
                if (en.vk == (int)VK.Knob) tickKnobFailed = true; else if (en.vk == (int)VK.Lever) tickLeverFailed = true; else tickToggleFailed = true;
                ModLog.Info("wrench: the game's pose of a " + (VK)en.vk + " could not be called (" + ex.Message + ") — its model moves when the hand touches it");
            }
        }

        static bool fmtFailed;
        /// <summary>Like the game's confirm of a typed label: the float, the label's 16 characters, the 3D text.</summary>
        static unsafe void WriteLabel(EntityManager em, Entity f, float v)
        {
            if (!Ecs.HasC(em, f, tiLabelF)) return;
            var p = (byte*)em.GetComponentDataRawRW(f, tiLabelF); if (p == null) return;
            *(float*)p = v; int digits = *(int*)(p + 4);
            string s = null;
            if (!fmtFailed)
            {
                try
                {
                    var ls = digits == 4 ? ActionableLabelString.FromFloatTo4Digit(v, true) : ActionableLabelString.FromFloatTo8Digit(v, true);
                    var raw = (ushort*)&ls; var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < 16 && raw[i] != 0; i++) sb.Append((char)raw[i]);
                    s = sb.ToString();
                }
                catch (Exception ex) { fmtFailed = true; ModLog.Info("wrench: the game's number formatter could not be called (" + ex.Message + "), the mod writes the label itself"); }
            }
            if (s == null) s = Format(v, digits == 4 ? 4 : 8);
            if (Ecs.HasC(em, f, tiLabelS))
            {
                var q = (ushort*)em.GetComponentDataRawRW(f, tiLabelS);
                if (q != null) for (int i = 0; i < 16; i++) q[i] = i < s.Length ? s[i] : (ushort)0;
            }
            try
            {
                if (!Ecs.HasC(em, f, tiLabel)) return;
                var lab = (byte*)Ecs.RO(em, f, tiLabel); if (lab == null) return;
                var te = *(Entity*)lab; if (!Ecs.Alive(em, te) || !Ecs.HasC(em, te, tiText)) return;
                var h = Couplers.Header(em, te, tiText); if (h == null) return;
                if (h->Capacity < s.Length)
                {
                    Unity.Entities.BufferHeader.EnsureCapacity((Unity.Entities.BufferHeader*)h, s.Length, 2, 4, Unity.Entities.BufferHeader.TrashMode.RetainOldData, false, 0);
                    if (h->Capacity < s.Length) return;
                }
                var c = (char*)Couplers.Elems(h);
                for (int i = 0; i < s.Length; i++) c[i] = s[i];
                h->Length = s.Length;
            }
            catch (Exception ex) { ModLog.Info("wrench: the label's 3D text was not refreshed (" + ex.Message + ")"); }
        }
        /// <summary>The number in at most `max` characters (fallback of the game's own formatter): K / M / B like the game reads them back.</summary>
        internal static string Format(float v, int max)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            double a = Math.Abs(v); string suf = ""; double x = v;
            if (a >= 1e9) { x = v / 1e9; suf = "B"; } else if (a >= 1e6 && max <= 8) { x = v / 1e6; suf = "M"; } else if (a >= 1e4 && max <= 4) { x = v / 1e3; suf = "K"; }
            for (int dec = 4; dec >= 0; dec--)
            {
                string s = x.ToString("0." + new string('#', dec), ci) + suf;
                if (s.Length <= max) return s;
            }
            return x.ToString("0", ci) + suf;
        }
        /// <summary>What the player typed, as the game reads a label (digits, one '.' or ',', a leading '-', K / M / B).</summary>
        internal static bool Parse(string s, out float v)
        {
            v = 0f; if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim().Replace(',', '.'); double mul = 1;
            char last = char.ToUpperInvariant(s[s.Length - 1]);
            if (last == 'K') mul = 1e3; else if (last == 'M') mul = 1e6; else if (last == 'B') mul = 1e9;
            if (mul != 1) s = s.Substring(0, s.Length - 1);
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return false;
            d *= mul; if (double.IsNaN(d) || double.IsInfinity(d)) return false;
            v = (float)Math.Max(-1e20, Math.Min(1e20, d)); return true;
        }

        /// <summary>A game block's defaults: the same rows read on its prefab.</summary>
        static void VanillaDefaults(EntityManager em, Entity pre, string bn, List<Entry> list)
        {
            List<Entry> d; try { d = VanillaOf(em, pre, bn, true); } catch (Exception) { return; }
            var byId = new Dictionary<string, float>(); foreach (var e in d) byId[e.id] = e.value;
            foreach (var en in list) if (en.dbg == 0 && en.suffix == null) en.def = byId.TryGetValue(en.id, out var v) ? v : en.value;
        }
    }
}
