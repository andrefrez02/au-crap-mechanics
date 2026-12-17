using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace CrapMechanics
{
    /// <summary>0.37.0 [Debug] chip_test (Andre, 16/12: "pega um bp inteiro e joga ele dentro de um bloco 4x4x4"): the question the whole
    /// miniaturizer rests on, asked of the game itself. Can a logic block of the GAME live LOOSE in the world (instantiated from its
    /// prefab entity, in no part, with no cables) and still be ticked, with its ports linked port to port by the mod?
    /// On paper yes [recon/BlueprintUtility.cs:500, EPC_SCCondition.cs "Query: RO SCTypeCondition, RO buffer SpaceshipElectricPortRef,
    /// WithAll&lt;SCActive&gt;", EPC_SCWirelessTransmitter.cs: + LocalToWorld]. This test, 3 s after a launch, on the host only:
    ///   Constant.out -> Condition.A          (Condition: A == B; B has nothing: 0)
    ///   Condition.out -> Transmitter 1 (sender)        Transmitter 2 = receiver on the same channel
    /// and writes one "chip test:" line per second for 10 s; after 5 s Condition.B is linked to the Constant too (A == B must turn true).
    /// The four blocks are real, visible, and float near the ship (no part = no physics, they touch nothing). They are destroyed when the
    /// simulation ends. Nothing here runs with the option off.</summary>
    /// <remarks>0.37.2, after the first run (16/12): the ticks ran and the values crossed loose ports, then the game died ~15 s later with nothing
    /// in either log. The likely cause is the game's time rewind: loading a timepoint adds the "resolve again" mark to EVERY port (a query)
    /// and the resolver walks them through their blocks' Parent, which a loose block does not have; and what a timepoint saved of a loose
    /// block (ports, labels, server values) is restored through the block's NetcoreEntity, which it does not have either
    /// [recon/TimeRewindSystem__05_rewind_02.cs:217, 236, 366, 469]. So now:
    ///   - every entity of a loose block EXCEPT the block itself gets Unity's Disabled tag: no query of the game sees its ports, labels, knobs
    ///     or renderers any more (they are still read and written by entity, which is how the logic ticks use them), and it is not drawn;
    ///   - the copy the game's SpaceshipElectricGetInputs would do for those ports is done here, once per tick, before the logic ticks;
    ///   - while the game creates or loads a timepoint the blocks themselves are Disabled too, so nothing of theirs is ever in a save.
    /// Each loose block also gets its own spot (LocalToWorld written at once): two of the same kind at one spot were taken for a clip-welded
    /// stack by Clip Weld Unpatch, which rewired the receiver in the first run.</remarks>
    internal static class ChipTest
    {
        public static bool On;
        static TypeIndex tiDisabled, tiLEG, tiGT, tiCollider, tiUP; static Entity refPart; static bool hooked, hookTried; static int hidden;
        static readonly List<(Entity input, Entity output)> links = new List<(Entity, Entity)>();
        static int ticks, beat;
        static bool made, failed; static float t; static int lines;
        static readonly List<Entity> blocks = new List<Entity>();
        static Entity cst, cond, tx, rx; static Entity[] pCst, pCond, pTx, pRx;
        static TypeIndex tiPrefabTag, tiActive, tiResolve; static EntityQuery qPrefabs, qAny; static bool prepared;

        static bool Prepare(EntityManager em)
        {
            if (prepared) return true;
            tiPrefabTag = TypeManager.GetTypeIndex(Il2CppType.Of<Unity.Entities.Prefab>());
            tiActive = TypeManager.GetTypeIndex(Il2CppType.Of<SCActive>());
            tiDisabled = TypeManager.GetTypeIndex(Il2CppType.Of<Disabled>());
            tiLEG = TypeManager.GetTypeIndex(Il2CppType.Of<LinkedEntityGroup>());
            tiGT = TypeManager.GetTypeIndex(Il2CppType.Of<GarageTransform>());
            tiUP = TypeManager.GetTypeIndex(Il2CppType.Of<UniversePosition>());
            tiCollider = TypeManager.GetTypeIndex(Il2CppType.Of<Unity.Physics.PhysicsCollider>());
            var d = new EntityQueryDesc();
            var all = new Il2CppStructArray<ComponentType>(2); all[0] = ComponentType.ReadOnly(Ecs.tiPrefab); all[1] = ComponentType.ReadOnly(tiPrefabTag);
            d.All = all; d.Options = EntityQueryOptions.IncludePrefab;
            var arr = new Il2CppReferenceArray<EntityQueryDesc>(1); arr[0] = d;
            qPrefabs = em.CreateEntityQuery(arr);
            // fallback, in case the game's prefab entities do not carry Unity's Prefab tag: every entity with SCPrefab, the ones in no part
            var d2 = new EntityQueryDesc(); var all2 = new Il2CppStructArray<ComponentType>(1); all2[0] = ComponentType.ReadOnly(Ecs.tiPrefab);
            d2.All = all2; d2.Options = EntityQueryOptions.IncludePrefab | EntityQueryOptions.IncludeDisabledEntities;
            var arr2 = new Il2CppReferenceArray<EntityQueryDesc>(1); arr2[0] = d2; qAny = em.CreateEntityQuery(arr2);
            try { tiResolve = TypeManager.GetTypeIndex(Il2CppType.Of<SpaceshipElectricPortUpdateRuntimeEndEntity>()); } catch (Exception) { }
            prepared = true; return true;
        }

        public static void Step(EntityManager em, float dt)
        {
            if (!On || failed) return;
            try
            {
                if (!Signal.Launched) { if (made) Cleanup(em, "the simulation ended"); t = 0f; return; }
                if (Multi.IAmClient(em)) return;
                t += dt;
                if (!made) { if (t < 3f) return; t = 0f; Make(em); return; }
                if (t < 1f) return;
                if (lines >= 10)
                {
                    // a heartbeat every 5 s for 2 minutes, so the log says how long the game lived with the loose blocks
                    if (t < 5f || beat >= 24) return;
                    t = 0f; beat++;
                    foreach (var b in blocks) if (!Ecs.Alive(em, b)) throw new Exception("a loose block no longer exists (entity " + b.Index + ")");
                    ModLog.Info("chip test: still fine, " + (10 + beat * 5) + " s after the blocks were made (" + ticks + " ticks copied, timepoints seen " + hidden + ") | condition out " + P(em, pCond[4]) + " | receiver " + P(em, pRx[0]));
                    return;
                }
                t = 0f; lines++;
                if (lines == 6) { Link(em, pCond[1], pCst[0]); ModLog.Info("chip test: Condition.B now reads the Constant too (A == B: the output must be the 'true' value from here on)"); }
                Line(em);
                if (lines == 10) ModLog.Info("chip test: done (10 lines). The four loose blocks stay until the simulation ends.");
            }
            catch (Exception ex) { failed = true; ModLog.Warn("chip test: stopped: " + ex); try { Cleanup(em, "error"); } catch (Exception) { } }
        }

        static Entity Spawn(EntityManager em, Dictionary<ulong, Entity> prefabs, string name, float3 pos)
        {
            ulong h = Ecs.HashPrefab(name);
            if (h == 0 || !prefabs.TryGetValue(h, out var pf)) throw new Exception("prefab entity of " + name + " not found (" + prefabs.Count + " prefab entities with SCPrefab)");
            Entity e;
            try { e = em.Instantiate(pf); } finally { Ecs.Dirty(); }
            blocks.Add(e);
            bool hadPrefabTag = Ecs.Has(em, e, tiPrefabTag), hadActive = Ecs.Has(em, e, tiActive), hadParent = Ecs.Has(em, e, Ecs.tiParent);
            if (!hadActive) Ecs.Add(em, e, ComponentType.ReadWrite(tiActive));
            // 0.37.3 (second run, 16/12: "a super bug when the simulation started" — Andre's 117 t ship torn apart one second after the
            // blocks were made): a block fresh from its prefab is a GARAGE block, and a garage block is a solid, still body of its own
            // (PhysicsCollider on the block [recon/EPC_SpaceshipComponent.cs:48]); its pose is its GarageTransform, which was the
            // prefab's (the origin: the middle of the ship), whatever its LocalTransform said. Four solid blocks appeared inside the hull.
            // Now the block leaves the physics world the way the game takes far parts out of it (no PhysicsWorldIndex) and its
            // GarageTransform is written too.
            bool hadCollider = Ecs.Has(em, e, tiCollider), hadWorld = Ecs.Has(em, e, Ecs.tiPWI);
            if (hadWorld) Ecs.Remove(em, e, ComponentType.ReadWrite(Ecs.tiPWI));
            unsafe { if (Ecs.HasC(em, e, tiGT)) { var gt = (float*)em.GetComponentDataRawRW(e, tiGT); gt[4] = pos.x; gt[5] = pos.y; gt[6] = pos.z; } }   // RigidTransform: quaternion (+0), position (+16)
            // 0.37.7 (4th run: all four blocks sat at the same far-away spot, LocalTransform 386083040, -19536348, 56095480): the block carries a
            // UniversePosition (left at zero) and the game's floating origin rewrites Position = UniversePosition - centre every tick. Its
            // universe position is now the reference part's plus the offset; without it there is no telling the loose blocks apart (Clip Weld
            // Unpatch kept taking the two transmitters for a stack) and the wireless range is measured from nowhere.
            bool hadUP = Ecs.HasC(em, e, tiUP);
            unsafe
            {
                if (hadUP && Ecs.HasC(em, refPart, tiUP) && Ecs.HasC(em, refPart, Ecs.tiLT))
                {
                    var pu = (double*)Ecs.RO(em, refPart, tiUP); var pp = Ecs.LT(em, refPart).Position;
                    var u = (double*)em.GetComponentDataRawRW(e, tiUP);
                    u[0] = pu[0] + (pos.x - pp.x); u[1] = pu[1] + (pos.y - pp.y); u[2] = pu[2] + (pos.z - pp.z);
                }
            }
            unsafe
            {
                if (Ecs.HasC(em, e, Ecs.tiLT)) { var lt = (LocalTransform*)em.GetComponentDataRawRW(e, Ecs.tiLT); lt->Position = pos; if (lt->Scale == 0f) lt->Scale = 1f; }
                if (Ecs.HasC(em, e, Ecs.tiLTW)) { var w = (LocalToWorld*)em.GetComponentDataRawRW(e, Ecs.tiLTW); var m = w->Value; m.c3 = new float4 { x = pos.x, y = pos.y, z = pos.z, w = 1f }; w->Value = m; }
            }
            // everything of the block but the block itself: out of every query (ports, labels, knobs, renderers)
            int off = 0, group = 0;
            if (Ecs.Has(em, e, tiLEG))
            {
                var leg = Ecs.BufferEntities(em, e, tiLEG); group = leg.Length;
                foreach (var c in leg)
                {
                    if (c.Index == e.Index && c.Version == e.Version) continue;
                    if (Ecs.Alive(em, c) && !Ecs.Has(em, c, tiDisabled)) { Ecs.Add(em, c, ComponentType.ReadWrite(tiDisabled)); off++; }
                }
            }
            var ports = Ecs.Ports(em, e);
            // a port born with the game's "resolve my cable again" mark would be walked by the game from its (empty) cable link, in a block that
            // is in no part: the mark comes off before the game's system runs (this is the frame's Update; that system runs in the simulation)
            int marked = 0;
            if (tiResolve.Value != 0) foreach (var p in ports) if (Ecs.Alive(em, p) && Ecs.Has(em, p, tiResolve)) { Ecs.Remove(em, p, ComponentType.ReadWrite(tiResolve)); marked++; }
            ModLog.Info("chip test: " + name + " = entity " + e.Index + ":" + e.Version + " from prefab " + pf.Index + " — " + ports.Length + " port(s), Prefab tag " + hadPrefabTag +
                        ", SCActive before " + hadActive + ", Parent " + hadParent + ", LocalTransform " + Ecs.HasC(em, e, Ecs.tiLT) + ", LocalToWorld " + Ecs.HasC(em, e, Ecs.tiLTW) + ", ports with the resolve mark " + marked + "; " + off + " of its " + group + " entities switched off (Disabled); UniversePosition " + hadUP + "; solid body: collider " + hadCollider + ", in the physics world " + hadWorld + " (taken out)"
                        + "; port entities " + string.Join(",", System.Array.ConvertAll(ports, q => q.Index.ToString())));
            return e;
        }

        /// <summary>input reads output: the game's SpaceshipElectricGetInputs copies output._portValue into input._portValue every tick when
        /// input._runtimeType == DataInput (0), input._runtimeEndEntity == output and output._runtimeType == DataOutput (1).</summary>
        static unsafe void Link(EntityManager em, Entity input, Entity output)
        {
            var i = (byte*)em.GetComponentDataRawRW(input, Ecs.tiPort); var o = (byte*)em.GetComponentDataRawRW(output, Ecs.tiPort);
            *(Entity*)i = output; *(Entity*)(i + 12) = output; i[21] = 0;
            o[21] = 1;
            for (int k = links.Count - 1; k >= 0; k--) if (links[k].input.Index == input.Index && links[k].input.Version == input.Version) links.RemoveAt(k);
            links.Add((input, output));
        }

        static void Make(EntityManager em)
        {
            if (!Ecs.Prepare(em) || !Prepare(em)) { failed = true; return; }
            var parts = Ecs.Parts(em);
            if (parts.Count == 0) { t = 2f; return; }
            var prefabs = new Dictionary<ulong, Entity>();
            foreach (var p in Ecs.QueryList(qPrefabs)) { ulong h = Ecs.Prefab(em, p); if (h != 0 && !prefabs.ContainsKey(h)) prefabs[h] = p; }
            int tagged = prefabs.Count;
            if (tagged == 0)
            {
                int any = 0;
                foreach (var p in Ecs.QueryList(qAny)) { any++; if (Ecs.Has(em, p, Ecs.tiParent)) continue; ulong h = Ecs.Prefab(em, p); if (h != 0 && !prefabs.ContainsKey(h)) prefabs[h] = p; }
                ModLog.Info("chip test: no entity has SCPrefab + the Prefab tag; " + any + " entities with SCPrefab in all, " + prefabs.Count + " kinds among the ones in no part (used as prefabs)");
            }
            else ModLog.Info("chip test: " + tagged + " prefab entities (SCPrefab + Prefab tag)");
            refPart = parts[0];
            float3 at = Ecs.Add(Ecs.Position(em, parts[0]), new float3 { x = 0f, y = 6f, z = 0f });
            cst = Spawn(em, prefabs, "SC_Constant", at);
            cond = Spawn(em, prefabs, "SC_Condition", Ecs.Add(at, new float3 { x = 1f, y = 0f, z = 0f }));
            tx = Spawn(em, prefabs, "SC_WirelessTransmitter", Ecs.Add(at, new float3 { x = 2f, y = 0f, z = 0f }));
            rx = Spawn(em, prefabs, "SC_WirelessTransmitter", Ecs.Add(at, new float3 { x = 3f, y = 0f, z = 0f }));
            made = true; lines = 0; beat = 0; ticks = 0; links.Clear(); Hook();
            pCst = Ecs.Ports(em, cst); pCond = Ecs.Ports(em, cond); pTx = Ecs.Ports(em, tx); pRx = Ecs.Ports(em, rx);
            if (pCst.Length < 1 || pCond.Length < 5 || pTx.Length < 1 || pRx.Length < 1) throw new Exception("ports: constant " + pCst.Length + ", condition " + pCond.Length + ", transmitters " + pTx.Length + " / " + pRx.Length);
            Link(em, pCond[0], pCst[0]);      // Condition.A <- Constant
            Link(em, pTx[0], pCond[4]);       // Transmitter 1 sends the Condition's result
            unsafe { var r = (byte*)em.GetComponentDataRawRW(pRx[0], Ecs.tiPort); r[21] = 1; }   // Transmitter 2 = receiver (its port acts as an output)
            ModLog.Info("chip test: 4 loose game blocks made 6 m above the first part, channel " + Ecs.Channel(em, tx) + " / " + Ecs.Channel(em, rx) +
                        ". Expected: Condition.A = the Constant's value; Condition.out = its 'true' value (1) when A == B, else 0; the receiver = Condition.out.");
        }

        static string P(EntityManager em, Entity p)
        {
            if (!Ecs.RawPortPub(em, p, out byte kind, out float val, out Entity end, out _)) return "?";
            byte rt = 255; unsafe { try { rt = ((byte*)Ecs.RO(em, p, Ecs.tiPort))[21]; } catch (Exception) { } }
            return val.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " (type " + kind + "/" + rt + (Ecs.IsNull(end) ? "" : ", end " + end.Index) + ")";
        }
        static void Line(EntityManager em)
        {
            foreach (var b in blocks) if (!Ecs.Alive(em, b)) throw new Exception("a loose block no longer exists (entity " + b.Index + ") — something in the game destroyed it");
            if (lines == 1 || lines == 6)
            {
                // 0.37.6: where the game has the blocks (the 3rd run still had the two transmitters taken for a stack by Clip Weld Unpatch)
                var sb = new System.Text.StringBuilder("chip test: where they are (LocalTransform | LocalToWorld | GarageTransform):");
                foreach (var b in blocks)
                {
                    sb.Append(" [" + b.Index + " ");
                    try { var lt = Ecs.LT(em, b).Position; sb.Append(lt.x.ToString("F2") + "," + lt.y.ToString("F2") + "," + lt.z.ToString("F2")); } catch (Exception) { sb.Append("?"); }
                    sb.Append(" | ");
                    unsafe
                    {
                        try { var w = ((LocalToWorld*)Ecs.RO(em, b, Ecs.tiLTW))->Value.c3; sb.Append(w.x.ToString("F2") + "," + w.y.ToString("F2") + "," + w.z.ToString("F2")); } catch (Exception) { sb.Append("?"); }
                        sb.Append(" | ");
                        try { var g = (float*)Ecs.RO(em, b, tiGT); sb.Append(g[4].ToString("F2") + "," + g[5].ToString("F2") + "," + g[6].ToString("F2")); } catch (Exception) { sb.Append("?"); }
                    }
                    sb.Append("]");
                }
                ModLog.Info(sb.ToString());
            }
            ModLog.Info("chip test: [" + lines + "] constant.out " + P(em, pCst[0]) + " | condition A " + P(em, pCond[0]) + " B " + P(em, pCond[1]) + " out " + P(em, pCond[4]) +
                        " | sender " + P(em, pTx[0]) + " | receiver " + P(em, pRx[0]) + " | SCActive " + Ecs.Has(em, cst, tiActive) + "/" + Ecs.Has(em, cond, tiActive) + "/" + Ecs.Has(em, tx, tiActive) + "/" + Ecs.Has(em, rx, tiActive));
        }

        static void Cleanup(EntityManager em, string why)
        {
            int n = 0;
            foreach (var b in blocks) { try { if (Ecs.Alive(em, b)) { Ecs.Destroy(em, b); n++; } } catch (Exception) { } }
            blocks.Clear(); links.Clear(); made = false; lines = 0; beat = 0;
            ModLog.Info("chip test: " + n + " loose block(s) removed (" + why + ")");
        }
        public static void Forget() { blocks.Clear(); links.Clear(); made = false; lines = 0; beat = 0; t = 0f; }

        /// <summary>Once per physics tick, before the game's logic ticks (the postfix of the TickPre group): what SpaceshipElectricGetInputs does
        /// for the ports it can see — each input takes the value of the output it reads.</summary>
        public static unsafe void Tick(EntityManager em)
        {
            if (!made || links.Count == 0) return;
            try
            {
                for (int k = 0; k < links.Count; k++)
                {
                    var (i, o) = links[k];
                    if (!Ecs.Alive(em, i) || !Ecs.Alive(em, o)) continue;
                    float v = *(float*)((byte*)em.GetComponentDataRawRO(o, Ecs.tiPort) + 8);
                    var w = (byte*)em.GetComponentDataRawRW(i, Ecs.tiPort);
                    if (*(float*)(w + 8) != v) *(float*)(w + 8) = v;
                }
                ticks++;
            }
            catch (Exception ex) { if (!failed) { failed = true; ModLog.Warn("chip test: tick copy stopped: " + ex.Message); } }
        }

        // ---- the game's time rewind never sees a loose block
        static void Hook()
        {
            if (hookTried) return; hookTried = true;
            try
            {
                var h = Cycle.H ?? new HarmonyLib.Harmony(PluginInfo.PluginGuid + ".chip");
                var pre = new HarmonyLib.HarmonyMethod(typeof(ChipTest).GetMethod(nameof(HidePre), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic));
                var post = new HarmonyLib.HarmonyMethod(typeof(ChipTest).GetMethod(nameof(HidePost), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic));
                int n = 0;
                foreach (var name in new[] { "CreateTimepoint", "LoadTimepoint" })
                {
                    var m = HarmonyLib.AccessTools.Method(typeof(TimeRewindSystem.Bursted), name);
                    if (m == null) { ModLog.Warn("chip test: TimeRewindSystem.Bursted." + name + " not found"); continue; }
                    h.Patch(m, prefix: pre, postfix: post); n++;
                }
                hooked = n == 2;
                ModLog.Info("chip test: time rewind hooks " + (hooked ? "on (the loose blocks are hidden while the game saves or loads a timepoint)" : "NOT complete (" + n + " of 2)"));
                // 0.37.5 (third run, 16/12: "it crashed and I had only stopped the simulation"): going back to the garage, the game's
                // SpaceshipSystem.DestroySpaceship takes EVERY entity with SCPrefab and rebuilds it from the blueprint record the launch
                // wrote on it (SCSerializedBlueprintData, SCBoundsEntityRef) [recon_managed/SpaceshipSystem.cs:766-791]. A loose block
                // has neither: the game died there (also the first run's crash). The loose blocks go before it runs.
                var dm = HarmonyLib.AccessTools.Method(typeof(SpaceshipSystem), "DestroySpaceship");
                if (dm == null) ModLog.Warn("chip test: SpaceshipSystem.DestroySpaceship not found — stopping the simulation with loose blocks WILL crash the game");
                else
                {
                    h.Patch(dm, prefix: new HarmonyLib.HarmonyMethod(typeof(ChipTest).GetMethod(nameof(BeforeRecall), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)));
                    ModLog.Info("chip test: recall hook on (the loose blocks are removed before the game takes the ship back to the garage)");
                }
            }
            catch (Exception ex) { ModLog.Warn("chip test: time rewind hooks failed: " + ex.Message); }
        }
        static void BeforeRecall()
        {
            try
            {
                if (blocks.Count == 0) return;
                var w = World.DefaultGameObjectInjectionWorld; if (w == null || !w.IsCreated) return;
                Cleanup(w.EntityManager, "the game is taking the ship back to the garage");
            }
            catch (Exception ex) { ModLog.Warn("chip test: recall: " + ex.Message); }
        }
        static bool hiddenNow;
        static void HidePre()
        {
            try
            {
                if (!made || hiddenNow) return;
                var em = JointSystem.CurrentEm; hiddenNow = true; hidden++;
                foreach (var b in blocks) if (Ecs.Alive(em, b) && !Ecs.Has(em, b, tiDisabled)) Ecs.Add(em, b, ComponentType.ReadWrite(tiDisabled));
                ModLog.Info("chip test: the game is saving or loading a timepoint — loose blocks hidden");
            }
            catch (Exception ex) { ModLog.Warn("chip test: hide: " + ex.Message); }
        }
        static void HidePost()
        {
            try
            {
                if (!hiddenNow) return;
                var em = JointSystem.CurrentEm; hiddenNow = false;
                foreach (var b in blocks) if (Ecs.Alive(em, b) && Ecs.Has(em, b, tiDisabled)) Ecs.Remove(em, b, ComponentType.ReadWrite(tiDisabled));
                ModLog.Info("chip test: timepoint done — loose blocks back");
            }
            catch (Exception ex) { ModLog.Warn("chip test: show: " + ex.Message); }
        }
    }
}
