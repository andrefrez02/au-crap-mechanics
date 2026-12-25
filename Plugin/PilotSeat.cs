using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CrapMechanics
{
    /// <summary>0.32.0 (a player building a mech, via Andre: "I just need to read the mouse movements"; Andre: "the game's exact seat, two
    /// buttons on the right armrest, outputs on the base, yaw and pitch without moving the seat itself, a switch for angle or speed, a knob like
    /// the turret seat's for the angle range"). SC_PilotSeat = the game's SC_Seat (sitting, key bindings and height all from the game) with:
    ///  - 4 outputs on the front console: 0 mouse yaw, 1 mouse pitch, 2 button 1, 3 button 2;
    ///  - two range knobs (10..180 degrees) and the angle / speed switch on the console's top;
    ///  - two push buttons on the right armrest (the game's EPC_Actionable_Button: bindable to a key from the seat like any button).
    /// Seated, the cursor hides and the mouse drives the outputs (the turret seat's key, LeftCtrl, shows the cursor and pauses them; the middle
    /// button puts the angle back to 0). Angle mode: the mouse adds degrees (the turret seat's sensitivity) up to +-the knob's range, and the
    /// output is that angle over the range (-1..1, ready for a servo bearing); it stays where the mouse left it. Speed mode: the output is the
    /// mouse's speed over the knob's value in degrees per second (-1..1), 0 when the mouse stops. The left / right mouse buttons also press
    /// buttons 1 / 2 while aiming ([Pilot Seat] mouse_buttons). On a network the seated player's mouse goes to the server with the turret seat's
    /// message (ModNet.SendAim).</summary>
    internal sealed class Pilot
    {
        public Entity block, kYaw, kPitch, sw, b1, b2;
        public float tFind = 9f;
        public float yaw, pitch, vYaw, vPitch;           // angle (degrees) / smoothed speed (degrees per second)
        public float rangeY = 90f, rangeP = 90f; public bool angle = true;
        public float rawY, rawP; public bool sentSeated;  // client: the raw mouse sum sent to the server
        public bool remoteWas; public float lastRY, lastRP; public bool midWas;
        public readonly float[] outs = { float.NaN, float.NaN, float.NaN, float.NaN }; public float tOut;
        public int hY = int.MinValue, hP = int.MinValue, hS = int.MinValue;
        public bool logged, inPart, clickLogged;
        public int modeB1, modeB2; public bool b1Was, b2Was, b1On, b2On;   // 0.43.0: a button as a switch (Wrench: 0 = hold, 1 = switch)
        public bool angY, angP, axesOk; public int modeY, modeP; public float tMode = 9f;   // 0.42.6: angle / speed per axis (Wrench: 0 = the switch, 1 = angle, 2 = speed)
    }

    internal static partial class JointSystem
    {
        public static bool PilotMouseButtons = true;   // [Pilot Seat] mouse_buttons
        public static float PilotSmoothing = 0.08f;    // [Pilot Seat] speed_smoothing (s)
        static readonly Dictionary<long, Pilot> pilots = new Dictionary<long, Pilot>();
        internal static Pilot SeatedPilot;
        // where the actionables are in the block (models_v2: PILOT_KNOB_YAW / PILOT_KNOB_PITCH / PILOT_SWITCH / PILOT_BUTTONS, y of the pivots)
        static readonly float3[] PilotActs = {
            new float3 { x = 0.17f, y = -0.881f, z = 0.4375f }, new float3 { x = 0.075f, y = -0.881f, z = 0.4375f }, new float3 { x = -0.04f, y = -0.881f, z = 0.4375f },
            new float3 { x = 0.43f, y = -0.443f, z = 0.27f }, new float3 { x = -0.43f, y = -0.443f, z = 0.27f } };   // 0.32.3: one button on each armrest

        internal static void PilotTrack(Entity e)
        {
            long k = Ecs.K(e);
            if (pilots.TryGetValue(k, out var p) && p.block.Version == e.Version) return;
            pilots[k] = new Pilot { block = e };
        }
        internal static bool HasExtra(long k) => pilots.ContainsKey(k) || gyros.ContainsKey(k) || wheels.ContainsKey(k);

        // ---- shared by the new blocks: their actionables (children / BelongingSC) and which is which, by position in the block
        static TypeIndex tiActData; static bool actOk, actFailed;
        internal static TypeIndex TiActData => tiActData;   // 0.38.4b (Chip: the decoration switch turned off by a long press)
        static bool PrepareActs()
        {
            if (actOk) return true; if (actFailed) return false;
            try { tiActData = TypeManager.GetTypeIndex(Il2CppType.Of<ActionableData>()); actOk = true; return true; }
            catch (Exception ex) { actFailed = true; ModLog.Warn("new blocks: ActionableData: " + ex.Message); return false; }
        }
        /// <summary>The block's actionables, each given the index of the nearest position in `where` (within 5 cm), or -1.</summary>
        internal static Entity[] FindActs(EntityManager em, Entity block, float3[] where)
        {
            var r = new Entity[where.Length];
            if (!PrepareActs()) return r;
            var seen = new HashSet<long>(); var all = new List<Entity>();
            foreach (var f in Ecs.Children(em, block)) if (Ecs.HasC(em, f, tiActData) && seen.Add(Ecs.K(f))) all.Add(f);
            foreach (var f in BeaconIcon.ActionablesOf(em, block)) if (Ecs.HasC(em, f, tiActData) && seen.Add(Ecs.K(f))) all.Add(f);
            float3 ex, ey, ez, pb;
            try { Ecs.Axes(em, block, out ex, out ey, out ez); pb = Ecs.Position(em, block); } catch (Exception) { return r; }
            // 0.32.6: the mirrored version ("<name> M") has everything at -x
            bool mir = false; try { mir = hashMirror.Contains(Ecs.Prefab(em, block)); } catch (Exception) { }
            foreach (var f in all)
            {
                float3 d; try { d = Ecs.Sub(Ecs.Position(em, f), pb); } catch (Exception) { continue; }
                var l = new float3 { x = Ecs.Dot(d, ex) * (mir ? -1f : 1f), y = Ecs.Dot(d, ey), z = Ecs.Dot(d, ez) };
                int best = -1; float bd = 0.05f;
                for (int i = 0; i < where.Length; i++) { float dd = Ecs.Len(Ecs.Sub(l, where[i])); if (dd < bd) { bd = dd; best = i; } }
                if (best >= 0) r[best] = f;
            }
            return r;
        }
        internal static unsafe float ActValue(EntityManager em, Entity a)
        {
            if (!actOk || Ecs.IsNull(a) || !Ecs.Alive(em, a) || !Ecs.HasC(em, a, tiActData)) return float.NaN;
            var p = (float*)Ecs.RO(em, a, tiActData); return p == null ? float.NaN : p[0];
        }
        static string LocText(string key, string def)
        {
            try { var loc = Localization._cachedInstance; if (loc != null && loc._map != null && loc._map.ContainsKey(key)) return loc._map[key]; } catch (Exception) { }
            return def;
        }
        static void WriteOut(EntityManager em, Entity[] ps, int i, float v, float[] last, bool force)
        {
            if (ps == null || i >= ps.Length) return;
            if (!force && !float.IsNaN(last[i]) && System.Math.Abs(last[i] - v) < 1e-5f) return;
            if (!Ecs.Port(em, ps[i], out var kind, out _, out _) || kind != Ecs.PortOutput) return;
            Ecs.WritePort(em, ps[i], v); last[i] = v;
        }

        /// <summary>0.43.0: a button's output. Hold = what the button is doing; switch = each press turns it on or off and it stays.</summary>
        static bool PilotButton(int mode, bool pressed, ref bool was, ref bool on)
        {
            if (mode != 1) { was = pressed; on = false; return pressed; }
            if (pressed && !was) on = !on;
            was = pressed; return on;
        }

        // ---- every frame (JointSystem.Step, after the turret seats)
        static void PilotStep(EntityManager em, float dt)
        {
            if (pilots.Count == 0) { if (SeatedPilot != null) SeatedPilot = null; return; }
            if (!PrepareSeat(em) || !PrepareActs()) return;
            var chair = CurrentSeat(em);
            bool authoritative = Multi.Authoritative(em);
            Pilot seated = null; List<long> dead = null;
            foreach (var kv in pilots)
            {
                var p = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, p.block)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                    p.tFind += dt;
                    if (p.tFind >= 0.1f && Knobs.FocusUnknownOn(p.block, p.kYaw, p.kPitch, p.sw, p.b1, p.b2)) p.tFind = 3f;   // 0.32.1: instant tooltips
                    if (p.tFind >= 3f || (Ecs.IsNull(p.kYaw) && p.tFind >= 0.5f))
                    {
                        p.tFind = 0f; var a = FindActs(em, p.block, PilotActs);
                        p.kYaw = a[0]; p.kPitch = a[1]; p.sw = a[2]; p.b1 = a[3]; p.b2 = a[4];
                        if (!p.logged && !Ecs.IsNull(p.kYaw)) { p.logged = true; ModLog.Info("SC_PilotSeat " + p.block.Index + ": knobs " + p.kYaw.Index + "/" + p.kPitch.Index + ", switch " + p.sw.Index + ", buttons " + p.b1.Index + "/" + p.b2.Index); }
                    }
                    PilotKnobs(em, p);
                    bool inPart = Ecs.IsPart(em, Ecs.Parent(em, p.block));
                    if (!inPart) { if (p.inPart) { p.yaw = p.pitch = p.vYaw = p.vPitch = 0f; p.rawY = p.rawP = 0f; p.remoteWas = false; p.b1On = p.b2On = p.b1Was = p.b2Was = false; } p.inPart = false; continue; }   // garage: knobs only
                    p.inPart = true;
                    bool isSeated = IsTheBlock(em, chair, p.block);
                    if (isSeated) seated = p;
                    bool aiming = isSeated && !FreeCursor && !Phone.IsOpen && CursorLocked();
                    float dy = 0f, dp = 0f; bool l = false, r = false, mid = false;
                    if (aiming) { var d = InputKeys.MouseDelta(); dy = d.x * TurretSens; dp = d.y * TurretSens; l = InputKeys.LeftButton(); r = InputKeys.RightButton(); mid = InputKeys.MiddleButton(); }
                    if (!authoritative)
                    {
                        // a client: the server writes the outputs — send it this player's mouse (a raw sum; the server takes the differences)
                        if (isSeated)
                        {
                            p.rawY += dy; p.rawP += dp; p.sentSeated = true;
                            ModNet.SendAim(em, p.block, p.rawY, p.rawP, true, (byte)((l ? 1 : 0) | (r ? 2 : 0) | (mid ? 4 : 0)));
                        }
                        else if (p.sentSeated) { p.sentSeated = false; ModNet.SendAim(em, p.block, p.rawY, p.rawP, false); }
                        continue;
                    }
                    if (!isSeated && ModNet.RemoteAim(em, p.block, out var ry, out var rp))
                    {
                        byte b = ModNet.RemoteButtons(em, p.block);
                        if (p.remoteWas) { dy = ry - p.lastRY; dp = rp - p.lastRP; }
                        p.remoteWas = true; p.lastRY = ry; p.lastRP = rp;
                        l = (b & 1) != 0; r = (b & 2) != 0; mid = (b & 4) != 0;
                    }
                    else if (!isSeated) p.remoteWas = false;
                    if (mid && !p.midWas) { p.yaw = 0f; p.pitch = 0f; }   // middle button: back to the centre
                    p.midWas = mid;
                    float oy, op;
                    // 0.42.6 (2Cent: "separate switches for speed or angle for each axis on the seat that reads mouse input")
                    // 0.43.0 (2Cent: "the pilot seat stops outputting signals during time acceleration"): the speed of the mouse is the
                    // speed of the player's hand, in real seconds. dt is the game's time (Time.deltaTime follows the game's simulation
                    // speed), so in fast forward the same hand movement was read as several times slower and fell under the dead band.
                    float rdt = dt > 1e-6f ? Math.Min(0.1f, UnityEngine.Time.unscaledDeltaTime) : 0f;   // (paused: nothing)
                    if (isSeated && dt > 1e-6f && rdt > 1e-6f)
                    {
                        float sp = dt / rdt; bool fast = sp > 1.5f;
                        if (fast != pilotFast) { pilotFast = fast; ModLog.Info("pilot seat " + p.block.Index + ": the game runs " + sp.ToString("0.0") + " times real time (" + (fast ? "fast forward: the mouse speed is still measured in real seconds" : "back to normal") + "); cursor " + (aiming ? "locked, the mouse drives the outputs" : "NOT locked or the cursor is shown: the mouse does not drive the outputs")); }
                    }
                    float k = PilotSmoothing <= 0f ? 1f : 1f - (float)Math.Exp(-rdt / PilotSmoothing), idt = rdt > 1e-4f ? 1f / rdt : 0f;
                    oy = PilotAxis(p.angY, dy, k, idt, p.rangeY, ref p.yaw, ref p.vYaw);
                    op = PilotAxis(p.angP, dp, k, idt, p.rangeP, ref p.pitch, ref p.vPitch);
                    bool b1 = PilotButton(p.modeB1, ActValue(em, p.b1) >= 0.5f || (PilotMouseButtons && l), ref p.b1Was, ref p.b1On);
                    bool b2 = PilotButton(p.modeB2, ActValue(em, p.b2) >= 0.5f || (PilotMouseButtons && r), ref p.b2Was, ref p.b2On);
                    if ((l || r) && !p.clickLogged) { p.clickLogged = true; ModLog.Info("pilot seat " + p.block.Index + ": first mouse click (" + (l ? "left" : "right") + ") — button " + (l ? "1" : "2") + (PilotMouseButtons ? " pressed" : " NOT pressed: [Pilot Seat] mouse_buttons is off")); }
                    p.tOut += dt; bool force = p.tOut >= 0.5f; if (force) p.tOut = 0f;
                    var ps = Ecs.Ports(em, p.block);
                    if (ps == null || ps.Length < 4) continue;
                    WriteOut(em, ps, 0, oy, p.outs, force); WriteOut(em, ps, 1, op, p.outs, force);
                    WriteOut(em, ps, 2, b1 ? 1f : 0f, p.outs, force); WriteOut(em, ps, 3, b2 ? 1f : 0f, p.outs, force);
                }
                catch (Exception ex) { WarnLimited("pilot seat " + p.block.Index + ": " + ex.Message); }
            }
            if (dead != null) foreach (var k in dead) pilots.Remove(k);
            if (seated == null) ChairDiag(em, chair); else chairLogged = -1;
            if (seated != SeatedPilot)
            {
                if (seated != null)
                {
                    FreeCursor = false;
                    try { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; } catch (Exception) { }
                    pilotSatAt = UnityEngine.Time.unscaledTime; pilotRelocks = 0;
                    ModLog.Info("pilot seat " + seated.block.Index + ": sat down — the mouse drives its outputs (" + "yaw " + (seated.angY ? "angle" : "speed") + ", pitch " + (seated.angP ? "angle" : "speed") + "); " + TurretCursorKey + " shows the cursor, the middle button centres");
                }
                else ModLog.Info("pilot seat: stood up");
                SeatedPilot = seated;
            }
            // 0.32.3: the game sets the cursor itself when you sit (UIManager, on its own frame) — for the first second the lock is put back if it was taken
            if (seated != null && !FreeCursor && !Phone.IsOpen && UnityEngine.Time.unscaledTime - pilotSatAt < 1f && !CursorLocked())
            {
                try { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; } catch (Exception) { }
                if (pilotRelocks++ == 0) ModLog.Info("pilot seat: the game unlocked the cursor right after you sat — locked again");
            }
            if (seated != null && SeatedTurret == null && !Phone.IsOpen && InputKeys.Pressed(TurretCursorKey)) ReleaseCursor(!FreeCursor);
        }

        /// <summary>0.32.3 (Andre: "the pilot seat's cursor doesn't seem to go away"): the player sits on a chair that is not an active pilot
        /// seat — says once per chair what it is: one of ours still in the garage (the mouse drives the outputs only in flight), one of ours the
        /// mod does not follow (a bug), or the block the chair belongs to.</summary>
        static long chairLogged = -1; static float pilotSatAt = -9f; static int pilotRelocks; static bool pilotFast;
        static unsafe void ChairDiag(EntityManager em, Entity chair)
        {
            if (Ecs.IsNull(chair) || !Ecs.Alive(em, chair)) { chairLogged = -1; return; }
            long ck = Ecs.K(chair); if (ck == chairLogged) return; chairLogged = ck;
            Entity sc = Entity.Null;
            try { if (attachedOk && Ecs.HasC(em, chair, tiBelongSeat)) sc = *(Entity*)Ecs.RO(em, chair, tiBelongSeat); } catch (Exception) { }
            if (Ecs.IsNull(sc)) { ModLog.Info("seat check: you sit on chair " + chair.Index + " (no block found for it)"); return; }
            bool isPilot = false; try { isPilot = JointSystem.KindFromHash(Ecs.Prefab(em, sc), out var kd, out _, out _) && kd == Kind.Pilot; } catch (Exception) { }
            if (!isPilot) return;   // a game seat or the turret seat: nothing to say
            bool tracked = pilots.TryGetValue(Ecs.K(sc), out var p) && p.block.Version == sc.Version;
            bool inPart = Ecs.IsPart(em, Ecs.Parent(em, sc));
            ModLog.Info("pilot seat " + sc.Index + ": you sit on it " + (!inPart ? "in the GARAGE — the mouse drives its outputs only in flight (launch first)"
                : tracked ? "in flight but it was not taken as seated (chair " + chair.Index + ") — please send this log" : "in flight but the mod is not following this block yet (chair " + chair.Index + ")"));
        }

        /// <summary>0.42.6: one mouse axis to its output (-1..1): angle = the sum of the movement over the range, speed = degrees per second over it.</summary>
        static float PilotAxis(bool angle, float d, float k, float idt, float range, ref float sum, ref float vel)
        {
            if (angle) { sum = Math.Max(-range, Math.Min(range, sum + d)); vel = 0f; return sum / range; }
            vel += (d * idt - vel) * k; if (Math.Abs(vel) < 0.01f) vel = 0f; sum = 0f;
            return Math.Max(-1f, Math.Min(1f, vel / range));
        }
        /// <summary>The range knobs (10..180 degrees) and the angle / speed switch: kept by SCGuid (Knobs.Persist), with their pointer hints.</summary>
        static void PilotKnobs(EntityManager em, Pilot p)
        {
            float v = ActValue(em, p.kYaw);
            if (!float.IsNaN(v)) { v = Knobs.Persist(em, p.kYaw, p.block, v, "yaw"); p.rangeY = (float)Math.Round(10f + 170f * Math.Max(0f, Math.Min(1f, v))); }
            v = ActValue(em, p.kPitch);
            if (!float.IsNaN(v)) { v = Knobs.Persist(em, p.kPitch, p.block, v, "pitch"); p.rangeP = (float)Math.Round(10f + 170f * Math.Max(0f, Math.Min(1f, v))); }
            v = ActValue(em, p.sw);
            if (!float.IsNaN(v)) { v = Knobs.Persist(em, p.sw, p.block, v, "sw"); p.angle = !(v < 0.5f); }
            // 0.42.6: the Wrench's choice per axis; not chosen = the switch, which rules both as always
            p.tMode += UnityEngine.Time.deltaTime;
            if (p.tMode >= 0.25f)
            { p.tMode = 0f; p.modeY = (int)Math.Round(Knobs.StoredOr(em, p.block, "yawmode", 0f)); p.modeP = (int)Math.Round(Knobs.StoredOr(em, p.block, "pitchmode", 0f));
              p.modeB1 = (int)Math.Round(Knobs.StoredOr(em, p.block, "btn1mode", 0f)); p.modeB2 = (int)Math.Round(Knobs.StoredOr(em, p.block, "btn2mode", 0f)); }
            bool ay = p.modeY == 0 ? p.angle : p.modeY == 1, ap = p.modeP == 0 ? p.angle : p.modeP == 1;
            if (!p.axesOk || ay != p.angY) { p.angY = ay; p.yaw = p.vYaw = 0f; }
            if (!p.axesOk || ap != p.angP) { p.angP = ap; p.pitch = p.vPitch = 0f; }
            p.axesOk = true;
            int hy = (int)p.rangeY + (p.angY ? 0 : 1000), hp = (int)p.rangeP + (p.angP ? 0 : 1000), hs = (p.angle ? 1 : 2) + (p.modeY != 0 && p.modeP != 0 ? 10 : p.modeY != 0 ? 20 : p.modeP != 0 ? 30 : 0);
            if (hy != p.hY && !Ecs.IsNull(p.kYaw)) { p.hY = hy; Knobs.Hint(em, p.kYaw, (p.angY ? LocText("SC_PilotSeat_KnobYaw", "Yaw range: ±{0}°") : LocText("SC_PilotSeat_KnobYawSpeed", "Yaw: full output at {0}°/s")).Replace("{0}", ((int)p.rangeY).ToString())); }
            if (hp != p.hP && !Ecs.IsNull(p.kPitch)) { p.hP = hp; Knobs.Hint(em, p.kPitch, (p.angP ? LocText("SC_PilotSeat_KnobPitch", "Pitch range: ±{0}°") : LocText("SC_PilotSeat_KnobPitchSpeed", "Pitch: full output at {0}°/s")).Replace("{0}", ((int)p.rangeP).ToString())); }
            if (hs != p.hS && !Ecs.IsNull(p.sw)) { p.hS = hs; Knobs.Hint(em, p.sw, p.modeY != 0 && p.modeP != 0 ? LocText("SC_PilotSeat_SwitchOff", "Not used: set in the Wrench") : (p.angle ? LocText("SC_PilotSeat_SwitchAngle", "Mouse out: angle") : LocText("SC_PilotSeat_SwitchSpeed", "Mouse out: speed")) + (p.modeY != 0 ? LocText("SC_PilotSeat_OnlyPitch", " (pitch)") : p.modeP != 0 ? LocText("SC_PilotSeat_OnlyYaw", " (yaw)") : "")); }
        }

        internal static void ForgetExtras() { pilots.Clear(); gyros.Clear(); wheels.Clear(); SeatedPilot = null; }
    }
}
