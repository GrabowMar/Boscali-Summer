using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Core.Game
{
    /// <summary>The save folder, and what can be said about a save without the game: publishing that never replaces or
    /// truncates an earlier file, the autosave ring, and what a load would lose.</summary>
    internal sealed class BattleSaveFiles
    {
        internal const string StateKey = "boscaliSave";
        internal const string Stamp = "yyyy-MM-dd HH.mm.ss";

        // An autosave's key has '~' where a save of the player's has the space after the time stamp. No mission name can
        // fake it, so the ring only ever deletes its own files.
        private const char AutoMark = '~';
        private static readonly string[] UnitLists = { "aircraft", "vehicles", "ships", "buildings" };

        // The prompt and delayed restore read the same block. An explicit load always starts a fresh read.
        private FileInfo cachedFile;
        private JObject cachedState;

        internal static bool IsAuto(string key) => key.Length > Stamp.Length && key[Stamp.Length] == AutoMark;

        /// <summary>Autosaves past the newest <paramref name="keep"/> of each mission; <paramref name="keys"/> is newest first.</summary>
        internal static string[] Expired(IEnumerable<string> keys, int keep) =>
            keys.Where(IsAuto).GroupBy(key => key.Substring(Stamp.Length + 1), StringComparer.Ordinal)
                .SelectMany(mission => mission.Skip(keep)).ToArray();

        internal static JObject VersionStamp(string mod, string game) => new JObject { ["mod"] = mod, ["game"] = game };

        /// <summary>What loading this save would lose or change, for the player to read before confirming; null when nothing.</summary>
        internal static string Warning(JObject save, Func<string, bool> knownType, string mod, string game)
        {
            var unknown = new List<string>();
            foreach (string list in UnitLists)
                if (save[list] is JArray units)
                    foreach (JToken unit in units)
                        if ((string)unit["type"] is string type && type.Length > 0 && !knownType(type)) unknown.Add(type);
            string warning = unknown.Count == 0 ? "" : (unknown.Count == 1 ? "1 unit" : unknown.Count + " units") + " would be missing (unknown types: " +
                string.Join(", ", unknown.Distinct().Take(3)) + "). ";
            // Saves from before the version stamp carry none and say nothing about it.
            JToken version = save[StateKey]?["version"];
            if ((string)version?["game"] is string madeWith && madeWith != game) warning += "Saved with game " + madeWith + ", this is " + game + ". ";
            if ((string)version?["mod"] is string madeBy && madeBy != mod) warning += "Saved with Boscali " + madeBy + ", this is " + mod + ".";
            return warning.Length == 0 ? null : warning.TrimEnd();
        }

        internal string Publish(string folder, DateTime savedAt, string missionName, JObject root, bool auto = false)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string title = string.Concat((missionName ?? "Battle").Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)).Trim();
            if (title.Length > 60) title = title.Substring(0, char.IsHighSurrogate(title[59]) ? 59 : 60).Trim();
            string key = savedAt.ToString(Stamp, System.Globalization.CultureInfo.InvariantCulture) + (auto ? AutoMark : ' ') + title;
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            bool staged = false;
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    staged = true;
                    using (var text = new StreamWriter(stream, new System.Text.UTF8Encoding(false, true), 4096, leaveOpen: true))
                    using (var writer = new Newtonsoft.Json.JsonTextWriter(text))
                        root.WriteTo(writer);
                    stream.Flush(flushToDisk: true);
                }

                // Move within the same directory without replacing an earlier save. Let the move
                // decide collisions, including another writer finishing in the same second.
                for (int copy = 1; ; copy++)
                {
                    string suffix = copy == 1 ? "" : " (" + copy.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + ")";
                    string path = Path.Combine(folder, key + suffix + ".json");
                    try { File.Move(temp, path); }
                    catch (IOException) when (File.Exists(path)) { continue; }
                    staged = false;
                    Invalidate();
                    return path;
                }
            }
            finally
            {
                if (staged)
                {
                    try { File.Delete(temp); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                    {
                        ModLog.WarnOnce("BattleSaves.RemoveStagingFile", error);
                    }
                }
            }
        }

        internal bool Delete(string path)
        {
            if (path == null || !File.Exists(path)) return false;
            File.Delete(path);
            Invalidate();
            return true;
        }

        internal JObject ReadState(string path, bool refresh = false)
        {
            var file = path == null ? null : new FileInfo(path);
            if (!refresh && file != null && file.Exists && cachedFile != null && cachedFile.FullName == file.FullName &&
                cachedFile.LastWriteTimeUtc == file.LastWriteTimeUtc && cachedFile.Length == file.Length)
                return cachedState;

            Invalidate();
            if (file == null || !file.Exists) return null;
            // Keep only the block, not the mission tree that owns it.
            cachedState = (JObject.Parse(File.ReadAllText(path))[StateKey] as JObject)?.DeepClone() as JObject;
            cachedFile = file;
            return cachedState;
        }

        private void Invalidate()
        {
            cachedFile = null;
            cachedState = null;
        }
    }
}
