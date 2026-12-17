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
    internal static class Chip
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
        static ulong hPin, hPinPower; static TypeIndex[] tiRuns; static EntityQuery qGar, qCore, qUniv, qGarageBlocks, qPrefabs, qHand; static ulong hChip;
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
            if (!On || !Prepare(em)) return;
            try
            {
                Minis(em, dt);   // 0.38.1: the miniature in the glass, garage and flight
                if (!Signal.Launched)
                {
                    if (live.Count > 0) Remove(em, "the simulation ended");
                    tried.Clear();
                    if (InputKeys.Pressed(MakeKey)) Make(em);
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
        static unsafe void Make(EntityManager em)
        {
            var g = Single(em, qGar, tiGar); if (g == null) return;
            var map = *(byte**)(g + GameFields.Of(typeof(GarageGrabberSingleton), "_selectionEntitiesMapPtr", 224));
            var sel = new List<Entity>();
            if (map != null)
            {
                var keys = *(Entity**)(map + 8); var next = *(int**)(map + 16); var buckets = *(int**)(map + 24); int bucketCap = *(int*)(map + 44);
                if (keys != null && next != null && buckets != null && bucketCap > 0 && bucketCap < (1 << 24))
                    for (int b = 0; b < bucketCap; b++) for (int i = buckets[b], n = 0; i >= 0 && n < 100000; i = next[i], n++) sel.Add(keys[i]);
            }
            if (sel.Count == 0) { ShipShare.Toast(T("SC_Chip_NoSelection", "Circuit Chip: select the circuit first with the game's selection tool (G), then press {0}").Replace("{0}", MakeKey.ToString())); return; }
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
                        var w = (byte*)em.GetComponentDataRawRW(port, Ecs.tiPort); if (*(float*)(w + 8) != v) *(float*)(w + 8) = v;
                    }
                    foreach (var (i, o) in L.links)
                    {
                        float v = *(float*)((byte*)em.GetComponentDataRawRO(o, Ecs.tiPort) + 8);
                        var w = (byte*)em.GetComponentDataRawRW(i, Ecs.tiPort);
                        if (*(float*)(w + 8) != v) *(float*)(w + 8) = v;
                    }
                    foreach (var (src, n) in L.outs)   // what fed the OUT pin -> the chip's output N (the game passes it on to its cable)
                    {
                        if (n >= L.chipPorts.Length || !Ecs.Alive(em, L.chipPorts[n]) || !Ecs.Alive(em, src)) continue;
                        float v = *(float*)((byte*)em.GetComponentDataRawRO(src, Ecs.tiPort) + 8);
                        var w = (byte*)em.GetComponentDataRawRW(L.chipPorts[n], Ecs.tiPort); if (*(float*)(w + 8) != v) *(float*)(w + 8) = v;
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
        sealed class MiniSet { public Entity chip; public string guid; public int frames; public bool fitted; public Entity decoAct; public bool decoOn, decoLogged; public float decoHold; public Dictionary<long, (Entity e, int layer)> hid = new Dictionary<long, (Entity, int)>(); public List<(Entity e, float3 off, quaternion rot)> blocks = new List<(Entity, float3, quaternion)>(); }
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
        static unsafe void Minis(EntityManager em, float dt)
        {
            List<long> gone = null;
            foreach (var kv in minis)
            {
                var m = kv.Value;
                if (!Ecs.Alive(em, m.chip)) { (gone ??= new List<long>()).Add(kv.Key); continue; }
                if (!m.fitted && ++m.frames >= 3) { try { Fit(em, m); } catch (Exception ex) { m.fitted = true; ModLog.Warn("circuit chip: fitting the miniature: " + ex.Message); } }
                if (m.fitted) { try { Decorate(em, m, dt); } catch (Exception ex) { if (warns++ < 5) ModLog.Warn("circuit chip: decoration switch: " + ex.Message); } }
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
                foreach (var b in d.blocks)
                {
                    if (!prefabs.TryGetValue(b.prefab, out var pf)) continue;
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
            minis[Ecs.K(chip)] = m;
            ModLog.Info("circuit chip " + chip.Index + ": miniature of " + made + " block(s) built, fitting it in the glass");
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
            var lift = new float3 { x = -(lo.x + hi.x) * 0.5f * s, y = MiniFloor - lo.y * s, z = -(lo.z + hi.z) * 0.5f * s };
            foreach (var (e, off, r) in m.blocks) SetLocal(em, e, Ecs.Add(lift, Ecs.Mul(off, s)), r, s);
            ModLog.Info("circuit chip " + m.chip.Index + ": miniature fitted — " + size.x.ToString("F2") + " x " + size.y.ToString("F2") + " x " + size.z.ToString("F2") + " m drawn at scale " + s.ToString("F3") + " (" + (n / 8) + " renderers measured" + (odd > 0 ? ", " + odd + " far from their block left out" : "") + ")");
        }
        // ------------------------------------------------------------------ 0.38.4 decoration switch
        // Andre: "a switch on the block that takes away all the ports, the glass and every detail of the model (all transparent, even the switch
        // itself) and shows only the miniature, to look nice as decoration; it shows the rest again only if I look at it and hold E".
        // Hidden the way the game hides a block in the garage (GarageGrabber.SetSCInvisible: CRPLayerID = 31): every renderer of the chip goes to
        // layer 31 and gets its own layer back later. Only what is DRAWN goes: the ports, the switch's click box and the glue stay, so the
        // cables keep working and the switch can still be flipped (look at it, hold E: the chip shows up, press E on the switch).
        static readonly float3[] DecoSwitch = { new float3 { x = -0.244f, y = -0.1875f, z = 0.14f } };   // models_v2.CHIP_DECO_SW
        const int HiddenLayer = 31; const float DecoHoldTime = 0.8f;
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
            catch (Exception ex) { decoFailed = true; ModLog.Warn("circuit chip: the decoration switch is not available (" + ex.Message + ")"); return false; }
        }
        /// <summary>Once a frame: is the action key held, and where does the player's camera look from.</summary>
        static unsafe bool LookHeld(EntityManager em)
        {
            int f = UnityEngine.Time.frameCount; if (f == lookFrame) return lookHeld;
            lookFrame = f; lookHeld = false;
            if (!InputKeys.Holding(Phone.ActionKey)) return false;
            var l = Ecs.QueryList(qMine); if (l.Count == 0 || !Ecs.HasC(em, l[0], tiPCD)) return false;
            var cam = *(Entity*)((byte*)Ecs.RO(em, l[0], tiPCD) + 0xE8);   // PlayerControllerData._cameraEntity (TurretSeat.PlayerCamera)
            if (!Ecs.Alive(em, cam) || !Ecs.HasC(em, cam, Ecs.tiLTW)) return false;
            var w = ((LocalToWorld*)Ecs.RO(em, cam, Ecs.tiLTW))->Value;
            eye = new float3 { x = w.c3.x, y = w.c3.y, z = w.c3.z }; eyeFwd = math.normalize(new float3 { x = w.c2.x, y = w.c2.y, z = w.c2.z });
            lookHeld = true; return true;
        }
        /// <summary>The camera's ray meets the chip's 0.5 m box within 4.2 m (the game's reach).</summary>
        static bool LooksAt(EntityManager em, Entity chip)
        {
            Ecs.Pose(em, chip, out var p, out var r); var inv = Ecs.Inv(r);
            var o = Ecs.Rot(inv, Ecs.Sub(eye, p)); var d = Ecs.Rot(inv, eyeFwd);
            float t0 = 0f, t1 = 4.2f; const float h = 0.27f;
            for (int a = 0; a < 3; a++)
            {
                float oa = a == 0 ? o.x : a == 1 ? o.y : o.z, da = a == 0 ? d.x : a == 1 ? d.y : d.z;
                if (Math.Abs(da) < 1e-6f) { if (oa < -h || oa > h) return false; continue; }
                float ta = (-h - oa) / da, tb = (h - oa) / da; if (ta > tb) { var x = ta; ta = tb; tb = x; }
                t0 = Math.Max(t0, ta); t1 = Math.Min(t1, tb); if (t0 > t1) return false;
            }
            return true;
        }
        static unsafe void Decorate(EntityManager em, MiniSet m, float dt)
        {
            if (!PrepareDeco(em)) return;
            if (Ecs.IsNull(m.decoAct) || !Ecs.Alive(em, m.decoAct))
            {
                m.decoAct = JointSystem.FindActs(em, m.chip, DecoSwitch)[0];
                if (Ecs.IsNull(m.decoAct)) { if (!m.decoLogged) { m.decoLogged = true; ModLog.Info("circuit chip " + m.chip.Index + ": no decoration switch on this block (rebuild the bundle in the Modkit)"); } return; }
            }
            float v = JointSystem.ActValue(em, m.decoAct); bool on = !float.IsNaN(v) && v > 0.5f;
            if (on != m.decoOn)
            {
                m.decoOn = on;
                ModLog.Info("circuit chip " + m.chip.Index + ": decoration " + (on ? "ON — only the miniature is drawn (look at the chip and hold the action key to see it all)" : "off"));
            }
            // 0.38.4b (Andre: "the E should be a long press that puts the switch back to normal"): holding the action key 0.8 s while looking
            // at a decorated chip turns the switch off.
            if (on && LookHeld(em) && LooksAt(em, m.chip))
            {
                m.decoHold += dt;
                if (m.decoHold >= DecoHoldTime)
                {
                    var w = (float*)em.GetComponentDataRawRW(m.decoAct, JointSystem.TiActData); if (w != null) w[0] = 0f;
                    m.decoHold = 0f; on = false; m.decoOn = false;
                    ModLog.Info("circuit chip " + m.chip.Index + ": decoration off (action key held on the chip)");
                }
            }
            else m.decoHold = 0f;
            bool hide = on;
            if (!hide && m.hid.Count == 0) return;
            var group = Ecs.Has(em, m.chip, tiLEG) ? Ecs.BufferEntities(em, m.chip, tiLEG) : new Entity[0];
            foreach (var c in group)
            {
                if ((c.Index == m.chip.Index && c.Version == m.chip.Version) || !Ecs.Alive(em, c) || !Ecs.HasC(em, c, tiLayer)) continue;
                long k = Ecs.K(c); int cur = *(int*)Ecs.RO(em, c, tiLayer);
                if (hide)
                {
                    if (cur == HiddenLayer) continue;
                    m.hid[k] = (c, cur); *(int*)em.GetComponentDataRawRW(c, tiLayer) = HiddenLayer;
                }
                else if (m.hid.TryGetValue(k, out var old))
                {
                    if (cur == HiddenLayer) *(int*)em.GetComponentDataRawRW(c, tiLayer) = old.layer;
                    m.hid.Remove(k);
                }
            }
            if (!hide) m.hid.Clear();
        }
        static unsafe void Strip(EntityManager em, Entity e)
        {
            if (Ecs.HasC(em, e, tiBounds)) { var be = *(Entity*)Ecs.RO(em, e, tiBounds); if (Ecs.Alive(em, be)) Ecs.Destroy(em, be); }
            var group = Ecs.Has(em, e, tiLEG) ? Ecs.BufferEntities(em, e, tiLEG) : new[] { e };
            foreach (var c in group)
            {
                if (!Ecs.Alive(em, c)) continue;
                foreach (var t in tiStrip) if (Ecs.Has(em, c, t)) Ecs.Remove(em, c, ComponentType.ReadWrite(t));
            }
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
