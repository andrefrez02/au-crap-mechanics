using System;
using System.Collections.Generic;
using Unity.Entities;

namespace CrapMechanics
{
    /// <summary>0.42.0 — the Wrench's Debug group (Andre: "a debug tab where I put values on the input ports without having to build the logic
    /// in the garage, and what already has something on the port is overridden; the debug also shows the value going out of the outputs. For
    /// vanilla and for the mod" — temporary, flight only).
    ///
    /// An input port with an override gets the typed number every tick, over whatever its cable brings. The game copies cables into input
    /// ports in SpaceshipElectricGetInputs (OrderFirst of SpaceshipComponentsTickPostGroup: a DataInput port whose _runtimeEndEntity is a
    /// DataOutput port takes its _portValue [recon/Spaceship__part_a.cs:691-716]); nothing else writes input ports. So, in the prefix of that
    /// group (host, flight): the port's _runtimeEndEntity is set to Null (GetInputs leaves it alone) and the value written; in the postfix
    /// the end and the runtime type are put back (the cable, its colours and the direction logic see the port as it was) and the value is
    /// written again — it then stays until the next tick's group, for the mod's blocks too (they read _portValue). The game's blocks of
    /// the group read the value while the end is Null.
    /// Temporary: nothing is saved; all overrides go when the flight ends, the world unloads or the panel's switch is turned off.
    /// Host / solo only (the host runs the ship).</summary>
    internal static class PortDebug
    {
        sealed class Ov { public Entity port; public float v; public Entity end; public byte type; public bool held; }
        static readonly Dictionary<long, Ov> ovs = new Dictionary<long, Ov>();
        public static int Count => ovs.Count;

        public static bool Has(Entity port, out float v) { v = 0f; if (!ovs.TryGetValue(Ecs.K(port), out var o)) return false; v = o.v; return true; }
        public static void Set(Entity port, bool on, float v)
        {
            long k = Ecs.K(port);
            if (!on) { if (ovs.Remove(k)) ModLog.Info("debug: override off on port " + port.Index); return; }
            if (!ovs.TryGetValue(k, out var o)) { ovs[k] = o = new Ov { port = port }; ModLog.Info("debug: override on port " + port.Index + " = " + v); }
            o.v = v;
        }
        public static void Forget() { if (ovs.Count > 0) ModLog.Info("debug: " + ovs.Count + " port override(s) cleared"); ovs.Clear(); }

        /// <summary>Main thread, the mod cycle: the overrides only live in a flight of the host.</summary>
        public static void Step(EntityManager em)
        {
            if (ovs.Count == 0) return;
            bool host = true; try { host = Multi.Authoritative(em); } catch (Exception) { }
            if (!Signal.Launched || !host) Forget();
        }

