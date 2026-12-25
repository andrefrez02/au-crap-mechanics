using System;
using Il2CppInterop.Runtime;
using Unity.Entities;

namespace CrapMechanics
{
    /// <summary>0.19.2 (Andre: "set the bearing's maximum rotation with a knob on the bearing itself"; "if we added knobs to the pistons
    /// we could limit the level without logic"): the game's knob (EPC_Actionable_Knob, continuous, ActionableData._value.x 0..1) on the +Z panel:
    /// bearing: servo angle = 10 + 350 x value degrees (default 0.1 = 45); piston: stroke = (10 + 90 x value) % of the stroke (default 1 = 100 %).
    /// The pointer hint (ActionableTargetDrawCustomUIValue, FixedString64Bytes) shows the value, like the monitor's knob.</summary>
    internal static class Knobs
    {
        static TypeIndex tiData, tiHint, tiKnobC, tiToggle; static bool ok, failed;
        static bool Prepare()
        {
            if (ok) return true; if (failed) return false;
            try
            {
                tiData = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableData>());
                tiHint = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableTargetDrawCustomUIValue>());
                // 0.23.0: the bearing now has TWO actionables (knob + switch of the angle output) — both have ActionableData,
                // so the knob is now found by ActionableKnob and the switch by ActionableToggle.
                try { tiKnobC = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableKnob>()); } catch (Exception ex) { ModLog.Warn("knobs: ActionableKnob: " + ex.Message); }
                try { tiToggle = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableToggle>()); } catch (Exception ex) { ModLog.Warn("knobs: ActionableToggle: " + ex.Message); }
                BeaconIcon.SkipToggle = tiToggle;
                ok = true; return true;
            }
            catch (Exception ex) { failed = true; ModLog.Warn("knobs: " + ex.Message); return false; }
        }

        // ---------------------------------------------------------------- 0.32.1 (Andre: "the mod's knob tooltips update about once a second,
        // it would be nice to make that instant"). The game draws the hint of the actionable under the pointer every frame
        // (UIIngamePointer: ActionablesController._assignedEntity, else _targetEntity). Our hints were rewritten every 0.1 s in the garage, but the
        // knob's ENTITY is looked up only once a second (the map) or every 3 s (joints, pilot seat): a knob the game had just made again showed
        // no text until then. Now, every frame: the pointer's actionable (FocusNow) and its block (FocusBlock); if it belongs to one of our
        // blocks and is not in the map, the map is rebuilt at once (at most every 0.25 s for the same unknown one); while it is one of ours, the
        // garage pass runs every frame instead of every 0.1 s. Joints and the pilot seat look their knobs up again at once when the pointer is on
        // an actionable of their block that they do not know.
        static TypeIndex tiCtrl; static EntityQuery qCtrl; static bool ctrlOk, ctrlFailed;
        public static Entity FocusNow, FocusBlock;
        static long focusKey = -1, unknownKey = -1; static float tUnknown;
        static unsafe Entity PointerActionable(EntityManager em)
        {
            if (!ctrlOk)
            {
                if (ctrlFailed) return Entity.Null;
                try
                {
                    tiCtrl = TypeManager.GetTypeIndex(Il2CppType.Of<ActionablesController>());
                    var a = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ComponentType>(1); a[0] = ComponentType.ReadOnly(tiCtrl);
                    qCtrl = em.CreateEntityQuery(a); ctrlOk = true;
                }
                catch (Exception ex) { ctrlFailed = true; ModLog.Warn("knobs: ActionablesController not found (tooltips keep the 0.1 s pace): " + ex.Message); return Entity.Null; }
            }
            Entity c = Entity.Null; foreach (var e in Ecs.QueryList(qCtrl)) { c = e; break; }
            if (!Ecs.HasC(em, c, tiCtrl)) return Entity.Null;
            var p = (byte*)Ecs.RO(em, c, tiCtrl); if (p == null) return Entity.Null;
            var held = *(Entity*)p; if (!Ecs.IsNull(held) && Ecs.Alive(em, held)) return held;
            var t = *(Entity*)(p + 8); return !Ecs.IsNull(t) && Ecs.Alive(em, t) ? t : Entity.Null;
        }
        /// <summary>Every frame (JointSystem.Step, before the 0.1 s garage pass): true when the garage pass should run now.</summary>
        public static bool FocusStep(EntityManager em)
        {
            if (!Prepare()) return false;
            Entity e; try { e = PointerActionable(em); } catch (Exception) { e = Entity.Null; }
            if (Ecs.IsNull(e)) { FocusNow = FocusBlock = Entity.Null; focusKey = -1; return false; }
            long k = Ecs.K(e);
            if (k != focusKey)
            {
                focusKey = k; FocusNow = e;
                try { FocusBlock = BeaconIcon.BlockOfActionable(em, e); } catch (Exception) { FocusBlock = Entity.Null; }
                if (!Ecs.IsNull(FocusBlock) && !Ecs.Alive(em, FocusBlock)) FocusBlock = Entity.Null;
            }
            if (Ecs.IsNull(FocusBlock)) return false;
            bool known = knobsMod.ContainsKey(k) || minKnobsMod.ContainsKey(k) || speedKnobsMod.ContainsKey(k) || turretKnobs.ContainsKey(k) || switchesMod.ContainsKey(k) || inSwitchesMod.ContainsKey(k);
            if (known) return true;
            float now = UnityEngine.Time.unscaledTime;
            if (k == unknownKey && now - tUnknown < 0.25f) return false;
            unknownKey = k; tUnknown = now;
            ulong h; try { h = Ecs.Prefab(em, FocusBlock); } catch (Exception) { return false; }
            bool ours = JointSystem.BlockWithKnob(h, out _, out _, out _, out _) || (JointSystem.KindFromHash(h, out var kind, out _, out _) && kind == Kind.TurretSeat);
            if (!ours) return false;
            tMap = 9f; return true;   // a knob of ours the map does not know yet: list again now
        }
        /// <summary>Is the pointer on an actionable of this block that is not one of `known`? (the caller then looks its actionables up again)</summary>
        public static bool FocusUnknownOn(Entity block, params Entity[] known)
        {
            if (Ecs.IsNull(FocusNow) || Ecs.IsNull(FocusBlock) || FocusBlock.Index != block.Index || FocusBlock.Version != block.Version) return false;
            foreach (var k in known) if (k.Index == FocusNow.Index && k.Version == FocusNow.Version) return false;
            return true;
        }

        /// <summary>Remote control (delivery 1): the types are looked up (Persist and Hint need them).</summary>
        public static bool Ready() => Prepare();
        /// <summary>Child of the block with ActionableData (the knob). Entity.Null if the block has none (old prefab).
        /// 0.32.0: never the bearing's MIN knob (IsMinKnob) — that one is FindMin's.</summary>
        public static Entity Find(EntityManager em, Entity block)
        {
            if (!Prepare()) return Entity.Null;
            if (tiKnobC.Value != 0) foreach (var f in Ecs.Children(em, block)) if (Ecs.HasC(em, f, tiKnobC) && Role(em, block, f) == 0) return f;
            foreach (var f in Ecs.Children(em, block)) if (Ecs.HasC(em, f, tiData) && !(tiToggle.Value != 0 && Ecs.HasC(em, f, tiToggle)) && Role(em, block, f) == 0) return f;
            // 0.19.3: in the garage the knob isn't in the block's Child (only in BelongingSC)
            foreach (var f in BeaconIcon.ActionablesOf(em, block))
                if (Ecs.HasC(em, f, tiData) && !(tiToggle.Value != 0 && Ecs.HasC(em, f, tiToggle)) && Role(em, block, f) == 0) return f;
            return Entity.Null;
        }
        /// <summary>0.32.0: the bearing's MIN knob (Entity.Null on an old prefab / a piston).</summary>
        public static Entity FindMin(EntityManager em, Entity block)
        {
            if (!Prepare()) return Entity.Null;
            foreach (var f in Ecs.Children(em, block)) if (Ecs.HasC(em, f, tiData) && !(tiToggle.Value != 0 && Ecs.HasC(em, f, tiToggle)) && IsMinKnob(em, block, f)) return f;
            foreach (var f in BeaconIcon.ActionablesOf(em, block))
                if (Ecs.HasC(em, f, tiData) && !(tiToggle.Value != 0 && Ecs.HasC(em, f, tiToggle)) && IsMinKnob(em, block, f)) return f;
            return Entity.Null;
        }
        /// <summary>0.32.0: is this knob the bearing's MIN knob? By its position in the block (models_v2: BEARING_KNOB_MIN / MINI_KNOB_MIN_YZ).
        /// Bearing (0.5 m): MIN at x +-0.042 on the +Z panel (z 0.244), the MAX at x +-0.12. Mini: MIN on the +-X face (z 0), the MAX on the +Z panel
        /// (z 0.119). Every other knob of the mod (pistons, the old bearings) is far from both: |x| >= 0.065 with z < 0.2, or |x| >= 0.12.</summary>
        public static bool IsMinKnob(EntityManager em, Entity block, Entity kn) => Role(em, block, kn) == 1;
        /// <summary>0.32.10: which knob of a bearing this is, by its position in the block: 0 = MAX (and every other knob of the mod), 1 = MIN,
        /// 2 = SPEED (models_v2: on the +X face, z 0 — x 0.244 on the bearing, 0.122 on the mini). The mirrored version has everything at -x,
        /// so its x is flipped back first: the mini's MIN knob (-X face) and the SPEED knob (+X face) differ only by that sign.</summary>
        public static int Role(EntityManager em, Entity block, Entity kn)
        {
            // 0.33.3c (Andre: "the Suspension's tooltip does not change while I turn it in the simulation"; his log: the spring stayed at the
            // default 2.5 Hz for the whole flight with the knob at 0.8): the Suspension's only knob sits at x 0 on the +Z face, exactly where
            // the rule below sees a bearing's MIN knob — so Find never returned it and, in flight, its value was never read
            if (JointSystem.IsSuspBlock(em, block)) return 0;
            try
            {
                Ecs.Axes(em, block, out var ex, out var ey, out var ez);
                var d = Ecs.Sub(Ecs.Position(em, kn), Ecs.Position(em, block));
                float lx = Ecs.Dot(d, ex), lz = Ecs.Dot(d, ez);
                // 0.36.0: the Arm Bearing's two ARM knobs sit on its +X cheek, above the base (y 0.0625; every bearing knob is at y -0.16):
                // role 3 — ArmBearing.cs finds them by position and keeps them itself
                if (Ecs.Dot(d, ey) > (JointSystem.IsArm3Block(em, block) ? -0.11f : -0.02f) && JointSystem.IsArmBlock(em, block)) return 3;   // 0.38.20: the 3-Axis has them in the base's upper row (y -0.0625)
                if (JointSystem.IsMirrored(em, block)) lx = -lx;
                if (Math.Abs(lz) < 0.09f && lx > 0.1f && lz > 0.03f) return 4;   // 0.38.14: the Bearing's SPRING knob (+X face, z +0.0625; the SPEED knob is at z -0.0625)
                if (Math.Abs(lz) < 0.09f) return lx > 0.1f ? 2 : 1;   // 0.33.0: these two sit at z -0.0625 now (0 before); the +Z panel's knobs are at z >= 0.119
                return Math.Abs(lx) < 0.085f && lz > 0.2f ? 1 : 0;
            }
            catch (Exception) { return 0; }
        }
        /// <summary>0.32.10: the bearing's SPEED knob (Entity.Null on an older bundle / a piston).</summary>
        public static Entity FindSpeed(EntityManager em, Entity block)
        {
            if (!Prepare()) return Entity.Null;
            foreach (var f in Ecs.Children(em, block)) if (Ecs.HasC(em, f, tiData) && !(tiToggle.Value != 0 && Ecs.HasC(em, f, tiToggle)) && Role(em, block, f) == 2) return f;
            foreach (var f in BeaconIcon.ActionablesOf(em, block))
                if (Ecs.HasC(em, f, tiData) && !(tiToggle.Value != 0 && Ecs.HasC(em, f, tiToggle)) && Role(em, block, f) == 2) return f;
            return Entity.Null;
        }
        /// <summary>0.32.10 (a player, via Andre: "the bearing settings should be on it"): the SPEED knob's value in rad/s, the config's unit —
        /// 0 (the first 2 % of the travel) = use [Bearing] servo_speed, then 0.1 to 10 rad/s in steps of 0.1.</summary>
        public static float SpeedOf(float v) => v < 0.02f ? 0f : (float)Math.Round((0.1f + (v - 0.02f) / 0.98f * 9.9f) * 10f) / 10f;
        static string SpeedHint(float sp) => sp > 0f
            ? Text("SC_Bearing_KnobSpeed", "Servo speed: {0} rad/s").Replace("{0}", sp.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))
            : Text("SC_Bearing_KnobSpeedCfg", "Servo speed: config ({0} rad/s)").Replace("{0}", JointSystem.ServoSpeed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        static int SpeedKey(float sp) => sp > 0f ? (int)Math.Round(sp * 10f) : -(int)Math.Round(JointSystem.ServoSpeed * 10f) - 1;   // the config's value is in the text too
        /// <summary>0.23.0: the switch of the angle output (child of the block with ActionableToggle). Entity.Null if the block has none.</summary>
        public static Entity FindSwitch(EntityManager em, Entity block)
        {
            if (!Prepare() || tiToggle.Value == 0) return Entity.Null;
            foreach (var f in Ecs.Children(em, block)) if (Ecs.HasC(em, f, tiToggle) && !IsSideSwitch(em, block, f)) return f;
            foreach (var f in BeaconIcon.ActionablesOf(em, block)) if (Ecs.HasC(em, f, tiToggle) && !IsSideSwitch(em, block, f)) return f;
            return Entity.Null;
        }
        /// <summary>0.33.0: is this toggle the bearing's INPUT switch? By where it sits: the input switch is on the +-X face (|x| 0.244 / 0.122 on
        /// the mini, |z| 0.0625), the angle output's switch on the +Z panel (|x| 0.205 / 0.010, z 0.244 / 0.119).</summary>
        public static bool IsSideSwitch(EntityManager em, Entity block, Entity sw)
        {
            try
            {
                Ecs.Axes(em, block, out var ex, out _, out var ez);
                var d = Ecs.Sub(Ecs.Position(em, sw), Ecs.Position(em, block));
                return Math.Abs(Ecs.Dot(d, ex)) > Math.Abs(Ecs.Dot(d, ez));
            }
            catch (Exception) { return false; }
        }
        /// <summary>0.23.0: true = switch on (degrees); false = off (-1..1). Without a switch (old prefab) returns the default.</summary>
        public static unsafe bool SwitchOn(EntityManager em, Entity sw, bool defaultValue = true)
        {
            if (!ok || !Ecs.Alive(em, sw) || !Ecs.HasC(em, sw, tiData)) return defaultValue;
            var p = (float*)Ecs.RO(em, sw, tiData); if (p == null) return defaultValue;
            return !(p[0] < 0.5f);
        }
        /// <summary>0..1 value of the knob (NaN if it can't be read).</summary>
        public static unsafe float ReadValue(EntityManager em, Entity knob)
        {
            if (!ok || !Ecs.Alive(em, knob) || !Ecs.HasC(em, knob, tiData)) return float.NaN;
            var p = (float*)Ecs.RO(em, knob, tiData); if (p == null) return float.NaN;
            float v = p[0]; return float.IsNaN(v) ? float.NaN : Math.Max(0f, Math.Min(1f, v));
        }
        /// <summary>Text of the pointer hint (up to 60 UTF-8 bytes; 0.31.35: cut on a character boundary, never in the middle of an accented letter).</summary>
        public static unsafe void Hint(EntityManager em, Entity knob, string txt)
        {
            if (!ok || !Ecs.Alive(em, knob) || !Ecs.HasC(em, knob, tiHint)) return;
            var bytes = System.Text.Encoding.UTF8.GetBytes(txt); int n = Math.Min(bytes.Length, 60);
            while (n > 0 && n < bytes.Length && (bytes[n] & 0xC0) == 0x80) n--;   // the next byte continues a character: step back to its start
            var p = (byte*)em.GetComponentDataRawRW(knob, tiHint); if (p == null) return;
            *(ushort*)p = (ushort)n; for (int i = 0; i < n; i++) p[2 + i] = bytes[i]; p[2 + n] = 0;
        }

        public static float ServoDegreesOf(float v) => (float)Math.Round(10f + 350f * v);
        /// <summary>0.33.1: the suspension's stiffness hint — Hz and how far it sinks under its load.</summary>
        static string SuspHint(float hz) => Text("SC_Suspension_Knob", "Stiffness: {0} Hz (sinks {1} cm)").Replace("{0}", hz.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))
                                             .Replace("{1}", JointSystem.SuspSagCm(hz).ToString("0", System.Globalization.CultureInfo.InvariantCulture));
        /// <summary>0.32.0: the MIN knob goes 0..360 degrees (0 = the servo never turns to the negative side).</summary>
        public static float ServoMinDegreesOf(float v) => (float)Math.Round(360f * v);
        /// <summary>0.32.0: the MIN knob's value that gives the same angle as the MAX knob's v (a block that never had a MIN knob stays symmetric).</summary>
        public static float MinSeedOf(float vMax) => Math.Max(0f, Math.Min(1f, ServoDegreesOf(vMax) / 360f));
        /// <summary>0.32.0: the MAX knob's stored value for this block (NaN when none) — the seed of a new MIN knob.</summary>
        public static float SavedMax(EntityManager em, Entity block)
        {
            LoadFile();
            string guid; try { guid = Ecs.Guid(em, block); } catch (Exception) { guid = ""; }
            return !string.IsNullOrEmpty(guid) && saved.TryGetValue(guid, out var v) ? v : float.NaN;
        }
        static string MinHint(bool spin, int g) => Text(spin ? "SC_GyroBearing_KnobServoMin" : "SC_Bearing_KnobServoMin", spin ? "Offset min: -{0}°" : "Servo min: -{0}°").Replace("{0}", g.ToString());
        /// <summary>0.20.0: " (1.50 m)" = pct of the stroke up to the Piston End; empty without an end.</summary>
        static string Meters(int pct, float strokeM) => strokeM > 0.0005f ? " (" + (strokeM * pct / 100f).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m)" : "";
        public static float StrokeFraction(float v) => (float)Math.Round(10f + 90f * v) / 100f;

        // ---------------------------------------------------------------- 0.25.0 (Andre: "three knobs on the turret seat, so I can set
        // its maximum angle in each dimension ... front part of the base"; "it applies in whole-ship mode too"): on the base's +Z face,
        // read left to right (= decreasing block X): yaw limit (0..180, 180 = free), pitch up (0..135) and
        // pitch down (0..135). The three are identical knobs; which is which comes from the X position. Value stored by SCGuid + suffix.
        public const float TurretYawMaxDeg = 180f, TurretPitchMaxDeg = 135f;
        static readonly string[] TurretSuffix = { "yaw", "up", "down" };
        public static int TurretDegrees(int i, float v) => (int)Math.Round((i == 0 ? TurretYawMaxDeg : TurretPitchMaxDeg) * v);
        static string TurretHint(int i, int g)
        {
            if (i == 0) return g >= TurretYawMaxDeg ? Text("SC_TurretSeat_KnobYawFree", "Turn: free (full circle)") : Text("SC_TurretSeat_KnobYaw", "Turn limit: ±{0}°").Replace("{0}", g.ToString());
            return (i == 1 ? Text("SC_TurretSeat_KnobUp", "Aim up limit: {0}°") : Text("SC_TurretSeat_KnobDown", "Aim down limit: {0}°")).Replace("{0}", g.ToString());
        }
        static readonly System.Collections.Generic.Dictionary<long, (Entity block, int i)> turretKnobs = new System.Collections.Generic.Dictionary<long, (Entity, int)>();
        static readonly System.Collections.Generic.Dictionary<long, int[]> turretLimits = new System.Collections.Generic.Dictionary<long, int[]>();
        static readonly System.Collections.Generic.HashSet<long> turretLogged = new System.Collections.Generic.HashSet<long>();
        /// <summary>0.25.0: turret seat limits (degrees) read from the 3 knobs. false = knobs not found yet (the caller's default stays).</summary>
        public static bool TurretLimits(Entity block, ref float yaw, ref float top, ref float low)
        {
            if (!turretLimits.TryGetValue(Ecs.K(block), out var l)) return false;
            if (l[0] >= 0) yaw = l[0]; if (l[1] >= 0) top = l[1]; if (l[2] >= 0) low = l[2];
            return true;
        }

        /// <summary>Per joint, every frame (cheap): finds the knob every 3 s if it doesn't have one; reads the value; updates the hint when it changes.</summary>
        public static void Step(EntityManager em, Joint j, float dt)
        {
            if (!Prepare()) return;
            if (!j.repairChecked) { j.repairChecked = true; try { RepairMiniM(em, j.block); } catch (Exception) { } }   // 0.42.1
            j.tKnob += dt;
            // 0.19.3 (Andre: "the tooltip only shows up after I start the simulation"): like the beacon — looks for the knob again every 3 s
            // (in the garage it may switch entities without the old one dying) and rewrites the hint when the entity changes; logs once when found
            if (j.tKnob < 3f && j.tKnob >= 0.1f && FocusUnknownOn(j.block, j.knob, j.knobMin, j.knobSpeed, j.knobSpring)) j.tKnob = 3f;   // 0.32.1: the pointer is on a knob of this block we do not know
            if (!Ecs.Alive(em, j.knob) || j.tKnob >= 3f)
            {
                if (j.tKnob < 3f && !Ecs.Alive(em, j.knob)) { if (j.tKnob < 0.5f) return; }
                j.tKnob = 0f; var k = Find(em, j.block);
                if (Ecs.IsNull(k)) { j.knob = k; return; }
                if (k.Index != j.knob.Index || k.Version != j.knob.Version)
                {
                    j.knob = k; j.knobHint = int.MinValue;
                    if (DetailedLogKnob) ModLog.Info(j.name + " " + j.block.Index + ": knob = entity " + k.Index + (Ecs.HasC(em, k, tiHint) ? " (tooltip ok)" : " (NO tooltip component — rebuild the bundle in the Modkit)"));
                }
            }
            if (Ecs.IsNull(j.knob)) return;
            float v = ReadValue(em, j.knob); if (float.IsNaN(v)) return;
            v = Persist(em, j.knob, j.block, v);   // 0.19.15: value stored by SCGuid (the game doesn't save a generic block's knob in the BP)
            if (j.susp)
            {
                // 0.33.1: the suspension's knob = spring stiffness
                float hz = JointSystem.SuspFreqOf(v); j.suspHz = hz; int key = 500000 + (int)Math.Round(hz * 10f);
                if (key != j.knobHint) { j.knobHint = key; Hint(em, j.knob, SuspHint(hz)); if (DetailedLogKnob) ModLog.Info(j.name + " " + j.block.Index + ": stiffness knob " + hz.ToString("F1") + " Hz"); }
            }
            else if (j.kind == Kind.Bearing)
            {
                int g = (int)ServoDegreesOf(v); j.servoDegrees = g;
                if (g != j.knobHint) { j.knobHint = g; Hint(em, j.knob, Text(j.spin ? "SC_GyroBearing_KnobServo" : "SC_Bearing_KnobServo", j.spin ? "Offset max: +{0}°" : "Servo max: +{0}°").Replace("{0}", g.ToString())); if (DetailedLogKnob) ModLog.Info(j.name + " " + j.block.Index + ": servo knob " + g + " degrees"); }
                StepMin(em, j, v); StepSpeed(em, j); StepSpring(em, j);
            }
            else
            {
                int pct = (int)Math.Round(StrokeFraction(v) * 100f); j.strokeFraction = pct / 100f;
                // 0.20.0: with a Piston End the stroke is the distance to it: the hint shows the meters (key = pct x 1000 + meters in cm, to rewrite when it changes)
                float strokeM = j.withEnd ? j.stroke : Garage.ExtOf(j.block); if (strokeM <= 0.0005f) strokeM = j.strokeMax;   // 0.22.5 (Andre: "show it in % and in meters even without the piston end")
                int key = pct * 100000 + (int)Math.Round(strokeM * 100f);
                if (key != j.knobHint) { j.knobHint = key; Hint(em, j.knob, Text("SC_Piston_KnobStroke", "Stroke: {0}%").Replace("{0}", pct.ToString()) + Meters(pct, strokeM)); if (DetailedLogKnob) ModLog.Info(j.name + " " + j.block.Index + ": stroke knob " + pct + " %" + Meters(pct, strokeM)); }
            }
        }
        public static bool DetailedLogKnob = true;
        /// <summary>0.32.0: the bearing's MIN knob, in the simulation (looked up with the MAX knob's 3 s cycle). No MIN knob (old bundle) = symmetric.</summary>
        static void StepMin(EntityManager em, Joint j, float vMax)
        {
            if (!Ecs.Alive(em, j.knobMin) || j.tKnob == 0f)
            {
                var k = FindMin(em, j.block);
                if (Ecs.IsNull(k)) { j.knobMin = k; }
                if (k.Index != j.knobMin.Index || k.Version != j.knobMin.Version) { j.knobMin = k; j.knobMinHint = int.MinValue; }
            }
            if (Ecs.IsNull(j.knobMin)) { j.servoMinDegrees = (int)ServoMinDegreesOf(StoredOr(em, j.block, "min", MinSeedOf(vMax))); return; }   // 0.40.0: no knob on the model = the Wrench's value
            float v = ReadValue(em, j.knobMin); if (float.IsNaN(v)) return;
            v = Persist(em, j.knobMin, j.block, v, "min", MinSeedOf(vMax));
            int g = (int)ServoMinDegreesOf(v); j.servoMinDegrees = g;
            if (g != j.knobMinHint) { j.knobMinHint = g; Hint(em, j.knobMin, MinHint(j.spin, g)); if (DetailedLogKnob) ModLog.Info(j.name + " " + j.block.Index + ": servo MIN knob " + g + " degrees"); }
        }

        // ---------------------------------------------------------------- 0.38.13 the Bearing's SPRING knob (-X face): 0 (the first 3 %) = off, then a
        // spring of 0.8 to 6 Hz (mass-normalised, like the Suspension's). With it on, the servo (or, with no signal, the centre) is held by a
        // spring instead of a weld, and the torsion coil is drawn around the track.
        // 0.38.15 (Andre: "the spring did not work" — tested at 6 Hz, where a 1 m arm gives less than half a degree): softer range, 0.5 to 6 Hz, and
        // the tooltip says how much it gives: degrees per metre of arm under the piece's own weight (g / (2·pi·f)², like the Suspension's sag)
        public static float SpringOf(float v) => v < 0.03f ? 0f : (float)Math.Round((0.5f + 5.5f * Math.Min(1f, (v - 0.03f) / 0.97f)) * 10f) / 10f;
        public static float SpringSagDeg(float hz) { float w = 6.2831853f * hz; return Math.Min(90f, 57.29578f * 9.81f / (w * w)); }
        static string SpringHint(float hz) => hz <= 0f ? Text("SC_Bearing_SpringOff", "Spring: off") : Text("SC_Bearing_SpringOn3", "Spring: {0} Hz — with the weight 1 m from the axis it gives about {1}°, however heavy").Replace("{0}", hz.ToString("F1")).Replace("{1}", SpringSagDeg(hz).ToString("F0"));
        public static Entity FindSpring(EntityManager em, Entity block)
        {
            if (!Prepare()) return Entity.Null;
            foreach (var f in Ecs.Children(em, block)) if (Ecs.HasC(em, f, tiData) && !(tiToggle.Value != 0 && Ecs.HasC(em, f, tiToggle)) && Role(em, block, f) == 4) return f;
            foreach (var f in BeaconIcon.ActionablesOf(em, block))
                if (Ecs.HasC(em, f, tiData) && !(tiToggle.Value != 0 && Ecs.HasC(em, f, tiToggle)) && Role(em, block, f) == 4) return f;
            return Entity.Null;
        }
        static void StepSpring(EntityManager em, Joint j)
        {
            if (!Ecs.Alive(em, j.knobSpring) || j.tKnob == 0f)
            {
                var k = FindSpring(em, j.block);
                if (Ecs.IsNull(k)) { j.knobSpring = k; }
                if (k.Index != j.knobSpring.Index || k.Version != j.knobSpring.Version) { j.knobSpring = k; j.knobSpringHint = int.MinValue; }
            }
            float v;
            if (Ecs.IsNull(j.knobSpring)) v = StoredOr(em, j.block, "spr", 0f);   // 0.40.0: no knob on the model = the Wrench's value
            else { v = ReadValue(em, j.knobSpring); if (float.IsNaN(v)) return; }
            if (!Ecs.IsNull(j.knobSpring)) v = Persist(em, j.knobSpring, j.block, v, "spr");
            float hz = SpringOf(v);
            if (hz != j.springHz) { j.springHz = hz; j.springDirty = true; ModLog.Info(j.name + " " + j.block.Index + ": SPRING knob " + (hz > 0f ? hz.ToString("F1") + " Hz" : "off")); }
            int key = (int)Math.Round(hz * 10f) + 700000;
            if (key != j.knobSpringHint && !Ecs.IsNull(j.knobSpring)) { j.knobSpringHint = key; Hint(em, j.knobSpring, SpringHint(hz)); }
            BearingCoil.Show(em, j.block, hz > 0f);
        }

        /// <summary>0.32.10: the bearing's SPEED knob, in the simulation (looked up with the MAX knob's 3 s cycle). None (older bundle) = the config.</summary>
        static void StepSpeed(EntityManager em, Joint j)
        {
            if (!Ecs.Alive(em, j.knobSpeed) || j.tKnob == 0f)
            {
                var k = FindSpeed(em, j.block);
                if (Ecs.IsNull(k)) { j.knobSpeed = k; }
                if (k.Index != j.knobSpeed.Index || k.Version != j.knobSpeed.Version) { j.knobSpeed = k; j.knobSpeedHint = int.MinValue; }
            }
            if (Ecs.IsNull(j.knobSpeed)) { j.speedKnob = SpeedOf(StoredOr(em, j.block, "spd", 0f)); return; }   // 0.40.0: no knob on the model = the Wrench's value
            float v = ReadValue(em, j.knobSpeed); if (float.IsNaN(v)) return;
            v = Persist(em, j.knobSpeed, j.block, v, "spd");
            float sp = SpeedOf(v); int key = SpeedKey(sp);
            if (sp != j.speedKnob) { j.speedKnob = sp; if (DetailedLogKnob) ModLog.Info(j.name + " " + j.block.Index + ": servo SPEED knob " + (sp > 0f ? sp.ToString("F1") + " rad/s" : "= the config (" + JointSystem.ServoSpeed.ToString("F1") + " rad/s)")); }
            if (key != j.knobSpeedHint) { j.knobSpeedHint = key; Hint(em, j.knobSpeed, SpeedHint(sp)); }
        }

        // ---------------------------------------------------------------- 0.19.15 (Andre: "the knobs only update the tooltip during the
        // simulation" / "the knob value isn't being kept in the bp"). (1) In the garage the blocks don't become Joints (they aren't in a part), so
        // the knob was never read: GarageStep scans every actionable with BelongingSC and handles the ones belonging to a block of ours with a knob.
        // (2) The game only saves in the blueprint the generic EPC's BlueprintData (guid, pose, colour): the knob goes back to the default on every
        // garage/launch. We keep the value by SCGuid in BepInEx/config/CrapMechanics/knobs.txt and write it back into the
        // ActionableData when the knob (re)appears — works in the garage, at launch and on time rewind.
        static readonly System.Collections.Generic.Dictionary<string, float> saved = new System.Collections.Generic.Dictionary<string, float>();
        // 0.24.0: keeps the SCGuid along. It was a HashSet never cleared: an entity's index/version is reused between garage and
        // launch, so a NEW knob could land on an old key, skip the restore and write the default over the saved value.
        static readonly System.Collections.Generic.Dictionary<long, string> applied = new System.Collections.Generic.Dictionary<long, string>();   // knob entity -> guid already checked
        static readonly System.Collections.Generic.Dictionary<long, int> garageHint = new System.Collections.Generic.Dictionary<long, int>();
        static bool loaded, dirty; static float tStore; static string filePath;
        static string FilePath()
        {
            if (filePath == null) { var folder = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, PluginInfo.PluginName); System.IO.Directory.CreateDirectory(folder); filePath = System.IO.Path.Combine(folder, "knobs.txt"); }
            return filePath;
        }
        static void LoadFile()
        {
            if (loaded) return; loaded = true;
            try
            {
                if (!System.IO.File.Exists(FilePath())) return;
                foreach (var l in System.IO.File.ReadAllLines(FilePath()))
                {
                    var p = l.Trim().Split(' '); if (p.Length != 2) continue;
                    if (float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) saved[p[0]] = v;
                }
                ModLog.Info("knobs: " + saved.Count + " saved knob value(s) loaded from " + FilePath());
            }
            catch (Exception ex) { ModLog.Warn("knobs: could not read " + FilePath() + ": " + ex.Message); }
        }
        /// <summary>Writes the file at most once every 2 s when something changed.</summary>
        public static void Store(float dt)
        {
            if (!dirty) return; tStore += dt; if (tStore < 2f) return; tStore = 0f; dirty = false;
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (var kv in saved) sb.Append(kv.Key).Append(' ').Append(kv.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                System.IO.File.WriteAllText(FilePath(), sb.ToString());
            }
            catch (Exception ex) { ModLog.Warn("knobs: could not write " + FilePath() + ": " + ex.Message); }
        }
        /// <summary>The 1st time a knob (entity) is seen: if there's a stored value for the block's SCGuid, writes it into ActionableData and
        /// returns that value; after that, every change by the player goes to the file. Returns the value in effect.</summary>
        public static unsafe float Persist(EntityManager em, Entity knob, Entity block, float v, string suffix = null, float seed = float.NaN)
        {
            // 0.28.0: on a client the server's knob values rule. The game sends every actionable whose value changed on a client to the server
            // (NetcoreSendActionableValues), so a restore here would overwrite the host's knobs with this machine's saved ones.
            if (!Multi.Authoritative(em)) return v;
            LoadFile();
            string guid; try { guid = Ecs.Guid(em, block); } catch (Exception) { guid = ""; }
            if (string.IsNullOrEmpty(guid)) return v;
            if (suffix != null) guid += "|" + suffix;   // 0.23.1: the angle output switch has its own key
            long k = Ecs.K(knob);
            // 0.24.0 (Andre: "this update reset the bearings' angle and the pistons' size"): the file is only written
            // when the change came from the player. Before, a single pass in which the restore didn't happen (reused entity,
            // or ActionableData not writable yet) marked the knob as checked and the next call wrote the DEFAULT over
            // the saved value — permanent loss. Now it only marks it checked when the restore really took effect.
            if (!applied.TryGetValue(k, out var guidConf) || guidConf != guid)
            {
                if (saved.TryGetValue(guid, out var sv))
                {
                    if (Math.Abs(sv - v) <= 0.0005f) { applied[k] = guid; return v; }   // already at the saved value
                    float* p = null; try { p = (float*)em.GetComponentDataRawRW(knob, tiData); } catch (Exception) { }
                    if (p == null) return v;   // can't write yet: try again on the next step, without saving anything
                    p[0] = sv; applied[k] = guid;
                    if (DetailedLogKnob) ModLog.Info("knobs: block " + block.Index + " (" + guid.Substring(0, 8) + "…): knob restored to " + sv.ToString("F3") + " (was " + v.ToString("F3") + ")");
                    return sv;
                }
                if (!float.IsNaN(seed) && Math.Abs(seed - v) > 0.0005f)
                {
                    // 0.32.0: a knob the block never had (the bearing's MIN knob on an old build) starts from the value it has to have to change
                    // nothing (the MAX knob's angle), not from the prefab's default
                    float* ps = null; try { ps = (float*)em.GetComponentDataRawRW(knob, tiData); } catch (Exception) { }
                    if (ps == null) return v;   // can't write yet: next step
                    ps[0] = seed; saved[guid] = seed; dirty = true; applied[k] = guid;
                    if (DetailedLogKnob) ModLog.Info("knobs: block " + block.Index + " (" + guid.Substring(0, 8) + "…): new knob '" + suffix + "' set to " + seed.ToString("F3") + " (same as its pair)");
                    return seed;
                }
                saved[guid] = v; dirty = true; applied[k] = guid;   // block seen for the 1st time: seeds the file
                return v;
            }
            if (!saved.TryGetValue(guid, out var current) || Math.Abs(current - v) > 0.0005f) { saved[guid] = v; dirty = true; }
            return v;
        }
        /// <summary>0.38.18: is anything stored for this SCGuid (with or without a suffix)?</summary>
        public static bool HasGuid(string g) { LoadFile(); if (saved.ContainsKey(g)) return true; string p = g + "|"; foreach (var k in saved.Keys) if (k.StartsWith(p, StringComparison.Ordinal)) return true; return false; }
        /// <summary>0.38.18 (a blueprint that came in with new block ids): copies every value of oldG to newG (over what the first look seeded)
        /// and makes the knobs of newG be restored again on the next pass. Returns how many.</summary>
        public static int CopyGuid(string oldG, string newG)
        {
            LoadFile(); var add = new System.Collections.Generic.List<(string, float)>(); string p = oldG + "|";
            foreach (var kv in saved) if (kv.Key == oldG || kv.Key.StartsWith(p, StringComparison.Ordinal)) add.Add((newG + kv.Key.Substring(oldG.Length), kv.Value));
            foreach (var (k, v) in add) saved[k] = v;
            if (add.Count > 0)
            {
                dirty = true;
                var drop = new System.Collections.Generic.List<long>(); foreach (var kv in applied) if (kv.Value != null && kv.Value.StartsWith(newG, StringComparison.Ordinal)) drop.Add(kv.Key);
                foreach (var k in drop) applied.Remove(k);
            }
            return add.Count;
        }
        /// <summary>0.42.1 (CmBp: a blueprint's .cmbp loaded with it): these values win, and the knobs of their blocks are restored again on
        /// the next pass (the first look may already have seeded them with the prefab's defaults). Returns how many.</summary>
        public static int MergeFresh(System.Collections.Generic.Dictionary<string, float> add)
        {
            LoadFile(); int n = 0; var gs = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in add) { if (string.IsNullOrEmpty(kv.Key) || float.IsNaN(kv.Value)) continue; saved[kv.Key] = kv.Value; n++; if (kv.Key.Length >= 32) gs.Add(kv.Key.Substring(0, 32)); }
            if (n == 0) return 0;
            dirty = true;
            var drop = new System.Collections.Generic.List<long>();
            foreach (var kv in applied) if (kv.Value != null && kv.Value.Length >= 32 && gs.Contains(kv.Value.Substring(0, 32))) drop.Add(kv.Key);
            foreach (var k in drop) applied.Remove(k);
            return n;
        }
        // 0.42.1 (Andre: the proto4's front bearings at wrong angles; the Wrench's log showed every mirrored Mini Bearing of proto3 / proto4 with
        // MAX 1, MIN 0, SPEED 0.125 and the angle output 0 — the Mini Bearing's defaults (MAX 0.1, MIN 0.125, SPEED 0, output 1) one place off:
        // the old SC_MiniBearing M kept five controls after 0.40 (a packaging mistake) and they were stored under each other's keys). A
        // mirrored Mini Bearing with exactly those four values gets the defaults back, once; the M prefab now has the normal one's controls.
        static ulong hMiniM, hMiniGyroM; static bool repairHashes; static readonly System.Collections.Generic.HashSet<string> repaired = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        public static void RepairMiniM(EntityManager em, Entity block, ulong h = 0)
        {
            if (!repairHashes) { repairHashes = true; hMiniM = Ecs.HashPrefab("SC_MiniBearing M"); hMiniGyroM = Ecs.HashPrefab("SC_MiniGyroBearing M"); }
            if (h == 0) { try { h = Ecs.Prefab(em, block); } catch (Exception) { return; } }
            if (h == 0 || (h != hMiniM && h != hMiniGyroM)) return;
            if (!Multi.Authoritative(em)) return;
            string g; try { g = Ecs.Guid(em, block); } catch (Exception) { return; }
            if (string.IsNullOrEmpty(g) || repaired.Contains(g)) return;
            repaired.Add(g); LoadFile();
            bool Is(string k, float v) => saved.TryGetValue(k, out var x) && Math.Abs(x - v) < 1e-4f;
            if (!(Is(g, 1f) && Is(g + "|min", 0f) && Is(g + "|spd", 0.125f) && Is(g + "|sw", 0f))) return;
            saved[g] = 0.1f; saved[g + "|min"] = 0.125f; saved[g + "|spd"] = 0f; saved[g + "|sw"] = 1f; dirty = true;
            var drop = new System.Collections.Generic.List<long>(); foreach (var kv in applied) if (kv.Value != null && kv.Value.StartsWith(g, StringComparison.Ordinal)) drop.Add(kv.Key);
            foreach (var k in drop) applied.Remove(k);
            ModLog.Info("knobs: mirrored Mini Bearing " + block.Index + " (" + g.Substring(0, 8) + "…): its values were stored one place off (MAX 1, MIN 0, SPEED 0.125, output 0) — back to the defaults (MAX 45°, MIN 45°, speed from the config, output in degrees)");
        }
        /// <summary>0.31.40 (Ship Share): a copy of every stored value (key = "{SCGuid}" or "{SCGuid}|{suffix}").</summary>
        public static System.Collections.Generic.Dictionary<string, float> Snapshot() { LoadFile(); return new System.Collections.Generic.Dictionary<string, float>(saved); }
        /// <summary>0.31.40 (Ship Share): values that came with an imported ship (its blocks have new SCGuids, so nothing of the player's is
        /// replaced). Written to knobs.txt at once. Returns how many were added.</summary>
        public static int Merge(System.Collections.Generic.Dictionary<string, float> add)
        {
            LoadFile(); int n = 0;
            foreach (var kv in add) { if (string.IsNullOrEmpty(kv.Key) || float.IsNaN(kv.Value)) continue; saved[kv.Key] = kv.Value; n++; }
            if (n > 0) { dirty = true; tStore = 99f; Store(0f); }
            return n;
        }
        /// <summary>Remote control, delivery 2: a value kept in knobs.txt under "{SCGuid}|{suffix}" that belongs to no actionable (the Remote
        /// Computer's start state per row, set on the phone in the garage). false = nothing stored (or this machine is a client).</summary>
        /// <summary>0.40.0: once a second in the garage (after the actionables' map): the bearings whose model has no input switch / SPRING knob
        /// any more get them from the Wrench's stored values (which ports are open, the torsion coil), and the Arm Bearings are tracked
        /// (their lean limits drive the arm drawn at rest).</summary>
        static void StoredGarage(EntityManager em)
        {
            var inSw = new System.Collections.Generic.HashSet<long>(); foreach (var v in inSwitchesMod.Values) inSw.Add(Ecs.K(v.block));
            var spr = new System.Collections.Generic.HashSet<long>(); foreach (var v in springKnobsMod.Values) spr.Add(Ecs.K(v));
            var done = new System.Collections.Generic.HashSet<long>();
            foreach (var kv in knobsMod)
            {
                var b = kv.Value.block; if (!kv.Value.bearing || !Ecs.Alive(em, b) || !done.Add(Ecs.K(b)) || JointSystem.HasJoint(b)) continue;
                ulong h; try { h = Ecs.Prefab(em, b); } catch (Exception) { continue; }
                JointSystem.KindFromHash(h, out _, out _, out var name);
                if (!inSw.Contains(Ecs.K(b))) JointInputs.Apply(em, b, name, StoredOr(em, b, "inp", 0f) >= 0.5f);
                if (!spr.Contains(Ecs.K(b)) && name != null && !name.StartsWith("SC_Mini")) BearingCoil.Show(em, b, SpringOf(StoredOr(em, b, "spr", 0f)) > 0f);
                if (JointSystem.IsArmBlock(em, b)) JointSystem.ArmTrack(b);
            }
        }
        /// <summary>0.40.0: the text a knob / switch that left the model would show (the Wrench's row label).</summary>
        internal static string WrenchText(string suffix, bool spin, float v, float vMax)
        {
            switch (suffix)
            {
                case "min": return MinHint(spin, (int)ServoMinDegreesOf(v));
                case "spd": return SpeedHint(SpeedOf(v));
                case "spr": return SpringHint(SpringOf(v));
                case "sw": return Text(v >= 0.5f ? "SC_Bearing_SwitchDegrees" : "SC_Bearing_SwitchNorm", v >= 0.5f ? "Angle out: degrees" : "Angle out: -1..1");
                case "inp": return Text(v >= 0.5f ? "SC_Bearing_InputSide" : "SC_Bearing_InputBottom", v >= 0.5f ? "Input: side port" : "Input: bottom ports");
            }
            return suffix;
        }
        /// <summary>0.40.0: a setting that left the model (Wrench): its stored value, or the default the knob had.</summary>
        public static float StoredOr(EntityManager em, Entity block, string suffix, float def) => StoredValue(em, block, suffix, out var v) ? v : def;
        /// <summary>0.40.0: the bearing's INPUT switch (Entity.Null when the model has none: the Wrench keeps it as "inp").</summary>
        public static Entity FindInSwitch(EntityManager em, Entity block)
        {
            if (!Prepare() || tiToggle.Value == 0) return Entity.Null;
            foreach (var f in Ecs.Children(em, block)) if (Ecs.HasC(em, f, tiToggle) && IsSideSwitch(em, block, f)) return f;
            return Entity.Null;
        }
        /// <summary>0.40.0: angle output in degrees? The switch on the model, or the Wrench's "sw" (default on).</summary>
        public static bool AngleDegrees(EntityManager em, Entity block, Entity sw) => Ecs.Alive(em, sw) ? SwitchOn(em, sw) : StoredOr(em, block, "sw", 1f) >= 0.5f;
        public static bool StoredValue(EntityManager em, Entity block, string suffix, out float v)
        {
            v = 0f;
            if (!Multi.Authoritative(em))
            {
                // 0.43.0u: on a client, what the host told about its blocks (TellStep) — nothing of this machine's own file
                if (remote.Count == 0) return false;
                string rg; try { rg = Ecs.Guid(em, block); } catch (Exception) { rg = ""; }
                return !string.IsNullOrEmpty(rg) && remote.TryGetValue(rg + "|" + suffix, out v);
            }
            LoadFile();
            string guid; try { guid = Ecs.Guid(em, block); } catch (Exception) { guid = ""; }
            if (string.IsNullOrEmpty(guid)) return false;
            return saved.TryGetValue(guid + "|" + suffix, out v);
        }
        // ---------------------------------------------------------------- 0.43.0u (Andre, second test with another player: "I think the other
        // player has different settings ... maybe the ship share has to run for the other player when he joins"). The values the Wrench keeps
        // live in the HOST's knobs.txt; a client had none of them, so its Wrench (read only there) showed the defaults and its balls had the
        // default look. The host now tells every client the stored values of the blocks that are in the world: all of them when a player's
        // first hello arrives, then whatever changes (every 2 s). A client keeps them in memory only (its own file is not touched) and
        // StoredValue answers from them.
        static readonly System.Collections.Generic.Dictionary<string, float> remote = new System.Collections.Generic.Dictionary<string, float>(StringComparer.Ordinal);
        static int remoteSaid = -1;
        public static void RemoteSet(string key, float v) { remote[key] = v; }
        public static void RemoteClear() { if (remote.Count > 0) ModLog.Info("multiplayer: the host's block settings kept here (" + remote.Count + ") are dropped (left the network)"); remote.Clear(); remoteSaid = -1; }
        public static void RemoteSaid(int got)
        {
            if (got <= 0) return;
            if (remoteSaid < 0 || JointSystem.DetailedLog) ModLog.Info("multiplayer: " + got + " stored setting(s) of the host's blocks received (" + remote.Count + " kept) — the Wrench shows the host's values here (read only) and the mod's blocks look like the host's");
            remoteSaid = remote.Count;
        }
        static readonly System.Collections.Generic.Dictionary<string, float> told = new System.Collections.Generic.Dictionary<string, float>(StringComparer.Ordinal);
        static readonly System.Collections.Generic.HashSet<string> tellSkip = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        static System.Collections.Generic.HashSet<string> tellWorld; static EntityQuery qTellGuid; static IntPtr qTellWorld; static int tellCount = -1, tellEpoch = -1; static float tTell = 9f, tTellFull = 99f; static bool tellSaid;
        /// <summary>Host, once a frame while there are other players: tells them the stored values of the blocks in the world.</summary>
        public static void TellStep(EntityManager em, float dt)
        {
            if (!Multi.Authoritative(em) || !ModNet.HasPeers) { if (told.Count > 0) { told.Clear(); tellSkip.Clear(); } tellEpoch = -1; tTell = 9f; return; }
            tTell += dt; tTellFull += dt; if (tTell < 2f) return; tTell = 0f;
            LoadFile();
            if (ModNet.PeerEpoch != tellEpoch) { tellEpoch = ModNet.PeerEpoch; told.Clear(); }   // someone new: everything again
            var w = World.DefaultGameObjectInjectionWorld; if (w == null || !w.IsCreated) return;
            if (qTellWorld != w.Pointer)
            {
                var ti = TypeManager.GetTypeIndex(Il2CppInterop.Runtime.Il2CppType.Of<SCGuid>());
                var a = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ComponentType>(1); a[0] = ComponentType.ReadOnly(ti);
                qTellGuid = em.CreateEntityQuery(a); qTellWorld = w.Pointer; tellCount = -1;
            }
            int n = qTellGuid.CalculateEntityCountWithoutFiltering();
            if (tellWorld == null || n != tellCount || tTellFull >= 20f)
            {
                tellCount = n; tTellFull = 0f; tellSkip.Clear();
                tellWorld = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
                foreach (var e in Ecs.QueryList(qTellGuid)) { var g = Ecs.Guid(em, e); if (g.Length == 32) tellWorld.Add(g); }
            }
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, float>> batch = null;
            foreach (var kv in saved)
            {
                if (kv.Key.Length < 34 || kv.Key[32] != '|') continue;                // (a knob's own value: the game syncs those)
                if (told.TryGetValue(kv.Key, out var o) && o == kv.Value) continue;
                if (tellSkip.Contains(kv.Key)) continue;
                if (!tellWorld.Contains(kv.Key.Substring(0, 32))) { tellSkip.Add(kv.Key); continue; }
                (batch ??= new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, float>>()).Add(kv);
            }
            if (batch == null) return;
            foreach (var kv in batch) told[kv.Key] = kv.Value;
            ModNet.SendSettings(batch);
            if (!tellSaid || batch.Count > 50 || JointSystem.DetailedLog) { tellSaid = true; ModLog.Info("multiplayer: " + batch.Count + " stored setting(s) of the blocks in the world told to the other player(s) (their Wrench shows them, read only)"); }
        }
        /// <summary>0.43.0 (BlockFriction): every block that has a stored value under this suffix, SCGuid -> value; the ones within eps of
        /// skip are left out (a block put back to the default).</summary>
        public static void Suffixed(string suffix, System.Collections.Generic.Dictionary<string, float> into, float skip, float eps)
        {
            LoadFile(); into.Clear(); string end = "|" + suffix;
            foreach (var kv in saved)
                if (kv.Key.Length == 33 + suffix.Length && kv.Key.EndsWith(end, StringComparison.Ordinal) && !float.IsNaN(kv.Value) && Math.Abs(kv.Value - skip) > eps) into[kv.Key.Substring(0, 32)] = kv.Value;
        }
        /// <summary>Remote control, delivery 2: stores a value under "{SCGuid}|{suffix}" (written to knobs.txt by Store within 2 s). Host / solo only.</summary>
        public static bool StoreValue(EntityManager em, Entity block, string suffix, float v)
        {
            if (!Multi.Authoritative(em)) return false;
            LoadFile();
            string guid; try { guid = Ecs.Guid(em, block); } catch (Exception) { guid = ""; }
            if (string.IsNullOrEmpty(guid)) return false;
            string k = guid + "|" + suffix;
            if (!saved.TryGetValue(k, out var cur) || Math.Abs(cur - v) > 0.0005f) { saved[k] = v; dirty = true; }
            return true;
        }

        /// <summary>Every 0.5 s: knobs of our blocks that are NOT in a Joint (garage): tooltip + persistence.</summary>
        // 0.20.1: the scan of ALL actionables (BlockOfActionable + SCPrefab of each) only every 1 s; every 0.1 s it reads only the knobs
        // already known to belong to a block of ours (the 0.1 s step on a big ship scanned hundreds of the game's buttons)
        static readonly System.Collections.Generic.Dictionary<long, (Entity block, bool bearing, bool spin, float stroke)> knobsMod = new System.Collections.Generic.Dictionary<long, (Entity, bool, bool, float)>();
        static readonly System.Collections.Generic.Dictionary<long, Entity> speedKnobsMod = new System.Collections.Generic.Dictionary<long, Entity>();   // 0.32.10
        static readonly System.Collections.Generic.Dictionary<long, Entity> springKnobsMod = new System.Collections.Generic.Dictionary<long, Entity>();   // 0.38.13
        static readonly System.Collections.Generic.Dictionary<long, (Entity block, bool spin)> minKnobsMod = new System.Collections.Generic.Dictionary<long, (Entity, bool)>();   // 0.32.0
        static readonly System.Collections.Generic.Dictionary<long, Entity> switchesMod = new System.Collections.Generic.Dictionary<long, Entity>();   // 0.23.1: angle output switch
        static readonly System.Collections.Generic.Dictionary<long, (Entity block, string name)> inSwitchesMod = new System.Collections.Generic.Dictionary<long, (Entity, string)>();   // 0.33.0: the bearings' input switch
        static float tMap = 9f, tLast = -1f;
        public static unsafe void GarageStep(EntityManager em)
        {
            if (!Prepare()) return;
            float now = UnityEngine.Time.unscaledTime; tMap += tLast < 0f ? 9f : now - tLast; tLast = now;
            if (tMap >= 1f)
            {
                tMap = 0f; knobsMod.Clear(); minKnobsMod.Clear(); speedKnobsMod.Clear(); springKnobsMod.Clear(); switchesMod.Clear(); inSwitchesMod.Clear(); turretKnobs.Clear(); turretTmp.Clear(); turretBlock.Clear();
                ModLog.Trace("knobs: listing the world's actionables");
                Entity[] knobs; try { knobs = BeaconIcon.AllActionables(em); } catch (Exception) { return; }
                ModLog.Trace("knobs: " + knobs.Length + " actionable(s) to look at");
                foreach (var kn in knobs)
                {
                    if (ModLog.Tracing) ModLog.Trace("knobs: actionable " + kn.Index + ":" + kn.Version + " — owner?");
                    var block = BeaconIcon.BlockOfActionable(em, kn); if (Ecs.IsNull(block) || !Ecs.Alive(em, block)) continue;
                    if (ModLog.Tracing) ModLog.Trace("knobs: actionable " + kn.Index + " owner " + block.Index + " — prefab?");
                    ulong h; try { h = Ecs.Prefab(em, block); } catch (Exception) { continue; }
                    if (ModLog.Tracing) ModLog.Trace("knobs: actionable " + kn.Index + " prefab ok");
                    if (tiKnobC.Value != 0 && Ecs.HasC(em, kn, tiKnobC) && JointSystem.KindFromHash(h, out var tpT, out _, out _) && tpT == Kind.TurretSeat)
                    {
                        float x = 0f; try { Ecs.Axes(em, block, out var ex, out _, out _); x = Ecs.Dot(Ecs.Sub(Ecs.Position(em, kn), Ecs.Position(em, block)), ex); } catch (Exception) { continue; }
                        long kb = Ecs.K(block); if (!turretTmp.TryGetValue(kb, out var lt)) turretTmp[kb] = lt = new System.Collections.Generic.List<(Entity, float)>();
                        lt.Add((kn, x)); turretBlock[kb] = block; continue;
                    }
                    // 0.32.0: the pilot seat and the gyroscope keep their own actionables (PilotSeat.cs / GyroSensor.cs) — in the garage too
                    // 0.36.1 (Andre: "the tooltip of the reaction wheel's switches is not showing"): the Reaction Wheel (Gyro, 1) keeps its two
                    // hold switches itself as well, but only a LAUNCHED wheel was ever tracked — in the garage nobody wrote their hints
                    if (JointSystem.KindFromHash(h, out var kx, out var sx, out _) && (kx == Kind.Pilot || (kx == Kind.Gyro && (sx == 0f || sx == 1f || sx == 2f))))   // 0.37.1: + the Stabilizers (their HOLD HEADING switch)
                    { if (kx == Kind.Pilot) JointSystem.PilotTrack(block); else if (sx == 2f) JointSystem.StabTrack(block); else if (sx == 1f) JointSystem.WheelTrack(block); else JointSystem.GyroTrack(block); continue; }
                    if (!JointSystem.BlockWithKnob(h, out _, out var bearing, out var spin, out var strokeP)) continue;
                    if (bearing) { try { RepairMiniM(em, block, h); } catch (Exception) { } }   // 0.42.1
                    // 0.33.0: the bearing's INPUT switch (bottom inputs / side input) — its own list, hint and stored value
                    if (bearing && tiToggle.Value != 0 && Ecs.HasC(em, kn, tiToggle) && IsSideSwitch(em, block, kn))
                    { JointSystem.KindFromHash(h, out _, out _, out var bname); inSwitchesMod[Ecs.K(kn)] = (block, bname); continue; }
                    // 0.23.1 (Andre: "the bearing's switch has the wrong text"): the bearing has TWO actionables — the angle output
                    // switch landed here and took the knob's hint and stored value. Now it goes to its own list.
                    if (tiToggle.Value != 0 && Ecs.HasC(em, kn, tiToggle)) { switchesMod[Ecs.K(kn)] = block; continue; }
                    int role = bearing ? Role(em, block, kn) : 0;
                    if (role == 1) { minKnobsMod[Ecs.K(kn)] = (block, spin); continue; }   // 0.32.0
                    if (role == 2) { speedKnobsMod[Ecs.K(kn)] = block; continue; }          // 0.32.10
                    if (role == 3) { JointSystem.ArmTrack(block); continue; }               // 0.36.0: the Arm Bearing's arm knobs (ArmBearing.cs)
                    if (role == 4) { springKnobsMod[Ecs.K(kn)] = block; continue; }         // 0.38.13: the Bearing's SPRING knob
                    knobsMod[Ecs.K(kn)] = (block, bearing, spin, strokeP);
                }
            }
            if (turretTmp.Count > 0) TurretMap();
            if (tMap == 0f) { try { StoredGarage(em); } catch (Exception ex) { ModLog.Warn("knobs: wrench settings in the garage: " + ex.Message); } }
            ModLog.Trace("knobs: map ready (" + knobsMod.Count + " knob(s), " + switchesMod.Count + " switch(es))");
            foreach (var kv in knobsMod)
            {
                var kn = Ecs.OfKey(kv.Key); var block = kv.Value.block; bool bearing = kv.Value.bearing, spin = kv.Value.spin; float strokeMaxP = kv.Value.stroke;
                if (!Ecs.Alive(em, kn) || !Ecs.Alive(em, block)) continue;
                if (JointSystem.HasJoint(block)) continue;   // in the simulation the Joint takes care of it
                float v = ReadValue(em, kn); if (float.IsNaN(v)) continue;
                v = Persist(em, kn, block, v);
                long k = Ecs.K(kn); garageHint.TryGetValue(k, out var before);
                if (!bearing && JointSystem.IsSuspBlock(em, block))
                {
                    float hz = JointSystem.SuspFreqOf(v); int key = 500000 + (int)Math.Round(hz * 10f);
                    if (key != before) { garageHint[k] = key; Hint(em, kn, SuspHint(hz)); }
                }
                else if (bearing)
                {
                    int g = (int)ServoDegreesOf(v);
                    if (g != before) { garageHint[k] = g; Hint(em, kn, Text(spin ? "SC_GyroBearing_KnobServo" : "SC_Bearing_KnobServo", spin ? "Offset max: +{0}°" : "Servo max: +{0}°").Replace("{0}", g.ToString())); }
                }
                else
                {
                    int pct = (int)Math.Round(StrokeFraction(v) * 100f); float strokeM = Garage.ExtOf(block); if (strokeM <= 0.0005f) strokeM = strokeMaxP;   // 0.22.5: no Piston End = the piston's max stroke
                    int key = pct * 100000 + (int)Math.Round(strokeM * 100f);
                    if (key != before) { garageHint[k] = key; Hint(em, kn, Text("SC_Piston_KnobStroke", "Stroke: {0}%").Replace("{0}", pct.ToString()) + Meters(pct, strokeM)); }
                }
            }
            // 0.32.0: the bearings' MIN knobs (after the MAX knobs: a new one is seeded with its block's MAX angle)
            foreach (var kv in minKnobsMod)
            {
                var kn = Ecs.OfKey(kv.Key); var block = kv.Value.block;
                if (!Ecs.Alive(em, kn) || !Ecs.Alive(em, block)) continue;
                if (JointSystem.HasJoint(block)) continue;
                float v = ReadValue(em, kn); if (float.IsNaN(v)) continue;
                float vMax = SavedMax(em, block);
                v = Persist(em, kn, block, v, "min", float.IsNaN(vMax) ? float.NaN : MinSeedOf(vMax));
                int g = (int)ServoMinDegreesOf(v); long k = Ecs.K(kn); garageHint.TryGetValue(k, out var before);
                if (before != g + 2000) { garageHint[k] = g + 2000; Hint(em, kn, MinHint(kv.Value.spin, g)); }
            }
            // 0.32.10: the bearings' SPEED knobs
            foreach (var kv in speedKnobsMod)
            {
                var kn = Ecs.OfKey(kv.Key); var block = kv.Value;
                if (!Ecs.Alive(em, kn) || !Ecs.Alive(em, block)) continue;
                if (JointSystem.HasJoint(block)) continue;
                float v = ReadValue(em, kn); if (float.IsNaN(v)) continue;
                v = Persist(em, kn, block, v, "spd");
                int key = SpeedKey(SpeedOf(v)) + 300000; long k = Ecs.K(kn); garageHint.TryGetValue(k, out var before);
                if (before != key) { garageHint[k] = key; Hint(em, kn, SpeedHint(SpeedOf(v))); }
            }
            // 0.38.13: the Bearing's SPRING knob (and its coil)
            foreach (var kv in springKnobsMod)
            {
                var kn = Ecs.OfKey(kv.Key); var block = kv.Value;
                if (!Ecs.Alive(em, kn) || !Ecs.Alive(em, block)) continue;
                if (JointSystem.HasJoint(block)) continue;
                float v = ReadValue(em, kn); if (float.IsNaN(v)) continue;
                v = Persist(em, kn, block, v, "spr");
                float hz = SpringOf(v); int key = (int)Math.Round(hz * 10f) + 700000; long k = Ecs.K(kn); garageHint.TryGetValue(k, out var before);
                if (before != key) { garageHint[k] = key; Hint(em, kn, SpringHint(hz)); }
                BearingCoil.Show(em, block, hz > 0f);
            }
            foreach (var kv in turretKnobs)
            {
                var kn = Ecs.OfKey(kv.Key); var block = kv.Value.block; int i = kv.Value.i;
                if (!Ecs.Alive(em, kn) || !Ecs.Alive(em, block)) continue;
                float v = ReadValue(em, kn); if (float.IsNaN(v)) continue;
                v = Persist(em, kn, block, v, TurretSuffix[i]);
                int g = TurretDegrees(i, v); long kb = Ecs.K(block);
                if (!turretLimits.TryGetValue(kb, out var l)) turretLimits[kb] = l = new[] { -1, -1, -1 };
                if (l[i] != g) { if (DetailedLogKnob && l[i] >= 0) ModLog.Info("turret seat " + block.Index + ": " + TurretSuffix[i] + " limit " + l[i] + " -> " + g + " degrees"); l[i] = g; }
                long k = Ecs.K(kn); garageHint.TryGetValue(k, out var before);
                if (before != g + 1000) { garageHint[k] = g + 1000; Hint(em, kn, TurretHint(i, g)); }
            }
            // 0.23.1: angle output switch — its own hint and a value stored per block (the game doesn't save a generic block's actionable)
            ModLog.Trace("knobs: knobs done");
            foreach (var kv in switchesMod)
            {
                var sw = Ecs.OfKey(kv.Key); var block = kv.Value;
                if (!Ecs.Alive(em, sw) || !Ecs.Alive(em, block)) continue;
                float v = ReadValue(em, sw); if (float.IsNaN(v)) continue;
                v = Persist(em, sw, block, v, "sw");
                bool degrees = !(v < 0.5f); long k = Ecs.K(sw); int wants = degrees ? 1 : 2;
                if (!garageHint.TryGetValue(k, out var before) || before != wants)
                { garageHint[k] = wants; Hint(em, sw, Text(degrees ? "SC_Bearing_SwitchDegrees" : "SC_Bearing_SwitchNorm", degrees ? "Angle out: degrees" : "Angle out: -1..1")); }
            }
            // 0.33.0: the bearings' input switch — which side takes the servo signal; JointInputs closes the other side's ports and slides the lids
            foreach (var kv in inSwitchesMod)
            {
                var sw = Ecs.OfKey(kv.Key); var block = kv.Value.block;
                if (!Ecs.Alive(em, sw) || !Ecs.Alive(em, block)) continue;
                float v = ReadValue(em, sw); if (float.IsNaN(v)) continue;
                v = Persist(em, sw, block, v, "inp");
                bool side = !(v < 0.5f); long k = Ecs.K(sw); int wants = side ? 11 : 12;
                if (!garageHint.TryGetValue(k, out var before) || before != wants)
                { garageHint[k] = wants; Hint(em, sw, Text(side ? "SC_Bearing_InputSide" : "SC_Bearing_InputBottom", side ? "Input: side port" : "Input: bottom ports")); }
                try { JointInputs.Apply(em, block, kv.Value.name, side); } catch (Exception ex) { if (inWarn++ < 5) ModLog.Warn("bearing inputs: block " + block.Index + ": " + ex.Message); }
            }
            try { JointInputs.Flush(em); } catch (Exception ex) { if (inWarn++ < 5) ModLog.Warn("bearing inputs (cable update): " + ex.Message); }
            ModLog.Trace("knobs: switches done");
            if (garageHint.Count > 4096) garageHint.Clear();
        }
        static readonly System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<(Entity kn, float x)>> turretTmp = new System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<(Entity, float)>>();
        static readonly System.Collections.Generic.Dictionary<long, Entity> turretBlock = new System.Collections.Generic.Dictionary<long, Entity>();
        /// <summary>0.25.0: the knobs of each turret seat, in decreasing X order = yaw, pitch up, pitch down.</summary>
        static void TurretMap()
        {
            foreach (var kv in turretTmp)
            {
                var list = kv.Value; var block = turretBlock[kv.Key];
                if (list.Count < 3)
                {
                    if (turretLogged.Add(kv.Key)) ModLog.Warn("turret seat " + block.Index + ": " + list.Count + " knob(s), expected 3 — rebuild the bundle in the Modkit (the limits stay at yaw free / 135 up / 30 down)");
                    continue;
                }
                list.Sort((a, b) => b.x.CompareTo(a.x));
                for (int i = 0; i < 3; i++) turretKnobs[Ecs.K(list[i].kn)] = (block, i);
                if (turretLogged.Add(kv.Key)) ModLog.Info("turret seat " + block.Index + ": limit knobs = entities " + list[0].kn.Index + " (turn), " + list[1].kn.Index + " (up), " + list[2].kn.Index + " (down); x " + list[0].x.ToString("F2") + " / " + list[1].x.ToString("F2") + " / " + list[2].x.ToString("F2"));
            }
        }
        static int inWarn;
        public static void Forget() { JointInputs.Forget(); inSwitchesMod.Clear(); applied.Clear(); garageHint.Clear(); knobsMod.Clear(); minKnobsMod.Clear(); speedKnobsMod.Clear(); springKnobsMod.Clear(); switchesMod.Clear(); turretKnobs.Clear(); turretLogged.Clear(); tMap = 9f; }
        static string Text(string key, string defaultValue)
        {
            try { var loc = Localization._cachedInstance; if (loc != null && loc._map != null && loc._map.ContainsKey(key)) return loc._map[key]; } catch (Exception) { }
            return defaultValue;
        }
    }
}
