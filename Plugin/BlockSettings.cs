using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;

namespace CrapMechanics
{
    /// <summary>0.39.0 — every setting of a block of the mod in one list, for the Wrench's panel (Andre: "a UI with each block's own
    /// settings ... the model only represents the block and its ports, and we can put as many settings as we want, and more in a hidden
    /// Advanced tab").
    ///
    /// Two kinds, read and written the same way by the panel:
    ///   CONTROLS — the knobs and switches on the model (the game's actionables, found by BelongingSC and Child like the rest of the mod).
    ///              The value IS the actionable's ActionableData._value.x, so everything the mod already does with it keeps working
    ///              unchanged: the hint text the mod writes on it (the panel shows that text as the row's label, so every block's own
    ///              wording and units come for free), knobs.txt by block id, the blueprint, Ship Share, the game's own sync of actionables.
    ///              Rows in the model's order (top to bottom, then left to right, then front to back) so a copy pastes onto the same knob.
    ///   STORED   — settings with no part on the model ("Advanced"), kept in knobs.txt as "{guid}|{suffix}" (Knobs.StoredValue /
    ///              StoreValue: the file Ship Share already carries). Host / solo only, like the rest of the mod's state.
    /// When every block has all its settings here, the knobs can leave the models (step c of Andre's plan) without touching anything
    /// that reads the values: only the CONTROLS rows will move to STORED rows with the same suffixes.</summary>
    internal static partial class BlockSettings
    {
        internal enum K { Slider, Toggle, Choice, Number, Typed }
        internal sealed class Entry
        {
            public string id, label, tip, suffix; public K kind; public bool advanced;
            public Entity act; public int steps;
            public float min, max = 1f, step, def = float.NaN; public string unit = ""; public string[] options;
            public float value; public bool readOnly; public Func<float, string> fmt;   // fmt (0.40.0): a stored knob's label from its value
            public int vk = -1; public Entity[] acts; public Func<float, string> valText;   // 0.41.0: a row of a game block (BlockSettingsVanilla)
            public bool Vanilla => vk >= 0;
            public bool debug, display; public int dbg; public Entity port; public string labelBase;   // 0.42.0: the Debug group (PortDebug)
            public string Text()
            {
                if (valText != null) return valText(value);
                if (kind == K.Typed) return Format(value, 8);
                if (kind == K.Choice && options != null) { int i = (int)Math.Round(value); return i >= 0 && i < options.Length ? options[i] : value.ToString("0"); }
                if (kind == K.Toggle) return value >= 0.5f ? T("SC_Wrench_On", "ON") : T("SC_Wrench_Off", "OFF");
                if (kind == K.Number) return (value > 0f && min < 0f ? "+" : "") + value.ToString(step >= 1f ? "0" : "0.0") + unit;
                if (fmt != null) return "";
                return (value * 100f).ToString("0") + "%";
            }
        }

