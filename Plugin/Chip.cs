using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine.InputSystem;

namespace CrapMechanics
{
    /// <summary>0.38.0 Circuit Chip (Andre, 16/12: "a tool that takes a whole circuit and puts it inside a 4x4x4 block, a minified version
    /// in there"; form C1: "use a tool where I select the blocks, like G"). Step 1: making a chip and running it in flight.
    ///
    /// MAKING (garage): select blocks with the game's own selection tool (G: two corners), press [Chip] make_key. For every selected block
    /// (cables and whiteboards left out) the mod keeps: its prefab, the game's own blueprint record of it (BlueprintUtility.ComponentToBinary —
    /// knob modes, constants, channels...), its place, its mass, the direction the game resolved for each port, and every data link between
    /// two selected blocks (walked along the cables the game resolved: Ecs.Source). That is written to config/CrapMechanics/chips/pending.chip;
    /// the next Circuit Chip placed in the garage takes it (chips/&lt;the chip's SCGuid&gt;.chip). The circuit in the garage is not touched.
    /// The chip's mass = the selected blocks' mass / 2, rounded up (form B5), written on the chip's SCMass in the garage.
    ///
    /// FLIGHT (host only): for each chip in the ship, the blocks that compute (logic, maths, memory, delay, routers, wireless) are made LOOSE
    /// from their prefabs and their records (BlueprintUtility.ComponentFromBinary), the way [Debug] chip_test proved works: out of the
    /// physics world, everything of them but the block itself Disabled (no query of the game sees their ports, labels or renderers), their
    /// ports linked port to port as the cables linked them and copied once per tick (what SpaceshipElectricGetInputs would do), their
    /// UniversePosition kept on the chip every frame (the wireless range is measured from there). The other blocks (thrusters, sensors, the
    /// mod's blocks...) do not run: "only logic and maths" (Andre). Removed before the game takes the ship back to the garage
    /// (SpaceshipSystem.DestroySpaceship rebuilds every SCPrefab entity from a record a loose block does not have), hidden while it saves or
    /// loads a time rewind timepoint.</summary>
    internal static partial class Chip
    {
        public static bool On = true; public static Key MakeKey = Key.K;
        const string ChipPrefab = "SC_CircuitChip";
        const int RecSize = 256;

        sealed class Block { public ulong prefab; public bool runs; public float mass; public float3 off; public byte[] types = new byte[0]; public byte[] rec; public int pin, num; }   // 0.38.4: pin 1 = data pin (num 0..3 = pin 1..4; files of 0.38.3 may hold 4..7, read as num % 4), 2 = power pin (num 0..1)
        sealed class Data { public List<Block> blocks = new List<Block>(); public List<int[]> links = new List<int[]>(); public float mass; public float extent; }

        static string Dir => Path.Combine(BepInEx.Paths.ConfigPath, "CrapMechanics", "chips");
        static string FileOf(string guid) => Path.Combine(Dir, guid + ".chip");

