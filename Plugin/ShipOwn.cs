using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Configuration;

namespace CrapMechanics
{
    /// <summary>0.34.0 — the flight settings belong to the SHIP (Andre: "we set the value in the cfg, but if I set it very high for a giant ship
    /// and then start a new ship, light, the piston / bearing / suspension won't work well because it is still set for the giant one...
    /// new blueprint = default settings, and the giant settings stay tied to the giant blueprint only... and an option 'my cfg for every
    /// blueprint'").
    ///
    /// With [Share] my_settings_for_every_ship = false, the flight settings (the same sections Ship Share sends with a ship: TravelsWithShip)
    /// that are in the mod settings / the .cfg are the ones OF THE SHIP IN THE GARAGE:
    ///   - changing one of them saves it with that ship (config/CrapMechanics/myships/&lt;id&gt;.txt — only what differs from the defaults);
    ///   - when another ship comes into the garage, ITS values are put back in the settings (and in the .cfg);
    ///   - a ship the mod has nothing saved for — a new one — starts from the mod's DEFAULTS.
    /// A ship is recognised the way an imported one is: by the ids (SCGuid) of its blocks, which the game keeps when a blueprint is saved
    /// again, so every save of the same ship shares the settings. While the blocks in the world carry on from the ones of the last look
    /// (half of them still there) it is the same ship being built.
    /// A small state file remembers whose values the .cfg is holding and a hash of them: values that differ from it at the next start were
    /// typed by the player with the game closed (or are there from before this option existed) and are kept — for the ship they belonged to,
    /// or, when they belonged to none, for the first ship that shows up.
    /// An imported ship flying with the sender's settings (use_ship_settings) is left alone: those are an override, nothing here moves.</summary>
    internal static partial class ShipShare
    {
        public static ConfigEntry<bool> EveryShipCfg;
        /// <summary>The mod itself is writing the settings (a ship's values going in): not a change made by the player.</summary>
        public static bool Swapping;

        sealed class Own { public string Id = "", File; public HashSet<string> Sample = new HashSet<string>(StringComparer.Ordinal); public Dictionary<string, string> Settings = new Dictionary<string, string>(StringComparer.Ordinal); }
        static List<Own> owns; static Own cur; static HashSet<string> prevGuids, nowGuids;
        static bool ownDirty, attachNext, stateRead, stateChecked, oldUser, migrated; static float tOwnDirty; static string stateOwner = "", stateHash; static int emptyScans;

        public static bool PerShip() => EveryShipCfg != null && !EveryShipCfg.Value;
        static string OwnDir() { var d = Path.Combine(BepInEx.Paths.ConfigPath, PluginInfo.PluginName, "myships"); Directory.CreateDirectory(d); return d; }

        static void BindOwn(ConfigFile c)
        {
            // someone who already had the mod: nothing changes for them until they turn the option off themselves (see MigrateOnce)
            try { if (File.Exists(c.ConfigFilePath)) { var t = File.ReadAllText(c.ConfigFilePath); oldUser = t.Contains("[Piston]") && !t.Contains("my_settings_for_every_ship"); } } catch (Exception) { }
            EveryShipCfg = c.Bind("Share", "my_settings_for_every_ship", false, "Off = the flight settings belong to the ship: the ones in this menu (Thrusters, Physics, Piston, Motors, Bearing, Wheel, Recoupler, Slip Ring, Signal, Cheats, Reaction Wheel, Gyroscope, Suspension, Stabilizer and a few keys of Turret Seat, Beacon, Remote Computer and Air) are those of the ship in the garage. Change one and it is saved with that ship; bring another ship in and ITS values come back; a new ship starts from the mod's defaults — so the huge numbers of a giant ship no longer follow you into the small one. On = the old way: what is in the .cfg is used for every ship. Turn it off with a ship in the garage and the values that are here at that moment become that ship's. (Whoever already had the mod with changed flight settings starts with this On.)");
        }
        /// <summary>First run of this version over an older .cfg with flight settings changed by the player: keep the old behaviour.</summary>
        static void MigrateOnce()
        {
            if (migrated) return; migrated = true;
            if (!oldUser || EveryShipCfg == null || EveryShipCfg.Value) return;
            int n = Snapshot().Count; if (n == 0) return;
            Swapping = true; try { EveryShipCfg.Value = true; } finally { Swapping = false; }
            ModLog.Info("ship settings: this .cfg is from before 0.34.0 and has " + n + " flight setting(s) changed: [Share] my_settings_for_every_ship was turned ON (the same settings for every ship, as before). Turn it off, with a ship in the garage, to have settings per ship");
        }