        static TypeIndex tiData, tiHint, tiToggle, tiKnob, tiPrefabTag; static bool ok, failed;
        static EntityQuery qPrefabs;
        static bool Prepare(EntityManager em)
        {
            if (ok) return true; if (failed) return false;
            try
            {
                tiData = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableData>());
                tiHint = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableTargetDrawCustomUIValue>());
                tiToggle = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableToggle>());
                tiKnob = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableKnob>());
                tiPrefabTag = TypeManager.GetTypeIndex(Il2CppType.Of<Unity.Entities.Prefab>());
                var d = new EntityQueryDesc(); var all = new Il2CppStructArray<ComponentType>(2); all[0] = ComponentType.ReadOnly(Ecs.tiPrefab); all[1] = ComponentType.ReadOnly(tiPrefabTag);
                d.All = all; d.Options = EntityQueryOptions.IncludePrefab;
                var arr = new Il2CppReferenceArray<EntityQueryDesc>(1); arr[0] = d; qPrefabs = em.CreateEntityQuery(arr);
                ok = true; return true;
            }
            catch (Exception ex) { failed = true; ModLog.Warn("wrench: game types not found: " + ex.Message); return false; }
        }
        internal static string T(string key, string def)
        {
            try { var loc = Localization._cachedInstance; if (loc != null && loc._map != null && loc._map.ContainsKey(key)) return loc._map[key]; } catch (Exception) { }
            return def;
        }

        // ------------------------------------------------------------------ the mod's blocks (names, sizes) from the registration
        static readonly Dictionary<ulong, string> names = new Dictionary<ulong, string>();
        static readonly Dictionary<ulong, float3> sizes = new Dictionary<ulong, float3>();
        /// <summary>Plugin load: the registered components of the mod (name and size of each).</summary>
        public static void Connect(IReadOnlyList<EPC_SpaceshipComponent> regs)
        {
            try
            {
                if (regs == null) return;
                foreach (var e in regs)
                {
                    if (e == null) continue;
                    string n = e.name; ulong h = Ecs.HashPrefab(n); if (h == 0) continue;
                    names[h] = n;
                    try { var b = e._bounds; sizes[h] = new float3 { x = b.x, y = b.y, z = b.z }; } catch (Exception) { sizes[h] = new float3 { x = 0.5f, y = 0.5f, z = 0.5f }; }
                }
                ModLog.Info("wrench: " + names.Count + " blocks of the mod known");
            }
            catch (Exception ex) { ModLog.Warn("wrench: the mod's blocks could not be listed: " + ex.Message); }
        }
        public static bool Ours(ulong h) => names.ContainsKey(h);
        public static string NameOf(ulong h) => names.TryGetValue(h, out var n) ? n : vanilla.TryGetValue(h, out var v) ? v : null;
        public static string Base(string n) => n == null ? null : n.EndsWith(" M", StringComparison.Ordinal) ? n.Substring(0, n.Length - 2) : n;
        public static float3 SizeOf(ulong h) => sizes.TryGetValue(h, out var s) ? s : new float3 { x = 0.5f, y = 0.5f, z = 0.5f };
        public static string Title(string baseName) => T(baseName + "_Name", baseName);

        // ------------------------------------------------------------------ list
        /// <summary>Every setting of the block, CONTROLS first (model order), then the STORED ones of its kind.</summary>
        public static List<Entry> Of(EntityManager em, Entity block, bool withDebug = false)
        {
            var l = OfCore(em, block);
            if (withDebug && l != null && Signal.Launched)
            {
                bool host = true; try { host = Multi.Authoritative(em); } catch (Exception) { }
                if (host) try { PortDebug.Entries(em, block, l); } catch (Exception ex) { ModLog.Info("wrench: debug rows: " + ex.Message); }
            }
            return l;
        }
        static unsafe List<Entry> OfCore(EntityManager em, Entity block)
        {
            var list = new List<Entry>();
            if (!Prepare(em) || Ecs.IsNull(block) || !Ecs.Alive(em, block)) return list;
            ulong h = Ecs.Prefab(em, block); string bn = Base(NameOf(h)); if (bn == null || NoPanel(bn)) return list;
            bool host = Multi.Authoritative(em);
            if (vanilla.ContainsKey(h)) return VanillaOf(em, block, bn, host);   // 0.41.0
            Ecs.Pose(em, block, out var bp, out var br); var bi = Ecs.Inv(br);
            var seen = new HashSet<long>(); var acts = new List<(Entity e, float3 l)>();
            // 0.42.6 (2Cent: "copying settings from one bearing to a mirrored one, the maximum and minimum angles are pasted incorrectly"): the
            // rows are matched by their place in this list, and a mirrored block has its knobs left-right swapped, so MAX landed on MIN (the same
            // on the Gyroscope, the Reaction Wheel and the Pilot Seat). Mirrored blocks are read in the normal one's order now. Not the Remote
            // Computer: its mirrored version keeps its rows' left-to-right order.
            bool flipX = NameOf(h).EndsWith(" M", StringComparison.Ordinal) && bn != "SC_RemoteComputer";
            void Add(Entity f)
            {
                if (Ecs.IsNull(f) || !Ecs.Alive(em, f) || !Ecs.HasC(em, f, tiData) || !seen.Add(Ecs.K(f))) return;
                float3 l; try { l = Ecs.Rot(bi, Ecs.Sub(Ecs.Position(em, f), bp)); } catch (Exception) { l = new float3(); }
                if (flipX) l.x = -l.x;
                acts.Add((f, l));
            }
            try { foreach (var f in BeaconIcon.ActionablesOf(em, block)) Add(f); } catch (Exception) { }
            try { foreach (var f in Ecs.Children(em, block)) Add(f); } catch (Exception) { }
            acts.Sort((a, b) =>
            {
                int c = -Math.Round(a.l.y, 2).CompareTo(Math.Round(b.l.y, 2)); if (c != 0) return c;
                c = Math.Round(a.l.x, 2).CompareTo(Math.Round(b.l.x, 2)); if (c != 0) return c;
                return Math.Round(a.l.z, 2).CompareTo(Math.Round(b.l.z, 2));
            });
            int ik = 0;
            bool hasMin = false, hasSpd = false, hasSpr = false, hasSw = false, hasIn = false; int armKnobs = 0;
            bool bearingKind = IsBearing(bn);
            foreach (var (f, l) in acts)
            {
                if (!bearingKind) break;
                try
                {
                    if (Ecs.HasC(em, f, tiToggle)) { if (Knobs.IsSideSwitch(em, block, f)) hasIn = true; else hasSw = true; continue; }
                    int role = Knobs.Role(em, block, f);
                    if (role == 1) hasMin = true; else if (role == 2) hasSpd = true; else if (role == 3) armKnobs++; else if (role == 4) hasSpr = true;
                }
                catch (Exception) { }
            }
            foreach (var (f, l) in acts)
            {
                var en = new Entry { act = f, id = "c" + ik++, readOnly = !host && Signal.Launched };
                en.kind = Ecs.HasC(em, f, tiToggle) ? K.Toggle : K.Slider;
                var d = (byte*)Ecs.RO(em, f, tiData);
                en.value = d == null ? 0f : *(float*)d; en.steps = d == null ? 0 : *(int*)(d + 32);
                string hint = Hint(em, f);
                if (hint.Length == 0) { ik--; continue; }   // 0.39.2: no text of the mod on it = not a setting of the mod (the game's own knob of a copied block)
                en.label = hint;
                en.tip = "";
                list.Add(en);
            }
            // 0.40.0: the knobs and switches that left the model (Wrench) — same keys as the knobs had, so nothing saved is lost
            var gone = new List<Entry>();
            if (bearingKind)
            {
                bool mini = bn.StartsWith("SC_Mini", StringComparison.Ordinal), spin = bn.Contains("Gyro");
                if (!hasMin) gone.Add(Gone("min", 0.125f, v => Knobs.WrenchText("min", spin, v, 0f)));
                if (!hasSpd) gone.Add(Gone("spd", 0f, v => Knobs.WrenchText("spd", spin, v, 0f)));
                if (!hasSpr && !mini) gone.Add(Gone("spr", 0f, v => Knobs.WrenchText("spr", spin, v, 0f)));
                if (!hasSw) { var e = Gone("sw", 1f, v => Knobs.WrenchText("sw", spin, v, 0f)); e.kind = K.Toggle; gone.Add(e); }
                if (!hasIn) { var e = Gone("inp", 0f, v => Knobs.WrenchText("inp", spin, v, 0f)); e.kind = K.Toggle; gone.Add(e); }
                string abn = ArmBase(bn);   // 0.42.4: the "with Slip Ring" ones count as their Arm Bearing
                if ((abn == "SC_BearingArm" || abn == "SC_BearingArm3") && armKnobs == 0)
                {
                    bool three = abn == "SC_BearingArm3"; float lim = three ? JointSystem.Arm3MaxDeg : 90f;
                    string kMax = three ? "SC_BearingArm3_KnobArmMax" : "SC_BearingArm_KnobArmMax", kMin = three ? "SC_BearingArm3_KnobArmMin" : "SC_BearingArm_KnobArmMin";
                    string dMax = three ? "Lean forward max: +{0}°" : "Arm max: +{0}°", dMin = three ? "Lean back max: -{0}°" : "Arm min: -{0}°";
                    gone.Add(Gone("armmax", 0.5f, v => T(kMax, dMax).Replace("{0}", Math.Round(lim * v).ToString())));
                    gone.Add(Gone("armmin", 0.5f, v => T(kMin, dMin).Replace("{0}", Math.Round(lim * v).ToString())));
                    if (three)
                    {
                        gone.Add(Gone("arm2max", 0.5f, v => T("SC_BearingArm3_KnobArm2Max", "Lean right max: +{0}°").Replace("{0}", Math.Round(lim * v).ToString())));
                        gone.Add(Gone("arm2min", 0.5f, v => T("SC_BearingArm3_KnobArm2Min", "Lean left max: -{0}°").Replace("{0}", Math.Round(lim * v).ToString())));
                    }
                }
            }
            if (bn == "SC_CircuitChip" && acts.Count <= 2)
                for (int i = 2; i <= 8; i++) { int ii = i; gone.Add(Gone(Chip.SuffixOf(i), Chip.DefaultOf(i), v => Chip.WrenchText(ii, v))); }
            foreach (var g in gone) { g.readOnly = !host && Signal.Launched; g.value = Knobs.StoredOr(em, block, g.suffix, g.def); g.label = g.fmt(g.value); list.Add(g); }
            foreach (var s in Stored(bn)) { s.readOnly = !host; s.value = Knobs.StoredValue(em, block, s.suffix, out var v) ? v : s.def; list.Add(s); }
            return list;
        }

        /// <summary>0.42.4: the Arm Bearings with Slip Ring as their Arm Bearing (same settings, same texts).</summary>
        internal static string ArmBase(string bn) => bn == "SC_BearingArmRing" ? "SC_BearingArm" : bn == "SC_BearingArm3Ring" ? "SC_BearingArm3" : bn;
        /// <summary>The settings kept only in knobs.txt, by block kind.</summary>
        static List<Entry> Stored(string bn)
        {
            var l = new List<Entry>();
            bool bearing = bn.StartsWith("SC_Bearing", StringComparison.Ordinal) || bn.StartsWith("SC_MiniBearing", StringComparison.Ordinal) || bn == "SC_BearingRing";
            if (bearing)
                l.Add(new Entry { id = "spinlock", suffix = "spinlock", kind = K.Choice, advanced = true, def = 0f, options = new[] { T("SC_Wrench_Free", "Free"), T("SC_Wrench_Locked", "Locked"), T("SC_Wrench_Rigid", "Rigid") },
                                  label = T("SC_Wrench_SpinLock", "Head with no signal"),
                                  tip = T("SC_Wrench_SpinLockTip2", "Free: with nothing on its inputs the head turns freely (as always). Locked: the servo holds it at 0, like a constant 0 on the input (a heavy load can make it give a little). Rigid: it is fixed where it is, as if welded, with no servo at all. A signal always wins.") });
            if (bearing)
            {
                bool arm3B = ArmBase(bn) == "SC_BearingArm3", armB = arm3B || ArmBase(bn) == "SC_BearingArm";
                string stTip = T("SC_Wrench_StartTip3", "Off: the usual servo. At launch: the head turns to this angle (from its own zero, + = the MAX side; kept within the servo's MAX / MIN) and holds it until the first signal that is not 0; from then on it is a normal servo, from its usual zero. Always (0 = this angle): a signal of 0, or none, holds the head at this angle for the whole flight; +1 still goes to MAX and -1 to MIN.");
                l.Add(new Entry { id = "starton", suffix = "starton", kind = K.Choice, advanced = true, def = 0f, options = new[] { T("SC_Wrench_StartOff", "Off"), T("SC_Wrench_StartLaunch", "At launch"), T("SC_Wrench_StartAlways", "Always") }, label = T("SC_Wrench_StartOn", "Start angle"), tip = stTip });   // 0.42.6: + Always
                l.Add(new Entry { id = "startdeg", suffix = "startdeg", kind = K.Number, advanced = true, def = 0f, min = -360f, max = 360f, step = 1f, unit = "°", label = armB ? T("SC_Wrench_StartTurn", "Start angle: turn") : T("SC_Wrench_StartDeg", "Start angle value"), tip = stTip });
                if (armB)   // 0.42.6: one number per axis
                {
                    float lim = arm3B ? JointSystem.Arm3MaxDeg : 90f; string lnTip = T("SC_Wrench_StartLeanTip", "Where the stem leans with the Start angle on (limited by the MAX / MIN knobs of this lean). At launch: until this input's first signal that is not 0. Always: 0, or no signal, is this angle; +1 still goes to MAX and -1 to MIN. A lean set to Free or Locked ignores it.");
                    l.Add(new Entry { id = "arm1start", suffix = "arm1start", kind = K.Number, advanced = true, def = 0f, min = -lim, max = lim, step = 1f, unit = "°", label = arm3B ? T("SC_Wrench_StartLean1", "Start angle: forward/back") : T("SC_Wrench_StartLean", "Start angle: lean"), tip = lnTip });
                    if (arm3B) l.Add(new Entry { id = "arm2start", suffix = "arm2start", kind = K.Number, advanced = true, def = 0f, min = -lim, max = lim, step = 1f, unit = "°", label = T("SC_Wrench_StartLean2", "Start angle: sideways"), tip = lnTip });
                }
            }
            if (bn == "SC_PilotSeat")
            {
                // 0.42.6: angle / speed per mouse axis
                var pm = new[] { T("SC_Wrench_PilotSwitch", "Switch"), T("SC_Wrench_PilotAngle", "Angle"), T("SC_Wrench_PilotSpeed", "Speed") };
                string ptip = T("SC_Wrench_PilotTip", "What this mouse axis sends. Switch: whatever the switch on the seat says, for both axes. Angle: the output stays where the mouse left it. Speed: the output follows how fast the mouse moves and goes back to 0 when it stops.");
                l.Add(new Entry { id = "yawmode", suffix = "yawmode", kind = K.Choice, def = 0f, options = pm, tip = ptip, label = T("SC_Wrench_PilotYaw", "Mouse left/right (yaw)") });
                l.Add(new Entry { id = "pitchmode", suffix = "pitchmode", kind = K.Choice, def = 0f, options = pm, tip = ptip, label = T("SC_Wrench_PilotPitch", "Mouse up/down (pitch)") });
            }
            if (bn == "SC_CircuitChip")
            {
                // 0.40.0: the chip's collision box (ChipCollision.cs)
                string ctip = T("SC_Wrench_ColTip", "What of the chip other things bump into: the whole block, one MicroFrame cell in the middle of its bottom, a box of the size below standing on its bottom, or nothing (it pushes nothing). Counts from the next launch.");
                l.Add(new Entry { id = "colmode", suffix = "colmode", kind = K.Choice, advanced = true, def = 0f, tip = ctip, label = T("SC_Wrench_ColMode", "Collision"),
                                  options = new[] { T("SC_Wrench_ColBlock", "Block"), T("SC_Wrench_ColMicro", "MicroFrame"), T("SC_Wrench_ColCustom", "Custom"), T("SC_Wrench_ColNone", "None") } });
                string stip = T("SC_Wrench_ColSizeTip", "Size of the Custom collision box, in metres (it stands on the chip's bottom face, centred). Counts from the next launch.");
                l.Add(new Entry { id = "colx", suffix = "colx", kind = K.Number, advanced = true, def = 0.5f, min = 0.05f, max = 4f, step = 0.05f, unit = " m", tip = stip, label = T("SC_Wrench_ColX", "Custom width (X)") });
                l.Add(new Entry { id = "coly", suffix = "coly", kind = K.Number, advanced = true, def = 0.5f, min = 0.05f, max = 4f, step = 0.05f, unit = " m", tip = stip, label = T("SC_Wrench_ColY", "Custom height (Y)") });
                l.Add(new Entry { id = "colz", suffix = "colz", kind = K.Number, advanced = true, def = 0.5f, min = 0.05f, max = 4f, step = 0.05f, unit = " m", tip = stip, label = T("SC_Wrench_ColZ", "Custom depth (Z)") });
            }
            bool arm = ArmBase(bn) == "SC_BearingArm", arm3 = ArmBase(bn) == "SC_BearingArm3";
            if (arm || arm3)
            {
                var modes = new[] { T("SC_Wrench_ModeAuto", "Auto"), T("SC_Wrench_ModeServo", "Servo"), T("SC_Wrench_Free", "Free"), T("SC_Wrench_Locked", "Locked") };
                string modeTip = T("SC_Wrench_ArmModeTip", "Auto: a signal moves the stem like a servo, no signal lets it swing free between the MAX and MIN knobs (gravity, loads, the SPRING knob pulls it back). Servo: no signal holds it at 0. Free: always free (the input is ignored). Locked: rigid at the lock angle.");
                float lim = arm3 ? JointSystem.Arm3MaxDeg : 90f;
                l.Add(new Entry { id = "arm1mode", suffix = "arm1mode", kind = K.Choice, advanced = true, def = 0f, options = modes, tip = modeTip,
                                  label = arm3 ? T("SC_Wrench_Arm3Mode1", "Forward/back lean") : T("SC_Wrench_ArmMode", "Stem lean") });
                l.Add(new Entry { id = "arm1lock", suffix = "arm1lock", kind = K.Number, advanced = true, def = 0f, min = -lim, max = lim, step = 1f, unit = "°",
                                  label = arm3 ? T("SC_Wrench_Arm3Lock1", "Forward/back lock angle") : T("SC_Wrench_ArmLock", "Stem lock angle"),
                                  tip = T("SC_Wrench_ArmLockTip", "Where a Locked lean holds (limited by the MAX / MIN knobs). + = forward.") });
                if (arm3)
                {
                    l.Add(new Entry { id = "arm2mode", suffix = "arm2mode", kind = K.Choice, advanced = true, def = 0f, options = modes, tip = modeTip, label = T("SC_Wrench_Arm3Mode2", "Sideways lean") });
                    l.Add(new Entry { id = "arm2lock", suffix = "arm2lock", kind = K.Number, advanced = true, def = 0f, min = -lim, max = lim, step = 1f, unit = "°",
                                      label = T("SC_Wrench_Arm3Lock2", "Sideways lock angle"), tip = T("SC_Wrench_Arm3LockTip", "Where a Locked sideways lean holds. + = right.") });
                }
            }
            return l;
        }

        static bool IsBearing(string bn) => bn.StartsWith("SC_Bearing", StringComparison.Ordinal) || bn.StartsWith("SC_MiniBearing", StringComparison.Ordinal) || bn.StartsWith("SC_GyroBearing", StringComparison.Ordinal) || bn.StartsWith("SC_MiniGyroBearing", StringComparison.Ordinal);
        static Entry Gone(string suffix, float def, Func<float, string> fmt) => new Entry { id = "g_" + suffix, suffix = suffix, kind = K.Slider, def = def, fmt = fmt, tip = "" };
        /// <summary>Blocks whose only actionable is their own handle (the phone, the Wrench): no settings.</summary>
        static bool NoPanel(string bn) => bn == "SC_PhoneDock" || bn == "SC_WrenchRack";
        static unsafe string Hint(EntityManager em, Entity f)
        {
            try
            {
                if (!Ecs.HasC(em, f, tiHint)) return "";
                var p = (byte*)Ecs.RO(em, f, tiHint); if (p == null) return "";
                int n = *(ushort*)p; if (n <= 0 || n > 61) return "";
                var b = new byte[n]; for (int i = 0; i < n; i++) b[i] = p[2 + i];
                return System.Text.Encoding.UTF8.GetString(b);
            }
            catch (Exception) { return ""; }
        }

        // ------------------------------------------------------------------ write
        public static unsafe void Set(EntityManager em, Entity block, Entry en, float v)
        {
            if (en.readOnly || en.display) return;
            if (en.kind == K.Toggle) v = v >= 0.5f ? 1f : 0f;
            else if (en.kind == K.Choice) v = Math.Max(0, Math.Min((en.options?.Length ?? 1) - 1, (int)Math.Round(v)));
            else if (en.kind == K.Typed) { if (float.IsNaN(v) || float.IsInfinity(v)) return; }
            else if (en.kind == K.Number) { v = Math.Max(en.min, Math.Min(en.max, v)); if (en.step > 0f) v = (float)Math.Round(v / en.step) * en.step; }
            else { v = Math.Max(0f, Math.Min(1f, v)); if (en.steps > 0) v = (float)Math.Round(v * en.steps) / en.steps; }
            en.value = v;
            if (en.dbg > 0) { PortDebug.Write(em, en, v); return; }
            if (en.Vanilla) { VWrite(em, en, v); return; }
            if (en.suffix != null) { Knobs.StoreValue(em, block, en.suffix, v); if (en.suffix.StartsWith("col", StringComparison.Ordinal)) ChipCollision.Changed(); return; }
            if (Ecs.IsNull(en.act) || !Ecs.Alive(em, en.act) || !Ecs.HasC(em, en.act, tiData)) return;
            var d = (float*)em.GetComponentDataRawRW(en.act, tiData); if (d != null) d[0] = v;
        }
        /// <summary>The latest hint (label) and value of each row (the mod rewrites hints as values change).</summary>
        public static unsafe void Refresh(EntityManager em, Entity block, List<Entry> list)
        {
            if (!Prepare(em)) return;
            foreach (var en in list)
            {
                try
                {
                    if (en.suffix != null) { if (en.fmt != null) en.label = en.fmt(en.value); continue; }
                    if (en.dbg > 0) { PortDebug.Refresh(em, en); continue; }
                    if (en.Vanilla) { en.value = VRead(em, en, Entity.Null); continue; }
                    if (Ecs.IsNull(en.act) || !Ecs.Alive(em, en.act) || !Ecs.HasC(em, en.act, tiData)) continue;
                    var d = (float*)Ecs.RO(em, en.act, tiData); if (d != null) en.value = d[0];
                    string h = Hint(em, en.act); if (h.Length > 0) en.label = h;
                }
                catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------ defaults (the prefab's own actionables)
        /// <summary>The value each CONTROL has on a new block (its prefab's actionable at the same place); NaN where it can't be found.</summary>
        public static unsafe void FillDefaults(EntityManager em, Entity block, List<Entry> list)
        {
            try
            {
                if (!Prepare(em)) return;
                ulong h = Ecs.Prefab(em, block); Entity pre = Entity.Null;
                foreach (var e in Ecs.QueryList(qPrefabs)) { if (Ecs.Prefab(em, e) == h) { pre = e; break; } }
                if (Ecs.IsNull(pre)) return;
                if (vanilla.ContainsKey(h)) { VanillaDefaults(em, pre, Base(NameOf(h)), list); return; }
                Ecs.Pose(em, block, out var bp, out var br); var bi = Ecs.Inv(br);
                var kids = new List<(float3 l, float v)>();
                foreach (var f in Ecs.Children(em, pre))
                {
                    if (!Ecs.HasC(em, f, tiData) || !Ecs.HasC(em, f, Ecs.tiLT)) continue;
                    var d = (float*)Ecs.RO(em, f, tiData); if (d == null) continue;
                    kids.Add((Ecs.LT(em, f).Position, d[0]));
                }
                foreach (var en in list)
                {
                    if (en.suffix != null || Ecs.IsNull(en.act)) continue;
                    var l = Ecs.Rot(bi, Ecs.Sub(Ecs.Position(em, en.act), bp));
                    float best = 0.02f; float v = float.NaN;
                    foreach (var k in kids) { float dd = Ecs.Len(Ecs.Sub(k.l, l)); if (dd < best) { best = dd; v = k.v; } }
                    en.def = v;
                }
            }
            catch (Exception ex) { ModLog.Info("wrench: the defaults could not be read (" + ex.Message + ")"); }
        }

        // ------------------------------------------------------------------ copy / paste
        public static Dictionary<string, float> Copy(List<Entry> list) { var d = new Dictionary<string, float>(); foreach (var e in list) if (e.dbg == 0) d[e.id] = e.value; return d; }
        public static int Paste(EntityManager em, Entity block, List<Entry> list, Dictionary<string, float> src)
        {
            int n = 0; if (src == null) return 0;
            foreach (var e in list) if (e.dbg == 0 && src.TryGetValue(e.id, out var v) && !e.readOnly) { Set(em, block, e, v); n++; }
            return n;
        }
    }
}
