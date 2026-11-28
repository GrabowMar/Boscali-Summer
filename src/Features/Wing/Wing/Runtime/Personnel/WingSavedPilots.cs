using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Storage;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime.Personnel
{
    internal static class WingSavedPilots
    {
        public const string UserFile = "pilots.user.json", ExportFile = "exported_pilots.json";

        private static SavedPilotStore store;
        private static bool tallied, locked;

        public static string Problem { get; private set; }

        public static string FilePath => Path.Combine(WingConfig.RecordsRoot, UserFile);

        public static string Folder => Path.Combine(WingConfig.RecordsRoot, "Pilots");

        public static SavedPilotStore Store => store ?? Load();

        public static SavedPilotStore Load()
        {
            var problems = new List<string>();
            string json = null;
            bool unreadable = false;
            try
            {
                if (File.Exists(FilePath)) json = File.ReadAllText(FilePath);
            }
            catch (Exception e)
            {
                problems.Add(e.Message);
                unreadable = true;
            }
            store = SavedPilotStore.FromJson(json, problems);

            locked = false;
            Problem = null;
            if (unreadable || problems.Count > 0)
            {
                bool partial = !unreadable && !SavedPilotStore.Unreadable(json);
                string kept = FilePath + ".bad";
                try
                {
                    File.Copy(FilePath, kept, overwrite: true);
                    Problem = Path.GetFileName(FilePath) + (partial ? " loaded with problems: the original is kept as " + Path.GetFileName(kept)
                        : " could not be read: kept as " + Path.GetFileName(kept) + "; SAVE starts a new file");
                }
                catch (Exception e)
                {
                    locked = true;
                    Problem = Path.GetFileName(FilePath) + (partial ? " loaded with problems and could not be kept aside" : " could not be read or kept aside")
                        + ": saving is off until it is fixed";
                    problems.Add(e.Message);
                }
                WingLog.Logger.LogWarning("[Pilots] " + Problem);
            }
            foreach (string p in problems) WingLog.Logger.LogWarning("[Pilots] " + Path.GetFileName(FilePath) + ": " + p);
            WingPilotRoster.SavedTaken = c => store != null && store.Find(c) != null;
            tallied = false;
            return store;
        }

        public static bool IsSaved(string callsign) => Store.Find(callsign) != null;

        public static bool Save(CustomPilotRecord draft, string original, WingPilot live, out string why)
        {
            SavedPilotStore s = Store;
            string backup = s.ToJson();
            string target = draft != null ? PilotText.Callsign(draft.Callsign) : null;
            if (draft != null && !draft.HasCustomPortrait)
            {
                int faction = live != null && live.PortraitFaction >= 0 ? live.PortraitFaction : PortraitFactions.Local;
                draft = draft.Clone();
                draft.ApplySelection(PilotStudio.Frozen(draft.Name, draft.Callsign, null, faction));
            }
            if (!s.Save(draft, original, c => LiveUnsaved(c, live), out why)) return false;
            if (!Write())
            {
                store = SavedPilotStore.FromJson(backup, null);
                why = StudioWords.SaveFailed;
                return false;
            }
            CustomPilotRecord saved = s.Find(target);
            if (live != null && saved != null) WingPilotRoster.UpdateIdentity(live, saved);
            if (original != null && target != null && !string.Equals(original, target, StringComparison.OrdinalIgnoreCase))
            {
                MovePortrait(original, target);
                if (IsMe(original)) SetMe(target);
            }
            WingPilotRoster.Touch();
            return true;
        }

        public static bool Delete(string callsign, out string why)
        {
            why = null;
            SavedPilotStore s = Store;
            string backup = s.ToJson();
            if (!s.Remove(callsign))
            {
                why = callsign + " is not a saved pilot.";
                return false;
            }
            if (Write())
            {
                WingPilotRoster.Touch();
                return true;
            }
            store = SavedPilotStore.FromJson(backup, null);
            why = StudioWords.SaveFailed;
            return false;
        }

        public static void Import(out int added, out int skipped, out int files)
        {
            List<CustomPilotRecord> incoming = LoadFolder(Folder, out files);
            SavedPilotStore s = Store;
            string backup = s.ToJson();
            s.Import(incoming, c => LiveUnsaved(c, null), out added, out skipped);
            if (added > 0 && !Write())
            {
                store = SavedPilotStore.FromJson(backup, null);
                skipped += added;
                added = 0;
            }
            if (added > 0) WingPilotRoster.Touch();
        }

        public static bool Export(out int pilots)
        {
            pilots = Store.Records.Count;
            bool ok = AtomicFile.WriteAllText(Path.Combine(Folder, ExportFile), CustomPilotCodec.Encode(Store.Records), out string error);
            if (!ok) WingLog.Logger.LogWarning("[Pilots] could not export: " + error);
            return ok;
        }

        public static void Tally()
        {
            if (tallied || store == null) return;
            tallied = true;
            var roster = new List<WingPilot>();
            WingPilotRoster.Roster(roster);
            var lines = new List<MissionLine>(roster.Count);
            foreach (WingPilot p in roster) lines.Add(MissionLine.Of(p.Callsign, p.LastAircraft != null, p.Sorties, p.Kills, p.Xp));
            if (store.Tally(lines) && Write()) WingLog.Verbose("[Pilots] service records written");
        }

        private static List<CustomPilotRecord> LoadFolder(string dir, out int files)
        {
            var pilots = new List<CustomPilotRecord>();
            files = 0;
            try
            {
                if (!Directory.Exists(dir)) return pilots;
                foreach (string file in Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        pilots.AddRange(CustomPilotCodec.Decode(File.ReadAllText(file)).Pilots);
                        files++;
                    }
                    catch (Exception e)
                    {
                        WingLog.Logger.LogWarning("[Pilots] could not read " + Path.GetFileName(file) + ": " + e.Message);
                    }
                }
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning("[Pilots] could not list " + dir + ": " + e.Message);
            }
            return pilots;
        }

        public static void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                Process.Start(new ProcessStartInfo { FileName = Folder, UseShellExecute = true });
                WingToast.Show("Opened the Pilots folder");
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning("[Pilots] could not open the folder: " + e.Message);
                WingToast.Show("Pilots folder: " + Folder);
            }
        }

        public static BepInEx.Configuration.ConfigEntry<string> Me;

        public static bool IsMe(string callsign) =>
            Me != null && !string.IsNullOrEmpty(callsign) && string.Equals(Me.Value, callsign, StringComparison.OrdinalIgnoreCase);

        public static void SetMe(string callsign)
        {
            if (Me != null) Me.Value = callsign ?? "";
        }

        public static string PortraitFolder => Path.Combine(Folder, "Portraits");

        public static string PortraitPath(string callsign) => Path.Combine(PortraitFolder, PilotText.Callsign(callsign) + ".png");

        public static bool HasPortraitFile(string callsign)
        {
            try { return !string.IsNullOrEmpty(callsign) && File.Exists(PortraitPath(callsign)); }
            catch (Exception) { return false; }
        }

        public static bool LoadPortrait(string callsign, string source, out string why)
        {
            why = null;
            try
            {
                var info = new FileInfo(source);
                if (!info.Exists || info.Length > 32L * 1024 * 1024)
                {
                    why = "Pick a PNG or JPG under 32 MB.";
                    return false;
                }
                byte[] png = PilotPortrait.ToPortraitPng(File.ReadAllBytes(source));
                if (png == null)
                {
                    why = Path.GetFileName(source) + " is not a PNG or JPG image.";
                    return false;
                }
                Directory.CreateDirectory(PortraitFolder);
                File.WriteAllBytes(PortraitPath(callsign), png);
                PilotPortrait.Recheck(callsign);
                return true;
            }
            catch (Exception e)
            {
                why = "Could not read " + Path.GetFileName(source) + ": " + e.Message;
                return false;
            }
        }

        public static bool SavePortrait(string callsign, PortraitSelection look, string target, out string why)
        {
            why = null;
            try
            {
                byte[] png = HasPortraitFile(callsign) ? File.ReadAllBytes(PortraitPath(callsign)) : PilotPortrait.SelectionPng(look);
                if (png == null)
                {
                    why = "The portrait could not be drawn.";
                    return false;
                }
                File.WriteAllBytes(target, png);
                return true;
            }
            catch (Exception e)
            {
                why = "Could not write " + Path.GetFileName(target) + ": " + e.Message;
                return false;
            }
        }

        public static bool ClearPortrait(string callsign)
        {
            try
            {
                string path = PortraitPath(callsign);
                if (!File.Exists(path)) return false;
                string old = path + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(path, old);
                PilotPortrait.Recheck(callsign);
                return true;
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning("[Pilots] could not clear the portrait of " + callsign + ": " + e.Message);
                return false;
            }
        }

        private static void MovePortrait(string from, string to)
        {
            try
            {
                string a = PortraitPath(from), b = PortraitPath(to);
                if (!File.Exists(a) || File.Exists(b)) return;
                File.Move(a, b);
                PilotPortrait.Recheck(from);
                PilotPortrait.Recheck(to);
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning("[Pilots] could not carry the portrait of " + from + " to " + to + ": " + e.Message);
            }
        }

        private static bool LiveUnsaved(string callsign, WingPilot self)
        {
            WingPilot p = WingPilotRoster.FindByCallsign(callsign);
            return p != null && !ReferenceEquals(p, self) && (store == null || store.Find(callsign) == null);
        }

        private static bool Write()
        {
            if (locked)
            {
                WingLog.Logger.LogWarning("[Pilots] not writing " + Path.GetFileName(FilePath) + ": " + Problem);
                return false;
            }
            bool ok = AtomicFile.WriteAllText(FilePath, Store.ToJson(), out string error);
            if (!ok) WingLog.Logger.LogWarning("[Pilots] could not write " + Path.GetFileName(FilePath) + ": " + error);
            else Problem = null;
            return ok;
        }
    }
}