        // ------------------------------------------------------------------ the settings as text
        static List<KeyValuePair<ConfigDefinition, ConfigEntryBase>> ShipEntries()
        {
            var l = new List<KeyValuePair<ConfigDefinition, ConfigEntryBase>>();
            foreach (var kv in cfg) if (TravelsWithShip(kv.Key)) l.Add(kv);
            return l;
        }
        /// <summary>The flight settings that differ from the mod's defaults, "Section|key" -> the .cfg text of the value.</summary>
        static Dictionary<string, string> Snapshot()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in ShipEntries())
                if (!Equals(kv.Value.BoxedValue, kv.Value.DefaultValue)) d[kv.Key.Section + "|" + kv.Key.Key] = kv.Value.GetSerializedValue();
            return d;
        }
        static string HashOf(Dictionary<string, string> d)
        {
            var keys = new List<string>(d.Keys); keys.Sort(StringComparer.Ordinal);
            ulong h = 14695981039346656037UL;
            foreach (var k in keys) foreach (char ch in k + "=" + d[k] + "\n") { h ^= ch; h *= 1099511628211UL; }
            return h.ToString("x16");
        }

        // ------------------------------------------------------------------ files
        static void LoadOwn()
        {
            if (owns != null) return;
            owns = new List<Own>();
            try
            {
                foreach (var f in Directory.GetFiles(OwnDir(), "*.txt"))
                {
                    if (Path.GetFileName(f).StartsWith("_")) continue;
                    var o = new Own { Id = Path.GetFileNameWithoutExtension(f), File = f };
                    foreach (var l in File.ReadAllLines(f))
                    {
                        if (l.StartsWith("#")) continue;
                        if (l.StartsWith("block=") && l.Length >= 38) o.Sample.Add(l.Substring(6, 32));
                        else if (l.StartsWith("set ")) { int eq = l.IndexOf('='); if (eq > 4) o.Settings[l.Substring(4, eq - 4)] = l.Substring(eq + 1); }
                    }
                    if (o.Sample.Count > 0 && o.Settings.Count > 0) owns.Add(o);
                }
                if (owns.Count > 0) ModLog.Info("ship settings: " + owns.Count + " ship(s) with flight settings of their own (" + OwnDir() + ")");
            }
            catch (Exception ex) { ModLog.Warn("ship settings: reading " + OwnDir() + ": " + ex.Message); }
        }
        static void ReadState()
        {
            if (stateRead) return; stateRead = true; stateOwner = ""; stateHash = null;
            try
            {
                var f = Path.Combine(OwnDir(), "_state.txt"); if (!File.Exists(f)) return;
                foreach (var l in File.ReadAllLines(f)) { if (l.StartsWith("owner=")) stateOwner = l.Substring(6).Trim(); else if (l.StartsWith("hash=")) stateHash = l.Substring(5).Trim(); }
            }
            catch (Exception) { }
        }
        /// <summary>Whose values the .cfg holds from now on ("" = of a ship with nothing saved, or of no ship).</summary>
        static void WriteState(Own o)
        {
            stateOwner = o != null && o.File != null ? o.Id : ""; stateHash = HashOf(Snapshot());
            try { File.WriteAllText(Path.Combine(OwnDir(), "_state.txt"), "# Crap Mechanics: whose flight settings the .cfg is holding (see [Share] my_settings_for_every_ship). Written by the mod.\nowner=" + stateOwner + "\nhash=" + stateHash + "\n", new UTF8Encoding(false)); }
            catch (Exception ex) { ModLog.Warn("ship settings: state file: " + ex.Message); }
        }
        static HashSet<string> Sampled(HashSet<string> guids)
        {
            var all = new List<string>(guids); all.Sort(StringComparer.Ordinal);
            var s = new HashSet<string>(StringComparer.Ordinal); int step = Math.Max(1, all.Count / 256);
            for (int i = 0; i < all.Count; i += step) s.Add(all[i]);
            return s;
        }
        /// <summary>Writes the ship's file — or removes it when nothing differs from the defaults any more.</summary>
        static void WriteOwn(Own o)
        {
            try
            {
                if (o.Settings.Count == 0 || o.Sample.Count == 0)
                {
                    if (o.File != null) { try { File.Delete(o.File); } catch (Exception) { } ModLog.Info("ship settings: this ship is back to the defaults (its file was removed)"); }
                    o.File = null; owns.Remove(o); return;
                }
                if (o.Id.Length == 0) o.Id = Guid.NewGuid().ToString();
                var sb = new StringBuilder();
                sb.Append("# Crap Mechanics: the flight settings of one of YOUR ships (what differs from the mod's defaults). They go back into the mod settings\n");
                sb.Append("# whenever this ship is the one in the garage, with [Share] my_settings_for_every_ship = false. The ship is recognised by the ids of\n");
                sb.Append("# its blocks (a sample of them below). Delete this file and the ship starts from the defaults again.\n");
                sb.Append("saved=").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append('\n');
                var sm = new List<string>(o.Sample); sm.Sort(StringComparer.Ordinal); foreach (var g in sm) sb.Append("block=").Append(g).Append('\n');
                var keys = new List<string>(o.Settings.Keys); keys.Sort(StringComparer.Ordinal);
                foreach (var k in keys) sb.Append("set ").Append(k).Append('=').Append(o.Settings[k].Replace("\n", " ")).Append('\n');
                o.File = Path.Combine(OwnDir(), o.Id + ".txt");
                WriteNew2(o.File, new UTF8Encoding(false).GetBytes(sb.ToString()));
                if (!owns.Contains(o)) owns.Add(o);
            }
            catch (Exception ex) { ModLog.Warn("ship settings: saving: " + ex.Message); }
        }
        static void WriteNew2(string path, byte[] data) { string tmp = path + ".tmp"; File.WriteAllBytes(tmp, data); if (File.Exists(path)) File.Delete(path); File.Move(tmp, path); }

        // ------------------------------------------------------------------ which ship
        static int Hits(Own o, HashSet<string> guids) { int h = 0; foreach (var g in o.Sample) if (guids.Contains(g)) h++; return h; }
        static Own MatchOwn(HashSet<string> guids)
        {
            LoadOwn(); Own best = null; float bestF = 0f;
            foreach (var o in owns)
            {
                int hits = Hits(o, guids); float f = hits / (float)o.Sample.Count;
                if (f >= 0.5f && hits >= Math.Min(8, o.Sample.Count) && f > bestF) { best = o; bestF = f; }
            }
            return best;
        }
        /// <summary>The blocks now carry on from the ones of the last look: the same ship, being built or flown.</summary>
        static bool Continues(HashSet<string> before, HashSet<string> now)
        {
            if (before == null || before.Count == 0 || now.Count == 0) return false;
            var small = before.Count <= now.Count ? before : now; var big = small == before ? now : before; int c = 0;
            foreach (var g in small) if (big.Contains(g)) c++;
            return c * 2 >= small.Count;
        }

        // ------------------------------------------------------------------ values in and out
        /// <summary>Puts a ship's values in the settings (what it has nothing for goes to the default). Returns how many changed.</summary>
        static int Load(Own o)
        {
            int changed = 0; bool save = cfg.SaveOnConfigSet; Swapping = true;
            try
            {
                cfg.SaveOnConfigSet = false;
                foreach (var kv in ShipEntries())
                {
                    object v = kv.Value.DefaultValue;
                    if (o.Settings.TryGetValue(kv.Key.Section + "|" + kv.Key.Key, out var s)) { try { v = TomlTypeConverter.ConvertToValue(s, kv.Value.SettingType); } catch (Exception) { } }
                    if (!Equals(v, kv.Value.BoxedValue)) { kv.Value.BoxedValue = v; changed++; }
                }
            }
            catch (Exception ex) { ModLog.Warn("ship settings: putting the values in: " + ex.Message); }
            finally { cfg.SaveOnConfigSet = save; Swapping = false; }
            if (changed > 0)
            {
                try { cfg.Save(); } catch (Exception ex) { ModLog.Warn("ship settings: saving the .cfg: " + ex.Message); }
                try { CrapMechanicsPlugin.Apply(); Marker.ForgetKeys(); } catch (Exception ex) { ModLog.Warn("ship settings: applying: " + ex.Message); }
            }
            WriteState(o);
            return changed;
        }
        /// <summary>The values in the settings now are the current ship's: its file follows them.</summary>
        static void SaveCur()
        {
            ownDirty = false;
            if (!PerShip() || active != null) return;
            LoadOwn(); ReadState();
            if (cur == null)
            {
                // no ship (main menu, garage not looked at yet): the .cfg was holding someone's values — the change is theirs
                var owner = stateOwner.Length > 0 ? owns.Find(x => x.Id == stateOwner) : null;
                if (owner != null) { owner.Settings = Snapshot(); WriteOwn(owner); WriteState(owner.File != null ? owner : null); ModLog.Info("ship settings: changed with no ship in the world: saved with the ship the settings belonged to (" + owner.Settings.Count + " differ from the defaults)"); }
                else stateChecked = false;   // nobody's: the first ship that shows up takes them
                return;
            }
            cur.Settings = Snapshot();
            if (nowGuids != null && nowGuids.Count > 0) cur.Sample = Sampled(nowGuids);
            WriteOwn(cur); WriteState(cur);
            ModLog.Info("ship settings: saved with the ship in the garage: " + cur.Settings.Count + " setting(s) differ from the defaults" + (cur.File != null ? " (" + Path.GetFileName(cur.File) + ", " + cur.Sample.Count + " block ids)" : " (no file needed)"));
        }

        /// <summary>CrapMechanicsPlugin: a setting was changed (menu, or the .cfg reloaded).</summary>
        public static void OnSetting(ConfigEntryBase e)
        {
            if (Swapping || e == null || cfg == null) return;
            if (e == EveryShipCfg)
            {
                if (PerShip()) { attachNext = true; ModLog.Info("ship settings: per ship from now on — the flight settings that are in the menu now go to the ship in the garage"); }
                else { cur = null; prevGuids = null; ModLog.Info("ship settings: the same settings for every ship from now on (they stay as they are in the menu now)"); }
                lastCount = -1; tScan = 9f; return;
            }
            if (!PerShip() || !TravelsWithShip(e.Definition)) return;
            ownDirty = true; tOwnDirty = 0f;
        }
        static void OwnTick(float dt)
        {
            if (!ownDirty) return;
            tOwnDirty += dt; if (tOwnDirty >= 1.5f) SaveCur();
        }

        /// <summary>WorldStep, per-ship mode: which ship the blocks in the world are, and whose values must be in the settings.</summary>
        static void OwnScan(HashSet<string> guids, bool foreign)
        {
            LoadOwn(); ReadState(); nowGuids = guids;
            if (foreign) { cur = null; prevGuids = null; emptyScans = 0; return; }   // an imported ship with the sender's settings in effect
            if (guids.Count == 0)
            {
                // the garage stayed empty: what comes next is a new ship, and the menu already shows what it will start with
                if (cur != null && cur.Sample.Count > 0 && !attachNext && ++emptyScans >= 2)
                {
                    cur = new Own(); int ch = Load(cur);
                    if (ch > 0) { ModLog.Info("ship settings: empty garage: the defaults (" + ch + " setting(s) changed back)"); Toast(T("SC_Share_OwnNew", "New ship: the mod's default flight settings ({0} changed back)").Replace("{0}", ch.ToString())); }
                }
                prevGuids = guids; return;
            }
            emptyScans = 0;
            var m = MatchOwn(guids);
            bool fresh = attachNext;
            if (!stateChecked)
            {
                stateChecked = true;
                var snap = Snapshot();
                if (stateHash == null || HashOf(snap) != stateHash) fresh = true;                        // typed with the game closed, or from before this option
                else if (stateOwner.Length == 0 && snap.Count > 0 && m == null) fresh = true;             // set with the garage empty, then the game was closed
            }
            if (fresh)
            {
                var owner = !attachNext && stateOwner.Length > 0 ? owns.Find(x => x.Id == stateOwner) : null;
                attachNext = false;
                if (owner != null && owner != m)
                {
                    // the .cfg was holding another ship's values when they were changed: the change is that ship's, and this one gets its own below
                    owner.Settings = Snapshot(); WriteOwn(owner);
                    ModLog.Info("ship settings: the .cfg was changed while it held another ship's settings: saved with that ship (" + owner.Settings.Count + " differ from the defaults)");
                }
                else
                {
                    cur = m ?? new Own(); SaveCur(); prevGuids = guids;
                    if (cur.Settings.Count > 0) Toast(T("SC_Share_OwnAttached", "The flight settings in the mod settings now belong to this ship ({0} differ from the defaults). A new ship starts from the defaults").Replace("{0}", cur.Settings.Count.ToString()));
                    return;
                }
            }
            if (cur != null && cur.Sample.Count > 0 && Continues(prevGuids, guids))
            {
                // the same ship, growing or changing: its file keeps up with the blocks it has now
                if (cur.File != null) { int h = Hits(cur, guids); if (h * 5 < cur.Sample.Count * 4 || (cur.Sample.Count < 64 && guids.Count >= cur.Sample.Count * 2)) { ownDirty = true; tOwnDirty = 0f; } }
                else if (cur.Sample.Count < 64) cur.Sample = Sampled(guids);
            }
            else if (m != null)
            {
                if (m != cur)
                {
                    cur = m; int ch = Load(m);
                    ModLog.Info("ship settings: a ship with settings of its own is in the garage (" + Path.GetFileName(m.File) + "): " + m.Settings.Count + " differ from the defaults, " + ch + " changed in the menu");
                    if (ch > 0) Toast(T("SC_Share_OwnBack", "This ship's own flight settings are back in the mod settings ({0} differ from the defaults)").Replace("{0}", m.Settings.Count.ToString()));
                }
            }
            else if (cur != null && cur.Sample.Count == 0)
            {
                // the first blocks of the ship started in the empty garage: what was set meanwhile is this ship's
                cur.Sample = Sampled(guids); cur.Settings = Snapshot(); WriteOwn(cur); WriteState(cur);
            }
            else
            {
                cur = new Own { Sample = Sampled(guids) }; int ch = Load(cur);
                ModLog.Info("ship settings: a ship with nothing saved (" + guids.Count + " block ids): the mod's defaults" + (ch > 0 ? " — " + ch + " setting(s) changed back" : ""));
                if (ch > 0) Toast(T("SC_Share_OwnNew", "New ship: the mod's default flight settings ({0} changed back)").Replace("{0}", ch.ToString()));
            }
            prevGuids = guids;
        }
        static void ForgetOwn() { cur = null; prevGuids = null; nowGuids = null; emptyScans = 0; }

        /// <summary>Export: the flight settings of the blueprint being exported, which may not be the ship in the garage.</summary>
        static bool OwnSettingsOf(HashSet<string> bpGuids, ConfigDefinition def, ConfigEntryBase e, out string text)
        {
            text = null; if (!PerShip()) return false;
            if (nowGuids != null && active == null && Continues(bpGuids, nowGuids)) return false;   // it is the ship in the garage: what the menu shows
            var o = MatchOwn(bpGuids);
            if (o != null && o.Settings.TryGetValue(def.Section + "|" + def.Key, out text)) return true;
            try { text = TomlTypeConverter.ConvertToString(e.DefaultValue, e.SettingType); return true; } catch (Exception) { return false; }
        }
    }
}