        // ------------------------------------------------------------------ types
        static bool ready, failed; static TypeIndex tiGar, tiCore, tiUniv, tiMass, tiGT, tiDisabled, tiLEG, tiActive, tiUP, tiPrefabTag, tiWhite, tiHand;
        static TypeIndex tiCableT; static ulong hPin, hPinPower; static TypeIndex[] tiRuns; static EntityQuery qGar, qCore, qUniv, qGarageBlocks, qPrefabs, qHand; static ulong hChip;
        static bool Prepare(EntityManager em)
        {
            if (ready) return true; if (failed) return false;
            try
            {
                tiGar = TypeManager.GetTypeIndex(Il2CppType.Of<GarageGrabberSingleton>());
                tiCore = TypeManager.GetTypeIndex(Il2CppType.Of<Core.Singleton>());
                tiUniv = TypeManager.GetTypeIndex(Il2CppType.Of<UniverseCoreSingleton>());
                tiMass = TypeManager.GetTypeIndex(Il2CppType.Of<SCMass>());
                tiGT = TypeManager.GetTypeIndex(Il2CppType.Of<GarageTransform>());
                tiDisabled = TypeManager.GetTypeIndex(Il2CppType.Of<Disabled>());
                tiLEG = TypeManager.GetTypeIndex(Il2CppType.Of<LinkedEntityGroup>());
                tiActive = TypeManager.GetTypeIndex(Il2CppType.Of<SCActive>());
                tiUP = TypeManager.GetTypeIndex(Il2CppType.Of<UniversePosition>());
                tiPrefabTag = TypeManager.GetTypeIndex(Il2CppType.Of<Unity.Entities.Prefab>());
                tiWhite = TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeWhiteboard>());
                tiHand = TypeManager.GetTypeIndex(Il2CppType.Of<GarageHandComponent>());
                tiCableT = TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeCableCell>());
                tiRuns = new[] {
                    TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeConstant>()), TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeCondition>()),
                    TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeSignalProcessor>()), TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeAccumulator>()),
                    TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeMemory>()), TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeDelay>()),
                    TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeDifferentiator>()), TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeRemapper>()),
                    TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeFader>()), TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeSimpleThreshold>()),
                    TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeRound>()), TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeDataHub>()),
                    TypeManager.GetTypeIndex(Il2CppType.Of<SCTypeWirelessTransmitter>()) };
                qGar = One(em, tiGar); qCore = One(em, tiCore); qUniv = One(em, tiUniv); qHand = One(em, tiHand);
                var a = new Il2CppStructArray<ComponentType>(2); a[0] = ComponentType.ReadOnly(Ecs.tiPrefab); a[1] = ComponentType.ReadOnly(tiGT);
                qGarageBlocks = em.CreateEntityQuery(a);
                var d = new EntityQueryDesc(); var all = new Il2CppStructArray<ComponentType>(2); all[0] = ComponentType.ReadOnly(Ecs.tiPrefab); all[1] = ComponentType.ReadOnly(tiPrefabTag);
                d.All = all; d.Options = EntityQueryOptions.IncludePrefab;
                var arr = new Il2CppReferenceArray<EntityQueryDesc>(1); arr[0] = d; qPrefabs = em.CreateEntityQuery(arr);
                hChip = Ecs.HashPrefab(ChipPrefab); hPin = Ecs.HashPrefab("SC_ChipPin"); hPinPower = Ecs.HashPrefab("SC_ChipPinPower");
                Directory.CreateDirectory(Dir);
                ready = true; return true;
            }
            catch (Exception ex) { failed = true; ModLog.Warn("circuit chip: not available (" + ex.Message + ")"); return false; }
        }
        static EntityQuery One(EntityManager em, TypeIndex ti) { var a = new Il2CppStructArray<ComponentType>(1); a[0] = ComponentType.ReadOnly(ti); return em.CreateEntityQuery(a); }
        static unsafe byte* Single(EntityManager em, EntityQuery q, TypeIndex ti) { var l = Ecs.QueryList(q); if (l.Count == 0 || !Ecs.HasC(em, l[0], ti)) return null; return (byte*)Ecs.RO(em, l[0], ti); }
        static bool Runs(EntityManager em, Entity e) { foreach (var t in tiRuns) if (t.Value != 0 && Ecs.Has(em, e, t)) return true; return false; }

        // ------------------------------------------------------------------ every frame
        static float tGarage, tFlight; static int lastCountG = -1, flightScans;
        public static void Step(EntityManager em, float dt)
        {
            try { if (!Signal.Launched && Prepare(em)) BpIdsStep(em, dt); } catch (Exception ex) { ModLog.Warn("blueprint ids: " + ex.Message); bpPending = null; }   // 0.38.18
            try { if (!Signal.Launched && Prepare(em)) GCopyStep(em, dt); } catch (Exception ex) { if (warns++ < 5) ModLog.Warn("G copy: " + ex.Message); gcSel = null; gcKnown = null; }   // 0.43.0
            if (!On || !Prepare(em)) return;
            try
            {
                Minis(em, dt);   // 0.38.1: the miniature in the glass, garage and flight
                if (!Signal.Launched)
                {
                    if (live.Count > 0) Remove(em, "the simulation ended");
                    tried.Clear();
                    if (InputKeys.Pressed(MakeKey)) KeyPressed(em);   // 0.38.8: make / update a chip / take a blueprint
                    PinHints(em, dt);
                    flightScans = 0;
                    // 0.38.2 (lag): the garage blocks are read again when their number changes (a block placed or removed), and every 3 s
                    tGarage += dt; int gc = qGarageBlocks.CalculateEntityCountWithoutFiltering();
                    if ((gc != lastCountG && tGarage >= 0.3f) || tGarage >= 3f) { tGarage = 0f; lastCountG = gc; Garage(em); }
                    return;
                }
                if (Multi.IAmClient(em)) return;
                Follow(em);
                tFlight += dt; if (tFlight >= (flightScans < 10 ? 1f : 10f)) { tFlight = 0f; flightScans++; Flight(em); }   // 0.38.2: every second for the first 10, then every 10 s
            }
            catch (Exception ex) { if (warns++ < 5) ModLog.Warn("circuit chip: " + ex.Message); }
        }
        static int warns;

        // ------------------------------------------------------------------ making a chip
        public static bool HasSelection(EntityManager em) { try { return On && Prepare(em) && Selection(em).Count > 0; } catch (Exception) { return false; } }
        static unsafe List<Entity> Selection(EntityManager em)
        {
            var sel = new List<Entity>();
            var g = Single(em, qGar, tiGar); if (g == null) return sel;
            var map = *(byte**)(g + GameFields.Of(typeof(GarageGrabberSingleton), "_selectionEntitiesMapPtr", 224));
            if (map != null)
            {
                var keys = *(Entity**)(map + 8); var next = *(int**)(map + 16); var buckets = *(int**)(map + 24); int bucketCap = *(int*)(map + 44);
                if (keys != null && next != null && buckets != null && bucketCap > 0 && bucketCap < (1 << 24))
                    for (int b = 0; b < bucketCap; b++) for (int i = buckets[b], n = 0; i >= 0 && n < 100000; i = next[i], n++) sel.Add(keys[i]);
            }
            return sel;
        }
        static unsafe void Make(EntityManager em, List<Entity> sel)
        {
            var core = Single(em, qCore, tiCore); if (core == null) { ModLog.Warn("circuit chip: no Core.Singleton"); return; }
            var data = new Data(); var index = new Dictionary<long, int>(); var ents = new List<Entity>();
            int skippedCable = 0, skippedOther = 0;
            var buf = (byte*)Marshal.AllocHGlobal(1024);
            try
            {
                foreach (var e in sel)
                {
                    if (!Ecs.Alive(em, e) || !Ecs.HasC(em, e, Ecs.tiPrefab)) { skippedOther++; continue; }
                    if (Ecs.IsCable(em, e)) skippedCable++;   // 0.38.2: kept, for the miniature only (they never run)
                    ulong pf = Ecs.Prefab(em, e);
                    if (pf == hChip || Ecs.Has(em, e, tiWhite)) { skippedOther++; continue; }
                    for (int k = 0; k < 1024; k++) buf[k] = 0;
                    BlueprintUtility.ComponentToBinary(em, *(Core.Singleton*)core, e, (void*)buf, null);
                    var bl = new Block { prefab = pf, runs = !Ecs.IsCable(em, e) && Runs(em, e), rec = new byte[RecSize] };
                    if (pf == hPin || pf == hPinPower) { bl.pin = pf == hPin ? 1 : 2; bl.num = PinNum(em, e, bl.pin); bl.runs = false; }
                    Marshal.Copy((IntPtr)buf, bl.rec, 0, RecSize);
                    if (Ecs.HasC(em, e, tiMass)) bl.mass = *(float*)Ecs.RO(em, e, tiMass);
                    if (Ecs.HasC(em, e, tiGT)) { var gt = (float*)Ecs.RO(em, e, tiGT); bl.off = new float3 { x = gt[4], y = gt[5], z = gt[6] }; }
                    var ports = Ecs.Ports(em, e); bl.types = new byte[ports.Length];
                    for (int p = 0; p < ports.Length; p++) { try { bl.types[p] = ((byte*)Ecs.RO(em, ports[p], Ecs.tiPort))[21]; } catch (Exception) { bl.types[p] = 255; } }
                    index[Ecs.K(e)] = data.blocks.Count; data.blocks.Add(bl); ents.Add(e);
                }
            }
            finally { Marshal.FreeHGlobal((IntPtr)buf); }
            if (data.blocks.Count == 0) { ShipShare.Toast(T("SC_Chip_Empty", "Circuit Chip: nothing in the selection can go in a chip")); return; }
            // links: every port of a selected block that reads another selected block's output
            for (int bi = 0; bi < ents.Count; bi++)
            {
                var ports = Ecs.Ports(em, ents[bi]);
                for (int pi = 0; pi < ports.Length; pi++)
                {
                    byte rt = data.blocks[bi].types[pi]; if (rt != 0 && rt != 3 && rt != 5) continue;
                    var src = Ecs.Source(em, ports[pi], out _); if (Ecs.IsNull(src)) continue;
                    var owner = Ecs.Parent(em, src); if (!index.TryGetValue(Ecs.K(owner), out int bo)) continue;
                    int po = Array.FindIndex(Ecs.Ports(em, owner), q => q.Index == src.Index && q.Version == src.Version); if (po < 0) continue;
                    data.links.Add(new[] { bi, pi, bo, po });
                    data.blocks[bi].types[pi] = 0; if (po < data.blocks[bo].types.Length) data.blocks[bo].types[po] = 1;
                }
            }
            // 0.38.4: a cable from an output to a Chip Pin can be kept by the game on the OUTPUT's side only (Andre's chip: the pin's InOut port
            // walked to nothing, its link was lost). Every output of the selection is walked too; one that ends on a data pin feeds that pin.
            var pinPorts = new Dictionary<long, (int b, int p)>();
            for (int b = 0; b < ents.Count; b++) if (data.blocks[b].pin == 1) { var ps = Ecs.Ports(em, ents[b]); for (int p = 0; p < ps.Length; p++) pinPorts[Ecs.K(ps[p])] = (b, p); }
            if (pinPorts.Count > 0)
            {
                for (int bi = 0; bi < ents.Count; bi++)
                {
                    if (data.blocks[bi].pin != 0) continue;
                    var ports = Ecs.Ports(em, ents[bi]);
                    for (int pi = 0; pi < ports.Length && pi < data.blocks[bi].types.Length; pi++)
                    {
                        if (data.blocks[bi].types[pi] != 1) continue;
                        Entity t; try { t = Ecs.Source(em, ports[pi], out _); } catch (Exception) { continue; }
                        if (Ecs.IsNull(t) || !pinPorts.TryGetValue(Ecs.K(t), out var pp)) continue;
                        if (data.links.Exists(l => (l[0] == pp.b && l[1] == pp.p) || (l[2] == pp.b && l[3] == pp.p && l[0] == bi && l[1] == pi))) continue;
                        data.links.Add(new[] { pp.b, pp.p, bi, pi });
                        if (pp.p < data.blocks[pp.b].types.Length) data.blocks[pp.b].types[pp.p] = 0;
                    }
                }
                foreach (var kv in pinPorts)
                {
                    var (b, p) = kv.Value;
                    int into = data.links.FindAll(l => l[0] == b && l[1] == p).Count, from = data.links.FindAll(l => l[2] == b && l[3] == p).Count;
                    string trail = ""; if (into + from == 0) { try { Ecs.Source(em, Ecs.Ports(em, ents[b])[p], out trail); } catch (Exception) { } }
                    ModLog.Info("circuit chip: " + PinText(1, data.blocks[b].num) + " " + (into > 0 ? "is fed by the circuit: the chip's OUTPUT " + (data.blocks[b].num % 4 + 1)
                        : from > 0 ? "feeds " + from + " input(s) of the circuit: the chip's INPUT " + (data.blocks[b].num % 4 + 1)
                        : "has no wire to a selected block (walk:" + trail + ")"));
                }
            }
            // places relative to the middle of the circuit
            float3 c = default; foreach (var b in data.blocks) c = Ecs.Add(c, b.off); c = Ecs.Mul(c, 1f / data.blocks.Count);
            foreach (var b in data.blocks) { b.off = Ecs.Sub(b.off, c); data.extent = Math.Max(data.extent, Math.Max(Math.Abs(b.off.x), Math.Max(Math.Abs(b.off.y), Math.Abs(b.off.z)))); }
            foreach (var b in data.blocks) data.mass += b.mass;
            Save(data, Path.Combine(Dir, "pending.chip"));
            int runs = data.blocks.FindAll(b => b.runs).Count;
            var pinList = string.Join(", ", data.blocks.FindAll(b => b.pin != 0).ConvertAll(b => PinText(b.pin, b.num)));
            ModLog.Info("circuit chip: made from the selection — " + data.blocks.Count + " block(s) (" + runs + " that compute), " + data.links.Count + " data link(s), " +
                        data.mass.ToString("F0") + " kg (the chip weighs " + ChipMass(data).ToString("F0") + "), " + skippedCable + " cable cell(s) (drawn in the miniature only) and " + skippedOther + " other(s) left out; pins: " + (pinList.Length > 0 ? pinList : "none"));
            ShipShare.Toast(T("SC_Chip_Made", "Circuit Chip ready: {0} blocks ({1} compute), {2} links. The next Circuit Chip you place takes it.")
                .Replace("{0}", data.blocks.Count.ToString()).Replace("{1}", runs.ToString()).Replace("{2}", data.links.Count.ToString()));
        }
        static float ChipMass(Data d) => (float)Math.Ceiling(d.mass / 2f);
        // ------------------------------------------------------------------ 0.38.3 Chip Pins: the knob on top picks the chip port
        static readonly float3[] PinKnob = { new float3 { x = 0f, y = 0.0625f, z = 0.012f } };   // models_v2.PIN_KNOB
        static int PinNum(EntityManager em, Entity pin, int kind)
        {
            var a = JointSystem.FindActs(em, pin, PinKnob)[0]; float v = JointSystem.ActValue(em, a);
            int n = kind == 1 ? 4 : 2; if (float.IsNaN(v)) return 0;
            return Math.Max(0, Math.Min(n - 1, (int)Math.Floor(v * n)));
        }
        // 0.38.4 (Andre's test: an "IN 1" pin fed by the circuit gave nothing on any output): a data pin is only a NUMBER now. Its wire says
        // which way it goes: a pin that something in the circuit feeds is the chip's OUTPUT of that number, a pin that feeds the circuit is
        // its INPUT of that number. So the knob has 4 positions, 1..4.
        static string PinText(int kind, int num) => kind == 2 ? "POWER " + (num + 1) : "PIN " + (num % 4 + 1);
        static readonly Dictionary<long, (Entity act, int kind, int shown)> pins = new Dictionary<long, (Entity, int, int)>();
        static float tPins;
        /// <summary>Garage: the pins' knobs say what they are (hint), checked 5 times a second.</summary>
        static void PinHints(EntityManager em, float dt)
        {
            tPins += dt; if (tPins < 0.2f || pins.Count == 0) return; tPins = 0f;
            List<long> gone = null; var upd = new List<(long, (Entity, int, int))>();
            foreach (var kv in pins)
            {
                var (act, kind, shown) = kv.Value;
                if (!Ecs.Alive(em, act)) { (gone ??= new List<long>()).Add(kv.Key); continue; }
                float v = JointSystem.ActValue(em, act); if (float.IsNaN(v)) continue;
                int n = kind == 1 ? 4 : 2, num = Math.Max(0, Math.Min(n - 1, (int)Math.Floor(v * n)));
                if (num == shown) continue;
                Knobs.Hint(em, act, "Chip Pin: " + PinText(kind, num)); upd.Add((kv.Key, (act, kind, num)));
            }
            foreach (var (k, val) in upd) pins[k] = val;
            if (gone != null) foreach (var k in gone) pins.Remove(k);
        }

        // ------------------------------------------------------------------ 0.38.8 the K key (Andre: "an easy way to update the miniature without
        // breaking the block and losing the knobs"; "do both"):
        //   blocks selected (G)              -> the circuit waits for a chip (pending), as before
        //   nothing selected, aim at a chip  -> a waiting circuit goes INTO that chip (its knobs stay: they belong to the chip, not to the circuit);
        //                                       with nothing waiting, the chip is marked: the next K in the blueprint menu fills it
        //   blueprint menu open              -> the blueprint under the mouse becomes the circuit: into the marked chip, or waiting for one
        static string armedGuid; static int armedIndex;
        static void KeyPressed(EntityManager em)
        {
            if (ShipShare.UIOpen()) return;   // 0.38.9: the blueprint menu's K is read by ShipShare.Frame (MenuKey), which runs while the menu is open
            var sel = Selection(em);
            if (sel.Count > 0) { Make(em, sel); return; }
            // 0.42.4 (Andre): K aimed at a chip no longer arms it — K opens the Wrench's panel now (Wrench.cs), and that panel has the
            // "Fill from a blueprint" button. With nothing selected the Wrench says what to do.
            if (Wrench.GarageKey != MakeKey)
            {
                var chip = AimedChip(em);
                if (!Ecs.IsNull(chip)) { IntoChip(em, chip); return; }
                ShipShare.Toast(T("SC_Chip_NoSelection2", "Circuit Chip: select a circuit with the game's selection tool (G) and press {0}; or aim at a Circuit Chip and press {0} to update it from a blueprint").Replace("{0}", MakeKey.ToString()));
            }
        }
        /// <summary>0.39.0: the Wrench's panel of a chip — "Fill from a blueprint" (what K does aimed at the chip).</summary>
        public static void WrenchFill(EntityManager em, Entity chip)
        {
            try { if (!On || Signal.Launched || !Prepare(em)) return; IntoChip(em, chip); }
            catch (Exception ex) { ModLog.Warn("circuit chip: wrench: " + ex.Message); }
        }
        /// <summary>0.39.0: the Wrench's panel — "Make from the selection (G)" (what K does with blocks selected).</summary>
        public static void WrenchFromSelection(EntityManager em)
        {
            try
            {
                if (!On || Signal.Launched || !Prepare(em)) return;
                var sel = Selection(em);
                if (sel.Count > 0) { Make(em, sel); return; }
                ShipShare.Toast(T("SC_Chip_NoSelection3", "Circuit Chip: select the circuit with the game's selection tool (G) first, then use the Wrench's button again"));
            }
            catch (Exception ex) { ModLog.Warn("circuit chip: wrench: " + ex.Message); }
        }
        /// <summary>0.38.9: K in the blueprint menu (called from ShipShare.Frame while the menu is open).</summary>
        public static void MenuKey()
        {
            try { if (!On || !JointSystem.EmOk || Signal.Launched) return; var em = JointSystem.CurrentEm;   // only in the garage: in flight K belongs to the ship's key bindings
                 if (!Prepare(em)) return; FromBlueprintMenu(em); }
            catch (Exception ex) { ModLog.Warn("circuit chip: blueprint menu: " + ex); }
        }
        static Entity AimedChip(EntityManager em)
        {
            if (hChip == 0 || !CamRay(em)) return Entity.Null;
            Entity best = Entity.Null; float bd = 1e9f;
            foreach (var e in Ecs.QueryList(qGarageBlocks))
            {
                if (Ecs.Prefab(em, e) != hChip || Ecs.Has(em, e, tiPrefabTag)) continue;
                float d; try { d = LookDist(em, e); } catch (Exception) { continue; }
                if (d >= 0f && d < bd) { bd = d; best = e; }
            }
            return best;
        }
        static string Pending => Path.Combine(Dir, "pending.chip");
        static void IntoChip(EntityManager em, Entity chip)
        {
            string guid = Ecs.Guid(em, chip); if (guid.Length == 0) return;
            if (File.Exists(Pending))
            {
                File.Copy(Pending, FileOf(guid), true); File.Delete(Pending); Refresh(em, guid);
                armedGuid = null;
                ModLog.Info("circuit chip " + chip.Index + " (" + guid + "): the waiting circuit went into it (its knobs kept)");
                ShipShare.Toast(T("SC_Chip_Updated", "Circuit Chip: updated with the new circuit (the knobs are kept)"));
                return;
            }
            armedGuid = guid; armedIndex = chip.Index;
            ModLog.Info("circuit chip " + chip.Index + " (" + guid + "): marked — the next " + MakeKey + " in the blueprint menu fills it");
            ShipShare.Toast(T("SC_Chip_Armed", "Circuit Chip marked: open the blueprint menu, point at a blueprint and press {0} — this chip takes it (the knobs are kept)").Replace("{0}", MakeKey.ToString()));
        }
        /// <summary>A chip's file changed: its data and miniature are made again.</summary>
        static void Refresh(EntityManager em, string guid)
        {
            cache.Remove(guid);
            List<long> drop = null;
            foreach (var kv in minis) if (kv.Value.guid == guid) (drop ??= new List<long>()).Add(kv.Key);
            if (drop != null) foreach (var k in drop) { foreach (var b in minis[k].blocks) { try { if (Ecs.Alive(em, b.e)) Ecs.Destroy(em, b.e); } catch (Exception) { } } minis.Remove(k); }
            lastCount = -1; tMini = 5f; tGarage = 3f;
        }
        static void FromBlueprintMenu(EntityManager em)
        {
            string fileBase = ShipShare.Hovered();
            if (fileBase == null) { ShipShare.Toast(T("SC_Chip_PointAtBp", "Circuit Chip: point at a blueprint with the mouse, then press {0}").Replace("{0}", MakeKey.ToString())); return; }
            string path = Path.Combine(ShipShare.BlueprintsDir(), fileBase + ".bp");
            Data d;
            try { d = ImportBp(em, path, out string why); if (d == null) { ShipShare.Toast(T("SC_Chip_BpFailed", "Circuit Chip: could not read that blueprint ({0})").Replace("{0}", why)); return; } }
            catch (Exception ex) { ModLog.Warn("circuit chip: blueprint " + path + ": " + ex); ShipShare.Toast(T("SC_Chip_BpFailed", "Circuit Chip: could not read that blueprint ({0})").Replace("{0}", ex.Message)); return; }
            int runs = d.blocks.FindAll(b => b.runs).Count;
            if (armedGuid != null)
            {
                Save(d, FileOf(armedGuid)); Refresh(em, armedGuid);
                ModLog.Info("circuit chip " + armedIndex + " (" + armedGuid + "): filled from the blueprint " + fileBase);
                ShipShare.Toast(T("SC_Chip_FromBp", "Circuit Chip: filled from the blueprint — {0} blocks ({1} compute), {2} links (the knobs are kept)").Replace("{0}", d.blocks.Count.ToString()).Replace("{1}", runs.ToString()).Replace("{2}", d.links.Count.ToString()));
                armedGuid = null; return;
            }
            Save(d, Pending);
            ShipShare.Toast(T("SC_Chip_BpPending", "Circuit Chip ready from the blueprint: {0} blocks ({1} compute), {2} links. The next Circuit Chip you place takes it, or aim at a chip and press {3}.").Replace("{0}", d.blocks.Count.ToString()).Replace("{1}", runs.ToString()).Replace("{2}", d.links.Count.ToString()).Replace("{3}", MakeKey.ToString()));
        }

        /// <summary>0.38.8: a blueprint file read straight into a chip's data. The file: [u32 n] n x [u64 type][u32 size][u32 fields] + fields x 16
        /// bytes, then the records [u64 prefab hash][u32 schema][u32 0] + size bytes (bp_convert.py) — each record is what the game's
        /// ComponentToBinary writes, so each block is made for a moment from its prefab + record (ComponentFromBinary) to read its place, turn,
        /// mass, ports and pin number, and destroyed in the same frame. The wires are found the way the garage lays them: a port links to the
        /// cell in front of it (6.25 cm cell centres, 12.5 cm steps); a cable cell has two ends (+Z, and -Z straight / +Y bent); two ports facing
        /// each other link directly.</summary>
        static unsafe Data ImportBp(EntityManager em, string path, out string why)
        {
            why = null;
            if (!File.Exists(path)) { why = "file not found"; return null; }
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 4) { why = "empty file"; return null; }
            int off = 0; uint ns = BitConverter.ToUInt32(bytes, 0); off = 4; var sizes = new List<int>();
            if (ns > 4096) { why = "not a blueprint"; return null; }
            for (int i = 0; i < ns; i++) { if (off + 16 > bytes.Length) { why = "truncated"; return null; } int size = (int)BitConverter.ToUInt32(bytes, off + 8); uint nf = BitConverter.ToUInt32(bytes, off + 12); off += 16 + 16 * (int)nf; sizes.Add(size); }
            var recs = new List<(ulong h, byte[] p)>();
            while (off < bytes.Length)
            {
                if (off + 16 > bytes.Length) { why = "truncated"; return null; }
                ulong h = BitConverter.ToUInt64(bytes, off); int idx = (int)BitConverter.ToUInt32(bytes, off + 8); off += 16;
                if (idx < 0 || idx >= sizes.Count || off + sizes[idx] > bytes.Length) { why = "bad record"; return null; }
                var pl = new byte[sizes[idx]]; Buffer.BlockCopy(bytes, off, pl, 0, pl.Length); off += pl.Length; recs.Add((h, pl));
            }
            var core = Single(em, qCore, tiCore); var gar = Single(em, qGar, tiGar); var univ = Single(em, qUniv, tiUniv);
            if (core == null || gar == null || univ == null) { why = "the game is not ready"; return null; }
            var prefabs = new Dictionary<ulong, Entity>(); foreach (var pe in Ecs.QueryList(qPrefabs)) { ulong h = Ecs.Prefab(em, pe); if (h != 0 && !prefabs.ContainsKey(h)) prefabs[h] = pe; }
            var data = new Data(); int unknown = 0, big = 0, skipped = 0;
            var ports = new List<(int b, int p, float3 pos, float3 fwd, byte setup)>();
            var cells = new Dictionary<long, (float3 pos, float3 a, float3 b)>();
            var buf = (byte*)Marshal.AllocHGlobal(1024); var rng = new System.Random();
            try
            {
                foreach (var (h, pl) in recs)
                {
                    if (h == hChip) { skipped++; continue; }
                    if (!prefabs.TryGetValue(h, out var pf)) { unknown++; continue; }
                    if (pl.Length > RecSize) { big++; continue; }
                    Entity e; try { e = em.Instantiate(pf); } finally { Ecs.Dirty(); }
                    try
                    {
                        if (Ecs.Has(em, e, tiWhite)) { skipped++; continue; }
                        for (int k = 0; k < 1024; k++) buf[k] = 0;
                        Marshal.Copy(pl, 0, (IntPtr)buf, pl.Length);
                        for (int k = 0; k < 16; k++) buf[k] = (byte)rng.Next(256);   // a guid of its own for the moment it lives (the ship's blocks keep theirs)
                        BlueprintUtility.ComponentFromBinary(em, *(Core.Singleton*)core, *(GarageGrabberSingleton*)gar, *(UniverseCoreSingleton*)univ, e, (void*)buf, null);
                        var bl = new Block { prefab = h, rec = new byte[RecSize] }; Buffer.BlockCopy(pl, 0, bl.rec, 0, pl.Length);
                        bool cable = Ecs.IsCable(em, e);
                        bl.runs = !cable && Runs(em, e);
                        if (Ecs.HasC(em, e, tiMass)) bl.mass = *(float*)Ecs.RO(em, e, tiMass);
                        quaternion rot = quaternion.identity;
                        if (Ecs.HasC(em, e, tiGT)) { var gt = (float*)Ecs.RO(em, e, tiGT); rot = *(quaternion*)gt; bl.off = new float3 { x = gt[4], y = gt[5], z = gt[6] }; }
                        if (h == hPin || h == hPinPower)
                        {
                            bl.pin = h == hPin ? 1 : 2; bl.runs = false;
                            foreach (var c in Ecs.Has(em, e, tiLEG) ? Ecs.BufferEntities(em, e, tiLEG) : new Entity[0])
                            {
                                float v = JointSystem.ActValue(em, c); if (float.IsNaN(v)) continue;
                                int nn = bl.pin == 1 ? 4 : 2; bl.num = Math.Max(0, Math.Min(nn - 1, (int)Math.Floor(v * nn))); break;
                            }
                        }
                        int bi = data.blocks.Count;
                        var ps = Ecs.Ports(em, e); bl.types = new byte[ps.Length];
                        for (int pi = 0; pi < ps.Length; pi++)
                        {
                            var pp = (byte*)Ecs.RO(em, ps[pi], Ecs.tiPort); byte setup = pp[20]; bl.types[pi] = setup;
                            if (!Ecs.HasC(em, ps[pi], Ecs.tiLT)) continue;
                            var lt = Ecs.LT(em, ps[pi]);
                            ports.Add((bi, pi, Ecs.Add(bl.off, Ecs.Rot(rot, lt.Position)), Ecs.Rot(rot, Ecs.Rot(lt.Rotation, new float3 { z = 1f })), setup));
                        }
                        if (cable)
                        {
                            byte shape = *(byte*)Ecs.RO(em, e, tiCableT);
                            cells[CellKey(bl.off)] = (bl.off, Ecs.Rot(rot, new float3 { z = 1f }), Ecs.Rot(rot, shape == 0 ? new float3 { z = -1f } : new float3 { y = 1f }));
                        }
                        data.blocks.Add(bl);
                    }
                    finally { try { Ecs.Destroy(em, e); } catch (Exception) { } }
                }
            }
            finally { Marshal.FreeHGlobal((IntPtr)buf); }
            if (data.blocks.Count == 0) { why = "no block of it can go in a chip"; return null; }
            // the wires
            var portAt = new Dictionary<long, List<int>>();
            for (int i = 0; i < ports.Count; i++) { long k = CellKey(ports[i].pos); if (!portAt.TryGetValue(k, out var l)) portAt[k] = l = new List<int>(); l.Add(i); }
            var pairs = new HashSet<long>();
            const float C = 0.125f;
            for (int i = 0; i < ports.Count; i++)
            {
                var P = ports[i]; if (P.setup == 2) continue;
                var front = Ecs.Add(P.pos, Ecs.Mul(P.fwd, C));
                int other = -1;
                if (portAt.TryGetValue(CellKey(front), out var direct))
                    foreach (int j in direct) if (j != i && CellKey(Ecs.Add(ports[j].pos, Ecs.Mul(ports[j].fwd, C))) == CellKey(P.pos)) { other = j; break; }
                if (other < 0 && cells.TryGetValue(CellKey(front), out var cell) && (CellKey(Ecs.Add(cell.pos, Ecs.Mul(cell.a, C))) == CellKey(P.pos) || CellKey(Ecs.Add(cell.pos, Ecs.Mul(cell.b, C))) == CellKey(P.pos)))
                {
                    var prev = P.pos; var cur = cell;
                    for (int hop = 0; hop < 20000; hop++)
                    {
                        var ea = Ecs.Add(cur.pos, Ecs.Mul(cur.a, C)); var eb = Ecs.Add(cur.pos, Ecs.Mul(cur.b, C));
                        var next = CellKey(ea) == CellKey(prev) ? eb : ea;
                        if (cells.TryGetValue(CellKey(next), out var nc) && (CellKey(Ecs.Add(nc.pos, Ecs.Mul(nc.a, C))) == CellKey(cur.pos) || CellKey(Ecs.Add(nc.pos, Ecs.Mul(nc.b, C))) == CellKey(cur.pos))) { prev = cur.pos; cur = nc; continue; }
                        if (portAt.TryGetValue(CellKey(next), out var ends))
                            foreach (int j in ends) if (j != i && CellKey(Ecs.Add(ports[j].pos, Ecs.Mul(ports[j].fwd, C))) == CellKey(cur.pos)) { other = j; break; }
                        break;
                    }
                }
                if (other < 0) continue;
                long pk = Math.Min(i, other) * 1000000L + Math.Max(i, other); if (!pairs.Add(pk)) continue;
                var A = ports[i]; var B = ports[other];
                (int b, int p, float3 pos, float3 fwd, byte setup) inP, outP;
                if (A.setup == 1 && (B.setup == 0 || B.setup == 3 || B.setup == 5)) { outP = A; inP = B; }
                else if (B.setup == 1 && (A.setup == 0 || A.setup == 3 || A.setup == 5)) { outP = B; inP = A; }
                else if (A.setup == 0 && (B.setup == 3 || B.setup == 5)) { inP = A; outP = B; }
                else if (B.setup == 0 && (A.setup == 3 || A.setup == 5)) { inP = B; outP = A; }
                else continue;
                if (inP.b == outP.b) continue;
                data.links.Add(new[] { inP.b, inP.p, outP.b, outP.p });
                data.blocks[inP.b].types[inP.p] = 0; data.blocks[outP.b].types[outP.p] = 1;
            }
            float3 cc = default; foreach (var b in data.blocks) cc = Ecs.Add(cc, b.off); cc = Ecs.Mul(cc, 1f / data.blocks.Count);
            foreach (var b in data.blocks) { b.off = Ecs.Sub(b.off, cc); data.extent = Math.Max(data.extent, Math.Max(Math.Abs(b.off.x), Math.Max(Math.Abs(b.off.y), Math.Abs(b.off.z)))); data.mass += b.mass; }
            ModLog.Info("circuit chip: blueprint " + Path.GetFileName(path) + " read — " + data.blocks.Count + " block(s) (" + data.blocks.FindAll(b => b.runs).Count + " that compute), "
                + data.links.Count + " data link(s), " + cells.Count + " cable cell(s), " + data.mass.ToString("F0") + " kg" + (unknown > 0 ? "; " + unknown + " of a mod not installed left out" : "")
                + (big + skipped > 0 ? "; " + (big + skipped) + " left out (chips, whiteboards, records too big)" : ""));
            return data;
        }
        static long CellKey(float3 p) { long x = (long)Math.Round(p.x * 16f), y = (long)Math.Round(p.y * 16f), z = (long)Math.Round(p.z * 16f); return ((x + 1048576L) << 42) | ((y + 1048576L) << 21) | (z + 1048576L); }

        // ------------------------------------------------------------------ garage: chips take the pending circuit, weigh what they hold
        static readonly Dictionary<string, Data> cache = new Dictionary<string, Data>();
        static unsafe void Garage(EntityManager em)
        {
            if (hChip == 0) return;
            string pending = Path.Combine(Dir, "pending.chip");
            // what the player holds (the block under the cursor before it is placed) is an instance too: it never takes the circuit
            var hand = new HashSet<long>();
            foreach (var he in Ecs.QueryList(qHand)) foreach (var x in Ecs.BufferEntities(em, he, tiHand)) hand.Add(Ecs.K(x));
            var now = new HashSet<long>();
            foreach (var e in Ecs.QueryList(qGarageBlocks))
            {
                ulong ph = Ecs.Prefab(em, e);
                if ((ph == hPin || ph == hPinPower) && !Ecs.Has(em, e, tiPrefabTag) && !pins.ContainsKey(Ecs.K(e)))
                {
                    var act = JointSystem.FindActs(em, e, PinKnob)[0];
                    if (!Ecs.IsNull(act)) pins[Ecs.K(e)] = (act, ph == hPin ? 1 : 2, -1);
                }
                if (ph != hChip || Ecs.Has(em, e, tiPrefabTag) || hand.Contains(Ecs.K(e))) continue;
                now.Add(Ecs.K(e)); if (!seenChips.Contains(Ecs.K(e))) continue;   // placed for a whole scan before it takes a circuit
                string guid = Ecs.Guid(em, e); if (guid.Length == 0) continue;
                string f = FileOf(guid);
                if (!File.Exists(f) && File.Exists(pending))
                {
                    File.Move(pending, f); cache.Remove(guid);
                    ModLog.Info("circuit chip: block " + e.Index + " (" + guid + ") took the circuit");
                    ShipShare.Toast(T("SC_Chip_Taken", "Circuit Chip: this chip now holds the circuit"));
                }
                var d = Load(guid); if (d == null) continue;
                if (Ecs.HasC(em, e, tiMass))
                {
                    float m = ChipMass(d); var p = (float*)Ecs.RO(em, e, tiMass);
                    if (Math.Abs(*p - m) > 0.01f) *(float*)em.GetComponentDataRawRW(e, tiMass) = m;
                }
            }
            seenChips = now;
        }
        static HashSet<long> seenChips = new HashSet<long>();

        // ------------------------------------------------------------------ flight
        sealed class Live { public Entity chip, part; public Data d; public List<Entity> blocks = new List<Entity>(); public List<(Entity i, Entity o)> links = new List<(Entity, Entity)>(); public List<(Entity port, int n)> ins = new List<(Entity, int)>(); public List<(Entity src, int n)> outs = new List<(Entity, int)>(); public Entity[] chipPorts = new Entity[0]; public float scale; public List<float3> offs = new List<float3>(); }
        static readonly Dictionary<long, Live> live = new Dictionary<long, Live>();
        static readonly HashSet<long> tried = new HashSet<long>();
        static unsafe void Flight(EntityManager em)
        {
            List<long> gone = null;
            foreach (var kv in live) if (!Ecs.Alive(em, kv.Value.chip) || !Ecs.IsPart(em, Ecs.Parent(em, kv.Value.chip))) (gone ??= new List<long>()).Add(kv.Key);
            if (gone != null) foreach (var k in gone) { Drop(em, live[k]); live.Remove(k); }
            if (hChip == 0) return;
            Dictionary<ulong, Entity> prefabs = null;
            foreach (var e in Ecs.Components(em))
            {
                long k = Ecs.K(e);
                if (live.ContainsKey(k) || tried.Contains(k) || Ecs.Prefab(em, e) != hChip) continue;
                tried.Add(k);
                var part = Ecs.Parent(em, e); if (!Ecs.IsPart(em, part)) continue;
                var d = Load(Ecs.Guid(em, e)); if (d == null) { ModLog.Info("circuit chip: block " + e.Index + " holds no circuit"); continue; }
                if (!LogicOn(em, e)) { ModLog.Info("circuit chip " + e.Index + ": LOGIC switch off — only the miniature (nothing runs)"); continue; }   // 0.38.6
                if (prefabs == null) { prefabs = new Dictionary<ulong, Entity>(); foreach (var p in Ecs.QueryList(qPrefabs)) { ulong h = Ecs.Prefab(em, p); if (h != 0 && !prefabs.ContainsKey(h)) prefabs[h] = p; } }
                Start(em, e, part, d, prefabs);
            }
        }
        static unsafe void Start(EntityManager em, Entity chip, Entity part, Data d, Dictionary<ulong, Entity> prefabs)
        {
            var core = Single(em, qCore, tiCore); var gar = Single(em, qGar, tiGar); var univ = Single(em, qUniv, tiUniv);
            if (core == null || gar == null || univ == null) { ModLog.Warn("circuit chip: a game singleton is missing (core " + (core != null) + ", garage " + (gar != null) + ", universe " + (univ != null) + ")"); return; }
            var L = new Live { chip = chip, part = part, d = d, scale = d.extent > 0.2f ? 0.2f / d.extent : 1f };
            var made = new Entity[d.blocks.Count]; int n = 0, missing = 0;
            var rng = new System.Random();
            var buf = (byte*)Marshal.AllocHGlobal(1024);
            try
            {
                for (int i = 0; i < d.blocks.Count; i++)
                {
                    var b = d.blocks[i]; if (!b.runs) continue;
                    if (!prefabs.TryGetValue(b.prefab, out var pf)) { missing++; continue; }
                    Entity e; try { e = em.Instantiate(pf); } finally { Ecs.Dirty(); }
                    for (int k = 0; k < 1024; k++) buf[k] = 0;
                    Marshal.Copy(b.rec, 0, (IntPtr)buf, RecSize);
                    for (int k = 0; k < 16; k++) buf[k] = (byte)rng.Next(256);   // a fresh SCGuid (every record starts with it): never the one of the circuit it was made from
                    BlueprintUtility.ComponentFromBinary(em, *(Core.Singleton*)core, *(GarageGrabberSingleton*)gar, *(UniverseCoreSingleton*)univ, e, (void*)buf, null);
                    Loose(em, e);
                    made[i] = e; L.blocks.Add(e); L.offs.Add(Ecs.Mul(b.off, L.scale)); n++;
                }
            }
            finally { Marshal.FreeHGlobal((IntPtr)buf); }
            // port directions as the game had resolved them in the garage, then the links
            for (int i = 0; i < made.Length; i++)
            {
                if (Ecs.IsNull(made[i])) continue;
                var ps = Ecs.Ports(em, made[i]); var ty = d.blocks[i].types;
                for (int p = 0; p < ps.Length && p < ty.Length; p++)
                {
                    byte t = ty[p]; if (t == 3 || t == 5) t = 1; if (t > 2) continue;
                    var w = (byte*)em.GetComponentDataRawRW(ps[p], Ecs.tiPort); if (w[20] != 2) w[21] = t;
                }
            }
            int links = 0;
            // 0.38.3: the chip's own ports — 0..3 inputs, 4..7 outputs (models_v2.CHIP_PORTS); a link to or from a pin becomes a link to or from them
            var cp = Ecs.Ports(em, chip);
            foreach (var l in d.links)
            {
                var bi = d.blocks[l[0]]; var bo = d.blocks[l[2]];
                if (bi.pin == 1)   // 0.38.4: something feeds a data pin: the chip's output of the pin's number carries it
                {
                    int on = 4 + bi.num % 4; Entity src = Entity.Null;
                    if (bo.pin == 1) { if (bo.num % 4 < cp.Length) src = cp[bo.num % 4]; }   // pin straight to pin: the chip's input passes through
                    else if (!Ecs.IsNull(made[l[2]])) { var po2 = Ecs.Ports(em, made[l[2]]); if (l[3] < po2.Length) { src = po2[l[3]]; ((byte*)em.GetComponentDataRawRW(src, Ecs.tiPort))[21] = 1; } }
                    if (!Ecs.IsNull(src) && on < cp.Length) { L.outs.Add((src, on)); links++; }
                    continue;
                }
                if (bo.pin == 1)   // a data pin feeds a block: it reads the chip's input of the pin's number
                {
                    if (!Ecs.IsNull(made[l[0]])) { var pi2 = Ecs.Ports(em, made[l[0]]); if (l[1] < pi2.Length) { var a2 = (byte*)em.GetComponentDataRawRW(pi2[l[1]], Ecs.tiPort); a2[21] = 0; L.ins.Add((pi2[l[1]], bo.num % 4)); links++; } }
                    continue;
                }
                if (Ecs.IsNull(made[l[0]]) || Ecs.IsNull(made[l[2]])) continue;
                var pi = Ecs.Ports(em, made[l[0]]); var po = Ecs.Ports(em, made[l[2]]);
                if (l[1] >= pi.Length || l[3] >= po.Length) continue;
                var a = (byte*)em.GetComponentDataRawRW(pi[l[1]], Ecs.tiPort); var o = (byte*)em.GetComponentDataRawRW(po[l[3]], Ecs.tiPort);
                *(Entity*)a = po[l[3]]; *(Entity*)(a + 12) = po[l[3]]; a[21] = 0; o[21] = 1;
                L.links.Add((pi[l[1]], po[l[3]])); links++;
            }
            L.chipPorts = cp;
            live[Ecs.K(chip)] = L; Hook();
            Follow(em);
            ModLog.Info("circuit chip " + chip.Index + ": " + n + " block(s) running inside (" + (d.blocks.Count - n - missing) + " that do not compute stay out" + (missing > 0 ? ", " + missing + " whose prefab is not in the game" : "") + "), " + links + " link(s)");
        }
        /// <summary>A block made from its prefab is a garage block: a solid body of its own in the physics world, and everything of it in the
        /// game's queries. What [Debug] chip_test found it needs to run loose and harm nothing.</summary>
        static unsafe void Loose(EntityManager em, Entity e)
        {
            if (!Ecs.Has(em, e, tiActive)) Ecs.Add(em, e, ComponentType.ReadWrite(tiActive));
            if (Ecs.Has(em, e, Ecs.tiPWI)) Ecs.Remove(em, e, ComponentType.ReadWrite(Ecs.tiPWI));
            if (Ecs.Has(em, e, tiLEG))
                foreach (var c in Ecs.BufferEntities(em, e, tiLEG))
                    if (!(c.Index == e.Index && c.Version == e.Version) && Ecs.Alive(em, c) && !Ecs.Has(em, c, tiDisabled)) Ecs.Add(em, c, ComponentType.ReadWrite(tiDisabled));
        }
        /// <summary>Every frame: the loose blocks sit on the chip (their UniversePosition: the game's floating origin turns it into their Position).</summary>
        static unsafe void Follow(EntityManager em)
        {
            foreach (var L in live.Values)
            {
                if (!Ecs.Alive(em, L.chip)) continue;
                var part = Ecs.Parent(em, L.chip); if (!Ecs.HasC(em, part, tiUP) || !Ecs.HasC(em, part, Ecs.tiLT)) continue;
                var pu = (double*)Ecs.RO(em, part, tiUP); var pp = Ecs.LT(em, part).Position;
                Ecs.Pose(em, L.chip, out var cp, out var cr);
                for (int i = 0; i < L.blocks.Count; i++)
                {
                    var e = L.blocks[i]; if (!Ecs.HasC(em, e, tiUP)) continue;
                    var w = Ecs.Add(cp, Ecs.Rot(cr, L.offs[i]));
                    var u = (double*)em.GetComponentDataRawRW(e, tiUP);
                    u[0] = pu[0] + (w.x - pp.x); u[1] = pu[1] + (w.y - pp.y); u[2] = pu[2] + (w.z - pp.z);
                }
            }
        }
        /// <summary>Once per physics tick, before the logic ticks (TickPre postfix): each linked input takes its output's value.</summary>
        public static unsafe void Tick(EntityManager em)
        {
            if (live.Count == 0) return;
            try
            {
                foreach (var L in live.Values)
                {
                    foreach (var (port, n) in L.ins)   // the chip's input N (the game copied its cable into it) -> the block the IN pin fed
                    {
                        if (n >= L.chipPorts.Length || !Ecs.Alive(em, L.chipPorts[n])) continue;
                        float v = *(float*)((byte*)em.GetComponentDataRawRO(L.chipPorts[n], Ecs.tiPort) + 8);
                        if (*(float*)((byte*)em.GetComponentDataRawRO(port, Ecs.tiPort) + 8) != v) *(float*)((byte*)em.GetComponentDataRawRW(port, Ecs.tiPort) + 8) = v;   // 0.42.3: write access only when the value changed
                    }
                    foreach (var (i, o) in L.links)
                    {
                        float v = *(float*)((byte*)em.GetComponentDataRawRO(o, Ecs.tiPort) + 8);
                        if (*(float*)((byte*)em.GetComponentDataRawRO(i, Ecs.tiPort) + 8) != v) *(float*)((byte*)em.GetComponentDataRawRW(i, Ecs.tiPort) + 8) = v;
                    }
                    foreach (var (src, n) in L.outs)   // what fed the OUT pin -> the chip's output N (the game passes it on to its cable)
                    {
                        if (n >= L.chipPorts.Length || !Ecs.Alive(em, L.chipPorts[n]) || !Ecs.Alive(em, src)) continue;
                        float v = *(float*)((byte*)em.GetComponentDataRawRO(src, Ecs.tiPort) + 8);
                        if (*(float*)((byte*)em.GetComponentDataRawRO(L.chipPorts[n], Ecs.tiPort) + 8) != v) *(float*)((byte*)em.GetComponentDataRawRW(L.chipPorts[n], Ecs.tiPort) + 8) = v;
                    }
                }
            }
            catch (Exception ex) { if (warns++ < 5) ModLog.Warn("circuit chip (tick): " + ex.Message); }
        }
        static void Drop(EntityManager em, Live L) { foreach (var b in L.blocks) { try { if (Ecs.Alive(em, b)) Ecs.Destroy(em, b); } catch (Exception) { } } L.blocks.Clear(); L.links.Clear(); }
        static void Remove(EntityManager em, string why)
        {
            int n = 0; foreach (var L in live.Values) { n += L.blocks.Count; Drop(em, L); }
            live.Clear(); tried.Clear();
            if (n > 0) ModLog.Info("circuit chip: " + n + " loose block(s) removed (" + why + ")");
        }
        public static void Forget() { live.Clear(); tried.Clear(); }

        // ------------------------------------------------------------------ 0.38.1 the miniature in the glass
        // Andre: "it should have rendered what the blueprint shows". Every block of the circuit (the ones that do not compute too) is made
        // from its prefab and its record (colour, knob poses), then stripped of everything that makes it a ship block — prefab, garage pose,
        // guid, ports, colliders, physics, mass, power, actionables — so nothing of the game takes it for one (the ship it launches, the garage
        // selection, the circuits, the clicks); its bounds helper is destroyed. What is left are its renderers under a root the mod moves every
        // frame: on the chip's floor, turned with the chip, scaled down to fit the glass. Garage and flight alike (the chip block is the same
        // entity in both). Gone when the chip goes.
        // 0.38.2 (Andre's prints: the miniature "runs away from the block" in flight, does not start at the base, no cables, a bit of lag):
        // the roots are now CHILDREN of the chip (Unity's Parent): the game's transform hierarchy carries them with the chip in the garage and
        // in flight, nothing is moved by the mod every frame. Their UniversePosition is stripped too (the floating origin would write their
        // Position). Built at a tiny scale, then fitted once the game has worked out where their renderers are: the real bounds of the
        // drawn circuit (each renderer's CRPLocalBounds through its LocalToWorld) give the scale and the lift that puts it on the floor.
        sealed class MiniSet { public long hintKey = long.MinValue, poseKey = long.MinValue; public int lastEff = -9; public float tHide = 9f, tCtl = 9f; public Entity chip; public string guid; public int frames; public bool fitted; public Entity[] acts; public float tFind = 9f, viewHold; public float sFit = 1f; public float3 lo, hi; public string pose = ""; public string[] hints = new string[9]; public long[] hinted = new long[9]; public int view = -1; public Entity body; public bool force; public int normalLayer = -1; public bool miniHidden; public Dictionary<long, (Entity e, int layer)> miniHid = new Dictionary<long, (Entity, int)>(); public Dictionary<long, (Entity e, int layer)> hid = new Dictionary<long, (Entity, int)>(); public List<(Entity e, float3 off, quaternion rot)> blocks = new List<(Entity, float3, quaternion)>(); }
        static readonly Dictionary<long, MiniSet> minis = new Dictionary<long, MiniSet>();
        static TypeIndex[] tiStrip; static TypeIndex tiBounds, tiLocalBounds; static float tMini; static int miniFail, lastCount = -1;
        const float S0 = 0.02f;   // the scale the miniature is built at, before it is fitted
        static void PrepareStrip()
        {
            if (tiStrip != null) return;
            var l = new List<TypeIndex>();
            void Add(Func<Il2CppSystem.Type> f) { try { var t = TypeManager.GetTypeIndex(f()); if (t.Value != 0) l.Add(t); } catch (Exception ex) { ModLog.Warn("circuit chip: miniature: a type to strip is missing (" + ex.Message + ")"); } }
            Add(() => Il2CppType.Of<SCPrefab>()); Add(() => Il2CppType.Of<GarageTransform>()); Add(() => Il2CppType.Of<SCGuid>());
            Add(() => Il2CppType.Of<SpaceshipElectricPortRef>()); Add(() => Il2CppType.Of<SpaceshipElectricPort>());
            Add(() => Il2CppType.Of<Unity.Physics.PhysicsCollider>()); Add(() => Il2CppType.Of<SCColliderBlobInstances>()); Add(() => Il2CppType.Of<Unity.Physics.PhysicsWorldIndex>());
            Add(() => Il2CppType.Of<SCActive>()); Add(() => Il2CppType.Of<SCMass>()); Add(() => Il2CppType.Of<SCElectricPower>());
            Add(() => Il2CppType.Of<SCApplyForceToSP>()); Add(() => Il2CppType.Of<ApplyPhysicsStepToUniversePosition>()); Add(() => Il2CppType.Of<OceanFloatingData>());
            Add(() => Il2CppType.Of<ActionableData>()); Add(() => Il2CppType.Of<SCBlueprintClass>()); Add(() => Il2CppType.Of<SCBoundsEntityRef>());
            Add(() => Il2CppType.Of<SCInertiaToShockwave>()); Add(() => Il2CppType.Of<UniversePosition>());
            tiStrip = l.ToArray();
            tiBounds = TypeManager.GetTypeIndex(Il2CppType.Of<SCBoundsEntityRef>());
            tiLocalBounds = TypeManager.GetTypeIndex(Il2CppType.Of<CRPLocalBounds>());
        }
        static bool lastLaunched;
        static unsafe void Minis(EntityManager em, float dt)
        {
            List<long> gone = null;
            // 0.38.10 (Andre: "after I ran the simulation the VIEW went a bit wrong until I reloaded the blueprint"): launching and coming back
            // rebuild the chip's renderers; the layers kept to give back belong to the old ones. On every launch / return the chips show
            // everything again and the VIEW is applied anew.
            if (Signal.Launched != lastLaunched)
            {
                lastLaunched = Signal.Launched;
                foreach (var m in minis.Values) { RestoreAll(em, m); m.acts = null; m.view = -1; m.pose = ""; m.poseKey = long.MinValue; m.hintKey = long.MinValue; m.lastEff = -9; for (int i = 0; i < 9; i++) { m.hints[i] = null; m.hinted[i] = 0; } }
            }
            foreach (var kv in minis)
            {
                var m = kv.Value;
                if (!Ecs.Alive(em, m.chip)) { (gone ??= new List<long>()).Add(kv.Key); continue; }
                if (!m.fitted && ++m.frames >= 3) { try { Fit(em, m); } catch (Exception ex) { m.fitted = true; ModLog.Warn("circuit chip: fitting the miniature: " + ex.Message); } }
                // 0.42.3 (performance): a chip's controls are read 10 times a second (they were read, with the block's id text made anew for each
                // of the seven values kept by the Wrench, on every frame for every chip)
                if (m.fitted) { m.tCtl += dt; if (m.tCtl >= 0.1f) { float dc = m.tCtl; m.tCtl = 0f; try { Controls(em, m, dc); } catch (Exception ex) { if (warns++ < 5) ModLog.Warn("circuit chip: controls: " + ex.Message); } } }
            }
            if (gone != null) foreach (var k in gone) { foreach (var b in minis[k].blocks) { try { if (Ecs.Alive(em, b.e)) Ecs.Destroy(em, b.e); } catch (Exception) { } } minis.Remove(k); }
            // a new chip, or a chip that took a circuit: looked for when the number of blocks changes, and every 5 s
            tMini += dt; if (miniFail > 3 || hChip == 0) return;
            int count = qGarageBlocks.CalculateEntityCountWithoutFiltering();
            if (count == lastCount && tMini < 5f) return;
            lastCount = count; tMini = 0f;
            List<Entity> chips = null;
            foreach (var e in Ecs.QueryList(qGarageBlocks)) if (Ecs.Prefab(em, e) == hChip && !Ecs.Has(em, e, tiPrefabTag)) (chips ??= new List<Entity>()).Add(e);
            if (chips == null) return;
            var hand = new HashSet<long>(); foreach (var he in Ecs.QueryList(qHand)) foreach (var x in Ecs.BufferEntities(em, he, tiHand)) hand.Add(Ecs.K(x));
            Dictionary<ulong, Entity> prefabs = null;
            foreach (var c in chips)
            {
                long k = Ecs.K(c);
                string guid = Ecs.Guid(em, c);
                if (minis.TryGetValue(k, out var old)) { if (old.guid == guid) continue; foreach (var b in old.blocks) { try { if (Ecs.Alive(em, b.e)) Ecs.Destroy(em, b.e); } catch (Exception) { } } minis.Remove(k); }
                if (hand.Contains(k)) continue;

                var d = Load(guid); if (d == null) continue;
                if (prefabs == null) { prefabs = new Dictionary<ulong, Entity>(); foreach (var p in Ecs.QueryList(qPrefabs)) { ulong h = Ecs.Prefab(em, p); if (h != 0 && !prefabs.ContainsKey(h)) prefabs[h] = p; } }
                try { Build(em, c, guid, d, prefabs); }
                catch (Exception ex) { miniFail++; ModLog.Warn("circuit chip: miniature of chip " + c.Index + " failed: " + ex.Message); }
            }
        }
        const float MiniFloor = -0.118f, MiniW = 0.40f, MiniH = 0.32f;   // models_v2: CHIP_FLOOR + the floor's 6 mm + 1 mm; the glass's inside
        static unsafe void Build(EntityManager em, Entity chip, string guid, Data d, Dictionary<ulong, Entity> prefabs)
        {
            PrepareStrip();
            var core = Single(em, qCore, tiCore); var gar = Single(em, qGar, tiGar); var univ = Single(em, qUniv, tiUniv);
            if (core == null || gar == null || univ == null) return;
            var m = new MiniSet { chip = chip, guid = guid };
            var buf = (byte*)Marshal.AllocHGlobal(1024); var rng = new System.Random(); int made = 0;
            try
            {
                // 0.42.3 (performance, Andre: "focus a lot on the miniatures"): every miniature block is a handful of entities the game moves
                // and draws every frame; a whole ship in a chip doubled the world. A miniature of more than [Chip] mini_max_blocks draws only
                // its biggest blocks (by the block's box) — the hull and the large pieces, which is what shows at that size.
                HashSet<int> only = null;
                if (MiniMaxBlocks > 0)
                {
                    var idx = new List<int>();
                    for (int i = 0; i < d.blocks.Count; i++) { if (!prefabs.TryGetValue(d.blocks[i].prefab, out var pf0)) continue; if (!MiniCables && Ecs.Has(em, pf0, tiCableT)) continue; idx.Add(i); }
                    if (idx.Count > MiniMaxBlocks)
                    {
                        idx.Sort((x, y) => { int c = BlockIndex.Volume(d.blocks[y].prefab).CompareTo(BlockIndex.Volume(d.blocks[x].prefab)); return c != 0 ? c : x.CompareTo(y); });
                        only = new HashSet<int>(idx.GetRange(0, MiniMaxBlocks));
                        ModLog.Info("circuit chip " + chip.Index + ": the miniature draws its " + MiniMaxBlocks + " biggest blocks of " + idx.Count + " ([Chip] mini_max_blocks)");
                    }
                }
                int bi = -1;
                foreach (var b in d.blocks)
                {
                    bi++; if (only != null && !only.Contains(bi)) continue;
                    if (!prefabs.TryGetValue(b.prefab, out var pf)) continue;
                    if (!MiniCables && Ecs.Has(em, pf, tiCableT)) continue;   // 0.38.11 (Andre: "take the cables out"): [Chip] mini_cables
                    Entity e; try { e = em.Instantiate(pf); } finally { Ecs.Dirty(); }
                    for (int k = 0; k < 1024; k++) buf[k] = 0;
                    Marshal.Copy(b.rec, 0, (IntPtr)buf, RecSize);
                    for (int k = 0; k < 16; k++) buf[k] = (byte)rng.Next(256);
                    BlueprintUtility.ComponentFromBinary(em, *(Core.Singleton*)core, *(GarageGrabberSingleton*)gar, *(UniverseCoreSingleton*)univ, e, (void*)buf, null);
                    quaternion r = quaternion.identity;
                    if (Ecs.HasC(em, e, tiGT)) r = *(quaternion*)Ecs.RO(em, e, tiGT);
                    Strip(em, e);
                    if (!Ecs.Has(em, e, Ecs.tiParent)) Ecs.Add(em, e, ComponentType.ReadWrite(Ecs.tiParent));
                    *(Entity*)em.GetComponentDataRawRW(e, Ecs.tiParent) = chip;
                    m.blocks.Add((e, b.off, r)); made++;
                }
                foreach (var (e, off, r) in m.blocks) SetLocal(em, e, Ecs.Mul(off, S0), r, S0);
            }
            finally { Marshal.FreeHGlobal((IntPtr)buf); }
            // 0.38.11: the layer a block is drawn on, from a fresh miniature block (the chip's own may already be hidden)
            if (PrepareDeco(em)) foreach (var (e, _, _) in m.blocks) { foreach (var c in Ecs.Has(em, e, tiLEG) ? Ecs.BufferEntities(em, e, tiLEG) : new[] { e }) if (Ecs.HasC(em, c, tiLayer)) { int l = *(int*)Ecs.RO(em, c, tiLayer); if (l != HiddenLayer) { m.normalLayer = l; break; } } if (m.normalLayer >= 0) break; }
            minis[Ecs.K(chip)] = m;
            ModLog.Info("circuit chip " + chip.Index + ": miniature of " + made + " block(s) built, fitting it in the glass");
            if (!droppedLogged && dropped.Count > 0) { droppedLogged = true; ModLog.Info("circuit chip: the miniature keeps only what draws it; taken away: " + string.Join(", ", dropped)); }
        }
        static unsafe void SetLocal(EntityManager em, Entity e, float3 pos, quaternion rot, float scale)
        {
            if (!Ecs.HasC(em, e, Ecs.tiLT)) return;
            var lt = (LocalTransform*)em.GetComponentDataRawRW(e, Ecs.tiLT);
            lt->Position = pos; lt->Rotation = rot; lt->Scale = scale;
        }
        /// <summary>Once the game has placed the renderers: the drawn circuit's real bounds in the chip's own axes give the scale (fit the
        /// glass) and the lift (stand on the floor, centred).</summary>
        static unsafe void Fit(EntityManager em, MiniSet m)
        {
            m.fitted = true;
            Ecs.Pose(em, m.chip, out var cp, out var cr); var inv = Ecs.Inv(cr);
            float3 lo = new float3 { x = 1e9f, y = 1e9f, z = 1e9f }, hi = new float3 { x = -1e9f, y = -1e9f, z = -1e9f }; int n = 0, odd = 0;
            var cs = new float3[8];
            foreach (var (e, off, _) in m.blocks)
            {
                var group = Ecs.Has(em, e, tiLEG) ? Ecs.BufferEntities(em, e, tiLEG) : new[] { e };
                foreach (var c in group)
                {
                    if (!Ecs.Alive(em, c) || !Ecs.HasC(em, c, tiLocalBounds) || !Ecs.HasC(em, c, Ecs.tiLTW)) continue;
                    var bb = (float*)Ecs.RO(em, c, tiLocalBounds); var w = ((LocalToWorld*)Ecs.RO(em, c, Ecs.tiLTW))->Value;
                    bool far = false;
                    for (int k = 0; k < 8; k++)
                    {
                        var p = new float3 { x = bb[0] + ((k & 1) != 0 ? bb[3] : -bb[3]), y = bb[1] + ((k & 2) != 0 ? bb[4] : -bb[4]), z = bb[2] + ((k & 4) != 0 ? bb[5] : -bb[5]) };
                        var wp = math.transform(w, p);
                        cs[k] = Ecs.Mul(Ecs.Rot(inv, Ecs.Sub(wp, cp)), 1f / S0);   // in the circuit's own units
                        if (math.length(Ecs.Sub(cs[k], off)) > 4f) far = true;
                    }
                    // 0.38.4 (Andre: a 12-block circuit drawn tiny, "28,93 x 31,17 x 10,28 m"): a renderer the game has not placed yet (or one it
                    // draws somewhere else) is metres away from its block; it is left out of the measure.
                    if (far) { odd++; continue; }
                    for (int k = 0; k < 8; k++) { lo = math.min(lo, cs[k]); hi = math.max(hi, cs[k]); n++; }
                }
            }
            if (n == 0) { foreach (var (e, off, _) in m.blocks) { lo = math.min(lo, Ecs.Sub(off, new float3 { x = 0.25f, y = 0.25f, z = 0.25f })); hi = math.max(hi, Ecs.Add(off, new float3 { x = 0.25f, y = 0.25f, z = 0.25f })); } }
            var size = Ecs.Sub(hi, lo);
            float s = Math.Min(1f, Math.Min(MiniW / Math.Max(1e-3f, Math.Max(size.x, size.z)), MiniH / Math.Max(1e-3f, size.y)));
            m.sFit = s; m.lo = lo; m.hi = hi; m.pose = ""; m.poseKey = long.MinValue;   // 0.38.6: placed by Pose (the knobs), the next frame
            ModLog.Info("circuit chip " + m.chip.Index + ": miniature fitted — " + size.x.ToString("F2") + " x " + size.y.ToString("F2") + " x " + size.z.ToString("F2") + " m drawn at scale " + s.ToString("F3") + " (" + (n / 8) + " renderers measured" + (odd > 0 ? ", " + odd + " far from their block left out" : "") + ")");
        }
        // ------------------------------------------------------------------ 0.38.6 the chip's controls
        // Andre: "a switch that turns off all the logic of the miniature, three angle knobs with the switches, x / y / z knobs by the ports";
        // the power ports go and a SCALE knob takes their place; the decoration switch becomes a VIEW knob with 3 states: 1 normal, 2 only the
        // base with the ports (no glass), 3 all transparent (only with the logic off and no cable on the ports). Holding the action key on the
        // chip puts VIEW back to normal. Hidden = what the game does to hide a block in the garage (GarageGrabber.SetSCInvisible: CRPLayerID
        // 31); every renderer gets its own layer back. The ports, the click boxes and the glue stay.
        // Positions = the controls' pivots (models_v2: CHIP_LOGIC_SW, CHIP_KNOBS_MX, CHIP_KNOBS_PX).
        static readonly float3[] ChipActs = {
            new float3 { x = -0.244f, y = -0.1875f, z = -0.19f },                                   // LOGIC switch
            new float3 { x = -0.25f, y = -0.1875f, z = -0.105f }, new float3 { x = -0.25f, y = -0.1875f, z = -0.02f },   // VIEW, YAW
            new float3 { x = -0.25f, y = -0.1875f, z = 0.065f }, new float3 { x = -0.25f, y = -0.1875f, z = 0.15f },     // PITCH, ROLL
            new float3 { x = 0.25f, y = -0.1875f, z = -0.1875f }, new float3 { x = 0.25f, y = -0.1875f, z = -0.0625f },  // X, Y
            new float3 { x = 0.25f, y = -0.1875f, z = 0.0625f }, new float3 { x = 0.25f, y = -0.1875f, z = 0.1875f } };  // Z, SCALE
        static readonly string[] ActSuffix = { "logic", "view", "yaw", "pitch", "roll", "px", "py", "pz", "scale" };
        static readonly float[] ActDefault = { 1f, 0f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.75f / 1.75f };
        public static float ScaleMin = 0.25f, ScaleMax = 2f;   // [Chip] mini_scale_min / mini_scale_max
        public static bool MiniCables = false;                  // [Chip] mini_cables (0.38.11)
        public static int MiniMaxBlocks = 600;                  // [Chip] mini_max_blocks (0.42.3)
        const float CaseFloorY = -0.125f, FrameY = 0.002f;     // models_v2: CHIP_FLOOR (the glass's pivot), CHIP_FRAME_Y (posts + top frame)
        const int HiddenLayer = 31; const float ViewHoldTime = 0.8f;
        static TypeIndex tiLayer, tiPCD; static EntityQuery qMine; static bool decoOk, decoFailed; static int lookFrame = -1; static bool lookHeld;
        static float3 eye, eyeFwd;
        static bool PrepareDeco(EntityManager em)
        {
            if (decoOk) return true; if (decoFailed) return false;
            try
            {
                tiLayer = TypeManager.GetTypeIndex(Il2CppType.Of<CRPLayerID>());
                tiPCD = TypeManager.GetTypeIndex(Il2CppType.Of<PlayerControllerData>());
                var m = new Il2CppStructArray<ComponentType>(2); m[0] = ComponentType.ReadOnly(TypeManager.GetTypeIndex(Il2CppType.Of<MyPlayerController>())); m[1] = ComponentType.ReadOnly(tiPCD);
                qMine = em.CreateEntityQuery(m); decoOk = true; return true;
            }
            catch (Exception ex) { decoFailed = true; ModLog.Warn("circuit chip: the VIEW knob is not available (" + ex.Message + ")"); return false; }
        }
        /// <summary>Once a frame: is the action key held, and where does the player's camera look from.</summary>
        static unsafe bool LookHeld(EntityManager em)
        {
            int f = UnityEngine.Time.frameCount; if (f == lookFrame) return lookHeld;
            lookFrame = f; lookHeld = false;
            if (!InputKeys.Holding(Phone.ActionKey)) return false;
            lookHeld = CamRay(em); return lookHeld;
        }
        /// <summary>Where the player's camera is and looks (eye, eyeFwd).</summary>
        static unsafe bool CamRay(EntityManager em)
        {
            if (!PrepareDeco(em)) return false;
            var l = Ecs.QueryList(qMine); if (l.Count == 0 || !Ecs.HasC(em, l[0], tiPCD)) return false;
            var cam = *(Entity*)((byte*)Ecs.RO(em, l[0], tiPCD) + 0xE8);   // PlayerControllerData._cameraEntity (TurretSeat.PlayerCamera)
            if (!Ecs.Alive(em, cam) || !Ecs.HasC(em, cam, Ecs.tiLTW)) return false;
            var w = ((LocalToWorld*)Ecs.RO(em, cam, Ecs.tiLTW))->Value;
            eye = new float3 { x = w.c3.x, y = w.c3.y, z = w.c3.z }; eyeFwd = math.normalize(new float3 { x = w.c2.x, y = w.c2.y, z = w.c2.z });
            return true;
        }
        /// <summary>The camera's ray meets the chip's 0.5 m box within 4.2 m (the game's reach).</summary>
        static bool LooksAt(EntityManager em, Entity chip) => LookDist(em, chip) >= 0f;
        static float LookDist(EntityManager em, Entity chip)
        {
            Ecs.Pose(em, chip, out var p, out var r); var inv = Ecs.Inv(r);
            var o = Ecs.Rot(inv, Ecs.Sub(eye, p)); var d = Ecs.Rot(inv, eyeFwd);
            float t0 = 0f, t1 = 4.2f; const float h = 0.27f;
            for (int a = 0; a < 3; a++)
            {
                float oa = a == 0 ? o.x : a == 1 ? o.y : o.z, da = a == 0 ? d.x : a == 1 ? d.y : d.z;
                if (Math.Abs(da) < 1e-6f) { if (oa < -h || oa > h) return -1f; continue; }
                float ta = (-h - oa) / da, tb = (h - oa) / da; if (ta > tb) { var x = ta; ta = tb; tb = x; }
                t0 = Math.Max(t0, ta); t1 = Math.Min(t1, tb); if (t0 > t1) return -1f;
            }
            return t0;
        }
        /// <summary>0.40.0: the Wrench's label of a miniature setting that left the model (i = 2..8, ActSuffix).</summary>
        internal static string WrenchText(int i, float v)
        {
            switch (i)
            {
                case 2: return T("SC_Chip_Yaw", "Miniature yaw: {0}°").Replace("{0}", Signed(Angle(v)));
                case 3: return T("SC_Chip_Pitch", "Miniature pitch: {0}°").Replace("{0}", Signed(Angle(v)));
                case 4: return T("SC_Chip_Roll", "Miniature roll: {0}°").Replace("{0}", Signed(Angle(v)));
                case 5: return T("SC_Chip_PosX", "Miniature X: {0} cm").Replace("{0}", Signed(Cm(v)));
                case 6: return T("SC_Chip_PosY", "Miniature Y: {0} cm").Replace("{0}", Signed(Cm(v)));
                case 7: return T("SC_Chip_PosZ", "Miniature Z: {0} cm").Replace("{0}", Signed(Cm(v)));
                default: return T("SC_Chip_Scale", "Miniature scale: {0}%").Replace("{0}", Math.Round(Scale(v) * 100f).ToString());
            }
        }
        internal static string SuffixOf(int i) => ActSuffix[i];
        internal static float DefaultOf(int i) => ActDefault[i];
        static int Angle(float v) => (int)Math.Round((Clamp01(v) - 0.5f) * 24f) * 15;            // -180..180 in 15 degree steps, 0.5 = 0
        static int Cm(float v) => (int)Math.Round((Clamp01(v) - 0.5f) * 40f);                     // -20..20 cm, 0.5 = 0
        static float Scale(float v) { float lo = Math.Min(ScaleMin, ScaleMax), hi = Math.Max(ScaleMin, ScaleMax); return lo + (float)Math.Round(Clamp01(v) * (hi - lo) / 0.05f) * 0.05f; }
        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        static string Signed(int v) => v > 0 ? "+" + v : v.ToString();
        /// <summary>The value of one of the chip's controls (saved with the block like the other knobs of the mod), or its default.</summary>
        static float ActRead(EntityManager em, Entity chip, Entity act, int i)
        {
            float v = JointSystem.ActValue(em, act); if (float.IsNaN(v)) return Knobs.StoredOr(em, chip, ActSuffix[i], ActDefault[i]);   // 0.40.0: a knob that left the model = the Wrench's value
            return Knobs.Persist(em, act, chip, v, ActSuffix[i]);
        }
        /// <summary>Flight: is the chip's LOGIC switch on (on when the switch is not found: older bundle).</summary>
        static bool LogicOn(EntityManager em, Entity chip)
        {
            try { var a = JointSystem.FindActs(em, chip, ChipActs); return ActRead(em, chip, a[0], 0) >= 0.5f; } catch (Exception) { return true; }
        }
        static unsafe bool Cabled(EntityManager em, Entity chip)
        {
            foreach (var pt in Ecs.Ports(em, chip)) { if (!Ecs.HasC(em, pt, Ecs.tiPort)) continue; var e = *(Entity*)Ecs.RO(em, pt, Ecs.tiPort); if (!Ecs.IsNull(e)) return true; }
            return false;
        }
        static unsafe void Controls(EntityManager em, MiniSet m, float dt)
        {
            m.tFind += dt;
            if (m.acts == null || m.tFind >= 2f || (m.tFind >= 0.1f && Knobs.FocusUnknownOn(m.chip, m.acts))) { m.tFind = 0f; m.acts = JointSystem.FindActs(em, m.chip, ChipActs); }
            var v = new float[9]; for (int i = 0; i < 9; i++) v[i] = ActRead(em, m.chip, m.acts[i], i);
            bool logic = v[0] >= 0.5f; int view = Math.Max(0, Math.Min(2, (int)Math.Round(Clamp01(v[1]) * 2f)));
            int yaw = Angle(v[2]), pitch = Angle(v[3]), roll = Angle(v[4]), px = Cm(v[5]), py = Cm(v[6]), pz = Cm(v[7]); float sc = Scale(v[8]);
            // holding the action key on the chip puts VIEW back to normal
            if (view != 0 && PrepareDeco(em) && LookHeld(em) && LooksAt(em, m.chip))
            {
                m.viewHold += dt;
                if (m.viewHold >= ViewHoldTime && Ecs.Alive(em, m.acts[1]))
                {
                    var w = (float*)em.GetComponentDataRawRW(m.acts[1], JointSystem.TiActData); if (w != null) w[0] = 0f;
                    m.viewHold = 0f; view = 0; ModLog.Info("circuit chip " + m.chip.Index + ": VIEW back to normal (action key held on the chip)");
                }
            }
            else m.viewHold = 0f;
            bool cabled = view == 2 && Cabled(em, m.chip);
            int eff = view == 2 && (logic || cabled) ? 1 : view;
            if (view != m.view) { m.view = view; m.force = true; ModLog.Info("circuit chip " + m.chip.Index + ": VIEW " + (view == 0 ? "normal" : view == 1 ? "base only" : "miniature only" + (eff != 2 ? " (shows the base: " + (logic ? "the LOGIC is on" : "a cable is on a port") + ")" : ""))); }
            // 0.42.3 (performance): the nine tooltips were built (nine lookups in the game's texts) and compared on every frame for every
            // chip; now only when a value or a control's entity changed. The pose the same, by number instead of by text.
            long poseK = ((((((yaw + 180) * 400L + (pitch + 180)) * 400L + (roll + 180)) * 100L + (px + 50)) * 100L + (py + 50)) * 100L + (pz + 50)) * 2000L + (long)Math.Round(sc * 100f);
            long hintK = poseK * 18L + (logic ? 9 : 0) + view * 3 + eff;
            bool hintsDue = hintK != m.hintKey;
            if (!hintsDue) for (int i = 0; i < 9; i++) { var a0 = m.acts[i]; if (!Ecs.IsNull(a0) && Ecs.K(a0) != m.hinted[i]) { hintsDue = true; break; } }
            if (hintsDue)
            {
                m.hintKey = hintK;
            string[] t = {
                logic ? T("SC_Chip_LogicOn", "Logic: ON (the circuit runs in flight)") : T("SC_Chip_LogicOff", "Logic: OFF (only the miniature)"),
                view == 0 ? T("SC_Chip_View0", "View: normal") : view == 1 ? T("SC_Chip_View1", "View: base and ports only")
                    : eff == 2 ? T("SC_Chip_View2", "View: miniature only (hold E on the chip to see it all)") : T("SC_Chip_View2Blocked", "View: miniature only — needs LOGIC off and no cable on the ports"),
                T("SC_Chip_Yaw", "Miniature yaw: {0}°").Replace("{0}", Signed(yaw)), T("SC_Chip_Pitch", "Miniature pitch: {0}°").Replace("{0}", Signed(pitch)),
                T("SC_Chip_Roll", "Miniature roll: {0}°").Replace("{0}", Signed(roll)),
                T("SC_Chip_PosX", "Miniature X: {0} cm").Replace("{0}", Signed(px)), T("SC_Chip_PosY", "Miniature Y: {0} cm").Replace("{0}", Signed(py)),
                T("SC_Chip_PosZ", "Miniature Z: {0} cm").Replace("{0}", Signed(pz)), T("SC_Chip_Scale", "Miniature scale: {0}%").Replace("{0}", Math.Round(sc * 100f).ToString()) };
            for (int i = 0; i < 9; i++)
            {
                var a = m.acts[i]; if (Ecs.IsNull(a)) continue; long k = Ecs.K(a);
                if (t[i] == m.hints[i] && k == m.hinted[i]) continue;
                Knobs.Hint(em, a, t[i]); m.hints[i] = t[i]; m.hinted[i] = k;
            }
            }
            // the miniature's pose
            if (poseK != m.poseKey) { m.poseKey = poseK; Pose(em, m, yaw, pitch, roll, new float3 { x = px / 100f, y = py / 100f, z = pz / 100f }, sc); }
            Hide(em, m, eff);
        }
        static quaternion Axis(float3 ax, float deg) { float r = deg * (float)Math.PI / 180f, sn = (float)Math.Sin(r / 2), cs = (float)Math.Cos(r / 2); return new quaternion { value = new float4 { x = ax.x * sn, y = ax.y * sn, z = ax.z * sn, w = cs } }; }
        /// <summary>Fitted size x SCALE, turned around the circuit's middle (yaw about Y, pitch about X, roll about Z), standing on the floor at
        /// rest, moved by X / Y / Z.</summary>
        static void Pose(EntityManager em, MiniSet m, int yaw, int pitch, int roll, float3 move, float sc)
        {
            float s = m.sFit * sc;
            var q = Ecs.QMul(Axis(new float3 { y = 1f }, yaw), Ecs.QMul(Axis(new float3 { x = 1f }, pitch), Axis(new float3 { z = 1f }, roll)));
            var ctr = Ecs.Mul(Ecs.Add(m.lo, m.hi), 0.5f);
            var at = Ecs.Add(new float3 { x = 0f, y = MiniFloor + (ctr.y - m.lo.y) * s, z = 0f }, move);
            foreach (var (e, off, r) in m.blocks) SetLocal(em, e, Ecs.Add(at, Ecs.Rot(q, Ecs.Mul(Ecs.Sub(off, ctr), s))), Ecs.QMul(q, r), s);
        }
        /// <summary>The miniature's renderers hidden (layer 31) while the game hides its chip (moved with G), and shown again after.</summary>
        static unsafe void MiniVisible(EntityManager em, MiniSet m, bool visible)
        {
            if (visible == !m.miniHidden) return;
            m.miniHidden = !visible;
            if (!visible)
            {
                foreach (var (e, _, _) in m.blocks)
                    foreach (var c in Ecs.Has(em, e, tiLEG) ? Ecs.BufferEntities(em, e, tiLEG) : new[] { e })
                    {
                        if (!Ecs.Alive(em, c) || !Ecs.HasC(em, c, tiLayer)) continue;
                        int cur = *(int*)Ecs.RO(em, c, tiLayer); if (cur == HiddenLayer) continue;
                        m.miniHid[Ecs.K(c)] = (c, cur); *(int*)em.GetComponentDataRawRW(c, tiLayer) = HiddenLayer;
                    }
            }
            else
            {
                foreach (var (c, layer) in m.miniHid.Values) { try { if (Ecs.Alive(em, c) && Ecs.HasC(em, c, tiLayer)) *(int*)em.GetComponentDataRawRW(c, tiLayer) = layer; } catch (Exception) { } }
                m.miniHid.Clear();
            }
        }
        static unsafe void RestoreAll(EntityManager em, MiniSet m)
        {
            if (!decoOk) { m.hid.Clear(); return; }
            foreach (var (c, layer) in m.hid.Values)
            {
                try { if (Ecs.Alive(em, c) && Ecs.HasC(em, c, tiLayer) && *(int*)Ecs.RO(em, c, tiLayer) == HiddenLayer) *(int*)em.GetComponentDataRawRW(c, tiLayer) = layer; } catch (Exception) { }
            }
            m.hid.Clear();
        }
        /// <summary>eff 0: everything drawn; 1: the glass and the posts / top frame hidden; 2: every renderer of the chip hidden.</summary>
        // 0.38.11 (Andre: with G the miniature should move with the selection, not stay; and "after a simulation, VIEW back to normal but the
        // chip stays invisible until the blueprint is reloaded"). The game hides a block the same way (layer 31) while it is moved with G, and
        // when it hides a block it keeps the layer it had to give it back — so a chip hidden by VIEW across a launch got 31 back as "its" layer.
        // The chip's body renderer tells: at 31 without the VIEW having hidden it = the game hides the chip (moved with G)
        // (its miniature hides too; the copy under the mouse has its own). A chip left at 31 by the game: when the VIEW knob changes, every
        // renderer the VIEW wants drawn gets the layer blocks are drawn on (normalLayer) back.
        static unsafe void Hide(EntityManager em, MiniSet m, int eff)
        {
            if (!PrepareDeco(em)) return;
            if (Ecs.IsNull(m.body) || !Ecs.Alive(em, m.body))
            {
                m.body = Entity.Null;
                foreach (var c in Ecs.Has(em, m.chip, tiLEG) ? Ecs.BufferEntities(em, m.chip, tiLEG) : new Entity[0])
                {
                    if ((c.Index == m.chip.Index && c.Version == m.chip.Version) || !Ecs.HasC(em, c, tiLayer) || !Ecs.HasC(em, c, Ecs.tiLT)) continue;
                    var lp = Ecs.LT(em, c).Position; if (Math.Abs(lp.x) + Math.Abs(lp.y) + Math.Abs(lp.z) < 0.0005f) { m.body = c; break; }
                }
            }
            bool gameHidden = false, stuck = m.force && m.normalLayer >= 0; m.force = false;
            if (!Ecs.IsNull(m.body))
            {
                int bl = *(int*)Ecs.RO(em, m.body, tiLayer);
                if (bl != HiddenLayer) m.normalLayer = bl;
                else if (!m.hid.ContainsKey(Ecs.K(m.body)) && eff != 2 && !stuck) gameHidden = true;
            }
            MiniVisible(em, m, !gameHidden);
            if (eff == 0 && m.hid.Count == 0 && !stuck) return;
            // 0.42.3 (performance): the chip's own pieces were walked every frame while the VIEW was not normal; now when the VIEW changes and twice a second
            m.tHide += UnityEngine.Time.unscaledDeltaTime; if (eff == m.lastEff && !stuck && m.tHide < 0.5f) return; m.tHide = 0f; m.lastEff = eff;
            var group = Ecs.Has(em, m.chip, tiLEG) ? Ecs.BufferEntities(em, m.chip, tiLEG) : new Entity[0];
            foreach (var c in group)
            {
                if ((c.Index == m.chip.Index && c.Version == m.chip.Version) || !Ecs.Alive(em, c) || !Ecs.HasC(em, c, tiLayer)) continue;
                bool want = eff == 2;
                if (eff == 1 && Ecs.HasC(em, c, Ecs.tiLT))
                {
                    var lp = Ecs.LT(em, c).Position;
                    want = Math.Abs(lp.x) < 0.002f && Math.Abs(lp.z) < 0.002f && (Math.Abs(lp.y - CaseFloorY) < 0.0015f || Math.Abs(lp.y - FrameY) < 0.0008f);
                }
                long k = Ecs.K(c); int cur = *(int*)Ecs.RO(em, c, tiLayer);
                if (want) { if (cur != HiddenLayer) { m.hid[k] = (c, cur); *(int*)em.GetComponentDataRawRW(c, tiLayer) = HiddenLayer; } }
                else if (m.hid.TryGetValue(k, out var old)) { if (cur == HiddenLayer) *(int*)em.GetComponentDataRawRW(c, tiLayer) = old.layer; m.hid.Remove(k); }
                else if (stuck && cur == HiddenLayer) *(int*)em.GetComponentDataRawRW(c, tiLayer) = m.normalLayer;
            }
        }
        // 0.38.7 (Andre: a miniature of his whole mech — 4060 blocks — "started a mission of the game, made the mission's sound, then the game
        // crashed"; the log showed the mod's own power bridges and Long Range Transmitters running on the miniature's blocks): taking away a
        // list of components left everything else of a block alive — the game's and the mod's systems found the miniature's objectives,
        // transmitters, slip rings, cameras... Now a miniature entity keeps ONLY what draws it: its transform (LocalTransform, LocalToWorld,
        // Parent / Child, PostTransformMatrix, LinkedEntityGroup) and the renderer's own CRP components; lights, particles, lens flares,
        // cameras and outlines go too. Done in the frame the block is made, before any system sees it.
        // 0.38.9 (Andre: "the chip is not drawing" — the 0.38.7 list took away Simulate, the entity tag every system of the game asks for, and the paint):
        // + Simulate, Disabled (pieces the block keeps hidden), PrecomputedAabb, SCPaintableRenderer / SCPaintableColor (the colour).
        static readonly HashSet<string> KeepNames = new HashSet<string> { "LocalTransform", "LocalToWorld", "Parent", "Child", "PreviousParent", "PostTransformMatrix", "LinkedEntityGroup",
            "Simulate", "Disabled", "PrecomputedAabb", "SCPaintableRenderer", "SCPaintableColor",
            "ActiveWormholeWorld" };   // 0.38.9b: the renderer draws only what is in the active world (Hotbar keeps it on the phone for the same reason)
        static readonly Dictionary<int, bool> keepType = new Dictionary<int, bool>();
        static readonly HashSet<string> dropped = new HashSet<string>(); static bool droppedLogged;
        static bool Keep(TypeIndex ti)
        {
            if (keepType.TryGetValue(ti.Value, out bool k)) return k;
            string n = null; try { var t = TypeManager.GetType(ti); if (t != null) n = t.Name; } catch (Exception) { }
            k = n != null && (KeepNames.Contains(n) || (n.StartsWith("CRP") && !n.StartsWith("CRPLight") && !n.StartsWith("CRPParticle") && !n.StartsWith("CRPLensFlare")
                && !n.StartsWith("CRPCamera") && !n.Contains("Outline") && !n.StartsWith("CRPBlackHole") && !n.StartsWith("CRPWormhole") && !n.StartsWith("CRPLocalTerrain")
                && !n.StartsWith("CRPPlanet") && !n.StartsWith("CRPVolumetric") && !n.StartsWith("CRPShadow") && !n.StartsWith("CRPStar") && !n.StartsWith("CRPDebug")));
            keepType[ti.Value] = k; if (!k && n != null && dropped.Count < 400) dropped.Add(n);
            return k;
        }
        static unsafe void Strip(EntityManager em, Entity e)
        {
            if (Ecs.HasC(em, e, tiBounds)) { var be = *(Entity*)Ecs.RO(em, e, tiBounds); if (Ecs.Alive(em, be)) Ecs.Destroy(em, be); }
            var group = Ecs.Has(em, e, tiLEG) ? Ecs.BufferEntities(em, e, tiLEG) : new[] { e };
            var rm = new List<ComponentType>();
            foreach (var c in group)
            {
                if (!Ecs.Alive(em, c)) continue;
                rm.Clear();
                var types = em.GetComponentTypes(c, Unity.Collections.Allocator.Temp);
                for (int i = 0; i < types.Length; i++) { var ct = types[i]; if (!Keep(ct.TypeIndex)) rm.Add(ComponentType.ReadWrite(ct.TypeIndex)); }
                types.Dispose();
                for (int i = 0; i < rm.Count; i += 15)
                {
                    int cnt = Math.Min(15, rm.Count - i); var arr = new Il2CppStructArray<ComponentType>(cnt);
                    for (int j = 0; j < cnt; j++) arr[j] = rm[i + j];
                    try { var set = new ComponentTypeSet(arr); em.RemoveComponent(c, ref set); } finally { Ecs.Dirty(); }
                }
            }
        }
        /// <summary>0.38.7: the world is going away (back to the menu, a reload): the miniatures go first, the game never sees them.</summary>
        public static void WorldUnload(EntityManager em)
        {
            foreach (var m in minis.Values) foreach (var b in m.blocks) { try { if (Ecs.Alive(em, b.e)) Ecs.Destroy(em, b.e); } catch (Exception) { } }
            if (minis.Count > 0) ModLog.Info("circuit chip: " + minis.Count + " miniature(s) removed before the world unloads");
            minis.Clear(); lastCount = -1;
            if (live.Count > 0) Remove(em, "the world is unloading");
        }

        // ------------------------------------------------------------------ the game's recall and time rewind never meet a loose block
        static bool hookTried, hiddenNow;
        static void Hook()
        {
            if (hookTried) return; hookTried = true;
            try
            {
                var h = Cycle.H ?? new HarmonyLib.Harmony(PluginInfo.PluginGuid + ".chip");
                var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
                var dm = HarmonyLib.AccessTools.Method(typeof(SpaceshipSystem), "DestroySpaceship");
                if (dm != null) h.Patch(dm, prefix: new HarmonyLib.HarmonyMethod(typeof(Chip).GetMethod(nameof(BeforeRecall), flags)));
                else ModLog.Warn("circuit chip: SpaceshipSystem.DestroySpaceship not found — going back to the garage with a chip running WILL crash the game");
                foreach (var name in new[] { "CreateTimepoint", "LoadTimepoint" })
                {
                    var m = HarmonyLib.AccessTools.Method(typeof(TimeRewindSystem.Bursted), name);
                    if (m != null) h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(Chip).GetMethod(nameof(HidePre), flags)), postfix: new HarmonyLib.HarmonyMethod(typeof(Chip).GetMethod(nameof(HidePost), flags)));
                }
            }
            catch (Exception ex) { ModLog.Warn("circuit chip: hooks failed: " + ex.Message); }
        }
        static void BeforeRecall()
        {
            try { var w = World.DefaultGameObjectInjectionWorld; if (w != null && w.IsCreated && live.Count > 0) Remove(w.EntityManager, "the game is taking the ship back to the garage"); }
            catch (Exception ex) { ModLog.Warn("circuit chip: recall: " + ex.Message); }
        }
        static void HidePre()
        {
            try
            {
                if (live.Count == 0 || hiddenNow) return; hiddenNow = true; var em = JointSystem.CurrentEm;
                foreach (var L in live.Values) foreach (var b in L.blocks) if (Ecs.Alive(em, b) && !Ecs.Has(em, b, tiDisabled)) Ecs.Add(em, b, ComponentType.ReadWrite(tiDisabled));
            }
            catch (Exception ex) { ModLog.Warn("circuit chip: hide: " + ex.Message); }
        }
        static void HidePost()
        {
            try
            {
                if (!hiddenNow) return; hiddenNow = false; var em = JointSystem.CurrentEm;
                foreach (var L in live.Values) foreach (var b in L.blocks) if (Ecs.Alive(em, b) && Ecs.Has(em, b, tiDisabled)) Ecs.Remove(em, b, ComponentType.ReadWrite(tiDisabled));
            }
            catch (Exception ex) { ModLog.Warn("circuit chip: show: " + ex.Message); }
        }

        // ------------------------------------------------------------------ file: one line per block, one per link (text, base64 records)
        static void Save(Data d, string path)
        {
            var sb = new System.Text.StringBuilder("chip 1\n");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var b in d.blocks)
                sb.Append("B ").Append(b.prefab).Append(' ').Append(b.runs ? 1 : 0).Append(' ').Append(b.mass.ToString("R", inv)).Append(' ')
                  .Append(b.off.x.ToString("R", inv)).Append(' ').Append(b.off.y.ToString("R", inv)).Append(' ').Append(b.off.z.ToString("R", inv)).Append(' ')
                  .Append(b.types.Length == 0 ? "-" : BitConverter.ToString(b.types).Replace("-", "")).Append(' ').Append(Convert.ToBase64String(b.rec)).Append(b.pin != 0 ? " p=" + b.pin + ":" + b.num : "").Append('\n');
            foreach (var l in d.links) sb.Append("L ").Append(l[0]).Append(' ').Append(l[1]).Append(' ').Append(l[2]).Append(' ').Append(l[3]).Append('\n');
            File.WriteAllText(path, sb.ToString());
        }
        static Data Load(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            if (cache.TryGetValue(guid, out var c)) return c;
            string f = FileOf(guid); if (!File.Exists(f)) return null;
            try
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture; var d = new Data();
                foreach (var line in File.ReadAllLines(f))
                {
                    var p = line.Split(' ');
                    if (p[0] == "B" && p.Length >= 9)
                    {
                        var b = new Block { prefab = ulong.Parse(p[1]), runs = p[2] == "1", mass = float.Parse(p[3], inv),
                                            off = new float3 { x = float.Parse(p[4], inv), y = float.Parse(p[5], inv), z = float.Parse(p[6], inv) }, rec = Convert.FromBase64String(p[8]) };
                        if (p[7] != "-") { b.types = new byte[p[7].Length / 2]; for (int i = 0; i < b.types.Length; i++) b.types[i] = Convert.ToByte(p[7].Substring(i * 2, 2), 16); }
                        if (b.rec.Length < RecSize) Array.Resize(ref b.rec, RecSize);
                        if (p.Length >= 10 && p[9].StartsWith("p=")) { var q = p[9].Substring(2).Split(':'); b.pin = int.Parse(q[0]); b.num = int.Parse(q[1]); }
                        d.blocks.Add(b);
                    }
                    else if (p[0] == "L" && p.Length >= 5) d.links.Add(new[] { int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]) });
                }
                foreach (var b in d.blocks) { d.mass += b.mass; d.extent = Math.Max(d.extent, Math.Max(Math.Abs(b.off.x), Math.Max(Math.Abs(b.off.y), Math.Abs(b.off.z)))); }
                cache[guid] = d; return d;
            }
            catch (Exception ex) { ModLog.Warn("circuit chip: " + f + ": " + ex.Message); return null; }
        }
        static string T(string key, string def) { try { var loc = Localization._cachedInstance; if (loc != null && loc._map != null && loc._map.ContainsKey(key)) return loc._map[key]; } catch (Exception) { } return def; }
    }
}
