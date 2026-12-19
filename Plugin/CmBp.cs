using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CrapMechanics
{
    /// <summary>0.42.1 (Andre: "we have to take it out of knobs.txt and put it in the aupship and in the bp, to be compatible with the share";
    /// the extension his call: ".cmbp"). The mod's settings of a blueprint's blocks — knobs, switches and Wrench values (knobs.txt) and the
    /// names (names.txt) — in a file of their own NEXT TO the blueprint: Blueprints/&lt;id&gt;.cmbp, beside the game's &lt;id&gt;.bp / .bpmeta /
    /// .bpex. The game's .bp is never touched (it only keeps the game's own fields; anything added there could make it refuse the file or
    /// drop it on its next save).
    ///   written — whenever the game writes a .bp (a save, a save-as, the autosave): the folder is looked at every 3 s, and once a .bp has
    ///             been still for 1 s its .cmbp is written with the values of ITS blocks (by SCGuid) as they are at that moment. At the first
    ///             look after the game starts, every blueprint that has no .cmbp yet gets one from knobs.txt (the old ships carry their
    ///             values from then on);
    ///   read    — when a blueprint is loaded from the menu (BpIds: the blocks that came in): its .cmbp goes into the mod's values first —
    ///             what was saved with the ship wins over what knobs.txt had — and the knobs of those blocks are restored again;
    ///   Ship Share — the export takes the .cmbp when there is one; an import writes the new blueprint's .cmbp.
    /// knobs.txt stays the mod's working store (and the fallback for a blueprint with no .cmbp).</summary>
    internal static class CmBp
    {
        public const string Ext = ".cmbp";
        const int Format = 1;
        static readonly Dictionary<string, DateTime> seen = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, DateTime> pending = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static float tScan = 2f; static bool first = true; static int warns; static readonly Queue<string> migrate = new Queue<string>();

        /// <summary>Main thread, every frame (also with the mod cycle paused in a menu: a save happens there).</summary>
        public static void Step(float dt)
        {
            tScan += dt; if (tScan < 3f) return; tScan = 0f;
            string dir; try { dir = ShipShare.BlueprintsDir(); if (!Directory.Exists(dir)) return; } catch (Exception) { return; }
            try
            {
                var now = DateTime.UtcNow;
                foreach (var f in Directory.EnumerateFiles(dir, "*.bp"))
                {
                    DateTime t; try { t = File.GetLastWriteTimeUtc(f); } catch (Exception) { continue; }
                    if (!seen.TryGetValue(f, out var was))
                    {
                        seen[f] = t;
                        if (first && !File.Exists(Path.ChangeExtension(f, Ext))) migrate.Enqueue(f);
                        else if (!first) pending[f] = t;   // a new blueprint (save-as, import)
                        continue;
                    }
                    if (t != was) { seen[f] = t; pending[f] = t; }
                }
                first = false;
                var done = new List<string>();
                foreach (var kv in pending)
                {
                    if ((now - kv.Value).TotalSeconds < 1.0) continue;   // still being written
                    done.Add(kv.Key);
                    Write(kv.Key, "saved");
                }
                foreach (var d in done) pending.Remove(d);
                for (int i = 0; i < 4 && migrate.Count > 0; i++) Write(migrate.Dequeue(), "first copy from knobs.txt");   // a few per look: no hitch at the start
            }
            catch (Exception ex) { if (warns++ < 3) ModLog.Warn("cmbp: " + ex.Message); }
        }

        /// <summary>The .cmbp of one blueprint from the mod's current values of its blocks. Nothing is written when none of its blocks has any.</summary>
        static void Write(string bpPath, string why)
        {
            try
            {
                if (!File.Exists(bpPath)) return;
                var bytes = File.ReadAllBytes(bpPath);
                if (!ShipShare.ParseGuids(bytes, out _, out var guids, out var bad)) { if (warns++ < 5) ModLog.Info("cmbp: " + Path.GetFileName(bpPath) + " not read (" + bad + ")"); return; }
                var knobs = new SortedDictionary<string, float>(StringComparer.Ordinal); var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in Knobs.Snapshot()) if (kv.Key.Length >= 32 && guids.Contains(kv.Key.Substring(0, 32))) knobs[kv.Key] = kv.Value;
                foreach (var kv in Names.Snapshot()) if (kv.Key.Length >= 32 && guids.Contains(kv.Key.Substring(0, 32))) names[kv.Key] = kv.Value;
                string outPath = Path.ChangeExtension(bpPath, Ext);
                if (knobs.Count == 0 && names.Count == 0) { return; }
                WriteFile(outPath, knobs, names);
                ModLog.Info("cmbp: " + Path.GetFileName(outPath) + " written (" + why + "): " + knobs.Count + " value(s), " + names.Count + " name(s)");
            }
            catch (Exception ex) { if (warns++ < 5) ModLog.Warn("cmbp: " + Path.GetFileName(bpPath) + ": " + ex.Message); }
        }
        public static void WriteFile(string outPath, IDictionary<string, float> knobs, IDictionary<string, string> names)
        {
            var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("format", Format); w.WriteString("mod", PluginInfo.PluginName); w.WriteString("mod_version", PluginInfo.PluginVersion);
                w.WriteStartObject("knobs"); foreach (var kv in knobs) w.WriteNumber(kv.Key, kv.Value); w.WriteEndObject();
                w.WriteStartObject("names"); foreach (var kv in names) w.WriteString(kv.Key, kv.Value); w.WriteEndObject();
                w.WriteEndObject();
            }
            string tmp = outPath + ".tmp";
            File.WriteAllBytes(tmp, ms.ToArray());
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tmp, outPath);
            try { seen[Path.ChangeExtension(outPath, ".bp")] = File.GetLastWriteTimeUtc(Path.ChangeExtension(outPath, ".bp")); } catch (Exception) { }
        }
        /// <summary>The values of a .cmbp (false = no file / unreadable).</summary>
        public static bool Read(string fileBase, out Dictionary<string, float> knobs, out Dictionary<string, string> names)
        {
            knobs = new Dictionary<string, float>(StringComparer.Ordinal); names = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                string p = Path.Combine(ShipShare.BlueprintsDir(), fileBase + Ext); if (!File.Exists(p)) return false;
                using var j = JsonDocument.Parse(File.ReadAllBytes(p));
                var r = j.RootElement;
                if (r.TryGetProperty("knobs", out var k) && k.ValueKind == JsonValueKind.Object)
                    foreach (var e in k.EnumerateObject()) if (e.Value.ValueKind == JsonValueKind.Number && e.Value.TryGetSingle(out var v) && !float.IsNaN(v)) knobs[e.Name] = v;
                if (r.TryGetProperty("names", out var n) && n.ValueKind == JsonValueKind.Object)
                    foreach (var e in n.EnumerateObject()) if (e.Value.ValueKind == JsonValueKind.String) names[e.Name] = e.Value.GetString();
                return true;
            }
            catch (Exception ex) { ModLog.Warn("cmbp: " + fileBase + Ext + " not read: " + ex.Message); return false; }
        }
        /// <summary>The block SCGuids that have something in a .cmbp's values.</summary>
        public static HashSet<string> GuidsOf(Dictionary<string, float> knobs, Dictionary<string, string> names)
        {
            var r = new HashSet<string>(StringComparer.Ordinal);
            foreach (var k in knobs.Keys) if (k.Length >= 32) r.Add(k.Substring(0, 32));
            foreach (var k in names.Keys) if (k.Length >= 32) r.Add(k.Substring(0, 32));
            return r;
        }
        /// <summary>BpIds, a blueprint loaded with its own block ids: the .cmbp's values of these blocks go into the mod's (they win).</summary>
        public static int Apply(Dictionary<string, float> knobs, Dictionary<string, string> names, HashSet<string> blockGuids, out int nNames)
        {
            var k2 = new Dictionary<string, float>(StringComparer.Ordinal); var n2 = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in knobs) if (kv.Key.Length >= 32 && blockGuids.Contains(kv.Key.Substring(0, 32))) k2[kv.Key] = kv.Value;
            foreach (var kv in names) if (kv.Key.Length >= 32 && blockGuids.Contains(kv.Key.Substring(0, 32))) n2[kv.Key] = kv.Value;
            nNames = n2.Count > 0 ? Names.Merge(n2) : 0;
            return k2.Count > 0 ? Knobs.MergeFresh(k2) : 0;
        }
        /// <summary>BpIds, a copy with new block ids: the .cmbp's values of the file's block oldG become the values of the new block newG.</summary>
        public static int ApplyAs(Dictionary<string, float> knobs, Dictionary<string, string> names, string oldG, string newG, out int nNames)
        {
            var k2 = new Dictionary<string, float>(StringComparer.Ordinal); var n2 = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in knobs) if (kv.Key.StartsWith(oldG, StringComparison.Ordinal)) k2[newG + kv.Key.Substring(oldG.Length)] = kv.Value;
            foreach (var kv in names) if (kv.Key.StartsWith(oldG, StringComparison.Ordinal)) n2[newG + kv.Key.Substring(oldG.Length)] = kv.Value;
            nNames = n2.Count > 0 ? Names.Merge(n2) : 0;
            return k2.Count > 0 ? Knobs.MergeFresh(k2) : 0;
        }
        public static void Forget() { pending.Clear(); }
    }
}
