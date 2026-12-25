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
            public BepInEx.Configuration.ConfigEntry<float> cfgF; public BepInEx.Configuration.ConfigEntry<bool> cfgB;   // 0.43.0: a row that IS a setting of the mod's cfg (thrusters: every block of the type)
            public bool Cfg => cfgF != null || cfgB != null;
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
            if (frictionOnly.Contains(h)) { FrictionRow(em, block, bn, host, list, false); return list; }   // 0.43.0: a block of the game with nothing else to set
            if (vanilla.ContainsKey(h)) { var vl = VanillaOf(em, block, bn, host); FrictionRow(em, block, bn, host, vl, true); return vl; }   // 0.41.0
            ThrusterRows(em, block, bn, host, list);   // 0.43.0: the Mini Electric Thruster is a block of the mod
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
                if (!hasSpr) gone.Add(Gone("spr", 0f, v => Knobs.WrenchText("spr", spin, v, 0f)));   // 0.43.0 (Andre: "the mini bearing has no spring"): the Minis too — the joint always could, only this line was missing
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
            foreach (var s in Stored(bn, em, block)) { s.readOnly = !host; if (s.suffix != null) s.value = Knobs.StoredValue(em, block, s.suffix, out var v) ? v : s.def; list.Add(s); }
            FrictionRow(em, block, bn, host, list, !bn.StartsWith("SC_Wheel", StringComparison.Ordinal));   // 0.43.0
            return list;
        }

        /// <summary>0.42.4: the Arm Bearings with Slip Ring as their Arm Bearing (same settings, same texts).</summary>
        internal static string ArmBase(string bn) => bn == "SC_BearingArmRing" ? "SC_BearingArm" : bn == "SC_BearingArm3Ring" ? "SC_BearingArm3" : bn;
        /// <summary>The settings kept only in knobs.txt, by block kind.</summary>
        static List<Entry> Stored(string bn, EntityManager em, Entity block)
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
                // 0.43.0 (Andre: "the pilot seat has to have the setting to turn the buttons into switches")
                var bm = new[] { T("SC_Wrench_PilotBtnHold", "Hold"), T("SC_Wrench_PilotBtnSwitch", "Switch") };
                string btip = T("SC_Wrench_PilotBtnTip", "Hold: the output is 1 while the button is held (the armrest button, its key, or the mouse button while seated). Switch: each press turns the output on or off, and it stays. It starts off at every launch.");
                l.Add(new Entry { id = "btn1mode", suffix = "btn1mode", kind = K.Choice, def = 0f, options = bm, tip = btip, label = T("SC_Wrench_PilotBtn1", "Button 1 (left click)") });
                l.Add(new Entry { id = "btn2mode", suffix = "btn2mode", kind = K.Choice, def = 0f, options = bm, tip = btip, label = T("SC_Wrench_PilotBtn2", "Button 2 (right click)") });
            }
            if (bn == "SC_GravityGenerator")
            {
                // 0.43.0 (GravityGen.cs)
                l.Add(new Entry { id = "gvx", suffix = "gvx", kind = K.Number, advanced = false, def = 4f, min = 0.5f, max = JointSystem.GravMaxSize, step = 0.5f, unit = " m", label = T("SC_Wrench_GvX", "Area X (width)"), tip = T("SC_Wrench_GvSizeTip", "Size of the box where the gravity acts, in the block's own axes. It stands on the block's bottom face. With something on the AREA input, that input gives the longest side in metres and the other two keep this proportion. Bigger = more power."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m" });
                l.Add(new Entry { id = "gvy", suffix = "gvy", kind = K.Number, advanced = false, def = 3f, min = 0.5f, max = JointSystem.GravMaxSize, step = 0.5f, unit = " m", label = T("SC_Wrench_GvY", "Area Y (height)"), tip = T("SC_Wrench_GvSizeTip", "Size of the box where the gravity acts, in the block's own axes. It stands on the block's bottom face. With something on the AREA input, that input gives the longest side in metres and the other two keep this proportion. Bigger = more power."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m" });
                l.Add(new Entry { id = "gvz", suffix = "gvz", kind = K.Number, advanced = false, def = 4f, min = 0.5f, max = JointSystem.GravMaxSize, step = 0.5f, unit = " m", label = T("SC_Wrench_GvZ", "Area Z (depth)"), tip = T("SC_Wrench_GvSizeTip", "Size of the box where the gravity acts, in the block's own axes. It stands on the block's bottom face. With something on the AREA input, that input gives the longest side in metres and the other two keep this proportion. Bigger = more power."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m" });
                l.Add(new Entry { id = "gvg", suffix = "gvg", kind = K.Number, advanced = false, def = 9.8f, min = 0f, max = JointSystem.GravMax, step = 0.2f, unit = " m/s²", label = T("SC_Wrench_GvG", "Gravity"), tip = T("SC_Wrench_GvGTip", "Gravity inside the box (Earth 9.8, Moon 1.6). The GRAVITY input wins over this; a negative number there turns it around. More gravity = more power."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m/s²" });
                l.Add(new Entry { id = "gvdir", suffix = "gvdir", kind = K.Choice, def = 0f, options = new[] { T("SC_Wrench_GvDown", "Down"), T("SC_Wrench_GvUp", "Up"), T("SC_Wrench_GvIn", "To the centre"), T("SC_Wrench_GvOut", "From the centre") }, label = T("SC_Wrench_GvDir", "Direction"), tip = T("SC_Wrench_GvDirTip", "Down / Up: along the block (turn the block to turn the gravity). To the centre: like a little planet in the middle of the box. From the centre: everything is pushed to the walls.") });
                l.Add(new Entry { id = "gvpow", kind = K.Typed, display = true, label = T("SC_Wrench_GvPower", "Power it asks for"), tip = T("SC_Wrench_GvPowerTip", "For the size and gravity set here: [Gravity Generator] power_per_m3 x volume x gravity / 9.81. On a planet, holding its gravity back costs at least as much as that gravity."), valText = _ => JointSystem.GravAsks(em, block).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " P/s" });
                l.Add(new Entry { id = "gvox", suffix = "gvox", kind = K.Number, advanced = true, def = 0f, min = -15f, max = 15f, step = 0.25f, unit = " m", label = T("SC_Wrench_GvOx", "Move the area: X"), tip = T("SC_Wrench_GvOTip", "Moves the box away from the block, in the block's own axes, so the generator can sit under the floor or behind a wall."), valText = v => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m" });
                l.Add(new Entry { id = "gvoy", suffix = "gvoy", kind = K.Number, advanced = true, def = 0f, min = -15f, max = 15f, step = 0.25f, unit = " m", label = T("SC_Wrench_GvOy", "Move the area: Y"), tip = T("SC_Wrench_GvOTip", "Moves the box away from the block, in the block's own axes, so the generator can sit under the floor or behind a wall."), valText = v => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m" });
                l.Add(new Entry { id = "gvoz", suffix = "gvoz", kind = K.Number, advanced = true, def = 0f, min = -15f, max = 15f, step = 0.25f, unit = " m", label = T("SC_Wrench_GvOz", "Move the area: Z"), tip = T("SC_Wrench_GvOTip", "Moves the box away from the block, in the block's own axes, so the generator can sit under the floor or behind a wall."), valText = v => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m" });
                l.Add(new Entry { id = "gvcancel", suffix = "gvcancel", kind = K.Toggle, advanced = true, def = 1f, label = T("SC_Wrench_GvCancel", "Take out the planet's gravity"), tip = T("SC_Wrench_GvCancelTip", "ON: inside the box only this block's gravity counts. OFF: it is added to the planet's.") });
                l.Add(new Entry { id = "gvshow", suffix = "gvshow", kind = K.Choice, advanced = true, def = 0f, options = new[] { T("SC_Wrench_GvShowHand", "With the Wrench"), T("SC_Wrench_GvShowOn", "Always"), T("SC_Wrench_GvShowOff", "Never") }, label = T("SC_Wrench_GvShow", "Show the area"), tip = T("SC_Wrench_GvShowTip", "Draws the edges of the box. Blue = working, orange = no power or no gravity.") });
            }
            if (JointSystem.IsRingBlock(bn))
            {
                // 0.43.0 (Rings.cs)
                l.Add(new Entry { id = "rgpulse", suffix = "rgpulse", kind = K.Typed, def = 0.5f, min = 0.05f, max = 10f, step = 0.05f, label = T("SC_Wrench_RgPulse", "Signal length"), tip = T("SC_Wrench_RgPulseTip", "How long the output stays at 1 after a ball goes through the opening, in seconds."), valText = v => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " s" });
            }
            if (bn == "SC_Stabilizer" || bn == "SC_MiniStabilizer")
            {
                // 0.43.0 (2Cent: "it would be nice if you could set any power level on the stabilizer ... in the mech's pelvis ... it just tips over")
                l.Add(new Entry { id = "stlvl", suffix = "stlvl", kind = K.Typed, def = 1f, min = 0.1f, max = 100f, step = 0.5f, label = T("SC_Wrench_StLevel", "Power level"), tip = T("SC_Wrench_StLevelTip", "Multiplies this Stabilizer's torque: 1 = the mod's setting, 4 = four times as strong. A stronger one asks for more power, up to what its power cable takes."), valText = v => "x " + v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) });
            }
            if (Array.IndexOf(JointSystem.ChessNames, bn) >= 0)
            {
                // 0.43.0: the computer (ChessBot.cs)
                l.Add(new Entry { id = "chbot", suffix = "chbot", kind = K.Choice, def = 0f, options = new[] { T("SC_Wrench_ChBot0", "Nobody"), T("SC_Wrench_ChBot1", "Easy"), T("SC_Wrench_ChBot2", "Medium"), T("SC_Wrench_ChBot3", "Hard") }, label = T("SC_Wrench_ChBot", "Computer"), tip = T("SC_Wrench_ChBotTip", "Play alone: the computer plays one side. Easy looks one move ahead and makes mistakes, Medium looks three moves ahead, Hard thinks for up to a second and a half. A signal on the BOT input (0 to 3) rules over this.") });
                l.Add(new Entry { id = "chbotw", suffix = "chbotw", kind = K.Choice, def = 0f, options = new[] { T("SC_Wrench_ChBotBlack", "Black"), T("SC_Wrench_ChBotWhite", "White") }, label = T("SC_Wrench_ChBotSide", "Computer plays"), tip = T("SC_Wrench_ChBotSideTip", "The side the computer plays. White moves first.") });
            }
            int bi = Array.IndexOf(JointSystem.BallNames, bn);
            if (bi >= 0)
            {
                // 0.43.0: the balls
                l.Add(new Entry { id = "bllook", suffix = "bllook", kind = K.Choice, def = JointSystem.BallLookDef[bi], options = new[] { T("SC_Wrench_BlLookPool", "Pool ball"), T("SC_Wrench_BlLookFoot", "Football"), T("SC_Wrench_BlLookBasket", "Basketball") }, label = T("SC_Wrench_BlLook", "Look"), tip = T("SC_Wrench_BlLookTip", "What is drawn on the ball: a pool ball's spot, a football's patches or a basketball's seams. The rest of it takes paint. Any size can have any look.") });
                l.Add(new Entry { id = "blmass", suffix = "blmass", kind = K.Typed, def = JointSystem.BallMass[bi], min = 0.02f, max = 5000f, step = bi == 3 ? 0.05f : 1f, label = T("SC_Wrench_BlMass", "Mass"), tip = T("SC_Wrench_BlMassTip", "Weight of the ball in kg (click and type, or the wheel). Counts right away."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " kg" });
                l.Add(new Entry { id = "blbounce", suffix = "blbounce", kind = K.Number, advanced = false, def = JointSystem.BallBounceDef[bi], min = 0f, max = 1f, step = 0.05f, unit = "", label = T("SC_Wrench_BlBounce", "Bounce"), tip = T("SC_Wrench_BlBounceTip2", "Off walls, other balls and everything else: 0 = dead, 1 = keeps almost all its speed. How high it comes back from the floor is the setting below. Counts right away."), valText = v => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "" });
                l.Add(new Entry { id = "blfloor", suffix = "blfloor", kind = K.Number, advanced = false, def = JointSystem.BallFloorDef[bi], min = 0f, max = 1f, step = 0.05f, unit = "", label = T("SC_Wrench_BlFloor", "Floor bounce"), tip = T("SC_Wrench_BlFloorTip", "How high it comes back after falling on something: 0 = lands dead. Never more than the Bounce above. Low here and high above = balls that knock each other around without jumping off the table. Counts right away."), valText = v => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "" });
                l.Add(new Entry { id = "blfric", suffix = "blfric", kind = K.Number, advanced = false, def = 0.6f, min = 0f, max = 3f, step = 0.1f, unit = "", label = T("SC_Wrench_BlFric", "Grip"), tip = T("SC_Wrench_BlFricTip", "How much it grips what it touches (half this, half the other surface). More = easier for a claw to hold. Counts from the next launch."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "" });
                l.Add(new Entry { id = "blroll", suffix = "blroll", kind = K.Number, advanced = false, def = JointSystem.BallRollDef[bi], min = 0f, max = 10f, step = 0.1f, unit = "", label = T("SC_Wrench_BlRoll", "Rolling resistance"), tip = T("SC_Wrench_BlRollTip", "How fast it stops rolling: 0 = rolls for ever, 0.4 = pool table, 3 = thick carpet. Counts right away."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "" });
                l.Add(new Entry { id = "blhold", suffix = "blhold", kind = K.Number, advanced = false, def = 2f, min = 0f, max = 30f, step = 0.5f, unit = "", label = T("SC_Wrench_BlHold", "Stays put up to"), tip = T("SC_Wrench_BlHoldTip", "Rolling friction: the ball stops for real and stays where it is on slopes up to this angle, like on a table's cloth. 0 = any tilt makes it creep. Counts right away."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "°" });
                l.Add(new Entry { id = "bldrag", suffix = "bldrag", kind = K.Number, advanced = false, def = 0.05f, min = 0f, max = 10f, step = 0.05f, unit = "", label = T("SC_Wrench_BlDrag", "Air drag"), tip = T("SC_Wrench_BlDragTip", "Slows it down in the air, inside a Gravity Generator's area only (on top of the game's own drag). Counts right away."), valText = v => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "" });
                l.Add(new Entry { id = "blgrav", suffix = "blgrav", kind = K.Number, advanced = false, def = 1f, min = -5f, max = 5f, step = 0.1f, unit = "", label = T("SC_Wrench_BlGrav", "Gravity it feels"), tip = T("SC_Wrench_BlGravTip", "Multiplies the Gravity Generators' pull on this ball: 0.3 = beach ball, 1 = normal, negative = floats up. Counts right away."), valText = v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "" });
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
        /// <summary>0.43.0 (2Cent: "change the friction force for wheels and other blocks"; BlockFriction.cs): the row every block gets.
        /// Not the balls (they have their own Grip), not cables and pipes.</summary>
        static void FrictionRow(EntityManager em, Entity block, string bn, bool host, List<Entry> list, bool advanced)
        {
            if (Array.IndexOf(JointSystem.BallNames, bn) >= 0 || bn.IndexOf("Cable", StringComparison.Ordinal) >= 0 || bn.IndexOf("Pipe", StringComparison.Ordinal) >= 0) return;
            var e = new Entry { id = "fric", suffix = "fric", kind = K.Typed, advanced = advanced, min = 0f, max = BlockFriction.Max, step = 0.05f, def = BlockFriction.Game, readOnly = !host,
                                label = T("SC_Wrench_Fric", "Friction"), tip = T("SC_Wrench_FricTip", "How much this block grips what it touches in flight: 1.7 = the game's own (nothing is changed), 0 = slides, 3 = the most. With a value of its own the grip is half this and half what it touches. Counts right away; kept with the block."),
                                valText = v => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + (Math.Abs(v - BlockFriction.Game) < 0.005f ? " (" + T("SC_Wrench_FricGame", "game") + ")" : "") };
            e.value = Knobs.StoredOr(em, block, "fric", BlockFriction.Game); list.Add(e);
        }
        static bool NoPanel(string bn) => bn == "SC_PhoneDock" || bn == "SC_WrenchRack" || Array.IndexOf(RemoteComputer.ToolRacks, bn) >= 0;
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
            else if (en.kind == K.Typed) { if (float.IsNaN(v) || float.IsInfinity(v)) return; if (en.min < en.max && en.step > 0f) v = Math.Max(en.min, Math.Min(en.max, v)); }
            else if (en.kind == K.Number) { v = Math.Max(en.min, Math.Min(en.max, v)); if (en.step > 0f) v = (float)Math.Round(v / en.step) * en.step; }
            else { v = Math.Max(0f, Math.Min(1f, v)); if (en.steps > 0) v = (float)Math.Round(v * en.steps) / en.steps; }
            en.value = v;
            if (en.dbg > 0) { PortDebug.Write(em, en, v); return; }
            if (en.cfgF != null) { en.cfgF.Value = v; Thrusters.Changed(); return; }
            if (en.cfgB != null) { en.cfgB.Value = v >= 0.5f; return; }
            if (en.Vanilla) { VWrite(em, en, v); return; }
            if (en.suffix != null) { Knobs.StoreValue(em, block, en.suffix, v); if (en.suffix == "thrust") Thrusters.Changed(); else if (en.suffix.StartsWith("gv", StringComparison.Ordinal) || en.suffix.StartsWith("bl", StringComparison.Ordinal)) JointSystem.GravChanged(); if (en.suffix.StartsWith("col", StringComparison.Ordinal)) ChipCollision.Changed(); return; }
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
                    if (en.cfgF != null) { en.value = CrapMechanicsPlugin.V(en.cfgF); continue; }
                    if (en.cfgB != null) { en.value = CrapMechanicsPlugin.V(en.cfgB) ? 1f : 0f; continue; }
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
        public static Dictionary<string, float> Copy(List<Entry> list) { var d = new Dictionary<string, float>(); foreach (var e in list) if (e.dbg == 0 && !e.Cfg) d[e.id] = e.value; return d; }
        public static int Paste(EntityManager em, Entity block, List<Entry> list, Dictionary<string, float> src)
        {
            int n = 0; if (src == null) return 0;
            foreach (var e in list) if (e.dbg == 0 && !e.Cfg && src.TryGetValue(e.id, out var v) && !e.readOnly) { Set(em, block, e, v); n++; }
            return n;
        }
    }
}
