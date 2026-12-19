using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace CrapMechanics
{
    /// <summary>0.33.0 (a player, via Andre: "shift the connection ports to the side"; Andre: "a switch that opens the back ports or the side
    /// port ... the port that is not open closes or disappears"). Every bearing has ONE more servo input, on its -X face (the LAST port of the
    /// prefab), and an input switch on the +X face: off (down) = the bottom inputs, on (up) = the side input.
    ///
    /// CLOSING a port. The game makes one child entity per port, with a 12.5 cm box collider, and in the garage a cable end links to a port
    /// only when the port's forward (+Z of its LocalTransform) faces the cable end (GarageUpdateCables: dot(dir, portFwd) &lt; -0.99); the port
    /// looks for its cable one cell ahead along the same forward. So a closed port is the same entity, in the same cell, TURNED to face into
    /// the block: no cable end outside can face it, and one cell ahead of it is the inside of the bearing. Nothing of the port is moved,
    /// removed or retyped, and opening it is turning it back. After a turn the cells around the block are handed to the game's own cable
    /// update (the GarageCablesUpdateArea list it fills itself when a block is placed), which links or unlinks the cable in front of each port.
    /// Only in the garage: in flight the links are the ones the ship launched with, and the switch only picks which input the servo reads.
    ///
    /// A lid (an extra renderer of the model) covers the closed side: LidSide on the side input, LidDown — one cap per port — on the bottom
    /// inputs. An open port's lid waits 3 cm inside the block, behind the bottom of the port's pocket.
    /// An older bundle (no side input) has nothing to switch: the bearing reads its bottom inputs as before.</summary>
    internal static class JointInputs
    {
        class St
        {
            public Entity block, sidePort, lidSide, lidDown; public Entity[] bottom = new Entity[0];
            public int applied = -1; public float tFind = -99f, tCheck = -99f; public bool mini, logged, noSide;
        }
        static readonly Dictionary<long, St> sts = new Dictionary<long, St>();
        static int firstLogs;
        const float LidHide = 0.03f;   // models_v2.LID_HIDE
        static readonly quaternion FlipY = new quaternion { value = new float4 { x = 0f, y = 1f, z = 0f, w = 0f } };   // half a turn about the port's own Y: +Z -> -Z

        public static void Forget() { sts.Clear(); pending.Clear(); }
        /// <summary>0.42.1 (diagnostics): 1 = the side input, 0 = the bottom inputs, -1 = not applied / no side input.</summary>
        public static int SideState(Entity block) => sts.TryGetValue(Ecs.K(block), out var s) && !Ecs.IsNull(s.sidePort) ? s.applied : -1;

        /// <summary>Should the servo skip this input port? True for the side input while the switch is on the bottom inputs, and for a bottom
        /// input while it is on the side one. False for a bearing without the side input (older bundle) or not looked at yet.</summary>
        public static bool Skip(Entity block, Entity port)
        {
            if (!sts.TryGetValue(Ecs.K(block), out var s) || s.applied < 0 || Ecs.IsNull(s.sidePort)) return false;
            bool isSide = port.Index == s.sidePort.Index && port.Version == s.sidePort.Version;
            return isSide != (s.applied == 1);
        }

        /// <summary>Called for every bearing that has the input switch, with the switch's state (Knobs.GarageStep, garage and flight).</summary>
        public static unsafe void Apply(EntityManager em, Entity block, string name, bool side)
        {
            long k = Ecs.K(block); float now = Ecs.Now;
            if (!sts.TryGetValue(k, out var s)) { if (sts.Count > 8192) sts.Clear(); sts[k] = s = new St { block = block, mini = name != null && name.StartsWith("SC_Mini") }; }
            bool stale = Ecs.IsNull(s.sidePort) || !Ecs.Alive(em, s.sidePort);
            if ((stale && now - s.tFind >= 0.5f) || now - s.tFind >= 3f)
            {
                s.tFind = now; Find(em, s, name);
                if (stale) s.applied = -1;
            }
            if (Ecs.IsNull(s.sidePort)) return;
            int want = side ? 1 : 0;
            if (s.applied == want && now - s.tCheck < 1f) return;   // the poses are looked at again once a second (a rewind or a reload puts the prefab's back)
            s.tCheck = now;
            bool mir = JointSystem.IsMirrored(em, block);
            bool turned = Face(em, s.sidePort, new float3 { x = mir ? 1f : -1f, y = 0f, z = 0f }, side);
            foreach (var p in s.bottom) turned |= Face(em, p, new float3 { x = 0f, y = -1f, z = 0f }, !side);
            float h = s.mini ? 0.125f : 0.25f;
            Slide(em, s.lidSide, 0, (mir ? 1f : -1f) * (h - (side ? LidHide : 0f)));
            Slide(em, s.lidDown, 1, -h + (side ? 0f : LidHide));
            bool garage = false;
            if (turned)
            {
                foreach (var p in s.bottom) Ecs.ForgetPath(p);
                Ecs.ForgetPath(s.sidePort);
                try { garage = Garage.GT(em, block, out var gt) && !Ecs.IsPart(em, Ecs.Parent(em, block)); if (garage) Relink(gt.pos, s.mini ? 0.5f : 0.75f); } catch (Exception) { }
            }
            if (s.applied != want || turned)
            {
                bool first = s.applied < 0; s.applied = want;
                // a switch the player moved is always logged; the first look at each bearing (every bearing of a ship, at every load) only 6 times
                if (!first || firstLogs++ < 6)
                {
                    s.logged = true;
                    ModLog.Info(name + " " + block.Index + ": input switch on the " + (side ? "SIDE input" : "BOTTOM input" + (s.bottom.Length > 1 ? "s" : "")) + (turned ? " — " + (side ? "bottom" : "side") + " closed (port turned to face into the block)"
                        + (garage ? "; the cables around it are checked again by the game" : " (in flight: the links stay as launched)") : "")
                        + (Ecs.IsNull(s.lidSide) || Ecs.IsNull(s.lidDown) ? "; lid renderer NOT found (" + (Ecs.IsNull(s.lidSide) ? "side " : "") + (Ecs.IsNull(s.lidDown) ? "bottom" : "") + ")" : ""));
                }
            }
        }

        /// <summary>The side input (the prefab's last port), the bottom inputs (the ports before the pass-through ones) and the two lids.</summary>
        static void Find(EntityManager em, St s, string name)
        {
            s.sidePort = Entity.Null; s.bottom = new Entity[0];
            var ps = Ecs.Ports(em, s.block); if (ps == null || ps.Length == 0) return;
            int si = SlipRings.SideInputIndex(em, ps, name);
            if (si < 0)
            {
                if (!s.noSide) { s.noSide = true; ModLog.Info(name + " " + s.block.Index + ": this bundle's bearing has no side input (" + ps.Length + " ports) — rebuild the bundle in the Modkit; the bottom inputs work as before"); }
                return;
            }
            if (!SlipRings.Range(em, ps, name, out int begin, out _)) return;
            var b = new List<Entity>(); for (int i = JointSystem.ArmPorts(name); i < begin && i < ps.Length; i++) b.Add(ps[i]);   // 0.36.0: not the Arm Bearing's two arm ports
            s.bottom = b.ToArray(); s.sidePort = ps[si];
            float h = s.mini ? 0.125f : 0.25f;
            s.lidSide = Entity.Null; s.lidDown = Entity.Null;
            LocalTransform sp; try { sp = Ecs.LT(em, s.sidePort); } catch (Exception) { return; }
            foreach (var f in Ecs.Children(em, s.block))
            {
                if (!Ecs.HasC(em, f, Ecs.tiLT) || Ecs.HasC(em, f, Ecs.tiPort)) continue;
                var p = Ecs.LT(em, f).Position;
                // LidDown: on the block's axis, between the bottom face and LID_HIDE above it
                if (Math.Abs(p.x) < 0.002f && Math.Abs(p.z) < 0.002f && p.y > -h - 0.002f && p.y < -h + LidHide + 0.002f) { s.lidDown = f; continue; }
                // LidSide: at the side input's height and depth, between its face and LID_HIDE inside it
                float ax = Math.Abs(p.x);
                if (Math.Abs(p.y - sp.Position.y) < 0.002f && Math.Abs(p.z - sp.Position.z) < 0.002f && ax > h - LidHide - 0.002f && ax < h + 0.002f && (p.x > 0f) == (sp.Position.x > 0f)) s.lidSide = f;
            }
        }

        /// <summary>Turns the port so that it faces out of the block (open) or into it (closed). True when it had to be turned.</summary>
        static unsafe bool Face(EntityManager em, Entity port, float3 outward, bool open)
        {
            if (Ecs.IsNull(port) || !Ecs.Alive(em, port) || !Ecs.HasC(em, port, Ecs.tiLT)) return false;
            var lt = (LocalTransform*)Ecs.RO(em, port, Ecs.tiLT); if (lt == null) return false;
            bool isOpen = Ecs.Dot(Ecs.Rot(lt->Rotation, new float3 { x = 0f, y = 0f, z = 1f }), outward) > 0f;
            if (isOpen == open) return false;
            var w = (LocalTransform*)em.GetComponentDataRawRW(port, Ecs.tiLT); if (w == null) return false;
            w->Rotation = Ecs.QMul(w->Rotation, FlipY);
            return true;
        }

        /// <summary>Puts a lid at `value` along one axis of the block (0 = X, 1 = Y), only when it is somewhere else.</summary>
        static unsafe void Slide(EntityManager em, Entity lid, int axis, float value)
        {
            if (Ecs.IsNull(lid) || !Ecs.Alive(em, lid) || !Ecs.HasC(em, lid, Ecs.tiLT)) return;
            var lt = (LocalTransform*)Ecs.RO(em, lid, Ecs.tiLT); if (lt == null) return;
            float cur = axis == 0 ? lt->Position.x : lt->Position.y;
            if (Math.Abs(cur - value) < 0.0005f) return;
            var w = (LocalTransform*)em.GetComponentDataRawRW(lid, Ecs.tiLT); if (w == null) return;
            var p = w->Position; if (axis == 0) p.x = value; else p.y = value; w->Position = p;
        }

        // ---- the game's own cable update, asked for the cells around a block whose ports were turned.
        // GarageCablesUpdateArea { float3 _garagePosition; float3 _garageSize } is a buffer on a singleton; GarageUpdateCables empties it every
        // update after looking at every cable cell and port inside each box. The physics world still has the port's old pose in the frame the
        // port is turned, so the box is handed over a little later, twice.
        static readonly List<(float at, float3 pos, float size)> pending = new List<(float, float3, float)>();
        static TypeIndex tiArea; static EntityQuery qArea; static bool areaOk, areaFailed; static int areaWarn;
        static void Relink(float3 garagePos, float size)
        {
            float now = Ecs.Now;
            pending.Add((now + 0.15f, garagePos, size)); pending.Add((now + 0.6f, garagePos, size));
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct Area { public float3 pos, size; }
        /// <summary>Hands the due boxes to the game. Called every garage step (Knobs.GarageStep).</summary>
        public static unsafe void Flush(EntityManager em)
        {
            if (pending.Count == 0) return;
            float now = Ecs.Now;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                if (pending[i].at > now) continue;
                var it = pending[i]; pending.RemoveAt(i);
                if (areaFailed) continue;
                try
                {
                    if (!areaOk)
                    {
                        tiArea = TypeManager.GetTypeIndex(Il2CppType.Of<GarageCablesUpdateArea>());
                        var a = new Il2CppStructArray<ComponentType>(1); a[0] = ComponentType.ReadOnly(tiArea); qArea = em.CreateEntityQuery(a); areaOk = true;
                    }
                    var es = Ecs.QueryList(qArea);
                    if (es.Count == 0) continue;   // no garage in this world
                    var h = Couplers.Header(em, es[0], tiArea);
                    if (h == null) { if (areaWarn++ < 3) ModLog.Warn("bearing inputs: the game's cable update list could not be read — the cable in front of a switched port links again when something next to it is placed"); continue; }
                    var area = new Area { pos = it.pos, size = new float3 { x = it.size, y = it.size, z = it.size } };
                    Couplers.Attach(h, &area, sizeof(Area));
                }
                catch (Exception ex) { areaFailed = true; ModLog.Warn("bearing inputs: could not ask the game to check the cables again (" + ex.Message + ") — the cable in front of a switched port links again when something next to it is placed"); }
            }
        }
    }
}
