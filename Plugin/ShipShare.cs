using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BepInEx.Configuration;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CrapMechanics
{
    /// <summary>0.31.40 Ship Share (Andre: "to send my bp to a friend I had to take the bp, the .cfg, the configs... can we tie it all to the bp?
    /// ...without someone else's configs overwriting mine"). One file per ship, "&lt;name&gt;.aupship" (a zip):
    ///   ship.bp / ship.bpmeta / ship.bpex (the game's own files, .bpex only when the ship has one),
    ///   crapmech.json = the mod's knob values and Remote Computer names of THAT ship's blocks, and the flight settings of the sender.
    /// Export: hover a blueprint in the game's blueprint menu and press [Share] export_key (Ctrl+E): the file goes to
    /// "Documents/Crap Mechanics Workshop/Exported". Import: drop .aupship files in ".../Inbox": the ship appears in the blueprint menu's
    /// folder "Crap Mechanics: Workshop". Every block of the imported copy gets a NEW SCGuid (the game keeps the SCGuid when a ship is saved
    /// again, so two versions of a ship share them — and the mod keeps knobs and names by SCGuid): the copy's knobs and names are its own
    /// and nothing of the player's is touched. The sender's flight settings become a ship profile (config/CrapMechanics/ships) that is in
    /// effect only while that ship (or one saved from it) is the one in the garage / flying; the player's .cfg file is never written.</summary>
    internal static partial class ShipShare
    {
        public const string WorkshopFolder = "Crap Mechanics: Workshop";
        const string Ext = ".aupship";
        const ulong GuidFieldHash = 0x5a9afb0dddc03646UL;   // the SCGuid field of every struct in a .bp (16 bytes, type code 16)
        const int Format = 1;
        public static ConfigEntry<string> FolderCfg, ExportKeyCfg; public static ConfigEntry<bool> ShipSettingsCfg, ExportSettingsCfg, OpenFolderCfg, ClipboardCfg, ButtonsCfg;

        // ------------------------------------------------------------------ settings that travel with a ship
        // Whole sections: they only change how a ship's blocks behave. Never: [General], [Debug], [Bonus], [Multiplayer], [Share], keys,
        // the sound performance switches, nor the player's own view / comfort settings (camera, sensitivity, phone in the hand...).
        static readonly HashSet<string> ShipSections = new HashSet<string>(StringComparer.Ordinal) {
            "Thrusters", "Physics", "Piston", "Motor", "Small Motor", "Medium Motor", "Large Motor", "Fuel Motor", "Small Fuel Motor", "Medium Fuel Motor",
            "Large Fuel Motor", "Bearing", "Wheel", "Recoupler", "Slip Ring", "Signal", "Cheats",
            "Reaction Wheel", "Gyroscope", "Suspension", "Stabilizer", "Rubber", "Gravity Generator" };   // 0.33.1: the sections of the blocks added after Ship Share (0.32.x) and 0.33.1's
        static readonly HashSet<string> ShipKeys = new HashSet<string>(StringComparer.Ordinal) {
            "Turret Seat|whole_until_aimed", "Turret Seat|mass_factor_max", "Turret Seat|gain", "Turret Seat|max_speed", "Turret Seat|link_acceleration",
            "Turret Seat|infinite_inertia", "Beacon|power", "Remote Computer|power", "Remote Computer|range_m", "Remote Computer|wireless_send_ticks",
            "Air|frame_seam_like_game" };
        public static bool TravelsWithShip(ConfigDefinition d) => d != null && (ShipSections.Contains(d.Section) || ShipKeys.Contains(d.Section + "|" + d.Key));

        // ------------------------------------------------------------------ profile in effect
        sealed class Profile { public string Id, Name, File; public HashSet<string> Sample = new HashSet<string>(StringComparer.Ordinal); public Dictionary<string, string> Settings = new Dictionary<string, string>(StringComparer.Ordinal); }
        static List<Profile> profiles; static Profile active;
        static readonly Dictionary<ConfigEntryBase, object> over = new Dictionary<ConfigEntryBase, object>();
        static ConfigFile cfg;

        /// <summary>CrapMechanicsPlugin.V: the player's value, or the one of the ship profile in effect.</summary>
        public static T Value<T>(ConfigEntry<T> e)
        {
            if (active == null || over.Count == 0) return e.Value;
            return over.TryGetValue(e, out var o) && o is T t ? t : e.Value;
        }

        public static void Bind(ConfigFile c)
        {
            cfg = c;
            FolderCfg = c.Bind("Share", "folder", "", "Ship Share: the folder of shared ships. Empty = 'Crap Mechanics Workshop' in your Documents. Inside it: 'Exported' (the ships you export) and 'Inbox' (drop .aupship files here; the mod imports them and moves them to Inbox/Imported)");
            ExportKeyCfg = c.Bind("Share", "export_key", "Ctrl+E", "Ship Share: in the game's blueprint menu, point at a blueprint with the mouse and press this to export it as ONE file (<name>.aupship in the 'Exported' folder): the blueprint, the mod's knob values and Remote Computer names of its blocks, and your flight settings. Modifiers: Ctrl, Shift, Alt, joined with + (e.g. Ctrl+E, Shift+F5)");
            ExportSettingsCfg = c.Bind("Share", "export_flight_settings", true, "Ship Share: exported ships carry your flight settings (the sections that change how a ship's blocks behave: Thrusters, Physics, Piston, Motors, Bearing, Wheel, Recoupler, Slip Ring, Signal, Cheats and a few keys of Turret Seat, Beacon, Remote Computer and Air). Never your keys, debug, multiplayer, sound performance, camera or comfort settings");
            ShipSettingsCfg = c.Bind("Share", "use_ship_settings", true, "Ship Share: an imported ship that came with flight settings uses THEM while it (or a ship saved from it) is the one in the garage or flying; any other ship uses your settings. Your .cfg is never changed. Off = every ship uses your settings");
            OpenFolderCfg = c.Bind("Share", "open_explorer_after_export", false, "Ship Share: after an export, open the 'Exported' folder in Windows Explorer with the new file selected");
            ClipboardCfg = c.Bind("Share", "copy_to_clipboard", true, "Ship Share: after an export the file is put in the Windows clipboard, as if you had copied it in Explorer: paste it in Discord (or in a folder) with Ctrl+V");
            ButtonsCfg = c.Bind("Share", "menu_buttons", true, "Ship Share: buttons in the game's blueprint menu — a share icon in the corner of every blueprint (export) and an 'Import ship' button next to the Workshop button (opens a file window in your Downloads folder). Off = only the export key and the Inbox folder");
            BindOwn(c);   // 0.34.0: [Share] my_settings_for_every_ship (ShipOwn.cs)
        }

        // ------------------------------------------------------------------ folders
        static string Root()
        {
            string f = FolderCfg != null ? (FolderCfg.Value ?? "").Trim() : "";
            if (f.Length == 0) f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Crap Mechanics Workshop");
            return f;
        }
        static string Sub(string name) { var d = Path.Combine(Root(), name); Directory.CreateDirectory(d); return d; }
        internal static string BlueprintsDir() => Path.Combine(Application.persistentDataPath, "Blueprints");
        static string ProfilesDir() { var d = Path.Combine(BepInEx.Paths.ConfigPath, PluginInfo.PluginName, "ships"); Directory.CreateDirectory(d); return d; }
        static void EnsureFolders()
        {
            Sub("Exported"); var inbox = Sub("Inbox");
            var readme = Path.Combine(Root(), "README.txt");
            if (!File.Exists(readme))
                try
                {
                    File.WriteAllText(readme,
                        "Crap Mechanics - Ship Share\r\n\r\n" +
                        "EXPORT: in the game's blueprint menu, click the share icon on a ship (or point at it and press Ctrl+E). The file <name>.aupship is\r\n" +
                        "        saved in 'Exported' and copied: paste it in Discord with Ctrl+V.\r\n" +
                        "IMPORT: in the blueprint menu click 'Import ship' and pick the file (it opens in Downloads), or put .aupship files in 'Inbox'.\r\n" +
                        "        The ship appears in the folder 'Crap Mechanics: Workshop' (close and reopen the menu). Inbox files go to 'Inbox\\Imported'.\r\n" +
                        "The file carries the blueprint, the knob values and names of its blocks, and the sender's flight settings. Those settings are used only\r\n" +
                        "while that ship is in the garage or flying; your own settings and your other ships are never changed.\r\n\r\n" +
                        "EXPORTAR: no menu de blueprints do jogo, clique no icone de compartilhar de uma nave (ou aponte o mouse e aperte Ctrl+E). O arquivo\r\n" +
                        "          <nome>.aupship e salvo em 'Exported' e copiado: cole no Discord com Ctrl+V.\r\n" +
                        "IMPORTAR: no menu de blueprints clique em 'Importar nave' e escolha o arquivo (abre em Downloads), ou coloque arquivos .aupship em\r\n" +
                        "          'Inbox'. A nave aparece na pasta 'Crap Mechanics: Workshop' (feche e abra o menu). Os da Inbox vao para 'Inbox\\Imported'.\r\n" +
                        "O arquivo leva o blueprint, os valores dos knobs e os nomes dos blocos, e as configuracoes de voo de quem mandou. Elas so valem\r\n" +
                        "enquanto essa nave esta na garagem ou voando; as suas configuracoes e as suas outras naves nunca mudam.\r\n", new UTF8Encoding(false));
                }
                catch (Exception) { }
        }

        // ------------------------------------------------------------------ .bp reading: the SCGuid of every record
        /// <summary>Offsets (in the file) of every 16-byte guid field of every record, and the set of block SCGuids (hex of the 16 raw bytes, the
        /// same text knobs.txt and names.txt use). false when the file is not the format this mod knows (nothing is then exported / imported).</summary>
        public static bool ParseGuids(byte[] d, out List<int> fields, out HashSet<string> blocks, out string why)
        {
            fields = new List<int>(); blocks = new HashSet<string>(StringComparer.Ordinal); why = null;
            try
            {
                int o = 0; uint n = BitConverter.ToUInt32(d, o); o += 4;
                if (n == 0 || n > 4096) { why = "struct count " + n; return false; }
                var size = new int[n]; var guidOff = new List<int>[n]; var mainOff = new int[n];
                for (int i = 0; i < n; i++)
                {
                    uint sz = BitConverter.ToUInt32(d, o + 8), fc = BitConverter.ToUInt32(d, o + 12); o += 16;
                    if (sz > 1 << 20 || fc > 4096) { why = "struct " + i + " size " + sz + " fields " + fc; return false; }
                    size[i] = (int)sz; guidOff[i] = new List<int>(); mainOff[i] = -1;
                    for (int j = 0; j < fc; j++)
                    {
                        ulong fh = BitConverter.ToUInt64(d, o); uint off = BitConverter.ToUInt32(d, o + 8), tc = BitConverter.ToUInt32(d, o + 12); o += 16;
                        if (tc != 16) continue;
                        if (off + 16 > sz) { why = "guid field outside its struct"; return false; }
                        guidOff[i].Add((int)off); if (fh == GuidFieldHash) mainOff[i] = (int)off;
                    }
                }
                while (o < d.Length)
                {
                    if (o + 16 > d.Length) { why = "cut record header"; return false; }
                    uint si = BitConverter.ToUInt32(d, o + 8); o += 16;
                    if (si >= n) { why = "record with struct " + si; return false; }
                    if (o + size[si] > d.Length) { why = "cut record"; return false; }
                    foreach (var off in guidOff[si]) fields.Add(o + off);
                    if (mainOff[si] >= 0) blocks.Add(Hex(d, o + mainOff[si]));
                    o += size[si];
                }
                if (blocks.Count == 0) { why = "no block SCGuid found"; return false; }
                return true;
            }
            catch (Exception ex) { why = ex.Message; return false; }
        }
        static string Hex(byte[] d, int o) { var sb = new StringBuilder(32); for (int i = 0; i < 16; i++) sb.Append(d[o + i].ToString("x2")); return sb.ToString(); }
        static bool Zero(byte[] d, int o) { for (int i = 0; i < 16; i++) if (d[o + i] != 0) return false; return true; }
        static string GuidOfKey(string k) => k != null && k.Length >= 32 ? k.Substring(0, 32) : "";
        const string ZeroGuid = "00000000000000000000000000000000";

        // ------------------------------------------------------------------ EXPORT
        static void Export(string fileBase)
        {
            string bpDir = BlueprintsDir(), bpPath = Path.Combine(bpDir, fileBase + ".bp"), metaPath = Path.Combine(bpDir, fileBase + ".bpmeta"), exPath = Path.Combine(bpDir, fileBase + ".bpex");
            if (!File.Exists(bpPath) || !File.Exists(metaPath)) { Toast(T("SC_Share_ExportNoFile", "Export: this blueprint has no file yet (save it first)")); return; }
            byte[] bp = File.ReadAllBytes(bpPath); string meta = File.ReadAllText(metaPath);
            byte[] ex = File.Exists(exPath) ? File.ReadAllBytes(exPath) : null;
            if (!ParseGuids(bp, out _, out var guids, out var why)) { Toast(T("SC_Share_ExportBad", "Export failed: unknown blueprint format") + " (" + why + ")"); ModLog.Warn("share: export " + fileBase + ": " + why); return; }
            string name = "ship"; try { using var j = JsonDocument.Parse(meta); if (j.RootElement.TryGetProperty("_name", out var nm)) name = nm.GetString() ?? "ship"; } catch (Exception) { }
            guids.Remove(ZeroGuid);

            var knobs = new SortedDictionary<string, float>(StringComparer.Ordinal);
            foreach (var kv in Knobs.Snapshot()) { var g = GuidOfKey(kv.Key); if (g != ZeroGuid && guids.Contains(g)) knobs[kv.Key] = kv.Value; }
            var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in Names.Snapshot()) { var g = GuidOfKey(kv.Key); if (g != ZeroGuid && guids.Contains(g)) names[kv.Key] = kv.Value; }
            // 0.42.1: the values saved with this blueprint (CmBp) win over the working ones
            if (CmBp.Read(fileBase, out var cmK, out var cmN))
            {
                foreach (var kv in cmK) { var g = GuidOfKey(kv.Key); if (g != ZeroGuid && guids.Contains(g)) knobs[kv.Key] = kv.Value; }
                foreach (var kv in cmN) { var g = GuidOfKey(kv.Key); if (g != ZeroGuid && guids.Contains(g)) names[kv.Key] = kv.Value; }
            }
            var settings = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (ExportSettingsCfg == null || ExportSettingsCfg.Value)
            {
                var prof = Match(guids);   // a ship that came with settings carries THOSE on (the effective settings of this ship), not yours
                foreach (var kv in cfg)
                {
                    if (!TravelsWithShip(kv.Key)) continue;
                    string k = kv.Key.Section + "|" + kv.Key.Key;
                    settings[k] = prof != null && prof.Settings.TryGetValue(k, out var pv) ? pv : (prof == null && OwnSettingsOf(guids, kv.Key, kv.Value, out var ov) ? ov : kv.Value.GetSerializedValue());   // 0.34.0: with settings per ship, the ones of THIS blueprint
                }
            }

            var seatFiles = SeatFilesOf(guids);   // 0.31.40c: the game's seat key bindings (SeatKeyBindings/<seat id>.seat)
            var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("format", Format); w.WriteString("mod", PluginInfo.PluginName); w.WriteString("mod_version", PluginInfo.PluginVersion);
                w.WriteString("name", name); w.WriteString("exported", DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                w.WriteStartObject("knobs"); foreach (var kv in knobs) w.WriteNumber(kv.Key, kv.Value); w.WriteEndObject();
                w.WriteStartObject("names"); foreach (var kv in names) w.WriteString(kv.Key, kv.Value); w.WriteEndObject();
                w.WriteStartObject("settings"); foreach (var kv in settings) w.WriteString(kv.Key, kv.Value); w.WriteEndObject();
                w.WriteStartArray("plugins");
                try { foreach (var kv in BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins) w.WriteStringValue(kv.Value.ToString()); } catch (Exception) { }   // BepInEx PluginInfo.ToString(): "Name Version"
                w.WriteEndArray();
                w.WriteEndObject();
            }

            string outDir = Sub("Exported"), outPath = Path.Combine(outDir, SafeFileName(name) + Ext), tmp = outPath + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                void Add(string entry, byte[] data) { var e = z.CreateEntry(entry, System.IO.Compression.CompressionLevel.Optimal); using var s = e.Open(); s.Write(data, 0, data.Length); }
                Add("ship.bp", bp); Add("ship.bpmeta", Encoding.UTF8.GetBytes(meta)); if (ex != null) Add("ship.bpex", ex);
                Add("crapmech.json", ms.ToArray());
                foreach (var kv in seatFiles) Add("seats/" + kv.Key + ".seat", kv.Value);
                Add("README.txt", Encoding.UTF8.GetBytes("Crap Mechanics ship (" + name + "). Put this .aupship file in Documents\\Crap Mechanics Workshop\\Inbox (needs Crap Mechanics " + PluginInfo.PluginVersion + " or newer).\r\nColoque este arquivo .aupship em Documentos\\Crap Mechanics Workshop\\Inbox (precisa do Crap Mechanics " + PluginInfo.PluginVersion + " ou mais novo).\r\n"));
            }
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tmp, outPath);
            ModLog.Info("share: exported '" + name + "' (" + fileBase + ", " + guids.Count + " blocks, " + knobs.Count + " knob value(s), " + names.Count + " name(s), " + settings.Count + " setting(s), " + seatFiles.Count + " seat key binding file(s)" + (ex != null ? ", extra data" : "") + ") to " + outPath);
            Toast(T("SC_Share_Exported", "Exported '{0}' ({1} knobs, {2} names, {3} settings)").Replace("{0}", name).Replace("{1}", knobs.Count.ToString()).Replace("{2}", names.Count.ToString()).Replace("{3}", settings.Count.ToString()));
            if (ClipboardCfg == null || ClipboardCfg.Value) { if (CopyFileToClipboard(outPath)) { toast += "\n" + T("SC_Share_Copied", "Copied: paste it in Discord (or in a folder) with Ctrl+V"); toastT = 9f; } else ModLog.Warn("share: could not put the file in the clipboard"); }
            if (OpenFolderCfg != null && OpenFolderCfg.Value)
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + outPath + "\"") { UseShellExecute = false }); } catch (Exception) { }
        }
        static string SafeFileName(string s)
        {
            var sb = new StringBuilder(); foreach (var c in s ?? "") sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            var r = sb.ToString().Trim().Trim('.'); return r.Length == 0 ? "ship" : r.Length > 80 ? r.Substring(0, 80) : r;
        }

        // ------------------------------------------------------------------ IMPORT
        static float tInbox = 2.5f;
        static void InboxStep(float dt)
        {
            tInbox += dt; if (tInbox < 3f) return; tInbox = 0f;
            string inbox; try { EnsureFolders(); inbox = Sub("Inbox"); } catch (Exception ex) { if (inboxErr++ < 2) ModLog.Warn("share: folder " + Root() + ": " + ex.Message); return; }
            string[] files; try { files = Directory.GetFiles(inbox, "*" + Ext); } catch (Exception) { return; }
            foreach (var f in files)
            {
                // a file still being copied: wait until it is 2 s old and opens
                try { if ((DateTime.Now - File.GetLastWriteTime(f)).TotalSeconds < 2) continue; using (File.Open(f, FileMode.Open, FileAccess.Read, FileShare.None)) { } } catch (Exception) { continue; }
                string err = null, shown = Path.GetFileNameWithoutExtension(f);
                try { shown = Import(f); } catch (Exception ex) { err = ex.Message; }
                MoveDone(f, err == null ? "Imported" : "Failed", err);
                if (err != null) { ModLog.Warn("share: import " + Path.GetFileName(f) + " failed: " + err); Toast(T("SC_Share_ImportFailed", "Import failed: {0} (moved to Inbox/Failed)").Replace("{0}", Path.GetFileName(f)) + " — " + err); }
            }
        }
        static int inboxErr;
        static void MoveDone(string f, string sub, string err)
        {
            try
            {
                string d = Path.Combine(Path.GetDirectoryName(f), sub); Directory.CreateDirectory(d);
                string to = Path.Combine(d, Path.GetFileName(f));
                if (File.Exists(to)) to = Path.Combine(d, Path.GetFileNameWithoutExtension(f) + " " + DateTime.Now.ToString("yyyyMMdd-HHmmss") + Ext);
                File.Move(f, to);
                if (err != null) File.WriteAllText(to + ".txt", err);
            }
            catch (Exception ex) { ModLog.Warn("share: could not move " + f + ": " + ex.Message); }
        }
        /// <summary>Returns the ship's name. Throws with a short reason when the file can't be imported (nothing is then written).</summary>
        static string Import(string file)
        {
            byte[] bp = null, ex = null; string meta = null, json = null; var seatsIn = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            using (var z = ZipFile.OpenRead(file))
            {
                byte[] Read(string n) { var e = z.GetEntry(n); if (e == null) return null; if (e.Length > 256L << 20) throw new Exception(n + " too big"); using var s = e.Open(); var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }
                bp = Read("ship.bp"); ex = Read("ship.bpex"); var mb = Read("ship.bpmeta"); var jb = Read("crapmech.json");
                foreach (var e in z.Entries)
                    if (e.FullName.StartsWith("seats/", StringComparison.Ordinal) && e.FullName.EndsWith(".seat", StringComparison.Ordinal) && e.FullName.Length == 6 + 32 + 5)
                        seatsIn[e.FullName.Substring(6, 32)] = Read(e.FullName);
                if (bp == null || mb == null) throw new Exception("not a ship file (no ship.bp / ship.bpmeta)");
                meta = Encoding.UTF8.GetString(mb).TrimStart('﻿'); json = jb != null ? Encoding.UTF8.GetString(jb).TrimStart('﻿') : "{}";
            }
            if (!ParseGuids(bp, out var fields, out var guids, out var why)) throw new Exception("unknown blueprint format (" + why + ")");

            // new SCGuids: every guid field that holds one of the ship's block guids
            var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var g in guids) if (g != ZeroGuid) map[g] = System.Guid.NewGuid().ToByteArray();
            int changed = 0;
            foreach (var o in fields)
            {
                if (Zero(bp, o)) continue;
                if (!map.TryGetValue(Hex(bp, o), out var nb)) continue;
                Buffer.BlockCopy(nb, 0, bp, o, 16); changed++;
            }
            string NewKey(string k)
            {
                var g = GuidOfKey(k); if (g == ZeroGuid || !map.TryGetValue(g, out var nb)) return null;
                var sb = new StringBuilder(32); foreach (var b in nb) sb.Append(b.ToString("x2")); return sb + k.Substring(32);
            }

            string name = "ship", version = "";
            using (var j = JsonDocument.Parse(meta))
            {
                if (j.RootElement.TryGetProperty("_name", out var nm) && nm.ValueKind == JsonValueKind.String) name = nm.GetString();
                if (j.RootElement.TryGetProperty("_version", out var vv) && vv.ValueKind == JsonValueKind.String) version = vv.GetString();
            }
            var knobs = new Dictionary<string, float>(StringComparer.Ordinal); var names = new Dictionary<string, string>(StringComparer.Ordinal);
            var settings = new Dictionary<string, string>(StringComparer.Ordinal); var plugins = new List<string>(); string from = "";
            using (var j = JsonDocument.Parse(json))
            {
                var r = j.RootElement;
                if (r.TryGetProperty("format", out var fm) && fm.ValueKind == JsonValueKind.Number && fm.GetInt32() > Format) throw new Exception("made by a newer Crap Mechanics (format " + fm.GetInt32() + ")");
                if (r.TryGetProperty("mod_version", out var mv) && mv.ValueKind == JsonValueKind.String) from = mv.GetString();
                if (r.TryGetProperty("knobs", out var kn) && kn.ValueKind == JsonValueKind.Object)
                    foreach (var p in kn.EnumerateObject()) { var k = NewKey(p.Name); if (k != null && p.Value.ValueKind == JsonValueKind.Number) knobs[k] = (float)p.Value.GetDouble(); }
                if (r.TryGetProperty("names", out var na) && na.ValueKind == JsonValueKind.Object)
                    foreach (var p in na.EnumerateObject()) { var k = NewKey(p.Name); if (k != null && p.Value.ValueKind == JsonValueKind.String) names[k] = p.Value.GetString(); }
                if (r.TryGetProperty("settings", out var st) && st.ValueKind == JsonValueKind.Object)
                    foreach (var p in st.EnumerateObject())
                    {
                        int bar = p.Name.IndexOf('|'); if (bar <= 0 || p.Value.ValueKind != JsonValueKind.String) continue;
                        if (TravelsWithShip(new ConfigDefinition(p.Name.Substring(0, bar), p.Name.Substring(bar + 1)))) settings[p.Name] = p.Value.GetString();
                    }
                if (r.TryGetProperty("plugins", out var pl) && pl.ValueKind == JsonValueKind.Array) foreach (var p in pl.EnumerateArray()) if (p.ValueKind == JsonValueKind.String) plugins.Add(p.GetString());
            }

            // blueprint files: .bp (and .bpex) first, the .bpmeta last — the game lists blueprints by their .bpmeta
            string dir = BlueprintsDir(); Directory.CreateDirectory(dir);
            string id = System.Guid.NewGuid().ToString("D");
            string shown = UniqueName(dir, name);
            WriteNew(Path.Combine(dir, id + ".bp"), bp);
            if (ex != null) WriteNew(Path.Combine(dir, id + ".bpex"), ex);
            string metaOut;
            using (var ms = new MemoryStream())
            {
                using (var w = new Utf8JsonWriter(ms)) { w.WriteStartObject(); w.WriteString("_name", shown); w.WriteString("_folder", WorkshopFolder); w.WriteString("_version", version); w.WriteEndObject(); }
                metaOut = Encoding.UTF8.GetString(ms.ToArray());
            }
            WriteNew(Path.Combine(dir, id + ".bpmeta"), new UTF8Encoding(false).GetBytes(metaOut));

            int nk = Knobs.Merge(knobs), nn = Names.Merge(names);
            try { CmBp.WriteFile(Path.Combine(dir, id + CmBp.Ext), knobs, names); } catch (Exception cx) { ModLog.Warn("share: " + id + CmBp.Ext + " not written: " + cx.Message); }   // 0.42.1
            int nSeats = 0, nSeatRefs = 0; try { WriteSeatFiles(seatsIn, map, out nSeats, out nSeatRefs); } catch (Exception sx) { ModLog.Warn("share: seat key bindings not imported: " + sx.Message); }
            int ns = 0;
            if (settings.Count > 0) { SaveProfile(id, shown, map, settings); ns = settings.Count; profiles = null; }

            // mods the sender had that this game doesn't (informative: a ship may need them for its blocks)
            var missing = new List<string>();
            try
            {
                var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins) here.Add(kv.Value.Metadata.Name);
                foreach (var p in plugins) { int sp = p.LastIndexOf(' '); var nm = sp > 0 ? p.Substring(0, sp) : p; if (!here.Contains(nm)) missing.Add(p); }
            }
            catch (Exception) { }
            ModLog.Info("share: imported '" + name + "' as '" + shown + "' (" + id + ", folder '" + WorkshopFolder + "', " + guids.Count + " blocks with new ids, " + changed + " guid field(s) rewritten, " + nk + " knob value(s), " + nn + " name(s), " + ns + " flight setting(s), " + nSeats + " seat key binding file(s) (" + nSeatRefs + " block reference(s) moved to the new ids)" + (from.Length > 0 ? ", exported by Crap Mechanics " + from : "") + ")" + (missing.Count > 0 ? " — the sender also had mods not installed here: " + string.Join(", ", missing) : ""));
            string msg = T("SC_Share_Imported", "Imported '{0}' — blueprint menu, folder '{1}'").Replace("{0}", shown).Replace("{1}", WorkshopFolder);
            if (UIOpen()) refreshMenu = true;   // the menu lists the .bpmeta files when it opens: it is reopened on the next frame
            if (missing.Count > 0) msg += "\n" + T("SC_Share_Missing", "The sender also had: {0}").Replace("{0}", string.Join(", ", missing));
            Toast(msg);
            return shown;
        }
        static void WriteNew(string path, byte[] data) { string tmp = path + ".tmp"; File.WriteAllBytes(tmp, data); File.Move(tmp, path); }
        /// <summary>The name, or "name (2)", "name (3)"... when the Workshop folder already has a ship with that name.</summary>
        static string UniqueName(string dir, string name)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in Directory.GetFiles(dir, "*.bpmeta"))
                    try { using var j = JsonDocument.Parse(File.ReadAllText(f).TrimStart('﻿')); var r = j.RootElement; if (r.TryGetProperty("_folder", out var fo) && fo.GetString() == WorkshopFolder && r.TryGetProperty("_name", out var nm)) used.Add(nm.GetString() ?? ""); } catch (Exception) { }
            }
            catch (Exception) { }
            if (!used.Contains(name)) return name;
            for (int i = 2; ; i++) if (!used.Contains(name + " (" + i + ")")) return name + " (" + i + ")";
        }

        // ------------------------------------------------------------------ ship profiles (flight settings that came with a ship)
        static void SaveProfile(string id, string name, Dictionary<string, byte[]> map, Dictionary<string, string> settings)
        {
            // up to 256 of the copy's block ids, spread over the sorted list: enough to recognise the ship (and ships saved from it) in the garage
            var all = new List<string>(); foreach (var nb in map.Values) { var sb = new StringBuilder(32); foreach (var b in nb) sb.Append(b.ToString("x2")); all.Add(sb.ToString()); }
            all.Sort(StringComparer.Ordinal);
            var sbf = new StringBuilder();
            sbf.Append("# Crap Mechanics: flight settings that came with the shared ship '").Append(name).Append("'. In effect only while this ship (or one saved\n");
            sbf.Append("# from it) is in the garage or flying, and only with [Share] use_ship_settings = true. Delete this file to fly it with your settings.\n");
            sbf.Append("name=").Append(name).Append('\n').Append("blueprint=").Append(id).Append('\n');
            int step = Math.Max(1, all.Count / 256);
            for (int i = 0; i < all.Count; i += step) sbf.Append("block=").Append(all[i]).Append('\n');
            var keys = new List<string>(settings.Keys); keys.Sort(StringComparer.Ordinal);
            foreach (var k in keys) sbf.Append("set ").Append(k).Append('=').Append(settings[k].Replace("\n", " ")).Append('\n');
            File.WriteAllText(Path.Combine(ProfilesDir(), id + ".txt"), sbf.ToString(), new UTF8Encoding(false));
        }
        static void LoadProfiles()
        {
            if (profiles != null) return;
            profiles = new List<Profile>();
            try
            {
                foreach (var f in Directory.GetFiles(ProfilesDir(), "*.txt"))
                {
                    var p = new Profile { Id = Path.GetFileNameWithoutExtension(f), Name = Path.GetFileNameWithoutExtension(f), File = f };
                    foreach (var l in File.ReadAllLines(f))
                    {
                        if (l.StartsWith("#")) continue;
                        if (l.StartsWith("name=")) p.Name = l.Substring(5);
                        else if (l.StartsWith("block=") && l.Length >= 38) p.Sample.Add(l.Substring(6, 32));
                        else if (l.StartsWith("set ")) { int eq = l.IndexOf('='); if (eq > 4) p.Settings[l.Substring(4, eq - 4)] = l.Substring(eq + 1); }
                    }
                    if (p.Sample.Count > 0 && p.Settings.Count > 0) profiles.Add(p);
                }
                if (profiles.Count > 0) ModLog.Info("share: " + profiles.Count + " ship profile(s) with flight settings (" + ProfilesDir() + ")");
            }
            catch (Exception ex) { ModLog.Warn("share: ship profiles: " + ex.Message); }
        }
        /// <summary>The profile whose sampled block ids are mostly (half or more) among these SCGuids; the best one if several.</summary>
        static Profile Match(HashSet<string> guids) => Match(guids, out _, out _);
        static Profile Match(HashSet<string> guids, out Profile top, out int topHits)
        {
            LoadProfiles(); Profile best = null; float bestF = 0f, topF = -1f; top = null; topHits = 0;
            foreach (var p in profiles)
            {
                int hits = 0; foreach (var g in p.Sample) if (guids.Contains(g)) hits++;
                float f = hits / (float)p.Sample.Count;
                if (f > topF) { topF = f; top = p; topHits = hits; }
                if (f >= 0.5f && hits >= Math.Min(8, p.Sample.Count) && f > bestF) { best = p; bestF = f; }
            }
            return best;
        }
        static void Activate(Profile p)
        {
            if (p == active) return;
            over.Clear(); int differ = 0; var diffs = new List<string>();
            if (p != null)
                foreach (var kv in cfg)
                {
                    if (!TravelsWithShip(kv.Key) || !p.Settings.TryGetValue(kv.Key.Section + "|" + kv.Key.Key, out var s)) continue;
                    object v; try { v = TomlTypeConverter.ConvertToValue(s, kv.Value.SettingType); } catch (Exception) { continue; }
                    try { var av = kv.Value.Description?.AcceptableValues; if (av != null && !av.IsValid(v)) v = av.Clamp(v); } catch (Exception) { }
                    over[kv.Value] = v;
                    if (!Equals(v, kv.Value.BoxedValue)) { differ++; if (diffs.Count < 12) diffs.Add(kv.Key.Section + "." + kv.Key.Key + " " + kv.Value.GetSerializedValue() + " -> " + s); }
                }
            var before = active; active = p;
            try { CrapMechanicsPlugin.Apply(); } catch (Exception ex) { ModLog.Warn("share: applying settings: " + ex.Message); }
            if (p != null)
            {
                ModLog.Info("share: ship '" + p.Name + "' in the garage / flying: its own flight settings are in effect (" + over.Count + " setting(s), " + differ + " different from yours" + (diffs.Count > 0 ? ": " + string.Join(", ", diffs) + (differ > diffs.Count ? ", ..." : "") : "") + ")");
                if (differ > 0) Toast(T("SC_Share_ProfileOn", "'{0}': using the flight settings that came with this ship ({1} differ from yours)").Replace("{0}", p.Name).Replace("{1}", differ.ToString()));
            }
            else if (before != null)
            {
                ModLog.Info("share: ship '" + before.Name + "' is gone: your own flight settings again");
                Toast(T("SC_Share_ProfileOff", "Your flight settings again"));
            }
        }

        static float tScan = 9f; static int lastCount = -1; static float tFull; static string lastCheck;
        static EntityQuery qGuid; static IntPtr qWorld;
        /// <summary>Every 2 s while the mod cycle runs (blueprint menu closed): which imported ship (if any) is in the world.
        /// 0.31.40c: every entity with an SCGuid (the blocks of a ship being placed may not be children of a part yet).</summary>
        public static void WorldStep(EntityManager em, float dt)
        {
            MigrateOnce(); OwnTick(dt);
            tScan += dt; tFull += dt; if (tScan < 2f) return; tScan = 0f;
            bool want = ShipSettingsCfg == null || ShipSettingsCfg.Value, perShip = PerShip();   // 0.34.0: perShip = the player's own ships have settings too (ShipOwn.cs)
            LoadProfiles();
            if (!want || profiles.Count == 0) { if (active != null) Activate(null); if (!perShip) return; }
            var w = World.DefaultGameObjectInjectionWorld; if (w == null || !w.IsCreated) return;
            if (qWorld != w.Pointer)
            {
                var ti = TypeManager.GetTypeIndex(Il2CppInterop.Runtime.Il2CppType.Of<SCGuid>());
                var a = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ComponentType>(1); a[0] = ComponentType.ReadOnly(ti);
                qGuid = em.CreateEntityQuery(a); qWorld = w.Pointer; lastCount = -1;
            }
            int n = qGuid.CalculateEntityCountWithoutFiltering();
            if (n == lastCount && tFull < 15f) return;
            lastCount = n; tFull = 0f;
            var guids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in Ecs.QueryList(qGuid)) { var g = Ecs.Guid(em, e); if (g.Length == 32) guids.Add(g); }
            Profile best = null;
            if (want && profiles.Count > 0)
            {
                best = Match(guids, out var top, out int hits);
                string check = (top != null ? top.Name + " " + (hits * 10 / Math.Max(1, top.Sample.Count)) : "-");
                if (check != lastCheck) { lastCheck = check; ModLog.Info("share: ship check — " + guids.Count + " block id(s) in the world" + (top != null ? "; closest imported ship '" + top.Name + "': " + hits + " of its " + top.Sample.Count + " sampled ids present" + (best != null ? " (in effect)" : " (needs half)") : "")); }
                Activate(best);
            }
            if (perShip) OwnScan(guids, best != null);
        }
        /// <summary>The world was unloaded (main menu): no ship.</summary>
        public static void Forget() { lastCount = -1; tScan = 9f; qWorld = IntPtr.Zero; lastCheck = null; if (active != null) Activate(null); ForgetOwn(); }

        // ------------------------------------------------------------------ every frame (also with the blueprint menu open)
        static Key key = Key.None; static bool ctrl, shift, alt; static string keyText;
        static void ParseKey()
        {
            string s = ExportKeyCfg != null ? ExportKeyCfg.Value ?? "" : ""; if (s == keyText) return; keyText = s;
            key = Key.None; ctrl = shift = alt = false;
            foreach (var part in s.Split('+'))
            {
                var t = part.Trim(); if (t.Length == 0) continue;
                if (t.Equals("ctrl", StringComparison.OrdinalIgnoreCase) || t.Equals("control", StringComparison.OrdinalIgnoreCase)) ctrl = true;
                else if (t.Equals("shift", StringComparison.OrdinalIgnoreCase)) shift = true;
                else if (t.Equals("alt", StringComparison.OrdinalIgnoreCase)) alt = true;
                else if (Enum.TryParse<Key>(t, true, out var k)) key = k;
                else ModLog.Warn("share: [Share] export_key '" + s + "': '" + t + "' is not a key");
            }
        }
        static bool Mod(bool want, Key l, Key r) => !want || InputKeys.Holding(l) || InputKeys.Holding(r);
        public static void Frame()
        {
            float dt = Time.unscaledDeltaTime;
            if (toastT > 0f) toastT -= dt;
            try { InboxStep(dt); } catch (Exception ex) { if (inboxErr++ < 3) ModLog.Warn("share: inbox: " + ex.Message); }
            RunQueued();
            if (!UIOpen()) { refreshMenu = false; return; }
            if (refreshMenu) { refreshMenu = false; RefreshMenu(); }
            try { if (ButtonsCfg == null || ButtonsCfg.Value) { UiStep(dt); HoverStep(); } } catch (Exception ex) { if (uiErr++ < 3) ModLog.Warn("share: menu buttons: " + ex); }
            try { Chip.BpMenuFrame(dt); } catch (Exception) { }   // 0.38.18: which blueprint a click loads
            if (InputKeys.Pressed(Chip.MakeKey) && !InputKeys.Holding(Key.LeftCtrl) && !InputKeys.Holding(Key.RightCtrl)) Chip.MenuKey();   // 0.38.9: Circuit Chip from a blueprint
            ParseKey(); if (key == Key.None) return;
            if (!InputKeys.Pressed(key) || !Mod(ctrl, Key.LeftCtrl, Key.RightCtrl) || !Mod(shift, Key.LeftShift, Key.RightShift) || !Mod(alt, Key.LeftAlt, Key.RightAlt)) return;
            string fileBase = Hovered();
            if (fileBase == null) { Toast(T("SC_Share_PointAt", "Point at a blueprint with the mouse, then press {0} to export it").Replace("{0}", keyText)); return; }
            try { Export(fileBase); } catch (Exception ex) { ModLog.Warn("share: export " + fileBase + ": " + ex); Toast(T("SC_Share_ExportFailed", "Export failed: {0}").Replace("{0}", ex.Message)); }
        }
        internal static bool UIOpen()
        {
            try { var ui = UIManager._singleton; var m = ui != null ? ui._blueprintMenu : null; return m != null && m.gameObject.activeInHierarchy; } catch (Exception) { return false; }
        }
        internal static string Hovered()
        {
            try
            {
                var m = UIManager._singleton._blueprintMenu;
                foreach (var s in m.GetComponentsInChildren<UIBlueprintSave>(false))
                    if (s != null && s._isMouseOver && !string.IsNullOrEmpty(s._filenameWithoutExtension)) return s._filenameWithoutExtension;
            }
            catch (Exception ex) { ModLog.Warn("share: blueprint under the mouse: " + ex.Message); }
            return null;
        }

        // ------------------------------------------------------------------ message on screen (IMGUI: GUI.Label with a style works in this build)
        static string toast; static float toastT; static GUIStyle st;
        internal static void Toast(string s) { toast = "Crap Mechanics: " + s; toastT = 7f; }
        public static void Draw()
        {
            if (toastT <= 0f || string.IsNullOrEmpty(toast)) return;
            if (st == null) { st = new GUIStyle(); st.fontSize = 18; var n = st.normal; n.textColor = Color.white; st.normal = n; st.wordWrap = true; }
            float w = Math.Min(900f, Screen.width - 40f), lines = 1 + toast.Split('\n').Length + toast.Length / 80, h = 26f * lines + 16f, x = (Screen.width - w) / 2f, y = 40f;
            GUI.Box(new Rect(x, y, w, h), ""); GUI.Box(new Rect(x, y, w, h), "");
            GUI.Label(new Rect(x + 12f, y + 8f, w - 24f, h - 16f), toast, st);
        }
        static string T(string key, string def)
        {
            try { var loc = Localization._cachedInstance; if (loc != null && loc._map != null && loc._map.ContainsKey(key)) return loc._map[key]; } catch (Exception) { }
            return def;
        }
    }
}
