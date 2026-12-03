using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using UnityEngine;

namespace CrapMechanics
{
    /// <summary>0.31.40d (Andre: "the seat binds didn't come"): the game keeps each seat's key bindings OUTSIDE the blueprint, in
    /// &lt;persistentDataPath&gt;/SeatKeyBindings/{SCGuid.ToString()}.seat (JSON of SeatUpdateSystem.SeatData: a set of Binding, each with
    /// _targetActionableGuid = the SCGuid of the bound block and _linkedEntityIndex). The game itself copies these files when a blueprint is
    /// placed (UIBlueprintMenu.StartBlueprintPlacing). Ship Share carries the files of the ship's blocks (seats/&lt;block id hex&gt;.seat) and,
    /// on import, writes them under the new ids with every SCGuid inside moved to its new id too.</summary>
    internal static partial class ShipShare
    {
        static string SeatDir() => Path.Combine(Application.persistentDataPath, "SeatKeyBindings");
        static SCGuid ToSc(byte[] b) => new SCGuid { _a = BitConverter.ToUInt32(b, 0), _b = BitConverter.ToUInt32(b, 4), _c = BitConverter.ToUInt32(b, 8), _d = BitConverter.ToUInt32(b, 12) };
        static byte[] FromHex(string h) { var b = new byte[16]; for (int i = 0; i < 16; i++) b[i] = Convert.ToByte(h.Substring(i * 2, 2), 16); return b; }
        static string HexOf(byte[] b) { var sb = new StringBuilder(32); foreach (var x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }
        /// <summary>The file name the game uses for a block id (its own SCGuid.ToString, called through the game).</summary>
        static string SeatFile(byte[] guid) => Path.Combine(SeatDir(), ToSc(guid).ToString() + ".seat");

        /// <summary>Export: the .seat file of every block of the ship that has one (key = block id hex).</summary>
        static Dictionary<string, byte[]> SeatFilesOf(HashSet<string> guids)
        {
            var r = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (!Directory.Exists(SeatDir())) return r;
            foreach (var g in guids)
            {
                if (g == ZeroGuid) continue;
                string f; try { f = SeatFile(FromHex(g)); } catch (Exception) { continue; }
                if (File.Exists(f)) try { r[g] = File.ReadAllBytes(f); } catch (Exception) { }
            }
            return r;
        }

        /// <summary>Import: each seat file under its block's new id, with the SCGuids inside moved to their new ids.</summary>
        static void WriteSeatFiles(Dictionary<string, byte[]> seats, Dictionary<string, byte[]> map, out int files, out int refs)
        {
            files = 0; refs = 0; if (seats.Count == 0) return;
            Directory.CreateDirectory(SeatDir());
            // the same ids written as the game writes them as text, in case a file keeps them as strings
            var text = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in map) try { text[ToSc(FromHex(kv.Key)).ToString()] = ToSc(kv.Value).ToString(); } catch (Exception) { }
            foreach (var kv in seats)
            {
                if (!map.TryGetValue(kv.Key, out var nb) || kv.Value == null) continue;
                string json = Encoding.UTF8.GetString(kv.Value).TrimStart('﻿'), outJson = json; int n = 0;
                try { var node = JsonNode.Parse(json); if (node != null) { n = Walk(node, map, text); outJson = node.ToJsonString(); } }
                catch (Exception ex) { ModLog.Warn("share: seat file " + kv.Key + ": " + ex.Message + " (copied as it is)"); }
                string path = SeatFile(nb);
                if (File.Exists(path)) continue;   // never over a file of the player's (new ids: should not happen)
                File.WriteAllText(path, outJson, new UTF8Encoding(false));
                files++; refs += n;
            }
        }
        /// <summary>Replaces, in place, every {_a,_b,_c,_d} object (an SCGuid) and every string that is one of the ship's old ids.</summary>
        static int Walk(JsonNode n, Dictionary<string, byte[]> map, Dictionary<string, string> text)
        {
            int count = 0;
            if (n is JsonObject o)
            {
                if (o.Count == 4 && U(o["_a"], out var a) && U(o["_b"], out var b) && U(o["_c"], out var c) && U(o["_d"], out var d))
                {
                    var bytes = new byte[16]; BitConverter.GetBytes(a).CopyTo(bytes, 0); BitConverter.GetBytes(b).CopyTo(bytes, 4); BitConverter.GetBytes(c).CopyTo(bytes, 8); BitConverter.GetBytes(d).CopyTo(bytes, 12);
                    if (map.TryGetValue(HexOf(bytes), out var nb))
                    {
                        o["_a"] = BitConverter.ToUInt32(nb, 0); o["_b"] = BitConverter.ToUInt32(nb, 4); o["_c"] = BitConverter.ToUInt32(nb, 8); o["_d"] = BitConverter.ToUInt32(nb, 12);
                        return 1;
                    }
                    return 0;
                }
                var keys = new List<string>(); foreach (var kv in o) keys.Add(kv.Key);
                foreach (var k in keys)
                {
                    var ch = o[k];
                    if (ch is JsonValue v && v.TryGetValue<string>(out var str) && str != null && text.TryGetValue(str, out var ns)) { o[k] = ns; count++; }
                    else if (ch != null) count += Walk(ch, map, text);
                }
            }
            else if (n is JsonArray arr)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    var ch = arr[i];
                    if (ch is JsonValue v && v.TryGetValue<string>(out var str) && str != null && text.TryGetValue(str, out var ns)) { arr[i] = ns; count++; }
                    else if (ch != null) count += Walk(ch, map, text);
                }
            }
            return count;
        }
        static bool U(JsonNode n, out uint v)
        {
            v = 0; if (!(n is JsonValue j)) return false;
            if (j.TryGetValue<uint>(out v)) return true;
            if (j.TryGetValue<long>(out var l)) { v = unchecked((uint)l); return true; }
            return false;
        }
    }
}