        /// <summary>Prefix of SpaceshipComponentsTickPostGroup.</summary>
        public static unsafe void BeforeTickPost(EntityManager em)
        {
            if (ovs.Count == 0 || !Signal.Launched) return;
            List<long> dead = null;
            foreach (var kv in ovs)
            {
                var o = kv.Value;
                try
                {
                    if (!Ecs.Alive(em, o.port) || !Ecs.HasC(em, o.port, Ecs.tiPort)) { (dead ??= new List<long>()).Add(kv.Key); continue; }
                    var p = (byte*)em.GetComponentDataRawRW(o.port, Ecs.tiPort); if (p == null) continue;
                    o.end = *(Entity*)(p + 12); o.type = p[21]; o.held = true;
                    *(Entity*)(p + 12) = Entity.Null;
                    *(float*)(p + 8) = o.v;
                }
                catch (Exception) { }
            }
            if (dead != null) foreach (var k in dead) ovs.Remove(k);
        }
        /// <summary>Postfix of SpaceshipComponentsTickPostGroup.</summary>
        public static unsafe void AfterTickPost(EntityManager em)
        {
            if (ovs.Count == 0) return;
            foreach (var o in ovs.Values)
            {
                if (!o.held) continue; o.held = false;
                try
                {
                    if (!Ecs.Alive(em, o.port) || !Ecs.HasC(em, o.port, Ecs.tiPort)) continue;
                    var p = (byte*)em.GetComponentDataRawRW(o.port, Ecs.tiPort); if (p == null) continue;
                    if (Ecs.IsNull(*(Entity*)(p + 12))) *(Entity*)(p + 12) = o.end;   // something of the game set a new end meanwhile: keep that one
                    p[21] = o.type;
                    *(float*)(p + 8) = o.v;
                }
                catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------ rows of the Wrench's Debug group
        public static unsafe void Entries(EntityManager em, Entity block, List<BlockSettings.Entry> list)
        {
            var ports = Ecs.Ports(em, block); int nIn = 0, nOut = 0, nIo = 0;
            for (int i = 0; i < ports.Length; i++)
            {
                var pe = ports[i];
                if (!Ecs.Alive(em, pe) || !Ecs.HasC(em, pe, Ecs.tiPort)) continue;
                var p = (byte*)Ecs.RO(em, pe, Ecs.tiPort); if (p == null) continue;
                byte setup = p[20], run = p[21];
                if (setup == 2 || setup == 4) continue;   // power, plasma
                bool output = setup == 1 || ((setup == 3 || setup == 5) && run == 1);
                if (output)
                {
                    nOut++;
                    list.Add(new BlockSettings.Entry { id = "dout" + i, kind = BlockSettings.K.Typed, debug = true, display = true, dbg = 3, port = pe, label = BlockSettings.T("SC_Wrench_D_Output", "Output {0}").Replace("{0}", nOut.ToString()), tip = BlockSettings.T("SC_Wrench_D_OutTip", "The value this port sends right now."), def = float.NaN });
                    continue;
                }
                string name = setup == 0 ? BlockSettings.T("SC_Wrench_D_Input", "Input {0}").Replace("{0}", (++nIn).ToString()) : BlockSettings.T("SC_Wrench_D_Port", "Port {0} (in/out)").Replace("{0}", (++nIo).ToString());
                list.Add(new BlockSettings.Entry { id = "don" + i, kind = BlockSettings.K.Toggle, debug = true, dbg = 1, port = pe, label = name, labelBase = name, tip = BlockSettings.T("SC_Wrench_D_OnTip", "ON = this port gets the number below every tick, over what its cable brings (until the flight ends). The value in brackets is what arrives now."), def = float.NaN });
                list.Add(new BlockSettings.Entry { id = "dval" + i, kind = BlockSettings.K.Typed, debug = true, dbg = 2, port = pe, label = "   " + BlockSettings.T("SC_Wrench_D_Value", "value"), tip = BlockSettings.T("SC_Wrench_D_ValTip", "Click and type, or the mouse wheel / arrows (Shift x10, Ctrl x0.1). Changing it turns the override on."), def = float.NaN });
            }
            foreach (var e in list) if (e.dbg > 0) Refresh(em, e);
        }
        static unsafe float Live(EntityManager em, Entity pe)
        {
            if (!Ecs.Alive(em, pe) || !Ecs.HasC(em, pe, Ecs.tiPort)) return 0f;
            var p = (byte*)Ecs.RO(em, pe, Ecs.tiPort); if (p == null) return 0f;
            float v = *(float*)(p + 8); return float.IsNaN(v) || v > 1e20f ? 0f : v;
        }
        public static void Refresh(EntityManager em, BlockSettings.Entry e)
        {
            try
            {
                bool on = Has(e.port, out var ov);
                if (e.dbg == 3) e.value = Live(em, e.port);
                else if (e.dbg == 1) { e.value = on ? 1f : 0f; e.label = e.labelBase + "  (" + BlockSettings.Format(Live(em, e.port), 8) + ")"; }
                else if (e.dbg == 2) { if (on) e.value = ov; else e.value = Live(em, e.port); }
            }
            catch (Exception) { }
        }
        public static void Write(EntityManager em, BlockSettings.Entry e, float v)
        {
            if (e.dbg == 1) { Set(e.port, v >= 0.5f, Has(e.port, out var ov) ? ov : Live(em, e.port)); return; }
            if (e.dbg == 2) Set(e.port, true, v);
        }
    }
}
