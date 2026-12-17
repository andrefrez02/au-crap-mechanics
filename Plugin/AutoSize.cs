using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.35.0 — [Physics] auto_size (Andre: "the mod should size itself as the ship is built... people download the mod with the
    /// default config and get frustrated without knowing the ship did not work because a setting is too weak or too strong"; his answers
    /// in the form: every block that applies a force and has no size variants the way the motors do; mass first AND raise it when it
    /// gave way; the player's own value wins; on by default).
    ///
    /// What is sized, and only while the setting is at the mod's DEFAULT (a value the player typed for that ship always wins):
    ///   [Physics] base_reinforcement  — the game joints holding a bearing / piston to its base: x (vehicle mass / 2 t), and x2 whenever
    ///                                   one of them is seen past half of its breaking strain (x4 if the joint came undone near it);
    ///   [Bearing] servo_impulse       — (rigid_joints off) the weight of what it carries x its arm, three times over;
    ///   [Piston] max_impulse          — (rigid_joints off) the weight of what it carries plus 5 m/s2, three times over;
    ///   [Reaction Wheel] torque, capacity — enough to turn its part at 1 rad/s2;
    ///   [Stabilizer] torque           — x (vehicle mass / 7 t), and x1.5 whenever it spent a second at full torque still leaning 15 degrees.
    /// Nothing ever goes under the default. The Reaction Wheel and the Stabilizer ask for more power as they grow (x the square root of
    /// the factor, never past 90% of the limit of the cable on their power port). The motors are left alone: their sizes are their strength.
    /// What was learnt in flight is kept per block (config/CrapMechanics/autosize.txt, by the block's id), so the next launch starts there.</summary>
    internal static class AutoSize
    {
        public static bool On = true;
        /// <summary>On, and that setting is at its default.</summary>
        public static bool Reinforce, Servo, Piston, Wheel, Stab;
        public const float RefMass = 7000f, RefMassJoint = 2000f;

        static Dictionary<string, float> learned; static bool dirty; static float tDirty; static int warned, bumpLogs;
        static string FilePath() => Path.Combine(BepInEx.Paths.ConfigPath, PluginInfo.PluginName, "autosize.txt");
        static void Load()
        {
            if (learned != null) return;
            learned = new Dictionary<string, float>(StringComparer.Ordinal);
            try
            {
                var f = FilePath(); if (!File.Exists(f)) return;
                foreach (var l in File.ReadAllLines(f))
                {
                    if (l.Length == 0 || l[0] == '#') continue;
                    int eq = l.IndexOf('='); if (eq < 1) continue;
                    if (float.TryParse(l.Substring(eq + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 1f) learned[l.Substring(0, eq)] = v;
                }
                if (learned.Count > 0) ModLog.Info("auto size: " + learned.Count + " block(s) with a factor learnt in earlier flights (" + f + ")");
            }
            catch (Exception ex) { ModLog.Warn("auto size: reading: " + ex.Message); }
        }
        static string Key(EntityManager em, Entity block, string what)
        {
            string g = null; try { g = Ecs.Guid(em, block); } catch (Exception) { }
            return g != null && g.Length == 32 ? g + "|" + what : null;
        }
        /// <summary>The factor (1 or more) this block learnt in earlier flights for that setting.</summary>
        public static float Learned(EntityManager em, Entity block, string what)
        {
            Load(); var k = Key(em, block, what);
            return k != null && learned.TryGetValue(k, out var v) ? v : 1f;
        }
        /// <summary>It gave way: the block's factor goes up (never past max). Returns the new factor.</summary>
        public static float Bump(EntityManager em, Entity block, string what, float mult, float max, string why)
        {
            Load(); var k = Key(em, block, what); if (k == null) return 1f;
            float old = learned.TryGetValue(k, out var v) ? v : 1f, now = Math.Min(max, old * mult);
            if (now <= old) return old;
            learned[k] = now; dirty = true; tDirty = 0f;
            if (bumpLogs++ < 60) ModLog.Info("auto size: block " + block.Index + " " + what + " x" + old.ToString("0.##") + " -> x" + now.ToString("0.##") + " (" + why + "); kept for the next launches");
            return now;
        }
        public static void Step(float dt)
        {
            if (!dirty) return;
            tDirty += dt; if (tDirty < 3f) return;
            dirty = false;
            try
            {
                var keys = new List<string>(learned.Keys); keys.Sort(StringComparer.Ordinal);
                var sb = new StringBuilder("# Crap Mechanics, [Physics] auto_size: what each block learnt in flight (block id|setting = factor over the size by mass).\n# Delete a line (or the file) and that block starts from the size by mass again.\n");
                foreach (var k in keys) sb.Append(k).Append('=').Append(learned[k].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath()));
                File.WriteAllText(FilePath(), sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { if (warned++ < 3) ModLog.Warn("auto size: saving: " + ex.Message); }
        }
    }

    internal partial class Joint
    {
        public float autoMass, tAuto = -99f, autoImpulse, tAutoImpulse = -99f; public int autoLogs;
    }

    internal static partial class JointSystem
    {
        /// <summary>What the base joints of this bearing / piston are multiplied by.</summary>
        static float ReinforceMult(EntityManager em, Joint j)
        {
            if (!AutoSize.Reinforce) return BaseReinforce;
            float m = 0f; try { m = TipVehicleMass(em, j.partA); } catch (Exception) { }
            if (m > j.autoMass) j.autoMass = m;
            return BaseReinforce * Math.Max(1f, j.autoMass / AutoSize.RefMassJoint) * AutoSize.Learned(em, j.block, "reinf");
        }
        /// <summary>Watch (every frame of an active joint): every 2 s, did the vehicle grow or did a base joint come close to breaking?</summary>
        static void AutoReinforceCheck(EntityManager em, Joint j)
        {
            float now = UnityEngine.Time.time; if (now - j.tAuto < 2f) return; j.tAuto = now;
            bool again = false;
            if (j.strainMaxBf > 0f && j.strainMax / j.strainMaxBf > 0.5f)
            {
                float pct = 100f * j.strainMax / j.strainMaxBf;
                AutoSize.Bump(em, j.block, "reinf", 2f, 4096f, "a joint holding it to its base reached " + pct.ToString("F0") + "% of breaking");
                again = true;
            }
            float m = 0f; try { m = TipVehicleMass(em, j.partA); } catch (Exception) { }
            if (m > j.autoMass * 1.2f) again = true;
            if (!again) return;
            float before = j.autoMass;
            Reinforce(em, j);
            if (j.autoLogs++ < 4) ModLog.Info(j.name + " " + j.block.Index + ": auto size — base joints x" + ReinforceMult(em, j).ToString("F0") + " (vehicle " + j.autoMass.ToString("F0") + " kg" + (before > 0f && j.autoMass > before * 1.2f ? ", was " + before.ToString("F0") : "") + ", learnt x" + AutoSize.Learned(em, j.block, "reinf").ToString("0.##") + ")");
        }
        /// <summary>The joint came undone: if a base joint was close to breaking, the next launch starts stronger.</summary>
        static void AutoOnUndo(EntityManager em, Joint j)
        {
            if (!AutoSize.Reinforce || j.state != 2 || !(j.strainMaxBf > 0f) || j.strainMax / j.strainMaxBf < 0.8f) return;
            try { AutoSize.Bump(em, j.block, "reinf", 4f, 4096f, "it came undone with a base joint at " + (100f * j.strainMax / j.strainMaxBf).ToString("F0") + "% of breaking"); } catch (Exception) { }
        }

        /// <summary>Mass (kg) of the side this joint carries — the lighter of the two sides once the joint itself is taken out — and the
        /// distance (m) from the joint to that side's centre of mass.</summary>
        static unsafe bool Carried(EntityManager em, Joint j, out float mass, out float arm)
        {
            mass = 0f; arm = 0f;
            if (Ecs.IsNull(j.partA) || Ecs.IsNull(j.partB)) return false;
            float mA = SideMass(em, j, j.partA, out var cA), mB = SideMass(em, j, j.partB, out var cB);
            if (!(mA > 0f) || !(mB > 0f)) return false;
            Ecs.Pose(em, j.block, out var pos, out _);
            if (mB <= mA) { mass = mB; arm = Ecs.Len(Ecs.Sub(cB, pos)); } else { mass = mA; arm = Ecs.Len(Ecs.Sub(cA, pos)); }
            return true;
        }
        static unsafe float SideMass(EntityManager em, Joint skip, Entity start, out float3 com)
        {
            var seen = new HashSet<long> { Ecs.K(start) }; var list = new List<Entity> { start };
            bool grew = true; int guard = 0;
            while (grew && guard++ < 64)
            {
                grew = false;
                foreach (var o in allJoints.Values)
                {
                    if (o == skip || o.state != 2 || Ecs.IsNull(o.partA) || Ecs.IsNull(o.partB)) continue;
                    bool a = seen.Contains(Ecs.K(o.partA)), b = seen.Contains(Ecs.K(o.partB));
                    if (a == b) continue;
                    var other = a ? o.partB : o.partA; seen.Add(Ecs.K(other)); list.Add(other); grew = true;
                }
            }
            float m = 0f; com = default;
            foreach (var p in list)
            {
                if (!Ecs.Alive(em, p) || !Ecs.HasC(em, p, Ecs.tiMass) || !Ecs.HasC(em, p, Ecs.tiLT)) continue;
                var pm = (PhysicsMass*)Ecs.RO(em, p, Ecs.tiMass); if (!(pm->InverseMass > 0f)) continue;
                float mp = 1f / pm->InverseMass; com = Ecs.Add(com, Ecs.Mul(Ecs.CenterOfMass(em, p), mp)); m += mp;
            }
            if (m > 0f) com = Ecs.Mul(com, 1f / m);
            return m;
        }
        /// <summary>The servo bearing's force per step (rigid_joints off). Auto: recalculated at most every 2 s and only taken when it
        /// moved a quarter, because a new value means a new joint.</summary>
        static float ServoImpulseFor(EntityManager em, Joint j)
        {
            if (!AutoSize.Servo || Rigid) return ServoImpulse * j.scale * j.scale;
            return AutoImpulse(em, j, ServoImpulse, true);
        }
        static float PistonImpulseFor(EntityManager em, Joint j)
        {
            if (PistonImpulse <= 0f) return float.PositiveInfinity;
            if (!AutoSize.Piston || Rigid) return PistonImpulse * j.scale * j.scale;
            return AutoImpulse(em, j, PistonImpulse, false);
        }
        static float AutoImpulse(EntityManager em, Joint j, float floor, bool angular)
        {
            float now = UnityEngine.Time.time;
            if (j.autoImpulse > 0f && now - j.tAutoImpulse < 2f) return j.autoImpulse;
            j.tAutoImpulse = now;
            float need = 0f;
            try { if (Carried(em, j, out float m, out float arm)) need = (angular ? m * 9.81f * (arm + 0.5f) : m * (9.81f + 5f)) * 3f / 60f; } catch (Exception) { }
            float v = Math.Max(floor, need);
            if (j.autoImpulse > 0f && Math.Abs(v - j.autoImpulse) < 0.25f * j.autoImpulse) return j.autoImpulse;
            if (v > floor && j.autoLogs++ < 4) ModLog.Info(j.name + " " + j.block.Index + ": auto size — " + (angular ? "servo" : "piston") + " force per step " + v.ToString("F0") + " (the default is " + floor.ToString("F0") + ")");
            j.autoImpulse = v; return v;
        }

        // ---------------------------------------------------------------- Reaction Wheel, Stabilizer
        /// <summary>The power a grown block asks for: the setting x the square root of the factor, but (Andre: "it cannot go past the cable's
        /// limit, burning cables for no reason") never past 90% of the weakest cable on its power port (150 P/s the game's power cable,
        /// 400 the nanocable) — and never under what the setting itself asks.</summary>
        static float AutoPower(EntityManager em, Entity powerPort, float basePower, float factor, ref float cap, ref float tCap)
        {
            if (!(factor > 1f) || !(basePower > 0f)) return basePower;
            float now = UnityEngine.Time.time;
            if (!(cap > 0f) || now - tCap > 2f) { tCap = now; try { cap = SlipRings.MaxCable(em, powerPort); } catch (Exception) { cap = 150f; } }
            return Math.Min(basePower * (float)Math.Sqrt(factor), Math.Max(basePower, 0.9f * cap));
        }
        /// <summary>Factor over [Reaction Wheel] torque / capacity: enough to turn the part it is glued to at 1 rad/s2.</summary>
        static unsafe float WheelAuto(EntityManager em, Entity block, Entity part, ref float cached, ref float tCached, ref bool logged)
        {
            if (!AutoSize.Wheel || !(WheelTorque > 0f)) return 1f;
            float now = UnityEngine.Time.time; if (cached >= 1f && now - tCached < 2f) return cached;
            tCached = now; float f = 1f, iMax = 0f;
            if (Ecs.HasC(em, part, Ecs.tiMass))
            {
                var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass);
                float a = pm->InverseInertia.x, b = pm->InverseInertia.y, c = pm->InverseInertia.z;
                if (a > 0f) iMax = Math.Max(iMax, 1f / a); if (b > 0f) iMax = Math.Max(iMax, 1f / b); if (c > 0f) iMax = Math.Max(iMax, 1f / c);
                f = Math.Max(1f, Math.Min(1000f, iMax / WheelTorque));
            }
            if (cached >= 1f && Math.Abs(f - cached) < 0.25f * cached) return cached;
            if (f > 1f && !logged) { logged = true; ModLog.Info("SC_ReactionWheel " + block.Index + ": auto size — torque and capacity x" + f.ToString("0.#") + " (its part has " + iMax.ToString("F0") + " kg·m2 to turn); it asks for more power too, x" + Math.Sqrt(f).ToString("0.#") + " at most and never past 90% of its cable's limit"); }
            cached = f; return f;
        }
        /// <summary>Factor over [Stabilizer] torque: the vehicle's mass over 7 t, times what this block learnt.</summary>
        static float StabAuto(EntityManager em, Entity block, Entity part, ref float cached, ref float tCached, ref bool logged)
        {
            if (!AutoSize.Stab) return 1f;
            float now = UnityEngine.Time.time; if (cached >= 1f && now - tCached < 2f) return cached;
            tCached = now; float m = 0f; try { m = TipVehicleMass(em, part); } catch (Exception) { }
            float learnt = AutoSize.Learned(em, block, "stab"), f = Math.Min(1000f, Math.Max(1f, m / AutoSize.RefMass) * learnt);
            if (cached >= 1f && Math.Abs(f - cached) < 0.1f * cached) return cached;
            if (f > 1f && !logged) { logged = true; ModLog.Info("SC_Stabilizer " + block.Index + ": auto size — torque x" + f.ToString("0.#") + " (vehicle " + m.ToString("F0") + " kg, learnt x" + learnt.ToString("0.##") + "); it asks for more power too, x" + Math.Sqrt(f).ToString("0.#") + " at most and never past 90% of its cable's limit"); }
            cached = f; return f;
        }
    }
}
